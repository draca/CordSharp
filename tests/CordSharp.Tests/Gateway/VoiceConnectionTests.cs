using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;

namespace CordSharp.Tests.Gateway;

/// <summary>
///     <see cref="DiscordClient.JoinVoice" /> and the voice updates it passes on, with a fake connection: the core
///     client works without CordSharp's voice code.
/// </summary>
public class VoiceConnectionTests
{
    private const ulong GuildId = 10;
    private const ulong ChannelId = 30;

    private readonly DiscordClient client = FakeDiscord.CreateClient();
    private readonly Channel channel = new(ChannelId, ChannelType.GUILD_VOICE, GuildId, "voice", 64000);

    private sealed class FakeConnection : IVoiceConnection
    {
        public readonly List<string> Calls = new();
        public Channel? Channel;
        public ulong UserId;

        public void Start(Channel channel, ulong userId)
        {
            Channel = channel;
            UserId = userId;
            Calls.Add("start");
        }

        public void Stop() => Calls.Add("stop");

        public void VoiceStateUpdate(VoiceState state) => Calls.Add($"state {state.session_id}");

        public void VoiceServerUpdate(VoiceServerUpdate server) => Calls.Add($"server {server.endpoint}");
    }

    private void Dispatch(string type, string data)
    {
        client.Dispatch($$"""{"op":0,"s":1,"t":"{{type}}","d":{{data}}}""");
    }

    private void BotVoiceState(ulong? channelId)
    {
        string channelJson = channelId == null ? "null" : $"\"{channelId}\"";
        Dispatch("VOICE_STATE_UPDATE", $$"""
            {"guild_id":"{{GuildId}}","channel_id":{{channelJson}},"user_id":"{{FakeDiscord.BotId}}",
             "session_id":"sess","deaf":false,"mute":false,"self_deaf":true,"self_mute":false,"suppress":false}
            """);
    }

    private void VoiceServer()
    {
        Dispatch("VOICE_SERVER_UPDATE", $$"""{"token":"vt","guild_id":"{{GuildId}}","endpoint":"voice.example:443"}""");
    }

    [Fact]
    public void JoiningStartsTheConnectionWithTheBotUser()
    {
        FakeConnection connection = new();

        client.JoinVoice(channel, connection);

        Assert.Equal(["start"], connection.Calls);
        Assert.Same(channel, connection.Channel);
        Assert.Equal(FakeDiscord.BotId, connection.UserId);
    }

    [Fact]
    public void VoiceUpdatesOfTheGuildReachTheConnection()
    {
        FakeConnection connection = new();
        client.JoinVoice(channel, connection);

        BotVoiceState(ChannelId);
        VoiceServer();

        Assert.Equal(["start", "state sess", "server voice.example:443"], connection.Calls);
    }

    [Fact]
    public void ANewConnectionStopsThePreviousOne()
    {
        FakeConnection first = new();
        FakeConnection second = new();
        client.JoinVoice(channel, first);

        client.JoinVoice(channel, second);

        Assert.Equal(["start", "stop"], first.Calls);
        Assert.Equal(["start"], second.Calls);
    }

    [Fact]
    public void AlreadyInTheChannelReusesTheCachedSession()
    {
        // The bot is in the channel from an earlier connection
        BotVoiceState(ChannelId);
        VoiceServer();
        FakeConnection connection = new();

        client.JoinVoice(channel, connection);

        Assert.Equal(["start", "state sess", "server voice.example:443"], connection.Calls);
    }

    [Fact]
    public void ForcedRejoinDoesNotReuseTheSession()
    {
        BotVoiceState(ChannelId);
        VoiceServer();
        FakeConnection connection = new();

        client.JoinVoice(channel, connection, forceRejoin: true);

        Assert.Equal(["start"], connection.Calls);
    }

    [Fact]
    public void ACachedSessionInAnotherChannelIsNotReused()
    {
        BotVoiceState(ChannelId + 1);
        VoiceServer();
        FakeConnection connection = new();

        client.JoinVoice(channel, connection);

        Assert.Equal(["start"], connection.Calls);
    }
}
