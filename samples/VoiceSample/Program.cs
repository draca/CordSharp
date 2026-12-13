// A voice bot in one file: /join joins your voice channel and listens, /tone plays a tone, /leave leaves and writes
// what each person said to <user id>.wav. Voice is end-to-end encrypted (DAVE) in every channel; the library
// handles it, nothing here deals with keys.
using System.Collections.Concurrent;
using System.Net.WebSockets;
using CordSharp;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Logging;
using CordSharp.SlashCommands;
using CordSharp.Voice;
using CordSharp.Voice.Audio;

string token = Environment.GetEnvironmentVariable("DISCORD_TOKEN") ??
               throw new InvalidOperationException("Set DISCORD_TOKEN to the bot token");

await using DiscordClient client = await DiscordClient.CreateAsync(token,
    new DiscordClientOptions { Logger = new ConsoleLogger() });

VoiceClient voice = null;
ulong voiceGuild = 0;
// What each speaker said, as 48 kHz stereo 16-bit PCM
ConcurrentDictionary<ulong, MemoryStream> recordings = new();

client.Commands.AddGlobalCommand("join", "Join your voice channel and listen", [], async command =>
{
    VoiceState state = client.GetVoiceState(command.GuildId, command.User.user.id);
    Channel channel = state?.channel_id is { } id ? client.GetCachedChannel(id) : null;
    if (channel == null)
    {
        await command.RespondAsync("Join a voice channel first", ephemeral: true);
        return;
    }

    voice = client.CreateVoice(channel, empty: (_, _) => { }, playerDc: Disconnected, playerVoiceReady: (_, _) => { },
        receiveAudio: true);
    voiceGuild = command.GuildId;
    voice.AudioReceived += (_, frame) =>
    {
        // UserId is 0 until the speaker's first speaking event names them
        if (frame.UserId != 0 && frame.Pcm != null)
        {
            MemoryStream pcm = recordings.GetOrAdd(frame.UserId, _ => new MemoryStream());
            lock (pcm)
            {
                pcm.Write(frame.Pcm);
            }
        }
    };
    voice.UserSpeaking += (_, e) => Console.WriteLine($"{e.UserId} speaking: {e.Speaking != 0}");
    await command.RespondAsync($"Listening in {channel.name}");
}, "sample");

client.Commands.AddGlobalCommand("tone", "Play a two second tone", [], async command =>
{
    if (voice?.VoiceReady() != true)
    {
        await command.RespondAsync("Not in a voice channel yet", ephemeral: true);
        return;
    }

    voice.SendVoice(Tone(440, TimeSpan.FromSeconds(2)));
    await command.RespondAsync("Playing 440 Hz");
}, "sample");

client.Commands.AddGlobalCommand("leave", "Leave and save the recordings", [], async command =>
{
    voice?.Stop();
    client.SendVoiceStateUpdate(new VoiceConnect(voiceGuild, null, false, false));
    voice = null;
    foreach ((ulong user, MemoryStream pcm) in recordings)
    {
        lock (pcm)
        {
            WriteWav($"{user}.wav", pcm.ToArray());
        }
    }

    await command.RespondAsync($"Saved {recordings.Count} recording(s)");
    recordings.Clear();
}, "sample");

await client.Commands.UpdateDiscord();
await client.StartAsync();
Console.WriteLine($"Ready as {client.CurrentUser.username}. Ctrl+C to stop.");

TaskCompletionSource stop = new();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stop.TrySetResult();
};
await stop.Task;
return;

void Disconnected(object sender, WebSocketCloseStatus status)
{
    Console.WriteLine($"Voice connection closed: {status}");
}

// A sine tone in the voice client's PCM format
static MemoryStream Tone(double hz, TimeSpan length)
{
    int samples = (int)(PcmFormat.SampleRate * length.TotalSeconds);
    byte[] pcm = new byte[samples * PcmFormat.Channels * sizeof(short)];
    for (int i = 0; i < samples; i++)
    {
        short value = (short)(Math.Sin(2 * Math.PI * hz * i / PcmFormat.SampleRate) * short.MaxValue * 0.2);
        for (int c = 0; c < PcmFormat.Channels; c++)
        {
            BitConverter.TryWriteBytes(pcm.AsSpan((i * PcmFormat.Channels + c) * sizeof(short)), value);
        }
    }

    return new MemoryStream(pcm);
}

static void WriteWav(string path, byte[] pcm)
{
    using BinaryWriter w = new(File.Create(path));
    int byteRate = PcmFormat.SampleRate * PcmFormat.Channels * sizeof(short);
    w.Write("RIFF"u8);
    w.Write(36 + pcm.Length);
    w.Write("WAVEfmt "u8);
    w.Write(16);
    w.Write((short)1); // PCM
    w.Write((short)PcmFormat.Channels);
    w.Write(PcmFormat.SampleRate);
    w.Write(byteRate);
    w.Write((short)(PcmFormat.Channels * sizeof(short)));
    w.Write((short)16);
    w.Write("data"u8);
    w.Write(pcm.Length);
    w.Write(pcm);
}

internal sealed class ConsoleLogger : IDiscordLogger
{
    public Task WriteLog(string logentry, LogLevel traceLevel = LogLevel.Information)
    {
        if (traceLevel <= LogLevel.Information)
        {
            Console.WriteLine($"[{traceLevel}] {logentry}");
        }

        return Task.CompletedTask;
    }
}
