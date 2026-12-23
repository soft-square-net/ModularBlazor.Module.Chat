# T7 — Group calls (design, not built)

Status: approved 2026-12-22 and built as described (see the README, "Group calls (T7)"). Decisions: LiveKit, groups and channels of one tenant, call history included, a LiveKit container in the playground.

## Why a media server

T5a/T5b calls are one-to-one WebRTC (peer to peer, TURN as the fallback). A mesh of peers breaks down past 3–4 people: every person uploads their video once per other person. Group calls need a **selective forwarding unit (SFU)**: each person sends one stream to the server, which forwards it to the others.

## Recommendation

Use **LiveKit**, self-hosted (Apache-2.0, a single Go binary or container, has a .NET server SDK for tokens and an official JS client). Reasons: it brings its own TURN/relay and simulcast, rooms and room permissions come from a signed token, and the module never touches media. Alternatives (mediasoup, Janus, Jitsi) need more custom signalling code in the module.

The module stays the only door. LiveKit holds no accounts and no chat data; it only knows a room name and a token we sign.

## Shape

- **Option block** `Chat:Sfu` — `Url` (wss), `ApiKey`, `ApiSecret`. Empty means group calls are off (the call buttons are hidden). Dev uses placeholders and a local container; no real keys are committed.
- **Rooms** map one to one to a conversation: room name `chat-{tenant}-{conversationId}`. Only members of a group or channel can join; a direct chat keeps using T5a.
- **`POST /calls/room`** (`chat.send`, member of the conversation): checks membership, the legal hold is irrelevant, then returns `{ url, token }`. The token is a short-lived JWT (about 10 minutes, renewed by the client), identity = user id, name = display name, grants `roomJoin`, `canPublish`, `canSubscribe` for that room only. A moderator-style user (owner of the group) additionally gets `roomAdmin` to mute or remove people.
- **Ring** reuses the existing live hub: the starter sends a `call-group` notice to the other members ("X started a call in Y", Join/Ignore). The notice is the only thing that goes through `ChatLive`; media and in-call signalling go straight to the SFU.
- **Client** `call.js` gains `joinRoom(url, token, video)` using the LiveKit JS client (loaded as a module asset of Module.Chat, pinned version, no CDN). A grid of tiles, mute, camera, leave, and "who is speaking".
- **End of call**: the room is deleted by LiveKit when the last person leaves (empty timeout 1 minute). The module records a `CallRecord` row (conversation, starter, started, ended, peak participants) via a LiveKit webhook (`room_started`, `room_finished`), signature-checked with the API secret. This gives the call history that T5 does not have.

## Cross-tenant

Not in T7. Rooms are per tenant. A call that includes people from another organisation stays 1:1 (T5b). A shared room would need both tenants' policy checks per join and one SFU shared between tenants; that is a separate decision.

## Multi-tenant and privacy

- One SFU deployment may serve many tenants; isolation is the room name plus the token grants. Tokens are minted only after the tenant-scoped membership check.
- No recording and no media storage. LiveKit egress stays off.
- The audit log records `call.group.join`-style entries only for moderator actions (remove, mute), not for ordinary joins.
- The legal-hold rules are unchanged: a call leaves no message content.

## Work items

1. `Chat:Sfu` options and `GET /calls/config` (is the SFU on).
2. Token minting (`LiveKit.Server` SDK or a 40-line JWT writer; prefer the JWT writer to avoid a dependency) with unit tests: grants, expiry, wrong member, SFU off.
3. `POST /calls/room`, the `call-group` notice and the UI (Join banner, tiles).
4. Webhook endpoint, `CallRecord` entity and migration (4 providers), history list in the chat.
5. Playground: a LiveKit container in the AppHost (placeholder keys), so the page can be tested.
6. Docs and README.

## What cannot be tested here

Real audio and video: the browser pane blocks the microphone and camera. We can test token minting, room join refusals, the notice and the UI shell. A real call needs two devices and a running LiveKit.

## Decisions needed

1. LiveKit as the SFU (recommended), or another.
2. Groups and channels only, same tenant only (recommended).
3. Call history in the same step (recommended), or later.
4. Whether the playground may start a LiveKit container (one Docker container, removed when the playground stops).
