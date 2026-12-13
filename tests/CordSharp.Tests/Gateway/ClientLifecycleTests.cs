using System.Net;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.Testing;

namespace CordSharp.Tests.Gateway;

/// <summary>Options, login and dispose without a gateway; StartAsync itself runs in the live tests</summary>
public class ClientLifecycleTests
{
    private static FakeDiscordHandler LoginResponses()
    {
        return new FakeDiscordHandler()
            .RespondTo("/users/@me", HttpStatusCode.OK, """{"id":"1000","username":"bot"}""")
            .RespondTo("/gateway/bot", HttpStatusCode.OK,
                """{"url":"wss://gateway.invalid","shards":1,"session_start_limit":{"total":1000,"remaining":999,"reset_after":0,"max_concurrency":1}}""");
    }

    [Fact]
    public async Task CreateAsyncAppliesTheOptionsAndLogsIn()
    {
        FakeDiscordHandler http = LoginResponses();

        DiscordClient client = await DiscordClient.CreateAsync("token", new DiscordClientOptions
        {
            HttpHandler = http,
            Intents = GatewayIntents.Guilds,
            UseCompression = true
        });

        Assert.Equal(1000UL, client.CurrentUser.id);
        Assert.Equal(GatewayIntents.Guilds, client.Intents);
        Assert.True(client.UseCompression);
        Assert.Contains(http.Requests, r => r.Path == "/gateway/bot");
    }

    [Fact]
    public async Task CreateAsyncHonoursCancellation()
    {
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => DiscordClient.CreateAsync("token",
            new DiscordClientOptions { HttpHandler = LoginResponses() }, cts.Token));
    }

    [Fact]
    public async Task DisposingAClientThatNeverStartedDoesNothing()
    {
        await using DiscordClient client = FakeDiscord.CreateClient();
        Assert.Equal(ClientState.Idle, client.state.state);
    }

    [Fact]
    public void StateChangesAreRaised()
    {
        StateMachine<ClientState> machine = new(new RecordingLogger());
        List<(ClientState, ClientState)> seen = new();
        machine.Changed += (old, now) => seen.Add((old, now));

        machine.SetState(ClientState.Starting);
        machine.SetState(ClientState.Starting);
        machine.SetState(ClientState.Ready);

        Assert.Equal([(ClientState.Idle, ClientState.Starting), (ClientState.Starting, ClientState.Ready)], seen);
    }
}
