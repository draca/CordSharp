using System.Net.WebSockets;
using CordSharp.LiveTests.Framework;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Voice;

namespace CordSharp.LiveTests.Suites;

/// <summary>
///     Voice needs native libopus and libsodium (on Linux: the libopus and libsodium packages). The send test runs
///     without a human; receiving needs the tester to talk.
/// </summary>
[LiveSuite("Voice", 9)]
public sealed class VoiceTests
{
    private sealed class VoiceSession : IAsyncDisposable
    {
        public readonly TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public WebSocketCloseStatus? Disconnected;
        public VoiceClient Client;
        private LiveContext ctx;
        private Channel channel;

        public static async Task<VoiceSession> JoinAsync(LiveContext ctx, Channel channel, bool receive)
        {
            VoiceSession s = new() { ctx = ctx, channel = channel };
            long mark = ctx.Events.Mark();
            s.Client = ctx.Client.CreateVoice(channel,
                (_, _) => s.Finished.TrySetResult(),
                (_, status) => s.Disconnected = status,
                (_, _) => s.Ready.TrySetResult(),
                receiveAudio: receive);

            await ctx.Events.WaitAsync<VoiceState>(nameof(EventRecorder.UserVoiceStateUpdated),
                v => v.user_id == ctx.Me.id && v.channel_id == channel.id, since: mark);
            if (await Task.WhenAny(s.Ready.Task, Task.Delay(ctx.Timeout)) != s.Ready.Task)
            {
                throw new LiveTestFailure($"voice did not become ready within {ctx.Timeout.TotalSeconds:0}s " +
                                          $"(VoiceReady={s.Client.VoiceReady()}, disconnect={s.Disconnected})");
            }

            return s;
        }

        public async ValueTask DisposeAsync()
        {
            long mark = ctx.Events.Mark();
            Client.Stop();
            ctx.Client.SendVoiceStateUpdate(new VoiceConnect(ctx.GuildId, null, false, false));
            try
            {
                await ctx.Events.WaitAsync<VoiceState>(nameof(EventRecorder.UserVoiceStateUpdated),
                    v => v.user_id == ctx.Me.id && v.channel_id == null, TimeSpan.FromSeconds(10), mark);
            }
            catch (LiveTestFailure)
            {
                Console.Write("(leave not confirmed) ");
            }
        }
    }

    [LiveTest("Join a voice channel, send 3 s of audio, set channel status, play a soundboard sound, leave")]
    public async Task JoinAndSend(LiveContext ctx)
    {
        Channel voice = await ctx.CreateChannelAsync("voice", ChannelType.GUILD_VOICE);
        await using VoiceSession session = await VoiceSession.JoinAsync(ctx, voice, true);
        Check.True(session.Client.VoiceReady(), "VoiceReady() is false after the ready callback");
        Check.Equal(voice.id, session.Client.GetCurrentChannel()?.id ?? 0, "GetCurrentChannel");

        session.Client.SendVoice(TestAssets.SineWavePcm(3));
        await Task.Delay(500);
        Check.True(session.Client.IsSending(), "IsSending() is false right after SendVoice");
        if (await Task.WhenAny(session.Finished.Task, Task.Delay(TimeSpan.FromSeconds(15))) != session.Finished.Task)
        {
            throw new LiveTestFailure("send did not finish (no queue-empty callback) within 15 s");
        }

        Check.True(session.Disconnected == null, $"voice disconnected while sending: {session.Disconnected}");

        Check.Ok(await ctx.Rest.SetVoiceChannelStatusAsync(voice.id, $"live test {ctx.RunId}"));

        List<SoundboardSound> sounds = await ctx.Rest.ListDefaultSoundboardSoundsAsync();
        if (sounds is { Count: > 0 })
        {
            long mark = ctx.Events.Mark();
            Check.Ok(await ctx.Rest.SendSoundboardSoundAsync(voice.id, sounds[0].sound_id));
            await ctx.Events.WaitAsync<VoiceChannelEffect>(nameof(EventRecorder.VoiceChannelEffectSent),
                e => e.channel_id == voice.id, since: mark);
        }
    }

    [LiveTest("Rejoin with forceRejoin after leaving")]
    public async Task Rejoin(LiveContext ctx)
    {
        Channel voice = await ctx.CreateChannelAsync("voice-rejoin", ChannelType.GUILD_VOICE);
        await using (await VoiceSession.JoinAsync(ctx, voice, false))
        {
        }

        await using VoiceSession second = await VoiceSession.JoinAsync(ctx, voice, false);
        second.Client.SendVoice(TestAssets.SineWavePcm(1, 660));
        if (await Task.WhenAny(second.Finished.Task, Task.Delay(TimeSpan.FromSeconds(10))) != second.Finished.Task)
        {
            throw new LiveTestFailure("send after rejoin did not finish");
        }
    }

    [LiveTest("Alone in a DAVE channel: ready without a group, audio goes out in DAVE passthrough")]
    public async Task AloneNoDave(LiveContext ctx)
    {
        Channel voice = await ctx.CreateChannelAsync("voice-alone", ChannelType.GUILD_VOICE);
        // Before the fix this timed out: Discord sends only op 25 to a lone member, so no transition ever came
        await using VoiceSession session = await VoiceSession.JoinAsync(ctx, voice, false);
        VoiceNative native = (VoiceNative)session.Client;
        Check.True(session.Client.VoiceReady(), "VoiceReady() is false after the ready callback");
        Console.Write($"(DaveActive={native.DaveActive}) ");
        if (native.DaveActive)
        {
            Check.True(native.DavePassthrough, "DAVE encrypting although there is no group to share keys with");
        }

        session.Client.SendVoice(TestAssets.SineWavePcm(1));
        if (await Task.WhenAny(session.Finished.Task, Task.Delay(TimeSpan.FromSeconds(10))) != session.Finished.Task)
        {
            throw new LiveTestFailure("send while alone did not finish");
        }

        Check.True(session.Disconnected == null, $"voice disconnected while alone: {session.Disconnected}");
    }

    [LiveTest("DAVE end-to-end: tester hears the bot, bot decrypts the tester, re-key after leave/rejoin",
        Interactive = true)]
    public async Task Dave(LiveContext ctx)
    {
        if (!ctx.HasTester)
        {
            Check.Skip("no TesterUserId configured; DAVE only starts with a second user in the channel");
        }

        ulong tester = ctx.Config.TesterUserId;
        Channel voice = await ctx.CreateChannelAsync("voice-dave", ChannelType.GUILD_VOICE);

        // DAVE only negotiates when someone else is in the call, so the tester goes first
        long mark = ctx.Events.Mark();
        await ctx.AskTesterAsync($"Join <#{voice.id}> now and stay until told to leave. Keep your sound on.");
        await ctx.Events.WaitAsync<VoiceState>(nameof(EventRecorder.UserVoiceStateUpdated),
            v => v.user_id == tester && v.channel_id == voice.id, ctx.InteractiveTimeout, mark);

        await using VoiceSession session = await VoiceSession.JoinAsync(ctx, voice, true);
        VoiceNative native = (VoiceNative)session.Client;
        Check.True(native.DaveActive, "DAVE is not active although the tester is in the channel");

        await HearToneAsync(ctx, session, "first tone");

        // Receive: the tester's audio is DAVE-encrypted, decrypting it proves the MLS group keys match
        TaskCompletionSource<VoiceSpeakingEventArgs> speaking = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<VoiceReceivedEventArgs> audio = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int frames = 0;
        session.Client.UserSpeaking += (_, e) =>
        {
            if (e.UserId == tester)
            {
                speaking.TrySetResult(e);
            }
        };
        session.Client.AudioReceived += (_, e) =>
        {
            if (e.UserId == tester && e.Pcm is { Length: > 0 } && Interlocked.Increment(ref frames) >= 50)
            {
                audio.TrySetResult(e);
            }
        };
        await ctx.AskTesterAsync("Talk for a few seconds.");
        if (await Task.WhenAny(audio.Task, Task.Delay(ctx.InteractiveTimeout)) != audio.Task)
        {
            throw new LiveTestFailure($"decrypted {frames} frame(s) of the tester's audio, wanted 50 " +
                                      $"(speaking event: {speaking.Task.IsCompleted})");
        }

        Check.True(speaking.Task.IsCompleted, "no UserSpeaking event for the tester");

        // Leave and rejoin: the MLS group changes twice, the bot must follow the commits/welcome
        mark = ctx.Events.Mark();
        await ctx.AskTesterAsync($"Leave <#{voice.id}>, wait a few seconds, then join it again.");
        await ctx.Events.WaitAsync<VoiceState>(nameof(EventRecorder.UserVoiceStateUpdated),
            v => v.user_id == tester && v.channel_id != voice.id, ctx.InteractiveTimeout, mark);
        await ctx.Events.WaitAsync<VoiceState>(nameof(EventRecorder.UserVoiceStateUpdated),
            v => v.user_id == tester && v.channel_id == voice.id, ctx.InteractiveTimeout, mark);
        await Task.Delay(3000); // let the new epoch settle
        Check.True(session.Disconnected == null, $"voice disconnected during the re-key: {session.Disconnected}");
        Check.True(native.DaveActive, "DAVE not active after the tester rejoined");

        await HearToneAsync(ctx, session, "tone after rejoin");
        await ctx.SendAsync("DAVE test done, you can leave the voice channel.");
    }

    /// <summary>Plays a tone and asks the tester with buttons whether it was audible</summary>
    private static async Task HearToneAsync(LiveContext ctx, VoiceSession session, string what)
    {
        string yes = $"lt_heard_{Guid.NewGuid():N}", no = $"lt_silent_{Guid.NewGuid():N}";
        Message prompt = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id, new Message(
            content: $"<@{ctx.Config.TesterUserId}> Playing a tone in voice ({what}). Did you hear it?",
            components: new CordSharp.Builders.ComponentBuilder()
                .WithButton("Heard it", yes).WithButton("Heard nothing", no).Build())));
        Console.WriteLine($"      >> Did you hear the {what}? Click a button in Discord.");

        long mark = ctx.Events.Mark();
        Task<Interaction> answer = ctx.Events.WaitAsync<Interaction>(nameof(EventRecorder.InteractionReceived),
            i => i.User?.id == ctx.Config.TesterUserId && (i.data?.custom_id == yes || i.data?.custom_id == no),
            ctx.InteractiveTimeout, mark);

        // Repeat the tone until the tester answers, so they can't miss it
        while (!answer.IsCompleted)
        {
            session.Finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            session.Client.SendVoice(TestAssets.SineWavePcm(3));
            await Task.WhenAny(answer, session.Finished.Task, Task.Delay(TimeSpan.FromSeconds(10)));
            if (!answer.IsCompleted)
            {
                await Task.WhenAny(answer, Task.Delay(1500));
            }
        }

        session.Client.StopSending();
        Interaction click = await answer;
        bool heard = click.data.custom_id == yes;
        await click.UpdateMessageAsync(heard ? $"Heard the {what}" : $"Did NOT hear the {what}",
            components: new List<MessageComponent>());
        Check.True(heard, $"tester did not hear the {what} (DAVE-encrypted audio from the bot)");
        Check.True(prompt.id != null, "prompt message id");
    }
}
