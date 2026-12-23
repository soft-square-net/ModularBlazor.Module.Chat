# Encryption at rest per tenant: design note

Status: **built (T9).** The owner's decisions: encryption at rest now, search over a recent window in memory, `ITenantDataKeys` in the platform contracts, opt-in per tenant.

What differs from the proposal below:

- No per-property EF value converter: a converter cannot know the tenant's key or reach the tenant context. A `ChatDataInterceptor` seals in `SavingChanges` and opens in `InitializedInstance` (materialization), and puts the clear text back after the save, so objects in memory stay readable and the change tracker sees no change.
- The associated data is `"{tenantId}|{field}"` (the tenant and the field name), not the conversation: a sealed value copied to another tenant or another field does not open.
- The platform keeps no key table. The module keeps each tenant's data key, wrapped by the host's key ring (`ITenantDataKeys.CreateWrapped`), in its own tenant database (`chat.data_keys`).
- Sealed: message text and attachment list, conversation last-message preview, report text copy and note. A new column `Message.KeyVersion` records the key (0: clear). Search text is not stored for sealed messages.
- Only switching on is offered (`POST /encryption/enable`, `chat.manage`, audited as `encryption.enable`). A background job (`ChatEncryptionBackfill`) seals older rows. Key rotation (`POST /encryption/rotate`): a new key, the job re-seals older values; old keys are kept.
- Search of an encrypting tenant looks through the newest `Chat:EncryptedSearchWindow` messages (default 1000) of the caller's conversations, in memory, plus rows not sealed yet.


## What this is for

Today a message is protected by the database and by the platform (tenant-isolated databases, access checks). Someone with a database dump, a backup or a stolen disk reads every message in clear text. The goal of this note: a dump of a tenant's chat database is useless without a key the database does not hold, and one tenant's key cannot open another tenant's data.

It is **not** a defence against a platform operator who runs the host (the host holds the keys while it runs) or against a moderator with `chat.audit` (they read through the application). Say that plainly to customers.

## What the platform gives us (checked in the Platform checkout)

- `ISecretProtector` (`WebApi.Contracts/Security/Secrets.cs`): `Protect(SecretScope, string)` / `Unprotect`. Built on ASP.NET Data Protection with **one persisted key ring for the whole host**. `SecretScope(Purpose, TenantId, Subject)` makes a value unreadable under another scope, so isolation per tenant is by **derived purpose, not by a separate key**. Losing the key ring loses everything protected with it.
- `ISecretVault`: stores a secret outside the database and returns a reference; a deployment can plug in a real vault.
- Both are written for **small, write-only secrets** (API keys). Neither is designed for high-volume data: Data Protection is cheap per call, but every message read would pay it, and a vault round trip per message would not be acceptable.

So the platform has no per-tenant key service, no key rotation per tenant and no envelope-encryption helper. This note proposes adding the smallest thing that is missing.

## What would be encrypted

| Data | Encrypt? | Why |
|---|---|---|
| `Message.Text` | yes | the content |
| `Message.AttachmentsJson` | yes | file names and ids |
| `MessageReport.TextCopy` and the reporter's note | yes | a copy of message text |
| Legal-hold export | built from decrypted text at read time | nothing stored |
| Titles, member lists, ids, timestamps, call records | no | needed for listing and sorting; they reveal who talked to whom and when, not what was said |

`Message.SearchText` is the problem. It holds the text folded for search and is queried with `Contains` (`ConversationSpecs.cs`). Stored in clear it defeats the purpose; encrypted it cannot be searched in SQL.

## Proposal

**Envelope encryption with one data key per tenant.**

1. A new platform contract, `ITenantDataKeys` (proposed): `GetCurrentAsync(tenantId)` returns the active data key and its version; `GetAsync(tenantId, version)` returns an older one. Data keys are random 256-bit keys, themselves stored **wrapped by `ISecretProtector`** (scope: purpose `chat.data-key.v1`, tenant, version) in a small table. This keeps one key ring but gives each tenant its own data key, and rotation means a new version, not a new ring.
2. Chat stores each value as `v{version}.{nonce}.{ciphertext}` (AES-256-GCM, tenant id and conversation id as associated data, so a row copied to another chat or tenant fails to decrypt). The version in the value makes rotation lazy: new writes use the newest key, old rows stay readable, a background job can re-encrypt.
3. The data key is cached in memory per tenant for a few minutes. Decryption is local and fast.
4. Encrypt and decrypt in one place (an EF value converter on `Message.Text` and the other fields), so use cases do not change.

### Search

Three options, in order of preference:

- **A. Search only the recent window in memory.** Decrypt the last N messages of the caller's conversations and filter in the application. Simple and honest about cost; fine for chat sized data per person, poor for "search everything ever".
- **B. A blind index.** Store a keyed hash (HMAC with a separate per-tenant key) of each folded word. Exact word search works in SQL; prefix, partial and phrase search do not, and word frequency leaks. Arabic folding must happen before hashing.
- **C. Drop server-side message search for encrypted tenants.** Search titles and people only.

Recommendation: **A first**, and say in the UI that search covers recent messages. B only if customers insist.

### Retention, holds, reports

- Retention and erasure already tombstone text (`Text = ""`); an empty ciphertext is stored as empty, so nothing changes.
- Legal-hold export and a moderator's context read decrypt through the same converter and are already audited.
- A report keeps a text copy so it survives a deletion; that copy is encrypted with the same tenant key.

### Cross-tenant chats

Each organisation stores its **own copy** of an external chat, so each encrypts with its **own** tenant key. Nothing is sent between tenants encrypted at the Chat level; the transport is the existing `IExternalPeers` door. A tenant that turns encryption on does not affect the other side.

### Turning it on for an existing tenant

A per-tenant setting, off by default. When switched on: new messages are encrypted at once; a background job encrypts the old rows in batches (like the retention job), marking progress; reads accept both forms (a value without the `v{n}.` prefix is clear text). Switching off is not offered; it would mean writing clear text back.

### Backups and key loss

The data keys live in the database wrapped by the host key ring. A backup of the database **without** the key ring is useless, which is the point; so the key ring must be backed up separately and the runbook must say so. Losing the key ring loses the chats. That risk exists already for provider keys but is now much larger. Mitigation: a deployment can replace the key repository (the platform allows `IXmlRepository`) or the vault.

## What it costs

- One platform change (`ITenantDataKeys` and its table) in the Platform repo, then a Chat migration and converter. Two PRs in two repos.
- Every message read does one AES-GCM decrypt; measured cost is microseconds, but list pages of 50 to 100 messages should be checked.
- Search gets weaker (option A) unless a blind index is built.
- A support burden: "my chats are gone" after a lost key ring.

## Decisions needed

1. **Is this worth building now?** The threat covered is a stolen dump or backup, not the operator. Many customers run on disk or database encryption already.
2. **Search:** option A (recent window), B (blind index) or C (none)?
3. **Where does `ITenantDataKeys` live?** Proposed: Platform contracts, so Storage and Ai can use it too. If the owner prefers it inside Chat, the key table moves into the Chat database.
4. **Opt-in per tenant (proposed) or on for everyone?**

## Not covered

- Attachments in Storage (their own module and rules).
- Call media (the media server encrypts in transit; nothing is recorded).
- Metadata: who talked to whom, when, and how long calls lasted.
- Notifications and the live channel: they carry no message text today (only counts and ids); keep it that way.
