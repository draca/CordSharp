using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;

namespace CordSharp.Tests.Gateway;

/// <summary>CordSharp.Testing as a bot's own tests would use it: only its public helpers, no internals</summary>
public class TestingPackageTests
{
    [Fact]
    public async Task DispatchedMessageReachesTheHandler()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        RecordingHandler handler = new();
        client.AddClientHandler(handler);

        FakeDiscord.Dispatch(client, "MESSAGE_CREATE",
            """{"id":"1","channel_id":"2","content":"hello","author":{"id":"3","username":"u"}}""");

        Message message = (Message)(await handler.WaitFor(nameof(ClientHandler.MessageReceived)))!;
        Assert.Equal("hello", message.content);
    }

    [Fact]
    public async Task VoiceStateChangeIsRecordedWithOldAndNew()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        RecordingHandler handler = new();
        client.AddClientHandler(handler);

        FakeDiscord.Dispatch(client, "VOICE_STATE_UPDATE",
            """{"guild_id":"10","channel_id":"30","user_id":"5","session_id":"s","deaf":false,"mute":false,"self_deaf":false,"self_mute":false,"suppress":false}""");

        object? arg = await handler.WaitFor(nameof(ClientHandler.UserVoiceStateUpdated));
        (VoiceState? old, VoiceState? now) = ((VoiceState?, VoiceState?))arg!;
        Assert.Null(old);
        Assert.Equal(30UL, now!.channel_id);
    }

    [Fact]
    public async Task RestCallsGoToTheFakeHandler()
    {
        FakeDiscordHandler http = new FakeDiscordHandler().RespondJson("""{"id":"7","channel_id":"2","content":"sent"}""");
        DiscordClient client = FakeDiscord.CreateClient(http);

        await client.discordRest.SendMessageAsync(2, new Message { content = "sent" });

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal("/channels/2/messages", request.Path);
        Assert.Contains("\"sent\"", request.Body);
    }
}
