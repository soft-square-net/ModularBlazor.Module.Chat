# T8 — Group calls across organisations (design, not built)

Status: the five decisions at the end were accepted as recommended on 2026-12-23. Nothing is built yet.

## Where we are

- **T5a** one-to-one calls inside a tenant, peer to peer.
- **T5b** one-to-one calls across tenants: the signal travels through `IExternalPeers`, both tenants' policies (`AllowCalls`) and the block list are checked, and the browser uses TURN relay only, so neither person learns the other's address.
- **T7** group calls inside one tenant on LiveKit. Room `chat-{tenant}-{conversation}`, the token is minted by the tenant that owns the conversation, the webhook writes a `CallRecord` in that tenant.
- **External chats are always a pair** (key `x:{pairId}`, one person on each side). There is no cross-tenant group conversation, so there is nothing for a room to hang from today.

T7 states the limit: "a shared room would need both tenants' policy checks per join and one SFU shared between tenants; that is a separate decision." This note is that decision.

## The problem

Two organisations want one call with several people from each (an editorial desk and an agency desk, a press conference with partners). Today they can only do separate 1:1 calls. Three things are new compared with T7:

1. **Who owns the room.** Tokens, the webhook and the history live in one tenant's database.
2. **Who may be in it.** A person from tenant B must not end up in a room with a person from tenant C unless B and C allow each other. With only a host and a guest tenant this is simple; with three or more it is a pairwise question.
3. **Who sees whom.** A room shows every participant's name to everyone. Putting a colleague into a call exposes that colleague to the other organisation.

## Options

**A. Pair room (recommended for the first step).** A call is started from an existing external chat. The room belongs to that chat: `chat-x-{pairId}`. Exactly two tenants take part (the pair's tenants). Each side's pair member can add colleagues of *their own* tenant to the call. Both tenants' `AllowCalls` and block lists apply to every join.
- Reuses what exists: the pair is already consented (invitation accepted), both policies are known, the door is in place.
- Limit: two organisations only.

**B. Host group with guest tenants.** The host tenant's own group or channel is opened to named guests of other tenants. Needs a new kind of conversation membership (guests), a consent step per guest and pairwise checks for guest tenants among themselves. Much larger; it is really "external group chat" and should be its own tier (T9) rather than a call feature.

**C. Guest links.** The host hands out a link, anyone joins. Rejected: it bypasses both tenants' policy and block list and makes the SFU an open door.

Recommendation: **A now**. B only when external group chats exist.

## Shape of option A

- **Room.** Name `chatx-{host}-{pairId}` (built, the host is in the name so the tenant-less webhook finds it: the prefix differs from `chat-` so a pair id can never read as a tenant and a conversation). The `pairId` is already known to both tenants. The SFU is one deployment shared by the platform, configured at host level (`Chat:Sfu`, as in T7). No per-tenant secret; isolation is the room name plus the token grants.
- **Home of the room.** The host is the tenant with the smaller id (built: both sides agree without asking, and a call started from both sides is one room; the first draft said "the starter"). The host mints tokens and receives the webhooks. The other tenant's people never talk to the SFU's secret: they ask the host through the door.
- **Joining from the other tenant.** A person of tenant B presses Join. Tenant B's module checks its own side (policy, `AllowCalls`, block list, membership in the pair or being an added colleague), then runs `RequestExternalRoomTokenCommand(pairId, fromTenant, userId, displayName)` in the host's scope through `IExternalPeers`. The host checks its side again (policy, block list, that the pair exists and that the person is the pair's peer or was added), mints the token and returns it. Nothing is accepted from a client; no endpoint takes this command.
- **Adding colleagues.** `AddToExternalCallCommand` is run by the pair member of one tenant and names colleagues of the same tenant only. It sends the other side a notice ("X from organisation B wants to add Y and Z; accept?"). The pair member of the other tenant accepts or declines, so nobody is shown to an organisation without a person of that organisation agreeing. Added colleagues are listed in the room record, so a later join can be checked.
- **Token.** Same as T7: short-lived (about 10 minutes, renewed), identity = `{tenant}:{userId}` (the tenant prefix avoids a clash between users of different tenants), display name, grants for that one room, never `roomAdmin` for guests. Only the host's pair member may mute or remove people from the other side.
- **Relay.** The SFU is the only party that sees participants' network addresses; participants do not see each other's. So the T5b rule "relay only, no STUN" is not needed for the room itself, but the SFU must not be reachable in a way that leaks addresses through its own `rtc` settings (use the server's node IP as it is configured for T7).
- **Ring.** The starter's tenant sends a `call-group` notice to the pair's other tenant through the door; that tenant rings the local people who may join (the pair member, and added colleagues once accepted). It goes over the live hub only; nothing is stored.
- **Webhook and history.** The SFU webhook arrives at the host. The host writes its `CallRecord`. When the room ends it hands the finished call to the other tenant through the door (built as `ReceiveExternalCallRecordCommand`: one message at the end, not an event per step), so each organisation has the history in its own database. The record holds times, the peak and the starter's display name (which may be a colleague), nothing else; if the other tenant is down the host marks the record as waiting and the outbox job retries every minute for up to a week.
- **Policy.** New flag `AllowGroupCalls` next to `AllowCalls` (default off), on both tenants. Without a configured SFU the feature is hidden, as in T7.
- **Policy change mid-call.** Same rule as T5b: the check runs on each token request, so a call ends for a side at its next token renewal after that side switches it off or blocks the other. The host can also remove participants at once (SFU admin call).
- **Moderation and audit.** Mute/remove by the host's pair member is audited in the host (`call.group.remove`); invitations of colleagues are audited in the inviting tenant. Joins are not audited, as in T7. A report of a person in a call is not part of this step.
- **Legal hold.** Unchanged: no media, no recording, no message content. A held pair chat keeps its call history rows.
- **Privacy.** No recording, no egress. A person's display name is sent to the other tenant only when they join. Block list on either side prevents the join, and the blocked side learns nothing beyond "not allowed".

## Failure modes to handle

- The other tenant is down: token requests fail with a clear message; calls already running are unaffected (the SFU keeps the room), renewal fails at the next token.
- Duplicate or racing starts from both sides: the room name is the same, so the second start joins instead of ringing again (the host's `CallRecord` tells which).
- A colleague is removed from the tenant while in a call: the token expires at renewal; the check at renewal fails.
- A pair is blocked or the policy is switched off during a call: as above.

## Work items

1. `AllowGroupCalls` on `ExternalPolicy` (migration, 4 providers) and the policy page.
2. Room naming for pairs, `ParseRoom` for the `chat-x-` form, token identity with tenant prefix (unit tests: names, grants, no admin for guests, wrong tenant).
3. `RequestExternalRoomTokenCommand` and handler (both sides' checks, tests with two tenants as in the T5b tests).
4. `AddToExternalCallCommand`, the accept notice, the added-colleagues list (new table, migration).
5. Ring and call events across the door, `ReceiveExternalCallEventCommand`, history in both tenants.
6. Client: Join from an external chat, the add-colleagues dialog, tiles show the organisation next to the name; Arabic strings.
7. Playground: two tenants (acme, globex) already exist; add a seeded pair for tests. README and this note updated.

## What cannot be tested here

Real audio and video (the built-in browser blocks the microphone and camera). We can test token minting, both sides' refusals, the add-colleague consent, the notices and the UI shell. A real cross-organisation call needs two devices (or two profiles on two machines) and a running LiveKit.

## Decisions (accepted as recommended, 2026-12-23)

1. Option A first: a pair room for two organisations; option B waits for external group chats.
2. Colleagues are added only with the other side's pair member agreeing.
3. Only the host's pair member can mute and remove people.
4. New flag `AllowGroupCalls` on both tenants, default off (not a reuse of `AllowCalls`).
5. One platform-wide SFU, the secret kept at host level.
