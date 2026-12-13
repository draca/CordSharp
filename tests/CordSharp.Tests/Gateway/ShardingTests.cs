using CordSharp;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.Gateway;
using CordSharp.Testing;

namespace CordSharp.Tests.Gateway;

/// <summary>The identify gate (quota and max_concurrency buckets) and DiscordShardManager. No socket is involved.</summary>
public class ShardingTests
{
    private const string Hello = """{"op":10,"s":null,"t":null,"d":{"heartbeat_interval":45000}}""";

    /// <summary>A clock that only moves when the gate sleeps, so waits are measured exactly and cost no time</summary>
    private sealed class FakeClock
    {
        public DateTime Now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        public List<TimeSpan> Sleeps { get; } = new();

        public void Sleep(TimeSpan wait, CancellationToken ct)
        {
            Sleeps.Add(wait);
            Now += wait;
        }
    }

    private static SessionStartLimit Limit(int remaining, int maxConcurrency = 1, int resetAfter = 60_000)
    {
        return new SessionStartLimit
        {
            total = 1000, remaining = remaining, reset_after = resetAfter, max_concurrency = maxConcurrency
        };
    }

    private static IdentifyGate Gate(FakeClock clock, SessionStartLimit limit, Func<SessionStartLimit>? refresh = null)
    {
        IdentifyGate gate = new(refresh ?? (() => null!), null, () => clock.Now, clock.Sleep);
        gate.SetLimit(limit);
        return gate;
    }

    [Fact]
    public void ShardsInOneBucketIdentifyApart()
    {
        FakeClock clock = new();
        IdentifyGate gate = Gate(clock, Limit(100));

        Assert.True(gate.WaitTurn(0, CancellationToken.None));
        Assert.True(gate.WaitTurn(1, CancellationToken.None));
        Assert.True(gate.WaitTurn(2, CancellationToken.None));

        Assert.Equal(new[] { IdentifyGate.BucketSpacing, IdentifyGate.BucketSpacing }, clock.Sleeps);
        Assert.Equal(97, gate.Limit.remaining);
    }

    [Fact]
    public void ShardsInDifferentBucketsDoNotWait()
    {
        FakeClock clock = new();
        IdentifyGate gate = Gate(clock, Limit(100, maxConcurrency: 4));

        for (int shard = 0; shard < 4; shard++)
        {
            Assert.True(gate.WaitTurn(shard, CancellationToken.None));
        }

        Assert.Empty(clock.Sleeps);

        // Shard 4 is in bucket 0 again
        Assert.True(gate.WaitTurn(4, CancellationToken.None));
        Assert.Equal(new[] { IdentifyGate.BucketSpacing }, clock.Sleeps);
    }

    [Fact]
    public void BucketTurnIsFreeAgainAfterTheSpacing()
    {
        FakeClock clock = new();
        IdentifyGate gate = Gate(clock, Limit(100));

        gate.WaitTurn(0, CancellationToken.None);
        clock.Now += TimeSpan.FromSeconds(10);
        gate.WaitTurn(0, CancellationToken.None);

        Assert.Empty(clock.Sleeps);
    }

    [Fact]
    public void UsedUpQuotaRefreshesBeforeWaiting()
    {
        FakeClock clock = new();
        int refreshes = 0;
        IdentifyGate gate = Gate(clock, Limit(0), () =>
        {
            refreshes++;
            return Limit(5);
        });

        Assert.True(gate.WaitTurn(0, CancellationToken.None));

        Assert.Equal(1, refreshes);
        Assert.Empty(clock.Sleeps);
        Assert.Equal(4, gate.Limit.remaining);
    }

    [Fact]
    public void UsedUpQuotaWaitsForTheReset()
    {
        FakeClock clock = new();
        IdentifyGate gate = Gate(clock, Limit(0, resetAfter: 30_000), () => Limit(0, resetAfter: 20_000));

        Assert.True(gate.WaitTurn(0, CancellationToken.None));

        // Waits for the reset time of the refreshed quota, then assumes the full quota is back
        Assert.Equal(new[] { TimeSpan.FromSeconds(20) }, clock.Sleeps);
        Assert.Equal(999, gate.Limit.remaining);
    }

    [Fact]
    public void CancelledWaitGivesUpTheTurn()
    {
        FakeClock clock = new();
        IdentifyGate gate = Gate(clock, Limit(100));
        using CancellationTokenSource cts = new();

        gate.WaitTurn(0, CancellationToken.None);
        cts.Cancel();

        Assert.False(gate.WaitTurn(1, cts.Token));
        Assert.Equal(99, gate.Limit.remaining);
    }

    [Theory]
    [InlineData(0UL, 4, 0)]
    [InlineData(81384788765712384UL, 1, 0)]
    [InlineData(81384788765712384UL, 2, 0)]
    [InlineData(81384788765712384UL, 3, 1)]
    [InlineData(197038439483310086UL, 16, 2)]
    [InlineData(197038439483310086UL, 10, 0)]
    public void GuildsMapToShardsLikeDiscord(ulong guildId, int shardCount, int expected)
    {
        Assert.Equal(expected, DiscordShardManager.ShardIdFor(guildId, shardCount));
    }

    private static FakeDiscordHandler LoginResponses(int shards = 3, int maxConcurrency = 1)
    {
        return new FakeDiscordHandler()
            .RespondJson("""{"id":"42","username":"bot"}""")
            .RespondJson($$$"""
                {"url":"wss://gateway.discord.gg","shards":{{{shards}}},
                 "session_start_limit":{"total":1000,"remaining":999,"reset_after":1000,"max_concurrency":{{{maxConcurrency}}}}}
                """);
    }

    [Fact]
    public async Task ManagerLogsInOnceAndUsesTheRecommendedCount()
    {
        FakeDiscordHandler http = LoginResponses(shards: 3);

        DiscordShardManager manager = await DiscordShardManager.CreateAsync("t", null, null, 50, http);

        Assert.Equal(3, manager.ShardCount);
        Assert.Equal(new[] { "/users/@me", "/gateway/bot" }, http.Requests.Select(r => r.Path));
        for (int i = 0; i < 3; i++)
        {
            DiscordClient shard = manager.Shards[i];
            Assert.Equal(i, shard.ShardId);
            Assert.Equal(3, shard.ShardCount);
            Assert.Equal(42UL, shard.CurrentUser.id);
            // One REST client, so the rate limits are shared
            Assert.Same(manager.Rest, shard.discordRest);
            Assert.Same(manager.SessionStartLimit, shard.SessionStartLimit);
        }
    }

    [Fact]
    public async Task ManagerTakesAnExplicitShardCount()
    {
        DiscordShardManager manager = await DiscordShardManager.CreateAsync("t", null, 5, 50, LoginResponses(shards: 1));

        Assert.Equal(5, manager.ShardCount);
        Assert.Equal(4, manager.Shards[4].ShardId);
    }

    [Fact]
    public async Task ManagerRejectsZeroShards()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            DiscordShardManager.CreateAsync("t", null, 0, 50, LoginResponses()));
    }

    [Fact]
    public async Task GetShardPicksTheGuildsShard()
    {
        DiscordShardManager manager = await DiscordShardManager.CreateAsync("t", null, 3, 50, LoginResponses());

        Assert.Same(manager.Shards[1], manager.GetShard(81384788765712384UL));
    }

    [Fact]
    public async Task IdentifiesFromAllShardsSpendTheSharedQuota()
    {
        // max_concurrency 2: shards 0 and 1 are in different buckets, so neither waits
        DiscordShardManager manager =
            await DiscordShardManager.CreateAsync("t", null, 2, 50, LoginResponses(maxConcurrency: 2));
        try
        {
            foreach (DiscordClient shard in manager.Shards)
            {
                shard.state.SetState(ClientState.Connecting);
                shard.Dispatch(Hello);
                Assert.Equal(ClientState.Identify, shard.state.state);
            }

            Assert.Equal(997, manager.SessionStartLimit.remaining);
        }
        finally
        {
            manager.Stop();
        }
    }

    [Fact]
    public async Task HandlerFactoryGivesEachShardItsOwnHandler()
    {
        DiscordShardManager manager = await DiscordShardManager.CreateAsync("t", null, 2, 50, LoginResponses());
        List<DiscordClient> seen = new();

        manager.AddClientHandler(client =>
        {
            seen.Add(client);
            return new RecordingHandler();
        });

        Assert.Equal(manager.Shards, seen);
    }
}
