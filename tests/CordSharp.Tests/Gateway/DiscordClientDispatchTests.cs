using System.Net.WebSockets;
using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;

namespace CordSharp.Tests.Gateway;

/// <summary>Feeds gateway JSON straight into <see cref="DiscordClient.Dispatch" />, no socket involved.</summary>
public class DiscordClientDispatchTests
{
    private readonly DiscordClient client = FakeDiscord.CreateClient();
    private readonly RecordingHandler handler = new();

    public DiscordClientDispatchTests()
    {
        client.AddClientHandler(handler);
    }

    private static string Dispatch(string type, int seq, string data)
    {
        return $$"""{"op":0,"s":{{seq}},"t":"{{type}}","d":{{data}}}""";
    }

    private static string Member(ulong guild, ulong user, string name = "user")
    {
        return $$"""{"guild_id":"{{guild}}","user":{"id":"{{user}}","username":"{{name}}"},"roles":[]}""";
    }

    private static async Task AssertNotCalled(RecordingHandler handler, string name)
    {
        // Handlers run fire-and-forget, give a wrongly routed call time to show up
        await Task.Delay(200);
        Assert.DoesNotContain(handler.Calls, c => c.Name == name);
    }

    [Fact]
    public void SequenceFollowsDispatches()
    {
        client.Dispatch(Dispatch("TYPING_START", 5, "{}"));
        client.Dispatch(Dispatch("TYPING_START", 6, "{}"));

        Assert.Equal(6, client.GetSequenceNumber());
    }

    [Theory]
    [InlineData("""{"op":11,"s":null,"t":null,"d":null}""")] // heartbeat ACK
    [InlineData("""{"op":7,"s":null,"t":null,"d":null}""")] // reconnect
    [InlineData("""{"op":1,"s":null,"t":null,"d":null}""")] // heartbeat request
    public void PacketsWithoutSequenceKeepTheLastOne(string packet)
    {
        client.Dispatch(Dispatch("TYPING_START", 42, "{}"));

        client.Dispatch(packet);

        Assert.Equal(42, client.GetSequenceNumber());
    }

    [Fact]
    public void UnknownEventsAndGarbageAreIgnored()
    {
        client.Dispatch(Dispatch("SOMETHING_NEW", 3, "{}"));
        client.Dispatch("not json");

        Assert.Equal(3, client.GetSequenceNumber());
    }

    [Fact]
    public async Task MemberAddFiresUserJoined()
    {
        client.Dispatch(Dispatch("GUILD_MEMBER_ADD", 1, Member(10, 20, "newbie")));

        GuildMember member = (GuildMember)(await handler.WaitFor(nameof(ClientHandler.UserJoined)))!;
        Assert.Equal(20UL, member.Id);
        Assert.Equal(10UL, member.guild_id);
        await AssertNotCalled(handler, nameof(ClientHandler.GuildMemberUpdated));
    }

    [Fact]
    public async Task MemberRemoveFiresUserLeft()
    {
        client.Dispatch(Dispatch("GUILD_MEMBER_REMOVE", 1,
            """{"guild_id":"10","user":{"id":"20","username":"gone"}}"""));

        GuildMember member = (GuildMember)(await handler.WaitFor(nameof(ClientHandler.UserLeft)))!;
        Assert.Equal(20UL, member.Id);
        await AssertNotCalled(handler, nameof(ClientHandler.GuildMemberUpdated));
    }

    [Fact]
    public async Task MemberUpdateFiresGuildMemberUpdated()
    {
        client.Dispatch(Dispatch("GUILD_MEMBER_UPDATE", 1, Member(10, 20)));

        await handler.WaitFor(nameof(ClientHandler.GuildMemberUpdated));
    }

    [Fact]
    public void JoinIsCachedWhenGuildIsCached()
    {
        client.UpdateMembers(l => l.Add(new GuildMember(10, new User(1, "existing"))));

        client.Dispatch(Dispatch("GUILD_MEMBER_ADD", 1, Member(10, 20)));

        Assert.Contains(client.members, m => m.guild_id == 10 && m.Id == 20);
    }

    [Fact]
    public void JoinDoesNotCacheUncachedGuild()
    {
        // GetUsers loads a guild on first use when it has no cached members, one cached joiner would stop that
        client.Dispatch(Dispatch("GUILD_MEMBER_ADD", 1, Member(10, 20)));

        Assert.DoesNotContain(client.members, m => m.guild_id == 10);
    }

    [Fact]
    public void LeaveRemovesFromCache()
    {
        client.UpdateMembers(l =>
        {
            l.Add(new GuildMember(10, new User(20, "leaver")));
            l.Add(new GuildMember(10, new User(21, "stays")));
        });

        client.Dispatch(Dispatch("GUILD_MEMBER_REMOVE", 1,
            """{"guild_id":"10","user":{"id":"20","username":"leaver"}}"""));

        Assert.DoesNotContain(client.members, m => m.Id == 20);
        Assert.Contains(client.members, m => m.Id == 21);
    }

    [Fact]
    public void UpdateRefreshesCachedMember()
    {
        client.UpdateMembers(l => l.Add(new GuildMember(10, new User(20, "user"), nick: "old")));

        client.Dispatch(Dispatch("GUILD_MEMBER_UPDATE", 1,
            """{"guild_id":"10","nick":"new","user":{"id":"20","username":"user"},"roles":[]}"""));

        Assert.Equal("new", Assert.Single(client.members, m => m.Id == 20).nick);
    }

    [Fact]
    public async Task MessageCreateIsCachedAndDelivered()
    {
        client.Dispatch(Dispatch("MESSAGE_CREATE", 1,
            """{"id":"3","channel_id":"5","content":"hi","author":{"id":"20","username":"u"}}"""));

        Message message = (Message)(await handler.WaitFor(nameof(ClientHandler.MessageReceived)))!;
        Assert.Equal("hi", message.content);
        Assert.NotNull(client.messages.Find(m => m.id == 3));
    }

    [Fact]
    public async Task MessageUpdateReplacesCachedMessage()
    {
        client.Dispatch(Dispatch("MESSAGE_CREATE", 1, """{"id":"3","channel_id":"5","content":"old"}"""));
        client.Dispatch(Dispatch("MESSAGE_UPDATE", 2, """{"id":"3","channel_id":"5","content":"new"}"""));

        await handler.WaitFor(nameof(ClientHandler.MessageUpdated));
        Assert.Equal("new", Assert.Single(client.messages.FindAll(m => m.id == 3)).content);
    }

    [Fact]
    public async Task MessageDeleteRemovesCachedMessage()
    {
        client.Dispatch(Dispatch("MESSAGE_CREATE", 1, """{"id":"3","channel_id":"5","content":"x"}"""));
        client.Dispatch(Dispatch("MESSAGE_DELETE", 2, """{"id":"3","channel_id":"5"}"""));

        await handler.WaitFor(nameof(ClientHandler.MessageDeleted));
        Assert.Null(client.messages.Find(m => m.id == 3));
    }

    [Fact]
    public async Task InteractionGetsTheClient()
    {
        client.Dispatch(Dispatch("INTERACTION_CREATE", 1,
            """{"id":"8","application_id":"1000","type":2,"token":"tok","guild_id":"10"}"""));

        Interaction interaction = (Interaction)(await handler.WaitFor(nameof(ClientHandler.InteractionReceived)))!;
        Assert.Equal(8UL, interaction.id);
        Assert.Equal("tok", interaction.token);
    }

    [Theory]
    [InlineData(4004)] // authentication failed
    [InlineData(4010)] // invalid shard
    [InlineData(4011)] // sharding required
    [InlineData(4012)] // invalid API version
    [InlineData(4013)] // invalid intents
    [InlineData(4014)] // disallowed intents
    public void FatalCloseCodesStopReconnecting(int code)
    {
        client.HandleDisconnect(null, (WebSocketCloseStatus)code);

        Assert.Equal(ClientState.Idle, client.state.state);
    }

    [Theory]
    [InlineData(4007)] // invalid seq
    [InlineData(4009)] // session timed out
    public void UnresumableCloseCodesStartAFreshSession(int code)
    {
        client.Dispatch(Dispatch("TYPING_START", 9, "{}"));

        client.HandleDisconnect(null, (WebSocketCloseStatus)code);

        Assert.Equal(ClientState.Disconnected, client.state.state);
        Assert.Equal(-1, client.GetSequenceNumber());
        Assert.Equal("", client.session.session_id);
    }

    [Theory]
    [InlineData(1006)] // abnormal closure
    [InlineData(4000)] // unknown error
    [InlineData(4008)] // rate limited
    public void ResumableCloseCodesKeepTheSession(int code)
    {
        client.Dispatch(Dispatch("TYPING_START", 9, "{}"));

        client.HandleDisconnect(null, (WebSocketCloseStatus)code);

        Assert.Equal(ClientState.Disconnected, client.state.state);
        Assert.Equal(9, client.GetSequenceNumber());
    }
}
