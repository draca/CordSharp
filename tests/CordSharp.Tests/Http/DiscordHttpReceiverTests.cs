using System.Net;
using System.Text;
using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Voice.LibSodium;
using CordSharp.Testing;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Http;

/// <summary>Interactions and webhook events Discord POSTs to the bot's web server</summary>
public class DiscordHttpReceiverTests
{
    private readonly FakeDiscordHandler http = new();
    private readonly RecordingHandler handler = new();
    private readonly DiscordHttpReceiver receiver;
    private readonly DiscordClient client;
    private readonly byte[] publicKey;
    private readonly byte[] secretKey;

    /// <summary>What <see cref="Responder" /> does with each interaction, nothing by default</summary>
    private Func<Interaction, Task> respond = _ => Task.CompletedTask;

    public DiscordHttpReceiverTests()
    {
        (publicKey, secretKey) = Sodium_sign.CreateKeyPair();
        client = FakeDiscord.CreateClient(http);
        client.AddClientHandler(handler);
        client.AddClientHandler(new Responder(i => respond(i)));
        // The key comes from GET /applications/@me
        http.RespondTo("/applications/@me", HttpStatusCode.OK,
            $$"""{"id":"1","name":"bot","verify_key":"{{Convert.ToHexString(publicKey)}}"}""");
        receiver = DiscordHttpReceiver.For(client);
        // Most tests don't answer, they need not wait the full time
        receiver.InlineResponseWait = TimeSpan.FromMilliseconds(300);
    }

    /// <summary>
    ///     For tests whose handler answers in time: the handler runs on its own Task.Run, which on a busy CI runner can
    ///     take longer than 300 ms. The request returns as soon as the answer is there, so a long wait costs nothing.
    /// </summary>
    private static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(10);

    /// <summary>A module that answers interactions</summary>
    private sealed class Responder(Func<Interaction, Task> respond) : ClientHandler
    {
        public override Task InteractionReceived(Interaction interaction) => respond(interaction);
    }

    private const string Command = """{"id":"6","application_id":"1","type":2,"token":"tok","data":{"name":"ping"}}""";

    private IEnumerable<RecordedRequest> Callbacks => http.Requests.Where(r => r.Path.Contains("/callback"));

    private static string Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

    private string Sign(string timestamp, byte[] body)
    {
        return Convert.ToHexString(Sodium_sign.Sign(Encoding.UTF8.GetBytes(timestamp).Concat(body).ToArray(),
            secretKey)).ToLowerInvariant();
    }

    private Task<HttpReceiveResult> Interaction(string json, string? timestamp = null)
    {
        timestamp ??= Now;
        byte[] body = Encoding.UTF8.GetBytes(json);
        return receiver.HandleInteractionAsync(Sign(timestamp, body), timestamp, body);
    }

    private Task<HttpReceiveResult> Event(string json)
    {
        string timestamp = Now;
        byte[] body = Encoding.UTF8.GetBytes(json);
        return receiver.HandleEventAsync(Sign(timestamp, body), timestamp, body);
    }

    [Fact]
    public async Task PingGetsPong()
    {
        HttpReceiveResult result = await Interaction("""{"id":"5","type":1,"token":"t","version":1}""");

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("""{"type":1}""", result.Body);
    }

    [Fact]
    public async Task TheFirstResponseIsTheAnswer()
    {
        receiver.InlineResponseWait = AnswerWait;
        bool? sent = null;
        respond = async i => sent = await i.RespondAsync("pong", true);

        HttpReceiveResult result = await Interaction(Command);

        Assert.Equal(200, result.StatusCode);
        JObject body = JObject.Parse(result.Body!);
        Assert.Equal((int)InteractionCallbackType.CHANNEL_MESSAGE_WITH_SOURCE, body["type"]!.Value<int>());
        Assert.Equal("pong", body["data"]!["content"]!.ToString());
        Assert.Equal(1 << 6, body["data"]!["flags"]!.Value<int>());
        // Default mentions are applied as for the callback
        Assert.NotNull(body["data"]!["allowed_mentions"]);
        Assert.True(sent);
        Assert.Empty(Callbacks);
    }

    [Fact]
    public async Task ASecondResponseUsesTheCallback()
    {
        receiver.InlineResponseWait = AnswerWait;
        TaskCompletionSource second = new();
        respond = async i =>
        {
            await i.DeferAsync();
            await i.RespondAsync("again");
            second.SetResult();
        };

        HttpReceiveResult result = await Interaction(Command);
        await second.Task;

        Assert.Equal(200, result.StatusCode);
        Assert.Equal((int)InteractionCallbackType.DEFERRED_CHANNEL_MESSAGE_WITH_SOURCE,
            JObject.Parse(result.Body!)["type"]!.Value<int>());
        Assert.Contains("again", Assert.Single(Callbacks).Body);
    }

    [Fact]
    public async Task FilesGoThroughTheCallback()
    {
        respond = i => i.RespondAsync("file", files: [new Attachment(0, "a.txt", "attachment://a.txt", 1, "x"u8.ToArray())]).AsTask();

        HttpReceiveResult result = await Interaction(Command);

        Assert.Equal(202, result.StatusCode);
        RecordedRequest callback = await WaitForCallback();
        Assert.Equal("multipart/form-data", callback.ContentType?.MediaType);
    }

    [Fact]
    public async Task AResponseThatAsksForTheResultGoesThroughTheCallback()
    {
        respond = i => i.InteractionResponseWithResultAsync(new InteractionResponse(
            InteractionCallbackType.CHANNEL_MESSAGE_WITH_SOURCE, new InteractionCallbackData(content: "x")));

        HttpReceiveResult result = await Interaction(Command);

        Assert.Equal(202, result.StatusCode);
        Assert.Contains("with_response=true", (await WaitForCallback()).Path);
    }

    [Fact]
    public async Task AResponseAfterTheWaitGoesThroughTheCallback()
    {
        receiver.InlineResponseWait = TimeSpan.FromMilliseconds(50);
        TaskCompletionSource late = new();
        respond = async i =>
        {
            await Task.Delay(300);
            await i.RespondAsync("late");
            late.SetResult();
        };

        HttpReceiveResult result = await Interaction(Command);
        await late.Task;

        Assert.Equal(202, result.StatusCode);
        Assert.Contains("late", Assert.Single(Callbacks).Body);
    }

    private async Task<RecordedRequest> WaitForCallback()
    {
        for (int i = 0; i < 100 && !Callbacks.Any(); i++)
        {
            await Task.Delay(20);
        }

        return Assert.Single(Callbacks);
    }

    [Fact]
    public async Task AConfiguredKeyNeedsNoFetch()
    {
        DiscordHttpReceiver configured = new(_ => client, null, Convert.ToHexString(publicKey));

        string timestamp = Now;
        byte[] body = Encoding.UTF8.GetBytes("""{"id":"5","type":1}""");
        HttpReceiveResult result = await configured.HandleInteractionAsync(Sign(timestamp, body), timestamp, body);

        Assert.Equal(200, result.StatusCode);
        Assert.DoesNotContain(http.Requests, r => r.Path == "/applications/@me");
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("zz00000000000000000000000000000000000000000000000000000000000000")]
    public void ABadConfiguredKeyIsRefused(string key)
    {
        Assert.Throws<ArgumentException>(() => new DiscordHttpReceiver(_ => client, null, key));
    }

    [Fact]
    public async Task TheKeyIsFetchedOnceForRequestsThatComeTogether()
    {
        await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => Interaction("""{"id":"5","type":1}""")));

        Assert.Single(http.Requests, r => r.Path == "/applications/@me");
    }

    [Fact]
    public async Task CommandGoesToTheHandlersAndGets202()
    {
        HttpReceiveResult result = await Interaction(
            """{"id":"6","application_id":"1","type":2,"token":"tok","guild_id":"9","data":{"name":"ping"}}""");

        Assert.Equal(202, result.StatusCode);
        Assert.Null(result.Body);
        Interaction interaction = (Interaction)(await handler.WaitFor(nameof(ClientHandler.InteractionReceived)))!;
        Assert.Equal(6UL, interaction.id);

        // The handler answers through the callback endpoint, as for gateway interactions
        await interaction.RespondAsync("pong");
        Assert.Contains(http.Requests, r => r.Path == "/interactions/6/tok/callback");
    }

    [Fact]
    public async Task ABadSignatureGets401()
    {
        string timestamp = Now;
        byte[] body = Encoding.UTF8.GetBytes("""{"id":"5","type":1}""");
        string signature = Sign(timestamp, Encoding.UTF8.GetBytes("""{"id":"5","type":2}"""));

        Assert.Equal(401, (await receiver.HandleInteractionAsync(signature, timestamp, body)).StatusCode);
        Assert.Equal(401, (await receiver.HandleInteractionAsync("not hex", timestamp, body)).StatusCode);
        Assert.Equal(401, (await receiver.HandleInteractionAsync("", timestamp, body)).StatusCode);
        Assert.Equal(401, (await receiver.HandleEventAsync(signature, timestamp, body)).StatusCode);
    }

    [Fact]
    public async Task AnOldInteractionIsRefused()
    {
        string old = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds().ToString();

        Assert.Equal(401, (await Interaction("""{"id":"5","type":1}""", old)).StatusCode);
    }

    [Fact]
    public async Task AReplayIsNotHandledTwice()
    {
        string json = """{"id":"7","type":2,"token":"tok","data":{"name":"ping"}}""";
        Assert.Equal(202, (await Interaction(json)).StatusCode);
        Assert.Equal(202, (await Interaction(json)).StatusCode);

        await handler.WaitFor(nameof(ClientHandler.InteractionReceived));
        await Task.Delay(200);
        Assert.Single(handler.Calls, c => c.Name == nameof(ClientHandler.InteractionReceived));
    }

    [Fact]
    public async Task WithoutAKey503()
    {
        DiscordHttpReceiver noClient = new(_ => null);
        byte[] body = Encoding.UTF8.GetBytes("{}");

        Assert.Equal(503, (await noClient.HandleEventAsync("00", Now, body)).StatusCode);
    }

    [Fact]
    public async Task EventPingGets204()
    {
        HttpReceiveResult result = await Event("""{"version":1,"application_id":"1","type":0}""");

        Assert.Equal(204, result.StatusCode);
        Assert.Null(result.Body);
    }

    [Fact]
    public async Task ApplicationAuthorizedReachesTheHandlers()
    {
        HttpReceiveResult result = await Event("""
            {"version":1,"application_id":"1","type":1,"event":{"type":"APPLICATION_AUTHORIZED",
             "timestamp":"2026-12-11T10:00:00.000000","data":{"integration_type":0,"scopes":["bot"],
             "user":{"id":"3","username":"someone"},"guild":{"id":"9","name":"the guild"}}}}
            """);

        Assert.Equal(204, result.StatusCode);
        ApplicationAuthorized authorized =
            (ApplicationAuthorized)(await handler.WaitFor(nameof(ClientHandler.ApplicationAuthorized)))!;
        Assert.Equal(3UL, authorized.user.id);
        Assert.Equal("the guild", authorized.guild.name);
        Assert.Equal(new[] { "bot" }, authorized.scopes);
    }

    [Fact]
    public async Task EntitlementEventsUseTheGatewayHandlers()
    {
        await Event("""
            {"version":1,"application_id":"1","type":1,"event":{"type":"ENTITLEMENT_CREATE",
             "timestamp":"2026-12-11T10:00:00.000000","data":{"id":"11","sku_id":"12","application_id":"1",
             "user_id":"3","type":8,"deleted":false}}}
            """);

        Entitlement entitlement = (Entitlement)(await handler.WaitFor(nameof(ClientHandler.EntitlementCreated)))!;
        Assert.Equal(11UL, entitlement.id);
    }

    [Fact]
    public async Task EventsWithoutDataAreDropped()
    {
        await Event("""
            {"version":1,"application_id":"1","type":1,"event":{"type":"APPLICATION_DEAUTHORIZED",
             "timestamp":"2026-12-11T10:00:00.000000"}}
            """);
        await Event("""
            {"version":1,"application_id":"1","type":1,"event":{"type":"APPLICATION_DEAUTHORIZED",
             "timestamp":"2026-12-11T10:00:00.000000","data":{"user":{"id":"3","username":"someone"}}}}
            """);

        await handler.WaitFor(nameof(ClientHandler.ApplicationDeauthorized));
        await Task.Delay(100);
        ApplicationDeauthorized deauthorized = (ApplicationDeauthorized)Assert.Single(handler.Calls,
            c => c.Name == nameof(ClientHandler.ApplicationDeauthorized)).Arg!;
        Assert.Equal(3UL, deauthorized.user.id);
    }

    [Fact]
    public void TheEntryPointsAreNotPublic()
    {
        // Only the receiver may hand payloads to the handlers, after it checked the signature
        Assert.Null(typeof(DiscordClient).GetMethod(nameof(DiscordClient.ReceiveHttpInteraction)));
        Assert.Null(typeof(DiscordClient).GetMethod(nameof(DiscordClient.ReceiveWebhookEvent)));
    }

    [Fact]
    public async Task UnknownEventsAreUnhandled()
    {
        await Event("""
            {"version":1,"application_id":"1","type":1,"event":{"type":"LOBBY_MESSAGE_DELETE",
             "timestamp":"2026-12-11T10:00:00.000000","data":{"id":"1","lobby_id":"2"}}}
            """);

        Assert.Equal("LOBBY_MESSAGE_DELETE", await handler.WaitFor(nameof(ClientHandler.UnhandledEvent)));
    }
}
