using CordSharp.LiveTests.Framework;
using CordSharp;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.LiveTests.Suites;

[LiveSuite("Gateway", 1)]
public sealed class GatewayTests
{
    [LiveTest("READY arrived and the bot user is set")]
    public async Task Ready(LiveContext ctx)
    {
        await ctx.Events.WaitAsync<bool>(nameof(EventRecorder.Ready));
        Check.NotNull(ctx.Me, "CurrentUser");
        Check.True(ctx.Me.IsBot, "CurrentUser is not a bot");
        Check.True(ctx.Client.session?.session_id != null, "no session id after READY");
    }

    [LiveTest("GUILD_CREATE filled the cache with channels and roles")]
    public Task GuildCached(LiveContext ctx)
    {
        GuildCreate guild = Check.NotNull(ctx.Guild, "cached guild");
        Check.True(guild.channels is { Count: > 0 }, "cached guild has no channels");
        Check.True(guild.roles is { Count: > 0 }, "cached guild has no roles");
        Check.NotNull(ctx.Client.GetCachedRole(ctx.GuildId), "@everyone role in cache");
        return Task.CompletedTask;
    }

    [LiveTest("Channels created over REST show up in the cache via CHANNEL_CREATE")]
    public async Task ChannelCache(LiveContext ctx)
    {
        await ctx.Events.WaitAsync<Channel>(nameof(EventRecorder.ChannelCreated), c => c.id == ctx.Channel.id);
        Check.NotNull(ctx.Client.GetCachedChannel(ctx.Channel.id), "scratch channel in cache");
    }

    [LiveTest("GET /users/@me matches the gateway user")]
    public async Task CurrentUser(LiveContext ctx)
    {
        User me = Check.Ok(await ctx.Rest.GetMeAsync());
        Check.Equal(ctx.Me.id, me.id, "user id");
    }

    [LiveTest("Identify quota from /gateway/bot is known")]
    public Task SessionStartLimit(LiveContext ctx)
    {
        Check.NotNull(ctx.Client.SessionStartLimit, "SessionStartLimit");
        Console.Write($"(remaining {ctx.Client.SessionStartLimit.remaining}/{ctx.Client.SessionStartLimit.total}) ");
        return Task.CompletedTask;
    }

    [LiveTest("SetPresence with a custom status (op 3)")]
    public async Task Presence(LiveContext ctx)
    {
        Check.True(ctx.Client.SetPresence(StatusTypes.online, Activity.CustomStatus($"live test {ctx.RunId}")),
            "SetPresence returned false");
        await Task.Delay(500);
        Check.True(ctx.Client.SetPresence(StatusTypes.idle, new Activity("live tests", ActivityType.Watching)),
            "SetPresence returned false");
        await Task.Delay(500);
        Check.True(ctx.Client.SetPresence(StatusTypes.online), "SetPresence returned false");
    }

    [LiveTest("Request Guild Members (op 8) answers with GUILD_MEMBERS_CHUNK")]
    public async Task RequestGuildMembers(LiveContext ctx)
    {
        string nonce = $"lt{ctx.RunId}";
        Check.True(ctx.Client.RequestGuildMembers(ctx.GuildId, userIds: new[] { ctx.Me.id }, nonce: nonce),
            "RequestGuildMembers returned false");
        GuildMembersChunk chunk = await ctx.Events.WaitAsync<GuildMembersChunk>(
            nameof(EventRecorder.GuildMembersChunk), c => c.nonce == nonce);
        Check.True(chunk.members.Any(m => m.user.id == ctx.Me.id), "chunk did not contain the bot");
        Check.NotNull(ctx.Client.GetUser(ctx.Me.id), "bot user in member cache");
    }

    [LiveTest("GetMemberAsync / GetMembersAsync (cache with REST fallback)")]
    public async Task MemberLookup(LiveContext ctx)
    {
        GuildMember me = Check.NotNull(await ctx.Client.GetMemberAsync(ctx.GuildId, ctx.Me.id), "bot member");
        Check.Equal(ctx.Me.id, me.user.id, "member id");
        List<GuildMember> all = await ctx.Client.GetMembersAsync(ctx.GuildId);
        Check.True(all.Any(m => m.user.id == ctx.Me.id), "GetMembersAsync did not include the bot");
    }

    [LiveTest("Request Soundboard Sounds (op 31)")]
    public async Task RequestSoundboardSounds(LiveContext ctx)
    {
        Check.True(ctx.Client.RequestSoundboardSounds(new[] { ctx.GuildId }), "RequestSoundboardSounds returned false");
        await ctx.Events.WaitAsync<SoundboardSoundsEvent>(nameof(EventRecorder.SoundboardSounds),
            s => s.guild_id == ctx.GuildId);
    }

    [LiveTest("A second client with zlib-stream compression reaches READY", Slow = true)]
    public async Task Compression(LiveContext ctx)
    {
        // The options and the async lifecycle: StartAsync returns at READY, StopAsync waits for the gateway thread
        await using DiscordClient client = await DiscordClient.CreateAsync(ctx.Config.Token, new DiscordClientOptions
        {
            Logger = ctx.Logger, HttpHandler = ctx.Vectors?.CreateHttpHandler(), UseCompression = true
        });
        ctx.Vectors?.AttachExtra(client, "compressed");
        EventRecorder events = new() { DefaultTimeout = ctx.Timeout };
        client.AddClientHandler(events);
        using CancellationTokenSource startTimeout = new(ctx.Timeout);
        await client.StartAsync(startTimeout.Token);
        Check.Equal(ClientState.Ready, client.state.state, "state after StartAsync");

        await events.WaitAsync<GuildCreate>(nameof(EventRecorder.JoinedGuild), g => g.id == ctx.GuildId);

        // A compressed connection must keep decoding after READY, not just the first frame
        Message m = await ctx.SendAsync("compression check");
        await events.WaitAsync<Message>(nameof(EventRecorder.MessageReceived), x => x.id == m.id);
    }

    [LiveTest("DiscordShardManager with 2 shards: both READY, guild on the right shard", Slow = true)]
    public async Task Sharding(LiveContext ctx)
    {
        DiscordShardManager manager = await DiscordShardManager.CreateAsync(ctx.Config.Token, ctx.Logger, 2, 400,
            ctx.Vectors?.CreateHttpHandler());
        foreach (DiscordClient s in manager.Shards)
        {
            ctx.Vectors?.AttachExtra(s, $"shard{s.ShardId}");
        }

        EventRecorder events = new() { DefaultTimeout = TimeSpan.FromSeconds(ctx.Config.TimeoutSeconds + 15) };
        manager.AddClientHandler(events);
        manager.Start();
        try
        {
            Check.Equal(2, manager.ShardCount, "shard count");
            DiscordClient shard = manager.GetShard(ctx.GuildId);
            Check.Equal(DiscordShardManager.ShardIdFor(ctx.GuildId, 2), shard.ShardId ?? -1, "shard id for guild");

            await events.WaitAsync<GuildCreate>(nameof(EventRecorder.JoinedGuild), g => g.id == ctx.GuildId);
            DateTime until = DateTime.UtcNow.AddSeconds(30);
            while (events.Count(nameof(EventRecorder.Ready)) < 2 && DateTime.UtcNow < until)
            {
                await Task.Delay(250);
            }

            Check.Equal(2, events.Count(nameof(EventRecorder.Ready)), "READY count");
            Check.NotNull(shard.GetCachedGuild(ctx.GuildId), "guild in its shard's cache");
            Check.NotNull(manager.GetCachedGuild(ctx.GuildId), "manager.GetCachedGuild");
        }
        finally
        {
            manager.Stop();
        }
    }
}
