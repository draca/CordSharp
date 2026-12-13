using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Logging;
using CordSharp.Testing;

namespace CordSharp.Tests.Gateway;

/// <summary>Heartbeats, zombie connections, handler errors and cache snapshots. No socket is involved.</summary>
public class GatewayReliabilityTests
{
    private const string HeartbeatRequest = """{"op":1,"s":null,"t":null,"d":null}""";
    private const string HeartbeatAck = """{"op":11,"s":null,"t":null,"d":null}""";

    private static string Dispatch(string type, int seq, string data)
    {
        return $$"""{"op":0,"s":{{seq}},"t":"{{type}}","d":{{data}}}""";
    }

    private static string Guild(ulong id, string channels = "[]", string roles = "[]")
    {
        return $$"""{"id":"{{id}}","name":"g{{id}}","channels":{{channels}},"threads":[],"roles":{{roles}},"voice_states":[]}""";
    }

    [Fact]
    public void ServerHeartbeatRequestIsAnswered()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        DateTime before = DateTime.UtcNow;

        client.Dispatch(HeartbeatRequest);

        Assert.True(client.LastHeartbeatSent >= before);
        Assert.False(client.HeartbeatAcked);
    }

    [Fact]
    public void AckMarksHeartbeatAcknowledged()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.Dispatch(HeartbeatRequest);

        client.Dispatch(HeartbeatAck);

        Assert.True(client.HeartbeatAcked);
        Assert.True(client.CheckHeartbeatAcked());
    }

    [Fact]
    public void MissingAckDropsTheConnection()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.state.SetState(ClientState.Ready);
        client.Dispatch(HeartbeatRequest); // sent, never ACKed

        Assert.False(client.CheckHeartbeatAcked());
        Assert.Equal(ClientState.Disconnected, client.state.state);
    }

    [Fact]
    public void ZombieDropKeepsTheSessionForResume()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.Dispatch(Dispatch("TYPING_START", 7, "{}"));
        client.Dispatch(HeartbeatRequest);

        client.CheckHeartbeatAcked();

        Assert.Equal(7, client.GetSequenceNumber());
    }

    [Fact]
    public void HelloIdentifiesWithoutWaitingForTheHeartbeat()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.state.SetState(ClientState.Connecting);
        try
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

            client.Dispatch("""{"op":10,"s":null,"t":null,"d":{"heartbeat_interval":45000}}""");

            // The jittered first heartbeat runs on its own thread, the receive thread must not sleep
            Assert.True(watch.ElapsedMilliseconds < 1000, $"Hello blocked for {watch.ElapsedMilliseconds} ms");
            Assert.Equal(ClientState.Identify, client.state.state);
            Assert.True(client.HeartbeatAcked);
        }
        finally
        {
            client.Stop();
        }
    }

    [Fact]
    public void HelloWithoutIntervalReconnects()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.state.SetState(ClientState.Connecting);

        client.Dispatch("""{"op":10,"s":null,"t":null,"d":null}""");

        Assert.Equal(ClientState.Disconnected, client.state.state);
    }

    [Fact]
    public async Task HandlerExceptionsAreLoggedAndOthersStillRun()
    {
        RecordingLogger logger = new();
        DiscordClient client = FakeDiscord.CreateClient(logger: logger);
        RecordingHandler good = new();
        client.AddClientHandler(new ThrowingHandler());
        client.AddClientHandler(good);

        client.Dispatch(Dispatch("MESSAGE_CREATE", 1, """{"id":"3","channel_id":"5","content":"hi"}"""));

        await good.WaitFor(nameof(ClientHandler.MessageReceived));
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (!logger.Lines.Any(l => l.Level == LogLevel.Error) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }

        (string message, LogLevel _) = Assert.Single(logger.Lines, l => l.Level == LogLevel.Error);
        Assert.Contains("ThrowingHandler.MessageReceived", message);
        Assert.Contains("boom", message);
    }

    [Fact]
    public void GuildSnapshotIsNotChangedByLaterEvents()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.Dispatch(Dispatch("GUILD_CREATE", 1, Guild(10, """[{"id":"100","type":0,"name":"general"}]""")));
        IReadOnlyList<GuildCreate> snapshot = client.guilds;
        List<Channel> channels = snapshot[0].channels;

        client.Dispatch(Dispatch("GUILD_CREATE", 2, Guild(11)));
        client.Dispatch(Dispatch("CHANNEL_CREATE", 3, """{"id":"101","type":0,"guild_id":"10","name":"new"}"""));

        Assert.Single(snapshot);
        Assert.Single(channels);
        Assert.Equal(2, client.guilds.Count);
        Assert.Equal(2, client.GetCachedGuild(10).channels.Count);
        Assert.NotNull(client.GetCachedChannel(101));
    }

    [Fact]
    public void ChannelAndThreadEventsUpdateTheCache()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.Dispatch(Dispatch("GUILD_CREATE", 1, Guild(10, """[{"id":"100","type":0,"name":"old"}]""")));

        client.Dispatch(Dispatch("CHANNEL_UPDATE", 2, """{"id":"100","type":0,"guild_id":"10","name":"renamed"}"""));
        client.Dispatch(Dispatch("THREAD_CREATE", 3, """{"id":"200","type":11,"guild_id":"10","name":"thread"}"""));

        Assert.Equal("renamed", client.GetCachedChannel(100).name);
        Assert.Single(client.GetCachedGuild(10).threads);

        client.Dispatch(Dispatch("CHANNEL_DELETE", 4, """{"id":"100","type":0,"guild_id":"10"}"""));
        client.Dispatch(Dispatch("THREAD_DELETE", 5, """{"id":"200","type":11,"guild_id":"10"}"""));

        Assert.Null(client.GetCachedChannel(100));
        Assert.Null(client.GetCachedChannel(200));
    }

    [Fact]
    public void RoleEventsUpdateTheCache()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.Dispatch(Dispatch("GUILD_CREATE", 1, Guild(10, roles: """[{"id":"50","name":"old"}]""")));

        client.Dispatch(Dispatch("GUILD_ROLE_UPDATE", 2, """{"guild_id":"10","role":{"id":"50","name":"new"}}"""));
        client.Dispatch(Dispatch("GUILD_ROLE_CREATE", 3, """{"guild_id":"10","role":{"id":"51","name":"other"}}"""));

        Assert.Equal("new", client.GetCachedRole(50).name);
        Assert.Equal(2, client.GetCachedGuild(10).roles.Count);

        client.Dispatch(Dispatch("GUILD_ROLE_DELETE", 4, """{"guild_id":"10","role_id":"50"}"""));

        Assert.Null(client.GetCachedRole(50));
    }

    [Fact]
    public async Task ReadersCanEnumerateWhileTheGatewayWrites()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        client.Dispatch(Dispatch("GUILD_CREATE", 1, Guild(10)));
        using CancellationTokenSource stop = new(TimeSpan.FromSeconds(1));

        Task writer = Task.Run(() =>
        {
            for (int i = 0; !stop.IsCancellationRequested; i++)
            {
                client.Dispatch(Dispatch("CHANNEL_CREATE", i,
                    $$"""{"id":"{{1000 + i}}","type":0,"guild_id":"10","name":"c"}"""));
                client.Dispatch(Dispatch("GUILD_ROLE_CREATE", i, $$$"""{"guild_id":"10","role":{"id":"{{{i}}}"}}"""));
                client.UpdateMembers(l => l.Add(new GuildMember(10, new User((ulong)i, "u"))));
            }
        });

        Task reader = Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                foreach (GuildCreate guild in client.guilds)
                {
                    _ = guild.channels.Count(c => c.name == "c");
                    _ = guild.roles.Count(r => r.id > 5);
                }

                _ = client.members.Count(m => m.guild_id == 10);
            }
        });

        // A plain List throws "Collection was modified" here
        await Task.WhenAll(writer, reader);
    }

    private sealed class ThrowingHandler : ClientHandler
    {
        public override Task MessageReceived(Message message)
        {
            throw new InvalidOperationException("boom");
        }
    }
}
