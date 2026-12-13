# CordSharp

A small Discord library for .NET bots (.NET 10 and 11), with voice and Discord's end-to-end encryption (DAVE) in
managed code.

| Package | What it is |
|---|---|
| `CordSharp` | Gateway (with sharding), REST with rate limits, slash commands, HTTP interactions. No native dependencies. |
| `CordSharp.Voice` | Join, play and receive audio per speaker; DAVE and MLS without `libdave`. Needs libopus (see below). |
| `CordSharp.AspNetCore` | `MapDiscordInteractions` / `MapDiscordEvents` for interactions and webhook events over HTTP. |
| `CordSharp.Testing` | A client without network, a fake REST handler and a recording event handler for unit tests. |

The packages use each other's internals, so always use the same version of all of them.

## A bot

```csharp
await using DiscordClient client = await DiscordClient.CreateAsync(token, new DiscordClientOptions
{
    Logger = loggerFactory.CreateLogger("CordSharp").ToDiscordLogger()
});

client.Commands.AddGlobalCommand("ping", "Replies with pong", [], command => command.RespondAsync("pong"), "sample");
await client.Commands.UpdateDiscord();

await client.StartAsync(); // returns once the session is ready
```

Events arrive through a `ClientHandler` subclass (`client.AddClientHandler(...)`). Every REST method takes a
`CancellationToken`. Models keep fields CordSharp doesn't know yet in `ExtensionData`, and `client.RawGatewayReceived`
sees every gateway message.

## Voice

```csharp
VoiceClient voice = client.CreateVoice(channel, empty: (_, _) => { }, playerDc: (_, _) => { },
    playerVoiceReady: (_, _) => { }, receiveAudio: true);
voice.AudioReceived += (_, frame) => Save(frame.UserId, frame.Pcm); // 48 kHz stereo 16-bit PCM per speaker
voice.SendVoice(pcmStream);
```

DAVE is on in every voice channel; the library does the key exchange and the frame encryption. Its MLS code passes
the official RFC 9420 test vectors (cipher suite 2), and it is tested against Davey, an independent DAVE
implementation. A complete example is `samples/VoiceSample`.

Native libraries: libsodium comes with the package. libopus comes with it on Windows (x64, x86); on Linux install the
system package with the `libopus.so` link (`apt install libopus-dev`), on macOS `brew install opus`.

## HTTP interactions without a gateway

```csharp
DiscordRest rest = new(token);
DiscordHttpReceiver receiver = new(rest, interaction => Handle(interaction), publicKeyHex: publicKey);
app.MapDiscordInteractions("/interactions", receiver);
```

## License

MIT
