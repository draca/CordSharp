using System.Net;
using System.Reflection;
using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;

namespace CordSharp.Tests.Rest;

/// <summary>The REST API is async only; the client's cache helpers fall back to async REST calls</summary>
public class AsyncApiTests
{
    private readonly FakeDiscordHandler http = new();

    [Fact]
    public void EveryPublicRestMethodIsAsync()
    {
        // A sync method would block a thread pool thread for the whole request and any rate limit wait
        List<string> sync = typeof(DiscordRest)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => !m.IsSpecialName)
            .Where(m => !typeof(Task).IsAssignableFrom(m.ReturnType) &&
                        !(m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(ValueTask<>)))
            .Select(m => m.Name)
            .ToList();

        Assert.Empty(sync);
    }

    [Fact]
    public async Task LoginReadsTheBotUserAndTheGateway()
    {
        DiscordClient client = new("test-token", null, 50, http);
        // Both are requested at the same time, answered by path
        http.RespondTo("/users/@me", HttpStatusCode.OK, """{"id":"42","username":"bot"}""")
            .RespondTo("/gateway/bot", HttpStatusCode.OK, """
                {"url":"wss://gateway.discord.gg","shards":3,
                 "session_start_limit":{"total":1000,"remaining":999,"reset_after":1000,"max_concurrency":1}}
                """);

        await client.LoginAsync();

        Assert.Equal(42UL, client.CurrentUser.id);
        Assert.Equal(3, client.RecommendedShardCount);
        Assert.Equal(999, client.SessionStartLimit.remaining);
        Assert.Equal(new[] { "/gateway/bot", "/users/@me" }, http.Requests.Select(r => r.Path).Order());
    }

    [Fact]
    public async Task LoginFailsWithABadToken()
    {
        DiscordClient client = new("bad-token", null, 50, http);
        // Discord refuses both requests of the login with a bad token
        http.RespondTo("/users/@me", HttpStatusCode.Unauthorized, """{"message":"401: Unauthorized","code":0}""")
            .RespondTo("/gateway/bot", HttpStatusCode.Unauthorized, """{"message":"401: Unauthorized","code":0}""");

        Exception error = await Assert.ThrowsAsync<Exception>(() => client.LoginAsync());

        // The user is reported, not the gateway
        Assert.Contains("user", error.Message);
    }

    [Fact]
    public async Task MemberIsFetchedWhenNotCachedThenServedFromTheCache()
    {
        DiscordClient client = FakeDiscord.CreateClient(http);
        http.RespondJson("[]")
            .RespondJson("""{"user":{"id":"5","username":"a"},"nick":"Nick","roles":[]}""");

        GuildMember first = await client.GetMemberAsync(10, 5);
        GuildMember second = await client.GetMemberAsync(10, 5);

        Assert.Equal("Nick", first.nick);
        Assert.Equal(10UL, first.guild_id);
        Assert.Same(first, second);
        Assert.Equal(new[] { "/guilds/10/members?limit=1000&after=0", "/guilds/10/members/5" },
            http.Requests.Select(r => r.Path));
    }

    [Fact]
    public async Task MissingMemberIsNull()
    {
        DiscordClient client = FakeDiscord.CreateClient(http);
        http.RespondJson("[]").Respond(HttpStatusCode.NotFound, """{"message":"Unknown Member","code":10007}""");

        Assert.Null(await client.GetMemberAsync(10, 5));
    }

    [Fact]
    public async Task MessageIsFetchedOnceThenCached()
    {
        DiscordClient client = FakeDiscord.CreateClient(http);
        http.RespondJson("""{"id":"2","channel_id":"1","content":"hi"}""");

        Message first = await client.GetMessageAsync(1, 2);
        Message second = await client.GetMessageAsync(1, 2);

        Assert.Equal("hi", first.content);
        Assert.Same(first, second);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task MessageWithoutIdsIsNotRequested()
    {
        DiscordClient client = FakeDiscord.CreateClient(http);

        Assert.Null(await client.GetMessageAsync(0, 0));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task MessagesFallBackToTheChannelHistory()
    {
        DiscordClient client = FakeDiscord.CreateClient(http);
        http.RespondJson("""[{"id":"3","channel_id":"1","content":"a"},{"id":"4","channel_id":"1","content":"b"}]""");

        List<Message> found = await client.GetMessagesAsync(1, m => m.content == "b");

        Assert.Equal(4UL, Assert.Single(found).id);
        Assert.Equal("/channels/1/messages?limit=50", Assert.Single(http.Requests).Path);
    }

    [Fact]
    public async Task FailedDmReturnsTheErrorResponse()
    {
        DiscordRest rest = FakeDiscord.CreateClient(http).discordRest;
        http.Respond(HttpStatusCode.Forbidden, """{"message":"Cannot send messages to this user","code":50007}""");

        DiscordResponse<Message> response = await rest.SendDmMessageAsync(9, new Message(content: "hi"));

        Assert.False(response.IsSuccess);
        Assert.Null(response.Value);
        Assert.Equal(50007, response.Error.code);
    }
}
