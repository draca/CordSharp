using System.Net;
using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Rest;

public class DiscordRestTests
{
    private readonly FakeDiscordHandler http = new();
    private readonly DiscordRest rest;

    public DiscordRestTests()
    {
        rest = FakeDiscord.CreateClient(http).discordRest;
    }

    private static Attachment FileAttachment(string name = "log.txt")
    {
        return new Attachment(0, name, $"attachment://{name}", 5, "hello"u8.ToArray());
    }

    [Fact]
    public async Task SendsBotTokenOnEveryRequest()
    {
        await rest.GetUserAsync(42);

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal("Bot", request.Authorization?.Scheme);
        Assert.Equal("test-token", request.Authorization?.Parameter);
        Assert.Equal("/users/42", request.Path);
    }

    [Fact]
    public async Task JsonBodyIsUtf8()
    {
        await rest.SendMessageAsync(5, new Message(content: "héllo ✓"));

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal("application/json", request.ContentType?.MediaType);
        Assert.Equal("utf-8", request.ContentType?.CharSet);
        Assert.Equal("héllo ✓", JObject.Parse(request.Body)["content"]!.ToString());
    }

    [Fact]
    public async Task SendMessageWithoutFilesIsPlainJson()
    {
        await rest.SendMessageAsync(5, new Message(content: "hi"));

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("/channels/5/messages", request.Path);
        Assert.Equal("application/json", request.ContentType?.MediaType);
    }

    [Fact]
    public async Task SendMessageUploadsAttachmentsWithPayloadJson()
    {
        await rest.SendMessageAsync(5, new Message(content: "see file", attachments: [FileAttachment()]));

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal("multipart/form-data", request.ContentType?.MediaType);
        Assert.Contains("name=payload_json", request.Body);
        Assert.Contains("name=\"files[0]\"", request.Body);
        Assert.Contains("filename=log.txt", request.Body);
        Assert.Contains("see file", request.Body);
        Assert.Contains("hello", request.Body);
    }

    [Fact]
    public async Task SendDmMessageUploadsAttachmentsWithPayloadJson()
    {
        http.RespondJson("""{"id":"77","type":1}""");

        await rest.SendDmMessageAsync(9, new Message(content: "dm", attachments: [FileAttachment()]));

        Assert.Equal(2, http.Requests.Count);
        Assert.Equal("/users/@me/channels", http.Requests[0].Path);
        Assert.Equal("/channels/77/messages", http.Requests[1].Path);
        Assert.Contains("name=payload_json", http.Requests[1].Body);
        Assert.Contains("name=\"files[0]\"", http.Requests[1].Body);
    }

    [Fact]
    public async Task SendMessageTruncatesToMaxLength()
    {
        await rest.SendMessageAsync(5, new Message(content: new string('a', DiscordConstants.MaxMessageLength + 50)));

        string content = JObject.Parse(Assert.Single(http.Requests).Body)["content"]!.ToString();
        Assert.Equal(DiscordConstants.MaxMessageLength, content.Length);
    }

    [Fact]
    public async Task ReplySendsMessageReference()
    {
        await rest.SendMessageAsync(5, new Message(content: "reply",
            messageReference: new MessageReference(message_id: 11, guild_id: 22, channel_id: 5)));

        JObject body = JObject.Parse(Assert.Single(http.Requests).Body);
        Assert.Null(body["referenced_message"]);
        JToken reference = body["message_reference"]!;
        Assert.Equal("11", reference["message_id"]!.ToString());
        Assert.Equal("22", reference["guild_id"]!.ToString());
        Assert.Equal("5", reference["channel_id"]!.ToString());
    }

    [Fact]
    public async Task DmChannelIsCachedPerUser()
    {
        http.RespondJson("""{"id":"77","type":1}""");

        await rest.SendDmMessageAsync(9, new Message(content: "one"));
        await rest.SendDmMessageAsync(9, new Message(content: "two"));

        Assert.Single(http.Requests, r => r.Path == "/users/@me/channels");
        Assert.Equal(2, http.Requests.Count(r => r.Path == "/channels/77/messages"));
    }

    [Fact]
    public async Task FailedDmChannelIsNotCachedOrSentTo()
    {
        http.Respond(HttpStatusCode.Forbidden, """{"message":"Cannot send messages to this user","code":50007}""");
        http.RespondJson("""{"id":"77","type":1}""");

        var sentResponse = await rest.SendDmMessageAsync(9, new Message(content: "one"));
        Message sent = sentResponse.Value;
        HttpResponseMessage first = sentResponse.Response;
        await rest.SendDmMessageAsync(9, new Message(content: "two"));

        Assert.Equal(HttpStatusCode.Forbidden, first.StatusCode);
        Assert.Null(sent);
        // The failed create posted nothing, the second send created the channel again and posted
        Assert.Equal(2, http.Requests.Count(r => r.Path == "/users/@me/channels"));
        Assert.Single(http.Requests, r => r.Path == "/channels/77/messages");
    }

    [Fact]
    public async Task RetriesAfterRateLimit()
    {
        http.Respond(HttpStatusCode.TooManyRequests, """{"message":"You are being rate limited.","retry_after":0.01,"global":false}""");
        http.RespondJson("""{"id":"1","content":"ok"}""");

        var sentResponse = await rest.SendMessageAsync(5, new Message(content: "hi"));
        Message sent = sentResponse.Value;
        HttpResponseMessage response = sentResponse.Response;

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("ok", sent.content);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task RetriesAfterCloudflareRateLimitWithoutJson()
    {
        http.Respond(HttpStatusCode.TooManyRequests, "<html>slow down</html>",
            r => r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero));
        http.RespondJson("""{"id":"1"}""");

        HttpResponseMessage response = (await rest.SendMessageAsync(5, new Message(content: "hi"))).Response;

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task GivesUpAfterRepeatedRateLimits()
    {
        for (int i = 0; i < 20; i++)
        {
            http.Respond(HttpStatusCode.TooManyRequests, """{"retry_after":0.001}""");
        }

        HttpResponseMessage response = (await rest.SendMessageAsync(5, new Message(content: "hi"))).Response;

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(6, http.Requests.Count); // first try + 5 retries
    }

    [Fact]
    public async Task RetryAfterPrefersJsonBody()
    {
        HttpResponseMessage response = new(HttpStatusCode.TooManyRequests)
            { Content = new StringContent("""{"retry_after":2.5}""") };
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(9));

        Assert.Equal(TimeSpan.FromSeconds(2.5), await DiscordRest.GetRetryAfterAsync(response));
    }

    [Fact]
    public async Task RetryAfterFallsBackToHeader()
    {
        HttpResponseMessage response = new(HttpStatusCode.TooManyRequests)
            { Content = new StringContent("<html>cloudflare</html>") };
        response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(3));

        Assert.Equal(TimeSpan.FromSeconds(3), await DiscordRest.GetRetryAfterAsync(response));
    }

    [Fact]
    public async Task RetryAfterDefaultsToOneSecond()
    {
        HttpResponseMessage response = new(HttpStatusCode.TooManyRequests) { Content = new StringContent("") };

        Assert.Equal(TimeSpan.FromSeconds(1), await DiscordRest.GetRetryAfterAsync(response));
    }

    [Fact]
    public async Task CreateApplicationEmojiSendsImageDataUri()
    {
        string file = Path.Combine(Path.GetTempPath(), $"emoji-{Guid.NewGuid():N}.gif");
        File.WriteAllBytes(file, [1, 2, 3]);
        try
        {
            http.RespondJson("""{"id":"5","name":"mana"}""");

            Emoji emoji = (await rest.CreateApplicationEmojiAsync("mana", file)).Value;

            RecordedRequest request = Assert.Single(http.Requests);
            Assert.Equal($"/applications/{FakeDiscord.BotId}/emojis", request.Path);
            JObject body = JObject.Parse(request.Body);
            Assert.Equal("mana", body["name"]!.ToString());
            Assert.Equal("data:image/gif;base64,AQID", body["image"]!.ToString());
            Assert.Equal(5UL, emoji.id);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task CreateApplicationEmojiFromBytesSendsImageDataUri()
    {
        http.RespondJson("""{"id":"6","name":"manaW"}""");

        Emoji emoji = (await rest.CreateApplicationEmojiAsync("manaW", [1, 2, 3], "image/png")).Value;

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal($"/applications/{FakeDiscord.BotId}/emojis", request.Path);
        JObject body = JObject.Parse(request.Body);
        Assert.Equal("manaW", body["name"]!.ToString());
        Assert.Equal("data:image/png;base64,AQID", body["image"]!.ToString());
        Assert.Equal(6UL, emoji.id);
    }

    [Fact]
    public async Task ListApplicationEmojisReturnsEmptyOnFailure()
    {
        http.Respond(HttpStatusCode.InternalServerError, "oops");

        var emojisResponse = await rest.ListApplicationEmojisAsync();
        List<Emoji> emojis = emojisResponse.Value;
        HttpResponseMessage response = emojisResponse.Response;

        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(emojis);
    }

    [Fact]
    public async Task ListApplicationEmojisReadsItems()
    {
        http.RespondJson("""{"items":[{"id":"1","name":"a"},{"id":"2","name":"b"}]}""");

        List<Emoji> emojis = (await rest.ListApplicationEmojisAsync()).Value;

        Assert.Equal(["a", "b"], emojis.Select(e => e.name));
    }

    [Fact]
    public async Task CreateReactionEncodesCustomEmoji()
    {
        HttpResponseMessage response = await rest.CreateReactionAsync(5, 3, new Emoji(9, "mana"));

        Assert.True(response.IsSuccessStatusCode);

        Assert.Equal("/channels/5/messages/3/reactions/mana%3A9/@me", Assert.Single(http.Requests).Path);
    }
}
