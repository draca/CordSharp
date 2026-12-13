# Discord library: gaps and bugs

An audit of the library (`src/CordSharp/`: gateway, REST, types, interactions) against Discord API v10.
Voice/DAVE was only checked at the API surface.

Every item gives the file and line where it shows up. **Section 1 lists bugs in code that already exists. Fix those first.** The later sections list features that are missing entirely.

> **Status (2026-11-14): everything in this document is done except the items under [Still open](#8-still-open).**
> Items marked ✅ are implemented and covered by tests in `CordSharp.Tests` (346 tests), and `CordSharp.LiveTests` has
> run them against the live Discord API (see [Live verification](#live-verification)). The new tests are in `Rest/RestInfrastructureTests.cs`, `Rest/RateLimiterTests.cs`,
> `Rest/EndpointTests.cs`, `Rest/InteractionFollowupTests.cs`, `Rest/AsyncApiTests.cs`, `Types/ModelTests.cs`,
> `Gateway/GatewayEventTests.cs`, `Gateway/ShardingTests.cs` and `Voice/RtpReceiveTests.cs`.

---

## 1. Bugs in existing features (fix first)

> **Status (2026-11-14): all of 1.1-1.15 are fixed.** While fixing 1.13, a related bug turned up: `Stop()` never ended the
> gateway loop, because `Connect()` replaced the token source the loop was watching. The gateway thread now has its own
> `runCts`. `CreateApplicationEmoji` lost its `roles` parameter, which application emojis don't accept. Presence is now
> settable with `DiscordClient.SetPresence(status, activity)`, and both `DeferAsync` methods take an `ephemeral` parameter.
>
> **Status (2026-11-14, project split):** the library is now its own project, `Discord/Discord.csproj`, with tests
> in `CordSharp.Tests`. Tests written during the split found and fixed four more bugs:
> - `EmbedBuilder` put `Url` into the image instead of `ImageUrl`.
> - A null `ulong?` snowflake was written as `""` instead of `null`, so `MessageReference` sent `"guild_id": ""`.
> - `Emoji.ToUrlEncode` percent-encoded every character.
> - The client didn't throw when `/gateway/bot` failed (`&&` should have been `||`).
>
> The split also made `DiscordRest` use one shared `HttpClient` (from section 3).

| # | Where | Problem | Effect |
|---|---|---|---|
| 1.1 | `DiscordClient.cs:521` (`GetOpCode`) | `session.sequence_number` is set to `-1` whenever a packet has `s == null`. Heartbeat ACK, Hello, Reconnect and Invalid Session all have `s == null`. | After every heartbeat ACK, the stored sequence is lost. Heartbeats send `null`, and **Resume sends `seq = -1`**, so resumes replay everything or fail. Only update the sequence when `s != null`. |
| 1.2 | `DiscordClient.cs:97-100` | `GUILD_MEMBER_ADD` and `GUILD_MEMBER_REMOVE` are routed to `HandleGuildMemberUpdate`. `HandleGuildMemberAdd` and `HandleGuildMemberRemove` (lines 939-963) are never registered. | `ClientHandler.UserJoined` and `UserLeft` **never fire**. Joins and leaves arrive as `GuildMemberUpdated` instead. |
| 1.3 | `DiscordClient.cs:859-865` | The member cache only re-adds a member if it removed one first. | New members never enter the cache. Removed members are re-added on `GUILD_MEMBER_REMOVE`, so the cache keeps users who left. |
| 1.4 | `Message.cs` + `Modules/Misc.cs:319` | Replies are sent in the `referenced_message` field. Discord reads `message_reference` when a message is created. The call in `Misc.cs` also passes `(msgid, channelId, guildId)` to a constructor whose parameters are `(message_id, guild_id, channel_id)`. | Replies are sent as plain messages. Guild and channel IDs are swapped. |
| 1.5 | `DiscordRest.cs:62-65` | In multipart uploads, the JSON part is added without the name `payload_json`. | Content, embeds and components on messages with attachments can be dropped. |
| 1.6 | `DiscordRest.cs:290-298` | `SendMessage` (channel messages) never collects `attachment.fileData`. Only `SendDmMessage` does. | File uploads only work in DMs. |
| 1.7 | `DiscordRest.cs:457-472` | `CreateApplicationEmoji` builds `imageData` but never adds it to the request body. The `FileStream` is also never disposed. | Creating an emoji always fails (`image` is a required field). |
| 1.8 | `Presence.cs:35-45` | The constructor assigns the *parameter* instead of `this.activities`, so `activities` stays `null`. The field is a `Dictionary`, but Discord expects an array of activity objects. `StatusTypes.invisable` is misspelled (Discord expects `invisible`). `since` is an `int`, but it holds a Unix timestamp in milliseconds, which overflows. | You can't set a custom status or activity. Invisible status is rejected. |
| 1.9 | `DiscordRest.cs:449-455` | `ListApplicationEmojis` indexes `list["items"]` without a null check. | Throws a `NullReferenceException` when the request fails. |
| 1.10 | `DiscordClient.cs:652-656` | `GetUser(ulong)` dereferences `member.user` when no member is found. | Throws a `NullReferenceException` for uncached users. |
| 1.11 | `DiscordRest.cs:95-100` | 429 handling deserializes the body and sleeps on `retry_after`. A Cloudflare 429 has an HTML body, which makes `rateLimit` null. | Throws a `NullReferenceException`. Read the `Retry-After` header as a fallback. |
| 1.12 | `DiscordClient.cs:411-425` | On Invalid Session (op 9), the client resumes or identifies immediately. Discord requires a random 1-5 s wait first. | Can cause repeated invalid sessions and burn identify quota. |
| 1.13 | `DiscordGateway.cs` + `DiscordClient.HandleDisconnect` | The close code is passed to `HandleDisconnect` but ignored. The client always reconnects and resumes. | Fatal codes (4004 auth failed, 4010-4014 bad shard/intents) loop forever. 4007 and 4009 should identify again instead of resuming. |
| 1.14 | `DiscordRest.cs:62,76` | JSON bodies are sent as `Encoding.Unicode` (UTF-16). | Works today but isn't standard. Use UTF-8. |
| 1.15 | `Interaction.DeferAsync` | Deferral is always ephemeral. | You can't defer a public response. |

---

## 2. Gateway

> **Status (2026-11-14): gateway reliability is done.** Items marked ✅ below are fixed and covered by
> `CordSharp.Tests/Gateway/GatewayReliabilityTests.cs`. Changes worth knowing:
> - The client now identifies/resumes right after Hello. The jittered first heartbeat runs on its own thread instead of
>   blocking the receive thread, and identify no longer waits for the first ACK. `ClientState.HeartBeat_Ack` is gone.
> - A heartbeat that is still un-ACKed when the next one is due drops the socket without a clean close, so the
>   session resumes on reconnect.
> - `DiscordClient.guilds` and `members` are now `IReadOnlyList<T>` snapshots instead of `List<T>`. Code that
>   modified them directly no longer compiles. The library updates them internally (tests use the internal `UpdateMembers`).

### Missing protocol handling
- ✅ **Server-requested heartbeat (op 1).** No handler is registered for `(Heartbeat, UNKNOWN)`. When Discord asks for an immediate heartbeat, the client ignores it.
- ✅ **Zombie connection detection.** The client never checks whether the previous heartbeat was ACKed before it sends the next one. A half-dead socket can stay "Ready" indefinitely.
- ✅ **Close-code handling.** Fixed with 1.13. There is still no enum of gateway close codes.
- ✅ **`session_start_limit`.** `/gateway/bot` returns the remaining identify quota, but the client ignores it. *Now
  exposed as `DiscordClient.SessionStartLimit`, counted down on identify; when it reaches 0 the client re-checks
  `/gateway/bot` and waits for the reset before connecting.*
- ✅ **Outbound gateway rate limit.** Discord allows 120 events per 60 s. The client has no limiter. *`Gateway/GatewaySendLimiter`:
  ordinary sends wait, 10 slots are reserved so heartbeat/identify/resume never wait.*
- ✅ **Compression.** No `zlib-stream` or `zstd-stream` support, and `compress` is always null. *`DiscordClient.UseCompression`
  turns on `zlib-stream` (`Gateway/ZlibStreamDecoder`, one inflate context per connection). Off by default. `zstd-stream`
  is not supported because .NET 10 has no built-in zstd.*
- ✅ **Sharding.** `shard` is always null. This is fine below 2,500 guilds, but there is no code path for more. *Set
  `ShardId`/`ShardCount` before `Start()`; `RecommendedShardCount` comes from `/gateway/bot`. One client per shard;
  `DiscordShardManager` runs them all (see below).*
- ✅ **Multi-shard management.** *`DiscordShardManager.CreateAsync(token, logger, shardCount?)` logs in once and builds
  one `DiscordClient` per shard (recommended count by default). All shards share one `DiscordRest`, so REST rate limits
  are shared, and one `Gateway/IdentifyGate`, which spends the identify quota and keeps to `max_concurrency`: shards with
  the same `shard_id % max_concurrency` identify at least 5.5 s apart, the others in parallel. A client takes its
  identify turn before opening the socket, so it doesn't sit idle after Hello. `GetShard(guildId)` finds a guild's shard,
  `Guilds` lists all cached guilds, `AddClientHandler` takes a handler or a per-shard factory. DMs only arrive on shard 0.
  A lone `DiscordClient` uses its own gate, which replaced its old quota code. The bot itself still runs one
  unsharded `DiscordClient`.*
- ✅ **Request Guild Members (op 8).** The opcode is defined but unused. Members are fetched over REST instead (see 3).
  *`DiscordClient.RequestGuildMembers(...)`; chunks fill the member cache and call `ClientHandler.GuildMembersChunk`.*
- ✅ **Update Presence (op 3).** Now public as `DiscordClient.SetPresence(status, activity)`.
- ✅ **Request Soundboard Sounds (op 31).** The opcode is defined but unused. *`DiscordClient.RequestSoundboardSounds(guildIds)`,
  answered by `ClientHandler.SoundboardSounds`.*
- ✅ Gateway close codes are now an enum (`GatewayCloseCode`) with `GatewayCloseCodes.IsFatal/RequiresNewSession`.
- ✅ Intents are settable (`DiscordClient.Intents`), the default is unchanged.

### ✅ Dispatch events not handled
Only about 30 events are parsed. Any other event is logged as "Unknown event type" and dropped. *All events in the
table now have a `ClientHandler` callback. Events that change cached data (`GUILD_UPDATE`, `GUILD_EMOJIS_UPDATE`,
`GUILD_STICKERS_UPDATE`, `GUILD_MEMBERS_CHUNK`, `THREAD_LIST_SYNC`, `MESSAGE_DELETE_BULK`, `USER_UPDATE`) update the
cache first. Events Discord adds later go to `ClientHandler.UnhandledEvent(type, json)`. A payload that fails to parse
is logged instead of ending the gateway thread.*

| Area | Missing events |
|---|---|
| Guild | `GUILD_UPDATE`, `GUILD_BAN_ADD/REMOVE`, `GUILD_EMOJIS_UPDATE`, `GUILD_STICKERS_UPDATE`, `GUILD_MEMBERS_CHUNK`, `GUILD_AUDIT_LOG_ENTRY_CREATE`, `GUILD_INTEGRATIONS_UPDATE`, `GUILD_SOUNDBOARD_*` |
| Messages | `MESSAGE_DELETE_BULK`, `MESSAGE_REACTION_REMOVE_ALL` (in the enum but has no handler), `MESSAGE_REACTION_REMOVE_EMOJI`, `MESSAGE_POLL_VOTE_ADD/REMOVE` |
| Channels | `CHANNEL_PINS_UPDATE`, `THREAD_LIST_SYNC`, `THREAD_MEMBER_UPDATE`, `THREAD_MEMBERS_UPDATE`, `STAGE_INSTANCE_*`, `VOICE_CHANNEL_EFFECT_SEND` |
| Other | `INVITE_CREATE/DELETE`, `WEBHOOKS_UPDATE`, `AUTO_MODERATION_*`, `ENTITLEMENT_*`, `INTEGRATION_*`, `USER_UPDATE`, `PRESENCE_UPDATE` (the intent is deliberately excluded) |

### ✅ `ClientHandler` callbacks missing for events that *are* handled
Channel, thread and role create/update/delete events only update the cache, so modules can't react to them. `MESSAGE_REACTION_REMOVE_ALL`, `GUILD_UPDATE` and `RESUMED` also have no callback.
*Added `ChannelCreated/Updated/Deleted`, `ThreadCreated/Updated/Deleted`, `RoleCreated/Updated/Deleted`,
`ReactionsCleared`, `GuildUpdated` and `Resumed`.*

### Robustness
- ✅ Handlers run with `Task.Run` fire-and-forget, so exceptions inside a handler are never observed or logged. *Now logged at Error level with the handler and callback name; other handlers still run.*
- ✅ `guilds` (`List<GuildCreate>`) and `members` (`List<GuildMember>`) are plain lists. The gateway thread writes to them while handler tasks read them, so they aren't thread-safe. `guild.channels`, `guild.threads` and `guild.roles` have the same problem. *Now copy-on-write: writers swap in a new list under a lock, so a list you hold is never changed. `ConcurrentList.ToArray/ToList` also now take its lock.*
- ✅ `HandleHello` calls `Thread.Sleep` for the heartbeat jitter on the gateway receive thread.
- ✅ The whole library is synchronous (`.GetAwaiter().GetResult()` everywhere). Methods marked `async` don't await anything.
  *The REST API is async only (2026-11-14): every `DiscordRest` method is `*Async`, the sync methods are gone, and a
  test fails if one comes back. Calls that used `out` now return `DiscordResponse<T>` (`Value`, `IsSuccess`,
  `Error`, `Response`). Methods that returned the object directly still do, as `Task<T>`. The rate limiter and
  retries wait with `Task.Delay`. Login is `DiscordClient.CreateAsync`, and the cache helpers that fall back to REST
  are `GetMemberAsync`, `GetMembersAsync`, `GetMessageAsync` and `GetMessagesAsync`. The gateway receive loop and the
  voice threads stay blocking on purpose, each on its own dedicated thread instead of a thread pool thread.*

---

## 3. REST

### Infrastructure
- ✅ **No per-route rate-limit buckets.** The `X-RateLimit-*` and `X-RateLimit-Bucket` headers are ignored. The client only reacts after it receives a 429, and `Thread.Sleep` blocks the calling thread.
  *`Rest/RestRateLimiter`: learns buckets from the headers, counts them per major parameter, reserves a slot
  before sending, and waits before a request instead of after the 429. The async API waits with `Task.Delay`.*
- ✅ **No global rate limit** (50 requests/s). *Also in `RestRateLimiter`; a global 429 blocks every route; interaction
  callbacks are exempt.*
- ✅ **A new `HttpClient` is created for every request** (`DiscordRest.cs:84`), which risks socket exhaustion. Use one shared instance or `IHttpClientFactory`.
- ✅ **No `X-Audit-Log-Reason` support** for moderation actions. *Every changing call takes an optional `reason`.*
- ✅ **No retry on 5xx or transient network errors.** *502/503/504 and network errors are retried 3 times with backoff.
  500 is not retried, because the request may already have been applied. A request that can't be sent
  comes back as a 503 response instead of `null`, which used to cause `NullReferenceException`s in callers.*
- ✅ **No `User-Agent` header.** Discord requires `DiscordBot ($url, $version)`. *`DiscordConstants.UserAgent`.*
- ✅ Errors come back as a bare `HttpResponseMessage`. The Discord error body (`code`, `message`, `errors`) is never parsed into a typed error.
  *`response.GetDiscordError()` returns a `DiscordError`; error logs use it.*
- ✅ The DM channel cache (`dmchannels`) caches a `null` channel when the create call fails.

### ✅ Missing endpoints
*Everything in the table below is in `DiscordRest.Endpoints.cs`. "Modify" methods take an object holding only the
fields to change, e.g. `new { topic = "x" }`. Changing command permissions needs a user's OAuth2 token, so only
reading them is implemented. `GetGuildMembers` now pages through the whole guild.*

Already implemented: messages (send, edit, delete, bulk delete, get), pin, list pins, create reaction, threads (create, add/remove member), roles (create, delete), members (get, list, modify), scheduled events (create, modify, delete), commands, application emojis, stickers, voice status, leave guild.

Missing:

| Area | Endpoints |
|---|---|
| Reactions | delete own/user reaction, get reactions, delete all, delete all for an emoji |
| Messages | unpin, crosspost, message history pagination (`before`/`after`/`around`; `GetMessages` only takes `limit`), start thread from a message, polls (create, end, get voters) |
| Channels | create guild channel, modify channel, edit/delete permission overwrites, invites, typing indicator, follow announcement channel |
| Threads | join/leave, list active/archived, get thread member(s), forum post creation |
| Guild | modify guild, list channels, list/modify roles (role `PATCH` is missing, positions), member search, add/remove a single member role, kick (`DELETE member`), bans (list, get, create, remove, bulk), prune, audit log, guild emojis/stickers CRUD, invites, widgets, onboarding |
| Members | **pagination**. `GetGuildMembers` stops at 1000 and doesn't use `after`. |
| Scheduled events | list/get events, get event users (the gateway sends add/remove, but REST lookups are missing) |
| Commands | edit/delete individual commands, command permissions |
| Webhooks | everything: create, execute, edit or delete webhook messages |
| Auto-moderation | all rules endpoints |
| Users | modify current user, list own guilds |
| Other | stage instances, soundboard, entitlements/SKUs, application role connection metadata |

---

## 4. Interactions

- ✅ **Follow-up messages are missing:** `POST /webhooks/{app_id}/{token}`, plus editing and deleting a follow-up. You can't send a second message after the first response, and you can't send a visible message after an ephemeral deferral.
- ✅ **No response helpers** for `UPDATE_MESSAGE` and `DEFERRED_UPDATE_MESSAGE` (component clicks), or for `APPLICATION_COMMAND_AUTOCOMPLETE_RESULT`. The enum values exist, but the payload helpers don't.
  *`FollowupAsync`, `EditFollowupAsync`, `DeleteFollowupAsync`, `GetOriginalResponseAsync`, `UpdateMessageAsync`,
  `DeferUpdateAsync` and `AutocompleteAsync` (capped at 25 choices).*
- ✅ **No attachments in interaction responses.** *`files:` on `RespondAsync`, `UpdateMessageAsync`, edits and follow-ups.*
- ✅ There is no `?with_response=true` support, so the callback response object is never read. *`InteractionResponseWithResultAsync`.*
- ✅ The code uses `client.CurrentUser.id` as the application ID. That works for bots, but `interaction.application_id` is already available on the interaction.
- ✅ `Interaction` is missing fields: `app_permissions`, `locale`, `guild_locale`, `entitlements`, `authorizing_integration_owners`, `context`, `attachment_size_limit`.
- ✅ `PING` (type 1) is only relevant for an HTTP interactions endpoint, which isn't supported. That's fine as long as the bot stays gateway-only.
  *`DiscordHttpReceiver` takes interactions and webhook events over HTTP (Ed25519 via libsodium), answers PING, and
  passes the rest to the same handlers; the bot serves it at `/api/discord/interactions` and `/api/discord/events`.*

---

## 5. Models and types

- ✅ **`Message`** is missing `guild_id`, `member`, `type`, `flags`, `mentions`, `mention_roles`, `mention_everyone`, `edited_timestamp`, `pinned`, `webhook_id`, `reactions`, `message_reference` (see 1.4), `allowed_mentions` (outbound), `poll`, `message_snapshots`, `interaction_metadata` and `nonce`.
  - Without `allowed_mentions`, bot output can ping `@everyone` or roles whenever the text contains them.
    *Behaviour change: `DiscordRest.DefaultAllowedMentions` is now `AllowedMentions.NoEveryone` (users, roles and
    replied authors ping, `@everyone`/`@here` never do). Set it to `null` for the old behaviour. Message edits now send
    only the editable fields (`MessageEdit`).*
- ✅ **`Channel`** only has `id`, `type`, `guild_id`, `name` and `bitrate`. It's missing `parent_id`, `position`, `topic`, `nsfw`, `permission_overwrites`, `user_limit`, `rate_limit_per_user`, `thread_metadata`, `owner_id`, `available_tags` (forum) and `last_message_id`.
  - `Channel.cs` imports `System.Text.Json.Serialization`, so its `[JsonConverter]` attributes are ignored by Newtonsoft. Check that this is intentional.
    *It wasn't intentional. Fixed in `Channel.cs`, and in `Guild.cs`, which had the same problem.*
- ✅ **Message components:** only the legacy types 1-8 are supported. **Components V2** is missing: Section (9), Text Display (10), Thumbnail (11), Media Gallery (12), File (13), Separator (14), Container (17), Label (18) and File Upload (19). The `IS_COMPONENTS_V2` flag (`1 << 15`) is also missing from `MessageFlags`.
- ✅ **`MessageFlags`** is not marked `[Flags]` and stops at `HAS_SNAPSHOT`. *Also a bug: `SUPPRESS_NOTIFICATIONS`,
  `IS_VOICE_MESSAGE` and `HAS_SNAPSHOT` were `1<<9..11` instead of `1<<12..14`.*
- ✅ **Polls:** no model at all. *`Poll.Create(question, answers, hours)` on `Message.poll`; `EndPoll`, `GetAnswerVoters`,
  vote events.*
- ✅ **Permissions:** check that `Permissions.cs` covers the newer bits (`SEND_POLLS`, `USE_EXTERNAL_APPS`, `CREATE_GUILD_EXPRESSIONS`, `SET_VOICE_CHANNEL_STATUS`, and so on). Permission computation from overwrites is missing because `Channel` has no overwrites.
  *Also a bug: the enum was an `int`, so every bit from 32 up (`REQUEST_TO_SPEAK` onwards) wrapped around to a low
  bit. It is now a `[Flags] ulong` with the new bits. `guild.GetPermissions(member, channel)` applies overwrites.*
- ✅ **No cached `Guild` update path.** `GuildCreate` is replaced on reconnect but never patched by `GUILD_UPDATE`.

---

## 6. Voice (surface only)

- ✅ `VoiceClient` only exposes sending (`SendVoice`). There is no public API for receiving audio or for speaking events per user, even though DAVE decryption exists internally.
  *`VoiceClient.UserSpeaking` and `AudioReceived` (decrypted Opus frame plus 48 kHz stereo PCM). Turn it on with
  `CreateVoice(..., receiveAudio: true)`; the bot then joins undeafened. The old receive code decrypted with a zero
  nonce and the wrong AAD, and its loop exited straight away. It is replaced by `RtpReceive`, which is tested against
  the send path. The full receive pipeline has not been tried in a real call yet.*
- ✅ No stage channel helpers (request to speak, suppress). *`ModifyCurrentUserVoiceState`, `ModifyUserVoiceState`, stage
  instance CRUD.*
- ✅ No soundboard playback. *`SendSoundboardSound` (Discord plays it, the bot must be in the channel) and soundboard CRUD.*
- ❌ No video. *Not planned. Probed live on 2026-11-24 with a bot token (probe code not kept):*
  - *Sending is blocked by Discord. The voice server accepts everything: Identify with `video`/`streams` gets video
    ssrcs in Ready, VP8 in Select Protocol `codecs` is negotiated, op 12 is accepted and other clients ask for the
    stream (op 15). DAVE-encrypted VP8 frames went out without errors. But the main gateway turns `self_video: true`
    back to `false` for bots, so clients show no camera. Go Live (gateway op 18) closes the gateway with
    `4001 Unknown opcode`.*
  - *Receiving works. With video asked for in Identify, the server sends op 12 with the other user's video ssrc,
    their VP8 packets (payload type 101, rtx on 96/102) arrive, and the existing `DaveDecryptor` decrypts the frames
    (VP8 keeps 10 header bytes in the clear on keyframes, 1 on delta frames). ffmpeg decoded them. Without RTCP
    receiver reports or keyframe requests the sender dropped to about 4 fps.*
  - *Identify with video once got 4006 with another user in the call; it did not repeat.*

---

## 7. Suggested order

1. ✅ **Gateway correctness:** fixes 1.1, 1.12 and 1.13, op 1 heartbeat requests, zombie detection, handler error logging and thread-safe caches.
2. ✅ **Event routing:** fixes 1.2 and 1.3, and give channel/role events a `ClientHandler` callback.
3. ✅ **REST correctness:** fixes 1.4-1.7, 1.11 and 1.14, a shared `HttpClient`, per-route buckets, and `allowed_mentions`.
4. ✅ **Interaction follow-ups and update responses.**
5. ✅ **Model completeness** for `Message` and `Channel`.
6. ✅ **New endpoints** as modules need them (moderation, webhooks, pagination).
7. ✅ Components V2, polls, compression and sharding.

---

## Live verification

✅ `CordSharp.LiveTests` (see `CordSharp.LiveTests/README.md`) ran every feature against a real guild on 2026-11-14 and
recorded the traffic as anonymized test vectors in `CordSharp.Tests/Vectors/Live/`, which `CordSharp.Tests` replays.
The items this document called out:

- ✅ **Sharding.** `DiscordShardManager` with 2 shards: both READY with the right `shard` array, the guild arrives on
  shard `(guild_id >> 22) % 2` (`Gateway.Sharding`, replayed by `RecordedShardsMatchDiscordsRouting`).
- ✅ **Compression.** A `zlib-stream` client reaches READY and keeps decoding after it (`Gateway.Compression`).
- ✅ **Default `allowed_mentions`.** `@everyone` in content doesn't ping (`Messages.AllowedMentionsDefault`).
- ✅ **Voice receive.** Audio from a real user decodes, with DAVE end-to-end encryption, in both directions and after
  a re-key (`Voice.Dave`).
- ✅ **Rate limits.** The run used 109 buckets and emptied 14; a real 429 on `/gateway/bot` was waited out and
  retried. No test fills a bucket on purpose.

The live run also found and fixed: the poll expire route, the sticker pack route, sticker upload Content-Type, and the
`VOICE_CHANNEL_STATUS_UPDATE` / `VOICE_CHANNEL_START_TIME_UPDATE` events, and a bot alone in a DAVE channel never
becoming ready: Discord only sends op 25 to a lone member, so no transition came. `DaveSessionManager` now raises
DaveReady on op 25 when no other user is known; audio goes out in DAVE passthrough until the first transition
(`Voice.AloneNoDave`, `Dave/DaveAloneTests.cs`).

## Compared with Discord.Net 3.20.2 (2026-12-11)

Added after diffing routes and events with Discord.Net:
- ✅ **Modal choice components:** `RadioGroup` (21), `CheckboxGroup` (22) and `Checkbox` (23), with `ChoiceOption`, and
  `file_types` on `FileUpload`. `ModalBuilder` has `AddLabel`, `AddRadioGroup`, `AddCheckboxGroup`, `AddCheckbox` and
  `AddFileUpload`. Labels go into the modal as they are; other inputs are still wrapped in an action row.
- ✅ **Voice state lookups:** `GetCurrentUserVoiceStateAsync` and `GetUserVoiceStateAsync` (404 when not in voice).
- ✅ **Guild message search:** `SearchGuildMessagesAsync(guild_id, GuildMessageSearch)`. While Discord is still
  indexing, the result has `IndexNotReady` and `retry_after`, and no messages.

Left out on purpose: the frameworks built on top (command modules, an entity object model, a message cache), HTTP
interactions, OAuth2 Bearer tokens, and small endpoints such as the welcome screen, vanity URL and SKU subscriptions.

## 8. Still open

- **`zstd-stream` compression.** Needs a zstd library; `zlib-stream` is supported.
- **Command permission editing.** Discord only accepts a user's Bearer token for it, which the bot doesn't have.
