# Discord live tests

`CordSharp.Tests` checks the library against a fake Discord. This project runs the same features against the **real**
Discord API with your own bot, in a guild you choose. It is a console app, not part of `dotnet test`, so it never runs
by accident and never needs a token in CI.

## 1. Make a test bot and a test guild

Use a separate bot and a throwaway guild, not the production bot or a real community. The tests create and delete
channels, roles, emojis, stickers, events, webhooks and automod rules, and post messages.

1. Create a guild that only you are in.
2. In the [Developer Portal](https://discord.com/developers/applications), create an application and open **Bot**:
   - Copy the token.
   - Turn on **Server Members Intent** and **Message Content Intent**. The library asks for them by default, and
     without them Discord closes the connection with 4014.
3. Invite the bot with the **Administrator** permission (the tests touch almost every permission):
   `https://discord.com/oauth2/authorize?client_id=<APPLICATION_ID>&scope=bot+applications.commands&permissions=8`
4. Turn on Developer Mode in Discord (Settings, Advanced) and copy the guild id and your own user id.

Optional: make the guild a **Community** guild to also test announcement, stage and forum channels. Those tests skip
themselves otherwise.

## 2. Give it your token

Use either a config file or environment variables. Environment variables override the file.

**Config file.** Copy the example and fill it in. `livetest.json` is in `.gitignore`.

```sh
cp tests/CordSharp.LiveTests/livetest.example.json tests/CordSharp.LiveTests/livetest.json
```

| Field | Env variable | |
|---|---|---|
| `Token` | `DISCORD_LIVE_TOKEN` | Bot token (with or without `Bot `) |
| `GuildId` | `DISCORD_LIVE_GUILD_ID` | The test guild |
| `TesterUserId` | `DISCORD_LIVE_TESTER_ID` | You. Gets the test DM and runs the interactive tests |
| `SoundFile` | `DISCORD_LIVE_SOUND_FILE` | Optional audio file for the soundboard create/delete test, relative to the config file. Longer than 5.2 s or bigger than 512 KB is cut to 5 s with ffmpeg |
| `TimeoutSeconds` | | How long to wait for a gateway event (default 30) |
| `InteractiveTimeoutSeconds` | | How long to wait for you (default 180) |

If there is no token anywhere and the console is interactive, the runner asks for it (input hidden). Nothing writes
the token to disk.

## 3. Run

```sh
dotnet run --project tests/CordSharp.LiveTests -- --list                 # what exists, no token needed
dotnet run --project tests/CordSharp.LiveTests                           # all automatic tests
dotnet run --project tests/CordSharp.LiveTests -- --filter Messages      # one suite (matches Suite.Test ids)
dotnet run --project tests/CordSharp.LiveTests -- --filter Voice.Join
dotnet run --project tests/CordSharp.LiveTests -- --interactive          # plus tests where you click/type in Discord
dotnet run --project tests/CordSharp.LiveTests -- --all                  # plus slow tests (compression, sharding)
dotnet run --project tests/CordSharp.LiveTests -- --keep                 # leave everything in place to look at
dotnet run --project tests/CordSharp.LiveTests -- --cleanup              # delete livetest* leftovers from earlier runs
```

The runner asks before it touches the guild (and warns if the guild has more than 25 members). Pass `--yes` to skip
that, for example in a script. `--verbose` prints the library's debug log.

Each run makes a category `livetest-run-<time>` with a scratch channel. Everything the tests create is named
`livetest...` and deleted at the end, even when tests fail. Ctrl+C stops after the current test and still cleans up.
If a run is killed, `--cleanup` removes what's left.

The exit code is 0 when nothing failed, 1 when a test failed and 2 for bad arguments or config.

## Test vectors

The suite is meant to run **once**, with `--all`, to record what the real API sends. Every run writes the traffic to
`CordSharp.Tests/Vectors/Live/` (one file per test plus `manifest.json`); `--no-record` turns that off. A full
`--all` run without `--filter` replaces the whole set. Anything narrower merges: it rewrites only the files of the
tests it ran and keeps the rest, so one fixed test can be re-recorded with `--filter Suite.Test`. A file holds:

- `rest`: method, path, request body (multipart parts by name and length), status, rate-limit headers, response body
- `gateway`: every gateway packet as received
- `clients`: gateway packets of extra clients a test starts itself, per client (`shard0`, `shard1` from
  `Gateway.Sharding`, `compressed` from `Gateway.Compression`; compressed frames are recorded after inflating)
- `voice`: voice gateway messages, JSON or base64 binary DAVE/MLS opcodes (`op` is the opcode byte)
- `voice_udp`: up to 300 raw voice UDP packets (before transport decryption)
- `dave_keys`: the bot's throwaway per-call DAVE keys, so a recorded MLS Welcome/Commit and the encrypted audio can
  be replayed offline

`CordSharp.Tests/Gateway/LiveVectorReplayTests.cs` replays them: every dispatch must parse, every event type must be
known, every voice message must decode, and each recorded shard's READY and guilds must match Discord's routing,
`(guild_id >> 22) % shard_count`. Endpoint tests can load a specific file for exact payloads.

The vectors are anonymized when they are written. User ids, usernames and display names, guild ids and names,
avatar/banner hashes and server tags are replaced with fakes, including inside mentions, URLs and REST paths.
Channel, message and role ids stay real. The fakes are an HMAC of the real value with a random salt in
`CordSharp.LiveTests/vectors.salt` (gitignored, created on first use), so the same user gets the same fake in every
run, and a re-recorded test still matches the rest of the set. Delete the salt and the next full run gets new fakes.
A fake id keeps `(id >> 22) % 720720` of the real one (720720 = lcm(1..16)), so shard routing is the same for any
shard count up to 16.

A filtered run only sees part of the guild, e.g. a bot's managed role without that bot's user object. So the
anonymizer keeps the real identities it has found in `CordSharp.LiveTests/vectors.known` (gitignored, next to the salt)
and replaces them in every later run as well. Keep both files private; together they undo the anonymization.

User ids also sit inside the binary DAVE messages: in plaintext in the op 27 proposals, and encrypted in the op 30
Welcome. Both are rewritten. The Welcome is decrypted with the recorded join key and encrypted again, so it still
decrypts, but the signatures from other clients and Discord, the tree hash and the KeyPackageRef no longer verify.
`CordSharp.Tests/Dave/LiveDaveVectorTests.cs` checks that the recorded Welcomes decrypt and contain the announced
(fake) users.

`--anonymize-vectors` anonymizes a set recorded before this existed. It refuses a set that is already anonymized,
because running it twice would remap the fakes again. Session ids, interaction and voice tokens in the vectors
expired long ago, and the recorder replaces the bot token if it ever shows up.

## DAVE (voice end-to-end encryption)

Discord only builds a DAVE group when another user is in the call. A bot alone in a channel gets the external sender
(op 25) and nothing else; it becomes ready and sends in DAVE passthrough (transport encryption only) until someone
joins. `Voice.AloneNoDave` checks that, so it and `Voice.JoinAndSend` (when nobody is in voice) don't cover the
encrypted path. `Voice.Dave` (interactive) has the tester join first. The bot then plays a tone until the tester clicks
*Heard it*, decrypts the tester's speech, and repeats the tone after the tester leaves and rejoins (a re-key).

## Test kinds

- **Automatic** (default): REST calls, plus the gateway events they cause. For example, creating a role must also
  produce `GUILD_ROLE_CREATE` and update the cache.
- **Interactive** (`--interactive`, needs `TesterUserId`): the runner posts instructions in the scratch channel and on
  the console ("Run `/livetest_... step:respond`", "Click A") and waits for you. Covers slash commands, autocomplete,
  modals, buttons, selects, other users' reactions, poll votes, typing, edits and deletes, DM replies, and voice
  receive.
- **Slow** (`--slow`): opens extra gateway sessions (zlib-stream compression, 2 shards). Each one uses identifies from
  the daily limit of 1000.

Voice tests need native `libopus` and `libsodium` installed (Linux: `libopus`/`libsodium` packages).

## Adding a test

Add a method to a class in `Suites/`:

```csharp
[LiveTest("What it checks")]                          // Interactive = true / Slow = true as needed
public async Task Something(LiveContext ctx)
{
    Channel channel = await ctx.CreateChannelAsync("something");   // deleted after the run
    Message sent = Check.Ok(await ctx.Rest.SendMessageAsync(channel.id, new Message(content: "hi")));
    await ctx.Events.WaitAsync<Message>(nameof(EventRecorder.MessageReceived), m => m.id == sent.id);
}
```

- `Check.Ok(response)` fails with Discord's error body (`403 50013: Missing Permissions`).
- `ctx.Events.WaitAsync` also sees events that arrived before the call, so there's no race with the REST call.
  Pass `since: ctx.Events.Mark()` when an older event of the same kind would match.
- Register anything you create that isn't a channel from `CreateChannelAsync` with `ctx.Cleanup(...)`, and name it
  with `ctx.Name(...)` (or a `livetest` prefix) so `--cleanup` can find it.
- `Check.Skip(reason)` / `Check.SkipIfUnsupported(response, feature, codes)` for guilds without a feature.
- New `ClientHandler` callbacks need an override in `Framework/EventRecorder.cs`.
