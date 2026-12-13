using System.Net;
using System.Text;
using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Voice.LibSodium;
using CordSharp.SlashCommands;
using CordSharp.Testing;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Http;

/// <summary>Interactions over HTTP without a gateway client: only a <see cref="DiscordRest" /> and callbacks</summary>
public class RestOnlyReceiverTests
{
    // A bot token whose first segment is base64 of "1000", the bot's id
    private const string Token = "MTAwMA.Gxxxxx.secret";

    private readonly FakeDiscordHandler http = new();
    private readonly DiscordRest rest;
    private readonly DiscordHttpReceiver receiver;
    private readonly byte[] secretKey;
    private readonly List<Interaction> received = new();
    private readonly List<WebhookEventBody> events = new();
    private readonly TaskCompletionSource callbackRan = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>What the interaction callback does, nothing by default</summary>
    private Func<Interaction, Task> respond = _ => Task.CompletedTask;

    public RestOnlyReceiverTests()
    {
        byte[] publicKey;
        (publicKey, secretKey) = Sodium_sign.CreateKeyPair();
        http.RespondTo("/applications/@me", HttpStatusCode.OK,
            $$"""{"id":"1000","name":"bot","verify_key":"{{Convert.ToHexString(publicKey)}}"}""");
        rest = new DiscordRest(Token, null, http) { Delay = (_, _) => Task.CompletedTask };
        receiver = new DiscordHttpReceiver(rest, async i =>
        {
            lock (received)
            {
                received.Add(i);
            }

            await respond(i);
            callbackRan.TrySetResult();
        }, e =>
        {
            lock (events)
            {
                events.Add(e);
            }

            callbackRan.TrySetResult();
            return Task.CompletedTask;
        });
        receiver.InlineResponseWait = TimeSpan.FromSeconds(2);
    }

    private static string Command(string name)
    {
        return $$$"""
                 {"id":"6","application_id":"1000","type":2,"token":"tok","guild_id":"10",
                  "channel":{"id":"20","guild_id":"10","type":0},
                  "member":{"user":{"id":"5","username":"user"},"roles":[]},
                  "data":{"name":"{{{name}}}","type":1,"options":[]}}
                 """;
    }

    private Task<HttpReceiveResult> Post(Func<string, string, ReadOnlyMemory<byte>, Task<HttpReceiveResult>> handle,
        string json)
    {
        string timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        byte[] body = Encoding.UTF8.GetBytes(json);
        string signature = Convert.ToHexString(Sodium_sign.Sign(Encoding.UTF8.GetBytes(timestamp).Concat(body).ToArray(),
            secretKey)).ToLowerInvariant();
        return handle(signature, timestamp, body);
    }

    [Fact]
    public async Task InteractionGoesToTheCallbackAndItsResponseIsTheAnswer()
    {
        respond = async i => await i.RespondAsync("pong");

        HttpReceiveResult result = await Post(receiver.HandleInteractionAsync, Command("ping"));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("pong", JObject.Parse(result.Body!)["data"]!["content"]!.ToString());
        Interaction interaction = Assert.Single(received);
        Assert.Same(rest, interaction.Rest);
    }

    [Fact]
    public async Task RegisteredCommandRunsInsteadOfTheCallback()
    {
        receiver.Commands.AddGlobalCommand("dice", "", new List<SlashCommandOption>(),
            command => command.RespondAsync("4"), "Misc");

        HttpReceiveResult result = await Post(receiver.HandleInteractionAsync, Command("dice"));

        Assert.Equal(200, result.StatusCode);
        Assert.Equal("4", JObject.Parse(result.Body!)["data"]!["content"]!.ToString());
        await Task.Delay(200);
        Assert.Empty(received);
    }

    [Fact]
    public async Task ResponseAfterTheWaitUsesTheCallbackEndpoint()
    {
        receiver.InlineResponseWait = TimeSpan.Zero;
        TaskCompletionSource sent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        respond = async i =>
        {
            await Task.Delay(100);
            await i.RespondAsync("late");
            sent.TrySetResult();
        };

        HttpReceiveResult result = await Post(receiver.HandleInteractionAsync, Command("ping"));
        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(202, result.StatusCode);
        RecordedRequest callback = Assert.Single(http.Requests, r => r.Path.Contains("/callback"));
        Assert.Equal("/interactions/6/tok/callback", callback.Path.Split('?')[0]);
        Assert.Equal("Bot " + Token, callback.Authorization!.ToString());
    }

    [Fact]
    public async Task WebhookEventGoesToItsCallback()
    {
        HttpReceiveResult result = await Post(receiver.HandleEventAsync,
            """{"version":1,"application_id":"1000","type":1,"event":{"type":"APPLICATION_AUTHORIZED","timestamp":"2026-12-11T10:00:00Z","data":{"integration_type":1}}}""");

        Assert.Equal(204, result.StatusCode);
        await callbackRan.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("APPLICATION_AUTHORIZED", Assert.Single(events).type);
    }

    [Fact]
    public async Task GlobalCommandsArePublishedWithTheIdFromTheToken()
    {
        http.RespondTo("/applications/1000/commands", HttpStatusCode.OK, "[]");
        receiver.Commands.AddGlobalCommand("dice", "Rolls", new List<SlashCommandOption>(), _ => Task.CompletedTask,
            "Misc");

        Assert.True(await receiver.Commands.UpdateDiscord());

        RecordedRequest put = Assert.Single(http.Requests, r => r.Method == HttpMethod.Put);
        Assert.Equal("/applications/1000/commands", put.Path);
        Assert.Contains("\"dice\"", put.Body);
    }

    [Theory]
    [InlineData("MTAwMA.Gxxxxx.secret", 1000UL)] // base64 without its padding
    [InlineData("NTE2MjY5MjM4MTcyOTA5NTc4.x.y", 516269238172909578UL)]
    [InlineData("not-a-token", 0UL)]
    [InlineData("", 0UL)]
    public void IdFromToken(string token, ulong id)
    {
        Assert.Equal(id, DiscordRest.IdFromToken(token));
    }

    [Fact]
    public void ASetApplicationIdWins()
    {
        rest.ApplicationId = 42;

        Assert.Equal(42UL, rest.ApplicationId);
    }

    [Fact]
    public async Task RespondingWithoutRestSaysWhatIsMissing()
    {
        Interaction interaction = new() { id = 8, token = "tok", application_id = 1000 };

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await interaction.RespondAsync("hi"));
    }
}
