using System.Net;
using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Rest;
using CordSharp.Testing;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Rest;

public class RestInfrastructureTests
{
    private readonly FakeDiscordHandler http = new();
    private readonly DiscordRest rest;

    public RestInfrastructureTests()
    {
        rest = FakeDiscord.CreateClient(http).discordRest;
    }

    private static Action<HttpResponseMessage> Headers(params (string Name, string Value)[] headers)
    {
        return response =>
        {
            foreach ((string name, string value) in headers)
            {
                response.Headers.TryAddWithoutValidation(name, value);
            }
        };
    }

    [Fact]
    public async Task SendsDiscordBotUserAgent()
    {
        await rest.GetUserAsync(1);

        string? agent = Assert.Single(http.Requests).Header("User-Agent");
        Assert.NotNull(agent);
        Assert.Matches(@"^DiscordBot \(\S+, [\d.]+\)$", agent);
    }

    [Fact]
    public async Task AuditLogReasonIsUrlEncoded()
    {
        await rest.RemoveGuildMemberAsync(1, 2, "spam & ads ✓");

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal("/guilds/1/members/2", request.Path);
        Assert.Equal(Uri.EscapeDataString("spam & ads ✓"), request.Header("X-Audit-Log-Reason"));
    }

    [Fact]
    public async Task NoReasonHeaderWithoutReason()
    {
        await rest.RemoveGuildMemberAsync(1, 2);

        Assert.Null(Assert.Single(http.Requests).Header("X-Audit-Log-Reason"));
    }

    [Fact]
    public async Task BadGatewayIsRetried()
    {
        http.Respond(HttpStatusCode.BadGateway, "<html>").RespondJson("""{"id":"7","username":"x"}""");

        var userResponse = await rest.GetUserAsync(7);
        User user = userResponse.Value;
        HttpResponseMessage response = userResponse.Response;

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(7UL, user.id);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task ServerErrorsStopAfterThreeRetries()
    {
        for (int i = 0; i < 10; i++)
        {
            http.Respond(HttpStatusCode.ServiceUnavailable);
        }

        var discardResponse = await rest.GetUserAsync(7);
        HttpResponseMessage response = discardResponse.Response;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task InternalServerErrorIsNotRetried()
    {
        // A 500 on a POST may have been applied, retrying could send the message twice
        http.Respond(HttpStatusCode.InternalServerError);

        await rest.SendMessageAsync(1, new Message(content: "hi"));

        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task NetworkErrorIsRetriedThenReturnedAsResponse()
    {
        http.Fail().Fail().Fail().Fail();

        var userResponse = await rest.GetUserAsync(7);
        User user = userResponse.Value;
        HttpResponseMessage response = userResponse.Response;

        Assert.NotNull(response);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(user);
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task NetworkErrorThenSuccess()
    {
        http.Fail().RespondJson("""{"id":"7","username":"x"}""");

        var userResponse = await rest.GetUserAsync(7);
        User user = userResponse.Value;
        Assert.True(userResponse.Response.IsSuccessStatusCode);
        Assert.Equal(7UL, user.id);
    }

    [Fact]
    public async Task DiscordErrorBodyIsParsed()
    {
        http.Respond(HttpStatusCode.BadRequest,
            """{"code":50035,"message":"Invalid Form Body","errors":{"content":{"_errors":[{"code":"BASE_TYPE_MAX_LENGTH"}]}}}""");

        DiscordError? error = (await rest.SendMessageAsync(1, new Message(content: "x"))).Response.GetDiscordError();

        Assert.NotNull(error);
        Assert.Equal(50035, error.code);
        Assert.Equal("Invalid Form Body", error.message);
        Assert.Equal(HttpStatusCode.BadRequest, error.Status);
        Assert.NotNull(error.errors?["content"]);
        Assert.Contains("50035", error.ToString());
    }

    [Fact]
    public async Task NonJsonErrorStillGivesAnError()
    {
        http.Respond(HttpStatusCode.Forbidden, "<html>cloudflare</html>");

        var discardResponse = await rest.GetUserAsync(1);
        DiscordError? error = discardResponse.Response.GetDiscordError();

        Assert.NotNull(error);
        Assert.Equal(HttpStatusCode.Forbidden, error.Status);
        Assert.Equal(0, error.code);
    }

    [Fact]
    public async Task SuccessHasNoError()
    {
        var discardResponse = await rest.GetUserAsync(1);
        Assert.Null(discardResponse.Response.GetDiscordError());
    }

    [Fact]
    public async Task MessagesNeverPingEveryoneByDefault()
    {
        await rest.SendMessageAsync(1, new Message(content: "@everyone hi"));

        JObject mentions = (JObject)JObject.Parse(Assert.Single(http.Requests).Body)["allowed_mentions"]!;
        List<string> parse = mentions["parse"]!.ToObject<List<string>>()!;
        Assert.Contains("users", parse);
        Assert.Contains("roles", parse);
        Assert.DoesNotContain("everyone", parse);
        Assert.True(mentions["replied_user"]!.Value<bool>());
    }

    [Fact]
    public async Task ExplicitAllowedMentionsAreKept()
    {
        await rest.SendMessageAsync(1, new Message(content: "@everyone") { allowed_mentions = AllowedMentions.All });

        JObject body = JObject.Parse(Assert.Single(http.Requests).Body);
        Assert.Contains("everyone", body["allowed_mentions"]!["parse"]!.ToObject<List<string>>()!);
    }

    [Fact]
    public async Task DefaultAllowedMentionsCanBeTurnedOff()
    {
        rest.DefaultAllowedMentions = null!;

        await rest.SendMessageAsync(1, new Message(content: "hi"));

        Assert.Null(JObject.Parse(Assert.Single(http.Requests).Body)["allowed_mentions"]);
    }

    [Fact]
    public async Task ModifyMessageOnlySendsEditableFields()
    {
        Message received = new(id: 2, channel_id: 1, content: "new text", author: new User(5, "x"))
        {
            type = MessageType.REPLY,
            pinned = true,
            poll = Poll.Create("q", ["a"]),
            reactions = new List<Reaction>(),
            flags = (int)(MessageFlags.CROSSPOSTED | MessageFlags.SUPPRESS_EMBEDS)
        };

        await rest.ModifyMessageAsync(received);

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal("/channels/1/messages/2", request.Path);
        JObject body = JObject.Parse(request.Body);
        Assert.Equal("new text", body["content"]!.ToString());
        Assert.Equal((int)MessageFlags.SUPPRESS_EMBEDS, body["flags"]!.Value<int>());
        foreach (string field in new[] { "type", "pinned", "poll", "reactions", "author", "id", "channel_id" })
        {
            Assert.Null(body[field]);
        }
    }

    [Fact]
    public async Task GuildMembersArePaged()
    {
        string page = "[" + string.Join(",",
            Enumerable.Range(1, 1000).Select(i => $$"""{"user":{"id":"{{i}}","username":"u{{i}}"},"roles":[]}""")) + "]";
        http.RespondJson(page).RespondJson("""[{"user":{"id":"5000","username":"last"},"roles":[]}]""");

        List<GuildMember> members = await rest.GetAllGuildMembersAsync(9);

        Assert.Equal(1001, members.Count);
        Assert.Equal(2, http.Requests.Count);
        Assert.Equal("/guilds/9/members?limit=1000&after=0", http.Requests[0].Path);
        Assert.Equal("/guilds/9/members?limit=1000&after=1000", http.Requests[1].Path);
    }

    [Fact]
    public async Task AsyncRequestsGoThroughTheSamePipeline()
    {
        http.Respond(HttpStatusCode.BadGateway).RespondJson("""{"id":"3","channel_id":"1","content":"hi"}""");

        DiscordResponse<Message> response = await rest.SendMessageAsync(1, new Message(content: "hi"));

        Assert.True(response.IsSuccess);
        Assert.Equal(3UL, response.Value.id);
        Assert.Null(response.Error);
        Assert.Equal(2, http.Requests.Count);
        Assert.NotNull(JObject.Parse(http.Requests[1].Body)["allowed_mentions"]);
    }

    [Fact]
    public async Task AsyncErrorIsParsed()
    {
        http.Respond(HttpStatusCode.Forbidden, """{"code":50013,"message":"Missing Permissions"}""");

        DiscordResponse<Message> response = await rest.GetMessageAsync(1, 2);

        Assert.False(response.IsSuccess);
        Assert.Null(response.Value);
        Assert.Equal(50013, response.Error.code);
    }

    [Fact]
    public async Task RateLimitHeadersMakeTheNextRequestWait()
    {
        List<TimeSpan> waits = new();
        rest.Delay = (t, _) =>
        {
            waits.Add(t);
            return Task.CompletedTask;
        };
        http.Respond(HttpStatusCode.OK, "{}",
            Headers(("X-RateLimit-Bucket", "abc"), ("X-RateLimit-Limit", "5"), ("X-RateLimit-Remaining", "0"),
                ("X-RateLimit-Reset-After", "2.5")));

        await rest.GetChannelAsync(1);
        // The fake delay doesn't advance the clock, so the limiter would wait forever: check one wait then stop
        rest.Delay = (t, _) =>
        {
            waits.Add(t);
            throw new OperationCanceledException();
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rest.GetChannelAsync(1));
        TimeSpan wait = Assert.Single(waits);
        Assert.InRange(wait.TotalSeconds, 2.0, 2.5);
    }
}
