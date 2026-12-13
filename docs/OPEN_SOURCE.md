# Open-sourcing the Discord library: notes

Ideas for publishing `CordSharp.csproj` (formerly `Discord.csproj`) as a library other applications can use. These are notes, not decisions. They were
written on 2026-12-11; the competitor facts below are from that day and will age.

## The pitch

**Discord's API in C#, with nothing in between, and first-class voice.**

For developers who already know Discord's API and want a thin client, especially for audio bots (music, soundboards,
recording). It is not a general replacement for Discord.Net.

## Selling points

### 1. Close to Discord, no layer in between (the headline)

- **Discord's docs are the library's docs.** Models use Discord's wire names (`guild_id`, `app_permissions`). Discord.Net
  puts `IGuild` / `SocketGuild` / `RestGuild`, `Optional<T>` and its own naming in between, so users have to learn two APIs.
- **New Discord features take a field or one call.** The public `RequestAsync` reaches any route, so anything Discord ships
  can be used the same day. A thick library has to model it first and release a version.
- **Fewer bugs in the translation.** What Discord sends is what you get: no entity cache claiming a stale value, no
  "this property is null on the REST variant".
- **Easy to debug.** JSON in, the same fields out. When something is wrong, compare with Discord's docs and you're done.

### 2. DAVE and MLS in managed code, no `libdave`

DAVE (end-to-end encrypted voice) has been required for voice calls outside stage channels since 2026, so every library
needs it. Discord.Net (3.19+) and NetCord (1.0 betas) have it, but both wrap Discord's native C++ `libdave`; NetCord's
release notes require exactly libdave 1.3.0. Ours (`Dave/`, `Dave/Mls/`) is managed code on the .NET crypto classes. The only
native libraries are libsodium and libopus, which every voice library needs.

- No native C++ build for ARM, Alpine or unusual platforms; no `libdave` version that must match the library's.
- You can step through it in the debugger; failures are C# exceptions, not native crashes.
- Discord.Net is still fixing DAVE bugs: an MLS fix from November 2026 is not in a release yet, and a byte-order fix is open.

### 3. Voice receive and mixing that a real bot uses

Decrypted per-speaker PCM and speaking events (`VoiceClient.AudioReceived`, `UserSpeaking`), an audio mixer with several
tracks (music with a soundboard on top), PCM clips. dracabot's recorder and soundboard run on it. Discord.Net's voice
receive has a bug history (receiving with more than one person in the channel was fixed in June 2026).

### 4. A fake Discord for testing

Now the `CordSharp.Testing` package (2026-12-11).

`FakeDiscordHandler` / `RecordingHandler` and gateway dispatch without a socket run the 390 library tests in about a
second. Shipped as a testing package, users could unit-test their own bots against a fake Discord. As far as we know,
none of the big libraries offers that.

### 5. Small and readable

One assembly of about 190 files, with Newtonsoft as the only managed dependency.

### 6. HTTP interactions and webhook events (an extra, not a selling point)

`DiscordHttpReceiver` hands interactions and webhook events to the same handlers as the gateway; switching is just the URL
in the Developer Portal. Discord.Net has HTTP interactions through its REST client and NetCord has a hosting package, so
this is not unique.

## Where we lose

- **Maturity and community.** Discord.Net has about 3.5k stars, years of fixes, documentation and a lot of answers online.
- **No command framework.** Discord.Net's `InteractionService` and NetCord's services register and route commands from
  attributes. Ours is a registry on the client (`client.Commands`, `SlashCommandManager`): commands are added by hand with
  a handler, and the client runs them and keeps them away from `InteractionReceived`. No attributes, no typed parameters,
  no autocomplete or context menu routing. For most bot authors this is the deciding feature.
- **NetCord is the real modern competitor:** active development, System.Text.Json, voice with DAVE, ASP.NET hosting.
  Against NetCord, only points 1–4 remain.
- **Thin cuts both ways.** Users need to know Discord's API: snowflakes, partial objects, permission bitfields, and quirks
  like REST messages having no `guild_id`. That suits people who read Discord's docs anyway and puts off beginners who want
  `guild.Owner.SendMessageAsync()`.

## Keeping "thin" consistent

If thinness is the selling point, it has to hold everywhere, not just in most places:

1. **Keep the wire names on the models.** Rename only the client surface (`discordRest`, `voiseList`, `PremissiondUtil`, ...).
2. **Public, documented escape hatches:**
   - `DiscordRest.RequestAsync` for any route, typed or untyped. Already public.
   - The raw gateway stream: `DiscordClient.RawGatewayReceived`, every packet as sent, before the client handles it
     (done 2026-12-11).
   - Unmodelled fields: the 24 main models (`Message`, `User`, `GuildMember`, `Guild`, `Channel`, `Interaction`, ...)
     derive from `DiscordObject`, whose `ExtensionData` keeps fields without a member and writes them back out (done
     2026-12-11). In recorded traffic these are small (nulls, flags, timestamps): a few hundred bytes per cached object.
3. **Helpers are extras, never a layer.** `RespondAsync`, permission calculation and the cache stay optional on top of the
   raw models, and you can always step around them.

## What the DAVE claim needs to be believed

People will hesitate to trust crypto written by someone else:

- interoperability tests against `libdave` or the official clients
- published MLS test vectors (`tests/CordSharp.Tests/Vectors` is a start)
- ideally an outside review

A small voice sample (join, play, receive per speaker) is the best demo.

Status (2026-12-11):

- **RFC 9420 vectors:** done. `Dave/MlsRfcVectorTests.cs` runs the official mlswg vectors for cipher suite 2
  (crypto basics, tree math, key schedule, secret tree, transcript hashes, welcome, tree validation, TreeKEM, joining
  another implementation's group). All pass. Left out: PrivateMessage and PSKs, which DAVE doesn't use.
- **Interop:** `Dave/DaveInteropTests.cs` puts CordSharp and Davey (an independent DAVE implementation in Rust, on
  OpenMLS) in one group, with the test as the voice server: both commit directions, a third member, a remove, and
  Opus frames both ways. Needs Node and `npm ci` in `tests/CordSharp.Tests/Interop`, skipped otherwise; all pass (2026-12-11), including a tampered frame being refused. libdave itself has no
  published build to test against; the official clients are covered by the bot, which receives their audio in real calls.
- **Voice sample:** `samples/VoiceSample` (join, tone, record per speaker to WAV).
- **Outside review:** open.

## Work before a first release

### Split it into packages by what they need

| Package | Contains | Native dependencies | Status |
|---|---|---|---|
| `CordSharp` (core) | REST, models, interactions, gateway, cache, slash commands, `DiscordHttpReceiver`, voice state (`JoinVoice`, `IVoiceConnection`, op 4) | none: Ed25519 is managed (`Http/Ed25519.cs`) | done |
| `CordSharp.Voice` | `VoiceClient`/`VoiceNative`, `CreateVoice` extension, audio mixer, Opus, libsodium, DAVE/MLS, RTP, voice gateway types | libopus, libsodium | done |
| `CordSharp.AspNetCore` | `MapDiscordInteractions(pattern, receiver)` / `MapDiscordEvents(...)`, `DiscordEndpoints.HandleAsync` for own routing (from the bot's `DiscordWebhookApi.Handle`) | none | done |
| `CordSharp.Testing` | `FakeDiscord` (client without network, `Receive`/`Dispatch` gateway JSON), `FakeDiscordHandler` (fake REST, recorded requests), `RecordingHandler` (every callback), `RecordingLogger` | none | done |

How it was done (2026-12-11):

1. Managed Ed25519 verify (RFC 8032 vectors, checked against libsodium), the receiver dropped libsodium.
2. Voice separated inside one project: `IVoiceConnection` in core, `DiscordClient.JoinVoice` keeps the session reuse,
   deafen and rejoin logic; `CreateVoice` became an extension method with the same signature; the voice packet sends
   left `DiscordGateway` (`SendVoicePacket`/`SendVoiceBinary`, named apart so the generic `SendPacket` can't take them
   without the sequence); the raw voice recording hooks are static on `VoiceNative`.
3. `CordSharp.Voice` project (`src/CordSharp.Voice`), namespaces `CordSharp.Voice`, `.Audio`, `.Dave(.Mls)`, `.Opus`,
   `.LibSodium`, `.Gateway` (voice gateway types), `.Rtp`. Core lets it see its internals (`DiscordGateway`, the
   client's logger), so both are released together with the same version.

### REST-only mode

Done (2026-12-11). The people who want HTTP interactions often have no gateway at all (serverless, command-only bots):

```csharp
DiscordRest rest = new(token);
DiscordHttpReceiver receiver = new(rest, interaction => interaction.RespondAsync("hi").AsTask());
receiver.Commands.AddGlobalCommand("dice", "Rolls a die", new(), c => c.RespondAsync("4"), "dice");
await receiver.Commands.UpdateDiscord();
// web server: return await receiver.HandleInteractionAsync(signature, timestamp, body)
```

- `Interaction` responds through `Interaction.Rest` (a `DiscordRest`); setting `client` still sets it.
- `new DiscordRest(token)` works without a client; `ApplicationId` is set, the gateway user, or read from the token.
- The REST-only receiver has its own `Commands` registry (registered commands run there, the rest go to the callback)
  and an optional webhook event callback.
- Not in REST-only mode: the cache, so `SlashCommandManager.CreateApiCommand` (the bot's web API) needs a client.
- The ASP.NET Core side is `CordSharp.AspNetCore`: `app.MapDiscordInteractions("/discord/interactions", receiver)`.

### Settle the public API (only possible before people depend on it)

- **Name.** Done (2026-12-11): the library is **CordSharp** (assembly, project `CordSharp/CordSharp.csproj`, namespaces
  `CordSharp.*`). The test projects are `CordSharp.Tests` / `CordSharp.LiveTests`; sub-namespaces such as
  `CordSharp.DiscordTypes.RestTypes` were kept as they were.
- **Shrink the public surface.** Done (2026-12-11): 29 types in `Dave`, `Dave/Mls`, `DiscordTypes/BinaryPacket`,
  `LibSodium`, `Opus` and `Gateway`, plus `DiscordGateway`, are `internal`. Still public because the API or the bot uses
  them: `ConcurrentList` (`client.messages`), `StateMachine` (`client.state`), `OpusFrameDecoder`, `EncryptionMode`,
  `Sodium_aead_aes256gcm`. `PublicApiAnalyzers` tracks the rest in `PublicAPI.Unshipped.txt` (RS0016/RS0017 on any
  change); move it to `PublicAPI.Shipped.txt` with the first release. RS0026/RS0027 (optional parameters
  on overloads) are turned off in `CordSharp.Package.props` (2026-12-13): the overloads are the API's style, and after
  the first release a new parameter goes in a new overload.
- **Cancellation.** Done 2026-12-11: every async `DiscordRest` method takes an optional `CancellationToken ct` as its
  last parameter (a test checks new ones do too). The client's own async helpers and `Interaction.RespondAsync` don't yet.
- **Lifecycle and configuration.** Done 2026-12-11: `CreateAsync(token, DiscordClientOptions, ct)`, `StartAsync(ct)`
  (returns at READY, throws on a fatal close), `StopAsync` (waits for the gateway thread), `IAsyncDisposable`, the same
  on `DiscordShardManager`. The old `CreateAsync`, `Start` and `Stop` stay. Open: an optional `services.AddDiscord(...)`.
- **Logging.** Done 2026-12-11: `ILogger.ToDiscordLogger()` (`MicrosoftDiscordLogger`) next to `IDiscordLogger`; no
  console output left in the library.
- **JSON library.** Newtonsoft is on a beta (14.0.1-beta2). Decide between staying on Newtonsoft and moving to
  System.Text.Json before the first release; either works with wire-named models.
- **Footguns.** `new Attachment(..., string file)` reads the file if the string is a path that exists and otherwise
  attaches nothing. Use `byte[]` / `Stream` overloads plus an explicit `FromFile(path)`.
- **Handler dispatch.** Each handler call runs on its own `Task.Run`: no order, no backpressure. Document it or make it
  configurable.
- **User-Agent.** Discord wants `DiscordBot (<library url>, <version>)`; `DiscordConstants.UserAgent` is a placeholder.

### Packaging

- Done (2026-12-11): targets `net11.0;net10.0` (the LTS), no `LangVersion preview`.
- Native libraries: libsodium comes from NuGet, Opus only as Windows x64/x86 packages (Linux uses the system libopus).
  Document it or ship native packages per platform (only the Voice package needs them).
- Done (2026-12-11): MIT (`CordSharp/LICENSE`, author draca); package metadata in `CordSharp/CordSharp.Package.props`
  (version 0.1.0-preview.1, exact-version dependencies between the four packages, README, XML docs, symbols, SourceLink);
  User-Agent `DiscordBot (https://github.com/draca/CordSharp, <version>)`; CI in `.github/workflows/cordsharp.yml` (tests on
  .NET 10 and 11 incl. Davey interop, sample build, packages as artifact).
- Done (2026-12-13): publishing. `.github/workflows/release.yml` runs on a tag `v<Version>`: CI tests, a check that the
  tag matches `<Version>`, then pushes the four packages with symbols to nuget.org (Trusted Publishing, no stored API
  key) and makes a GitHub release. See "Releasing" in the README.
- SourceLink and the package's commit point at the repository the packages are built in: right once they are built
  in `github.com/draca/CordSharp`.
- A separate repository (`git subtree split` keeps the history) or the same one with the bot consuming the package.
  `CordSharp.LiveTests` needs a bot token, so it can only run in CI with a secret.
- `MISSING_FEATURES.md` could become the public roadmap.

## Suggested order

1. ~~Rename, shrink the public surface, add the API analyzer.~~ Done 2026-12-11.
2. ~~Make the thin-API escape hatches public (raw gateway event, extension data on the models).~~ Done 2026-12-11.
3. ~~REST-only mode for interactions.~~ Done 2026-12-11.
4. ~~Split the packages (core, Voice, AspNetCore, Testing).~~ Done 2026-12-11.
5. ~~Cancellation tokens, the options object, the `ILogger` adapter.~~ Done 2026-12-11.
6. DAVE credibility: interop tests, vectors, a voice sample.
7. ~~Packaging, license, CI.~~ Done 2026-12-11, except the move to its own repository and publishing.
8. Later, to widen the audience beyond audio bots: a command framework.

## Sources (checked 2026-12-11)

- [Discord.Net releases](https://github.com/discord-net/Discord.Net/releases),
  [DAVE PRs](https://github.com/discord-net/Discord.Net/pulls?q=DAVE),
  [DAVE issues](https://github.com/discord-net/Discord.Net/issues?q=DAVE)
- [NetCord releases](https://github.com/NetCordDev/NetCord/releases), [NetCord repo](https://github.com/NetCordDev/NetCord),
  [NetCord voice docs](https://netcord.dev/docs/NetCord.Gateway.Voice.html)
- [DSharpPlus repo](https://github.com/DSharpPlus/DSharpPlus)
- [Discord: A/V E2EE enforcement for non-stage voice calls](https://support.discord.com/hc/en-us/articles/38749827197591-A-V-E2EE-Enforcement-for-Non-Stage-Voice-Calls),
  [Meet DAVE](https://discord.com/blog/meet-dave-e2ee-for-audio-video)
