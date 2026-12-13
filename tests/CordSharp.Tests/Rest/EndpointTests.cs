using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Rest;

/// <summary>Checks that the new endpoints hit the right route with the right body</summary>
public class EndpointTests
{
    private readonly FakeDiscordHandler http = new();
    private readonly DiscordRest rest;

    public EndpointTests()
    {
        rest = FakeDiscord.CreateClient(http).discordRest;
    }

    private RecordedRequest Single(HttpMethod method, string path)
    {
        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(method, request.Method);
        Assert.Equal(path, request.Path);
        return request;
    }

    [Fact]
    public async Task MessageHistoryPaging()
    {
        await rest.GetMessagesAsync(1, 500, before: 99);

        Single(HttpMethod.Get, "/channels/1/messages?limit=100&before=99");
    }

    [Fact]
    public async Task Reactions()
    {
        Emoji thumbs = new(0, "👍");
        await rest.DeleteOwnReactionAsync(1, 2, thumbs);
        await rest.DeleteUserReactionAsync(1, 2, thumbs, 3);
        await rest.GetReactionsAsync(1, 2, thumbs, after: 5, limit: 10);
        await rest.DeleteAllReactionsAsync(1, 2);
        await rest.DeleteAllReactionsForEmojiAsync(1, 2, new Emoji(77, "custom"));

        string e = Uri.EscapeDataString("👍");
        Assert.Equal(new[]
        {
            $"DELETE /channels/1/messages/2/reactions/{e}/@me",
            $"DELETE /channels/1/messages/2/reactions/{e}/3",
            $"GET /channels/1/messages/2/reactions/{e}?type=0&after=5&limit=10",
            "DELETE /channels/1/messages/2/reactions",
            "DELETE /channels/1/messages/2/reactions/custom%3A77"
        }, http.Requests.Select(r => $"{r.Method} {r.Path}"));
    }

    [Fact]
    public async Task BanWithMessageDeletion()
    {
        await rest.CreateGuildBanAsync(1, 2, 3600, "raid");

        RecordedRequest request = Single(HttpMethod.Put, "/guilds/1/bans/2");
        Assert.Equal(3600, JObject.Parse(request.Body)["delete_message_seconds"]!.Value<int>());
        Assert.Equal("raid", request.Header("X-Audit-Log-Reason"));
    }

    [Fact]
    public async Task BulkBanSendsIdsAsStrings()
    {
        await rest.BulkGuildBanAsync(1, [2, 3]);

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/guilds/1/bulk-ban").Body);
        Assert.Equal(new[] { "2", "3" }, body["user_ids"]!.ToObject<string[]>());
    }

    [Fact]
    public async Task MemberRoles()
    {
        await rest.AddGuildMemberRoleAsync(1, 2, 3);
        await rest.RemoveGuildMemberRoleAsync(1, 2, 3);

        Assert.Equal(new[] { "PUT /guilds/1/members/2/roles/3", "DELETE /guilds/1/members/2/roles/3" },
            http.Requests.Select(r => $"{r.Method} {r.Path}"));
    }

    [Fact]
    public async Task ModifyTakesOnlyTheChangedFields()
    {
        await rest.ModifyChannelAsync(5, new { topic = "new topic" });

        JObject body = JObject.Parse(Single(HttpMethod.Patch, "/channels/5").Body);
        Assert.Equal("new topic", body["topic"]!.ToString());
        Assert.Single(body.Properties());
    }

    [Fact]
    public async Task CreateChannelLeavesDefaultsOut()
    {
        await rest.CreateGuildChannelAsync(1, new ChannelCreate("voice", ChannelType.GUILD_VOICE) { user_limit = 5 });

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/guilds/1/channels").Body);
        Assert.Equal("voice", body["name"]!.ToString());
        Assert.Equal(2, body["type"]!.Value<int>());
        Assert.Equal(5, body["user_limit"]!.Value<int>());
        Assert.Null(body["topic"]);
    }

    [Fact]
    public async Task PermissionOverwrite()
    {
        await rest.EditChannelPermissionsAsync(5,
            new PermissionOverwrite(9, OverwriteType.Member, Permissions.SEND_MESSAGES, Permissions.REQUEST_TO_SPEAK));

        JObject body = JObject.Parse(Single(HttpMethod.Put, "/channels/5/permissions/9").Body);
        Assert.Equal(((ulong)Permissions.SEND_MESSAGES).ToString(), body["allow"]!.ToString());
        Assert.Equal((1UL << 32).ToString(), body["deny"]!.ToString());
        Assert.Equal(1, body["type"]!.Value<int>());
    }

    [Fact]
    public async Task ExecuteWebhookWaitsAndUploads()
    {
        WebhookMessage message = new("hi")
        {
            username = "Bot",
            attachments = [new Attachment(0, "a.txt", "attachment://a.txt", 1, "x"u8.ToArray())]
        };

        await rest.ExecuteWebhookAsync(1, "tok", message, thread_id: 7);

        RecordedRequest request = Single(HttpMethod.Post, "/webhooks/1/tok?wait=true&thread_id=7");
        Assert.Equal("multipart/form-data", request.ContentType?.MediaType);
        Assert.Contains("payload_json", request.Body);
        Assert.Contains("\"username\":\"Bot\"", request.Body);
    }

    [Fact]
    public async Task ForumPost()
    {
        await rest.CreateForumPostAsync(4, new ForumPostCreate("Title", new Message(content: "body"), [10]));

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/channels/4/threads").Body);
        Assert.Equal("Title", body["name"]!.ToString());
        Assert.Equal("body", body["message"]!["content"]!.ToString());
        Assert.Equal("10", body["applied_tags"]![0]!.ToString());
        Assert.NotNull(body["message"]!["allowed_mentions"]);
    }

    [Fact]
    public async Task ForwardMessage()
    {
        await rest.ForwardMessageAsync(10, 20, 30);

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/channels/10/messages").Body);
        Assert.Equal(MessageReference.Forward, body["message_reference"]!["type"]!.Value<int>());
        Assert.Equal("30", body["message_reference"]!["message_id"]!.ToString());
        Assert.Equal("20", body["message_reference"]!["channel_id"]!.ToString());
    }

    [Fact]
    public async Task PollIsSentWithTheMessage()
    {
        await rest.SendMessageAsync(1, new Message { poll = Poll.Create("Lunch?", ["Pizza", "Sushi"], 4) });

        JObject poll = (JObject)JObject.Parse(Single(HttpMethod.Post, "/channels/1/messages").Body)["poll"]!;
        Assert.Equal("Lunch?", poll["question"]!["text"]!.ToString());
        Assert.Equal("Sushi", poll["answers"]![1]!["poll_media"]!["text"]!.ToString());
        Assert.Equal(4, poll["duration"]!.Value<int>());
        Assert.Null(poll["answers"]![0]!["answer_id"]);
        Assert.Null(poll["expiry"]);
    }

    [Fact]
    public async Task EndPollAndVoters()
    {
        http.RespondJson("{}").RespondJson("""{"users":[{"id":"5","username":"a"}]}""");

        await rest.EndPollAsync(1, 2);
        List<User> voters = await rest.GetAnswerVotersAsync(1, 2, 1);

        Assert.Equal("POST /channels/1/polls/2/expire", $"{http.Requests[0].Method} {http.Requests[0].Path}");
        Assert.Equal("/channels/1/polls/2/answers/1?limit=100", http.Requests[1].Path);
        Assert.Equal(5UL, Assert.Single(voters).id);
    }

    [Fact]
    public async Task StageSpeaker()
    {
        await rest.ModifyCurrentUserVoiceStateAsync(1, 2, suppress: false);

        JObject body = JObject.Parse(Single(HttpMethod.Patch, "/guilds/1/voice-states/@me").Body);
        Assert.False(body["suppress"]!.Value<bool>());
        Assert.Equal("2", body["channel_id"]!.ToString());
    }

    [Fact]
    public async Task SoundboardPlayback()
    {
        await rest.SendSoundboardSoundAsync(1, 2, 3);

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/channels/1/send-soundboard-sound").Body);
        Assert.Equal("2", body["sound_id"]!.ToString());
        Assert.Equal("3", body["source_guild_id"]!.ToString());
    }

    [Fact]
    public async Task CommandsUseTheApplicationId()
    {
        await rest.DeleteGlobalCommandAsync(5);
        await rest.EditGuildCommandAsync(2, 5, new { description = "d" });

        Assert.Equal(new[]
        {
            $"DELETE /applications/{FakeDiscord.BotId}/commands/5",
            $"PATCH /applications/{FakeDiscord.BotId}/guilds/2/commands/5"
        }, http.Requests.Select(r => $"{r.Method} {r.Path}"));
    }

    [Fact]
    public async Task AuditLogQuery()
    {
        await rest.GetGuildAuditLogAsync(1, user_id: 2, action_type: 22, limit: 500);

        Single(HttpMethod.Get, "/guilds/1/audit-logs?user_id=2&action_type=22&limit=100");
    }

    [Fact]
    public async Task TypingIndicator()
    {
        await rest.TriggerTypingIndicatorAsync(3);

        RecordedRequest request = Single(HttpMethod.Post, "/channels/3/typing");
        Assert.Equal("", request.Body);
    }

    [Fact]
    public async Task ThreadMembership()
    {
        await rest.JoinThreadAsync(5);
        await rest.LeaveThreadAsync(5);
        await rest.ListPublicArchivedThreadsAsync(6, limit: 10);

        Assert.Equal(new[]
        {
            "PUT /channels/5/thread-members/@me",
            "DELETE /channels/5/thread-members/@me",
            "GET /channels/6/threads/archived/public?limit=10"
        }, http.Requests.Select(r => $"{r.Method} {r.Path}"));
    }

    [Fact]
    public async Task VoiceStateLookups()
    {
        http.RespondJson("""{"channel_id":"9","user_id":"2"}""");
        DiscordResponse<VoiceState> mine = await rest.GetCurrentUserVoiceStateAsync(1);
        http.Respond(System.Net.HttpStatusCode.NotFound, """{"message":"Unknown Voice State","code":10065}""");
        DiscordResponse<VoiceState> theirs = await rest.GetUserVoiceStateAsync(1, 3);

        Assert.Equal(new[] { "GET /guilds/1/voice-states/@me", "GET /guilds/1/voice-states/3" },
            http.Requests.Select(r => $"{r.Method} {r.Path}"));
        Assert.True(mine.IsSuccess);
        Assert.NotNull(mine.Value);
        Assert.False(theirs.IsSuccess);
        Assert.Equal(10065, theirs.Error!.code);
    }

    [Fact]
    public async Task GuildMessageSearchQuery()
    {
        http.RespondJson("""
            {"total_results":2,"doing_deep_historical_index":false,
             "messages":[[{"id":"10","content":"a b"}],[{"id":"11","content":"a c"}]],"threads":[],"members":[]}
            """);

        DiscordResponse<GuildMessageSearchResult> result = await rest.SearchGuildMessagesAsync(1, new GuildMessageSearch
        {
            Content = "a b&c",
            Limit = 50,
            AuthorTypes = { "-bot" },
            ChannelIds = { 5, 6 },
            Has = { "image" },
            SortAscending = true
        });

        Single(HttpMethod.Get, "/guilds/1/messages/search?limit=25&content=a%20b%26c&sort_order=asc" +
                               "&author_type=-bot&channel_id=5&channel_id=6&has=image");
        Assert.Equal(new ulong?[] { 10, 11 }, result.Value.Messages.Select(m => m.id));
        Assert.Equal(2, result.Value.total_results);
        Assert.False(result.Value.IndexNotReady);
    }

    [Fact]
    public async Task GuildMessageSearchWhileIndexing()
    {
        http.Respond(System.Net.HttpStatusCode.Accepted,
            """{"message":"Index not yet available. Try again later","code":110000,"documents_indexed":0,"retry_after":2}""");

        GuildMessageSearchResult result = (await rest.SearchGuildMessagesAsync(1, new GuildMessageSearch())).Value;

        Assert.True(result.IndexNotReady);
        Assert.Equal(2, result.retry_after);
        Assert.Empty(result.Messages);
    }
}
