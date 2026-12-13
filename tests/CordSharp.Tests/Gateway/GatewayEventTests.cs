using System.IO.Compression;
using System.Text;
using CordSharp;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Gateway;
using CordSharp.Logging;
using CordSharp.Testing;

namespace CordSharp.Tests.Gateway;

public class GatewayEventTests
{
    private readonly DiscordClient client;
    private readonly RecordingHandler handler = new();
    private readonly RecordingLogger logger = new();

    public GatewayEventTests()
    {
        client = FakeDiscord.CreateClient(logger: logger);
        client.AddClientHandler(handler);
    }

    private void Dispatch(string type, string data, int seq = 1)
    {
        client.Dispatch($$"""{"op":0,"s":{{seq}},"t":"{{type}}","d":{{data}}}""");
    }

    private void CreateGuild()
    {
        Dispatch("GUILD_CREATE", """
            {"id":"10","name":"g","owner_id":"1","roles":[],"channels":[{"id":"20","type":0,"name":"general"}],
             "threads":[{"id":"30","type":11,"name":"old","parent_id":"20"},{"id":"31","type":11,"name":"other","parent_id":"21"}],
             "members":[],"member_count":5,"joined_at":"2020-01-01"}
            """);
    }

    [Fact]
    public async Task ChannelEventsReachTheHandlers()
    {
        CreateGuild();
        Dispatch("CHANNEL_CREATE", """{"id":"21","type":0,"guild_id":"10","name":"new"}""");
        Dispatch("CHANNEL_DELETE", """{"id":"21","type":0,"guild_id":"10","name":"new"}""");
        Dispatch("THREAD_CREATE", """{"id":"32","type":11,"guild_id":"10","name":"t"}""");

        Assert.Equal(21UL, ((Channel)(await handler.WaitFor(nameof(ClientHandler.ChannelCreated)))!).id);
        await handler.WaitFor(nameof(ClientHandler.ChannelDeleted));
        await handler.WaitFor(nameof(ClientHandler.ThreadCreated));
    }

    [Fact]
    public async Task VoiceChannelStatusAndStartTimeReachTheHandlers()
    {
        // Payloads as recorded from the live API (Vectors/Live/Voice.JoinAndSend.json)
        Dispatch("VOICE_CHANNEL_STATUS_UPDATE", """{"status":"live test","id":"21","guild_id":"10"}""");
        Dispatch("VOICE_CHANNEL_START_TIME_UPDATE", """{"voice_start_time":1794671781,"id":"21","guild_id":"10"}""");
        Dispatch("VOICE_CHANNEL_STATUS_UPDATE", """{"status":null,"id":"22","guild_id":"10"}""", 2);

        VoiceChannelStatusUpdate status =
            (VoiceChannelStatusUpdate)(await handler.WaitFor(nameof(ClientHandler.VoiceChannelStatusUpdated),
                a => ((VoiceChannelStatusUpdate)a!).id == 21))!;
        Assert.Equal(21UL, status.id);
        Assert.Equal("live test", status.status);
        VoiceChannelStartTimeUpdate start =
            (VoiceChannelStartTimeUpdate)(await handler.WaitFor(nameof(ClientHandler.VoiceChannelStartTimeUpdated)))!;
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794671781), start.StartTime);
        Assert.DoesNotContain(logger.Lines, l => l.Level == LogLevel.Error);
    }

    [Fact]
    public async Task RoleEventsReachTheHandlers()
    {
        CreateGuild();
        Dispatch("GUILD_ROLE_CREATE", """{"guild_id":"10","role":{"id":"40","name":"r","permissions":"0"}}""");
        Dispatch("GUILD_ROLE_DELETE", """{"guild_id":"10","role_id":"40"}""");

        Assert.Equal(40UL, ((RoleUpdate)(await handler.WaitFor(nameof(ClientHandler.RoleCreated)))!).role.id);
        await handler.WaitFor(nameof(ClientHandler.RoleDeleted));
    }

    [Fact]
    public async Task GuildUpdateKeepsTheCreateOnlyFields()
    {
        CreateGuild();

        Dispatch("GUILD_UPDATE", """{"id":"10","name":"renamed","owner_id":"2","roles":[],"description":"d"}""");

        GuildCreate guild = (GuildCreate)(await handler.WaitFor(nameof(ClientHandler.GuildUpdated)))!;
        Assert.Equal("renamed", guild.name);
        GuildCreate cached = client.GetCachedGuild(10);
        Assert.Equal("renamed", cached.name);
        Assert.Equal("d", cached.description);
        Assert.Equal(2UL, cached.owner_id);
        Assert.Equal("general", Assert.Single(cached.channels).name);
        Assert.Equal(5, cached.member_count);
        Assert.Equal("2020-01-01", cached.joined_at);
    }

    [Fact]
    public async Task MembersChunkFillsTheCache()
    {
        Dispatch("GUILD_MEMBERS_CHUNK", """
            {"guild_id":"10","chunk_index":0,"chunk_count":1,"nonce":"n",
             "members":[{"user":{"id":"5","username":"a"},"roles":[]},{"user":{"id":"6","username":"b"},"roles":[]}]}
            """);

        GuildMembersChunk chunk = (GuildMembersChunk)(await handler.WaitFor(nameof(ClientHandler.GuildMembersChunk)))!;
        Assert.Equal("n", chunk.nonce);
        Assert.Equal(new ulong[] { 5, 6 }, client.members.Where(m => m.guild_id == 10).Select(m => m.user.id).OrderBy(x => x));
    }

    [Fact]
    public async Task ThreadListSyncReplacesThreadsOfTheListedChannels()
    {
        CreateGuild();

        Dispatch("THREAD_LIST_SYNC", """
            {"guild_id":"10","channel_ids":["20"],"threads":[{"id":"33","type":11,"name":"new","parent_id":"20"}],"members":[]}
            """);

        await handler.WaitFor(nameof(ClientHandler.ThreadListSynced));
        Assert.Equal(new ulong[] { 31, 33 }, client.GetCachedGuild(10).threads.Select(t => t.id).OrderBy(x => x));
    }

    [Fact]
    public async Task SimpleEventsArePassedOn()
    {
        Dispatch("GUILD_BAN_ADD", """{"guild_id":"10","user":{"id":"5","username":"a"}}""");
        Dispatch("MESSAGE_REACTION_REMOVE_ALL", """{"channel_id":"1","message_id":"2","guild_id":"10"}""");
        Dispatch("MESSAGE_POLL_VOTE_ADD", """{"user_id":"5","channel_id":"1","message_id":"2","answer_id":1}""");
        Dispatch("AUTO_MODERATION_ACTION_EXECUTION", """
            {"guild_id":"10","action":{"type":1},"rule_id":"3","rule_trigger_type":1,"user_id":"5","content":"bad"}
            """);

        Assert.Equal(5UL, ((GuildBanEvent)(await handler.WaitFor(nameof(ClientHandler.GuildBanAdded)))!).user.id);
        Assert.Equal(2UL, ((MessageReactionClear)(await handler.WaitFor(nameof(ClientHandler.ReactionsCleared)))!).message_id);
        Assert.Equal(1, ((PollVote)(await handler.WaitFor(nameof(ClientHandler.PollVoteAdded)))!).answer_id);
        Assert.Equal("bad",
            ((AutoModerationActionExecution)(await handler.WaitFor(nameof(ClientHandler.AutoModerationActionExecuted)))!)
            .content);
    }

    [Fact]
    public async Task BulkDeleteRemovesCachedMessages()
    {
        Dispatch("MESSAGE_CREATE", """{"id":"2","channel_id":"1","content":"a"}""");
        Dispatch("MESSAGE_CREATE", """{"id":"3","channel_id":"1","content":"b"}""");

        Dispatch("MESSAGE_DELETE_BULK", """{"ids":["2"],"channel_id":"1"}""");

        await handler.WaitFor(nameof(ClientHandler.MessagesBulkDeleted));
        Assert.Equal(new ulong?[] { 3 }, client.messages.ToArray().Select(m => m.id));
    }

    [Fact]
    public async Task UserUpdateRefreshesTheCurrentUser()
    {
        Dispatch("USER_UPDATE", $$"""{"id":"{{FakeDiscord.BotId}}","username":"renamed"}""");

        await handler.WaitFor(nameof(ClientHandler.UserUpdated));
        Assert.Equal("renamed", client.CurrentUser.username);
    }

    [Fact]
    public async Task UnknownEventsGoToUnhandledEvent()
    {
        Dispatch("SOMETHING_NEW", """{"x":1}""");

        Assert.Equal("SOMETHING_NEW", await handler.WaitFor(nameof(ClientHandler.UnhandledEvent)));
    }

    [Fact]
    public async Task ResumedIsPassedOn()
    {
        Dispatch("RESUMED", "{}");

        await handler.WaitFor(nameof(ClientHandler.Resumed));
    }

    [Fact]
    public void MalformedPayloadIsLoggedNotThrown()
    {
        Dispatch("GUILD_BAN_ADD", """{"guild_id":{"oops":true},"user":5}""");

        Assert.Contains(logger.Lines, l => l.Message.Contains("GUILD_BAN_ADD") && l.Level == LogLevel.Error);
    }

    [Theory]
    [InlineData(4004, true, false)]
    [InlineData(4010, true, false)]
    [InlineData(4014, true, false)]
    [InlineData(4007, false, true)]
    [InlineData(4009, false, true)]
    [InlineData(4000, false, false)]
    [InlineData(1000, false, false)]
    public void CloseCodes(int code, bool fatal, bool newSession)
    {
        Assert.Equal(fatal, GatewayCloseCodes.IsFatal(code));
        Assert.Equal(newSession, GatewayCloseCodes.RequiresNewSession(code));
    }
}

public class GatewaySendLimiterTests
{
    private DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly List<TimeSpan> waits = new();
    private readonly GatewaySendLimiter limiter;

    public GatewaySendLimiterTests()
    {
        limiter = new GatewaySendLimiter(() => now, (t, _) =>
        {
            waits.Add(t);
            now += t;
            return true;
        });
    }

    [Fact]
    public void OrdinarySendsLeaveRoomForHeartbeats()
    {
        for (int i = 0; i < GatewaySendLimiter.Limit - GatewaySendLimiter.Reserved; i++)
        {
            Assert.True(limiter.Acquire(false, CancellationToken.None));
        }

        Assert.Empty(waits);

        // A heartbeat still goes out right away
        Assert.True(limiter.Acquire(true, CancellationToken.None));
        Assert.Empty(waits);

        // An ordinary send waits until the oldest one leaves the 60 s window
        Assert.True(limiter.Acquire(false, CancellationToken.None));
        Assert.Equal(GatewaySendLimiter.Window, Assert.Single(waits));
    }

    [Fact]
    public void NeverMoreThan120InAMinute()
    {
        for (int i = 0; i < 300; i++)
        {
            limiter.Acquire(i % 2 == 0, CancellationToken.None);
            now += TimeSpan.FromMilliseconds(10);
            Assert.True(limiter.SentInWindow <= GatewaySendLimiter.Limit);
        }
    }

    [Fact]
    public void CancelledWaitGivesUp()
    {
        GatewaySendLimiter cancelling = new(() => now, (_, _) => false);
        for (int i = 0; i < GatewaySendLimiter.Limit; i++)
        {
            cancelling.Acquire(true, CancellationToken.None);
        }

        Assert.False(cancelling.Acquire(false, CancellationToken.None));
    }
}

public class ZlibStreamDecoderTests
{
    /// <summary>Compresses payloads the way Discord does: one zlib stream, a sync flush after each payload</summary>
    private static List<byte[]> Compress(params string[] payloads)
    {
        MemoryStream output = new();
        using ZLibStream zlib = new(output, CompressionLevel.Optimal, true);
        List<byte[]> messages = new();
        long last = 0;
        foreach (string payload in payloads)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(payload);
            zlib.Write(bytes, 0, bytes.Length);
            zlib.Flush();
            messages.Add(output.ToArray()[(int)last..]);
            last = output.Length;
        }

        return messages;
    }

    [Fact]
    public void DecodesConsecutivePayloadsFromOneStream()
    {
        string[] payloads =
        [
            """{"op":10,"d":{"heartbeat_interval":41250}}""",
            """{"op":11}""",
            "{\"op\":0,\"t\":\"MESSAGE_CREATE\",\"d\":{\"content\":\"" + new string('x', 50000) + " ✓\"}}"
        ];
        List<byte[]> messages = Compress(payloads);
        using ZlibStreamDecoder decoder = new();

        for (int i = 0; i < payloads.Length; i++)
        {
            Assert.True(messages[i].AsSpan()[^4..].SequenceEqual(new byte[] { 0, 0, 0xFF, 0xFF }));
            Assert.Equal(payloads[i], decoder.Decode(messages[i]));
        }
    }

    [Fact]
    public void PayloadSplitOverMessagesIsBuffered()
    {
        string payload = "{\"op\":0,\"d\":\"" + string.Concat(Enumerable.Range(0, 3000).Select(i => i.ToString())) + "\"}";
        byte[] message = Compress(payload)[0];
        using ZlibStreamDecoder decoder = new();

        int half = message.Length / 2;
        Assert.Null(decoder.Decode(message[..half]));
        Assert.Equal(payload, decoder.Decode(message[half..]));
    }
}
