using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Rest;

public class InteractionFollowupTests
{
    private const ulong AppId = 4242;
    private readonly FakeDiscordHandler http = new();
    private readonly Interaction interaction;

    public InteractionFollowupTests()
    {
        DiscordClient client = FakeDiscord.CreateClient(http);
        interaction = new Interaction { id = 8, token = "tok", application_id = AppId, client = client };
    }

    private RecordedRequest Single(HttpMethod method, string path)
    {
        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(method, request.Method);
        Assert.Equal(path, request.Path);
        return request;
    }

    [Fact]
    public async Task FollowupPostsToTheApplicationWebhook()
    {
        http.RespondJson("""{"id":"77","content":"later"}""");

        Message sent = await interaction.FollowupAsync("later", ephemeral: true);

        JObject body = JObject.Parse(Single(HttpMethod.Post, $"/webhooks/{AppId}/tok").Body);
        Assert.Equal("later", body["content"]!.ToString());
        Assert.Equal((int)MessageFlags.EPHEMERAL, body["flags"]!.Value<int>());
        Assert.Equal(77UL, sent.id);
    }

    [Fact]
    public async Task EditAndDeleteFollowup()
    {
        await interaction.EditFollowupAsync(5, "edited");
        await interaction.DeleteFollowupAsync(5);

        Assert.Equal(new[]
        {
            $"PATCH /webhooks/{AppId}/tok/messages/5",
            $"DELETE /webhooks/{AppId}/tok/messages/5"
        }, http.Requests.Select(r => $"{r.Method} {r.Path}"));
    }

    [Fact]
    public async Task UpdateMessageForComponentClicks()
    {
        await interaction.UpdateMessageAsync("clicked");

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/interactions/8/tok/callback").Body);
        Assert.Equal((int)InteractionCallbackType.UPDATE_MESSAGE, body["type"]!.Value<int>());
        Assert.Equal("clicked", body["data"]!["content"]!.ToString());
    }

    [Fact]
    public async Task DeferUpdateHasNoData()
    {
        await interaction.DeferUpdateAsync();

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/interactions/8/tok/callback").Body);
        Assert.Equal((int)InteractionCallbackType.DEFERRED_UPDATE_MESSAGE, body["type"]!.Value<int>());
    }

    [Fact]
    public async Task AutocompleteIsCappedAt25()
    {
        List<CommandOptionChoice> choices = Enumerable.Range(0, 40).Select(i => new CommandOptionChoice($"c{i}", i))
            .ToList();

        await interaction.AutocompleteAsync(choices);

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/interactions/8/tok/callback").Body);
        Assert.Equal((int)InteractionCallbackType.APPLICATION_COMMAND_AUTOCOMPLETE_RESULT, body["type"]!.Value<int>());
        Assert.Equal(25, body["data"]!["choices"]!.Count());
        Assert.Null(body["data"]!["allowed_mentions"]);
    }

    [Fact]
    public async Task RespondWithFileIsMultipart()
    {
        Attachment file = new(0, "a.txt", "attachment://a.txt", 1, "x"u8.ToArray());

        await interaction.RespondAsync("here", files: [file]);

        RecordedRequest request = Single(HttpMethod.Post, "/interactions/8/tok/callback");
        Assert.Equal("multipart/form-data", request.ContentType?.MediaType);
        Assert.Contains("name=payload_json", request.Body);
        Assert.Contains("files[0]", request.Body);
    }

    [Fact]
    public async Task ResponsesDontPingEveryone()
    {
        await interaction.RespondAsync("@everyone");

        JObject body = JObject.Parse(Single(HttpMethod.Post, "/interactions/8/tok/callback").Body);
        Assert.DoesNotContain("everyone", body["data"]!["allowed_mentions"]!["parse"]!.ToObject<List<string>>()!);
    }

    [Fact]
    public async Task WithResponseReturnsTheMessage()
    {
        http.RespondJson(
            """{"interaction":{"id":"8","type":2,"response_message_id":"55"},"resource":{"type":4,"message":{"id":"55","content":"hi"}}}""");

        InteractionCallbackResponse response = await interaction.InteractionResponseWithResultAsync(
            new InteractionResponse(InteractionCallbackType.CHANNEL_MESSAGE_WITH_SOURCE,
                new InteractionCallbackData(content: "hi")));

        Single(HttpMethod.Post, "/interactions/8/tok/callback?with_response=true");
        Assert.Equal(55UL, response.interaction.response_message_id);
        Assert.Equal("hi", response.resource.message.content);
    }

    [Fact]
    public void NewInteractionFieldsAreRead()
    {
        Interaction parsed = Newtonsoft.Json.JsonConvert.DeserializeObject<Interaction>(
            """
            {"id":"1","application_id":"2","type":2,"token":"t","version":1,"app_permissions":"2048",
             "locale":"de","guild_locale":"en-US","context":0,"attachment_size_limit":10485760,
             "authorizing_integration_owners":{"0":"99"},"entitlements":[]}
            """)!;

        Assert.Equal(Permissions.SEND_MESSAGES, parsed.AppPermissions);
        Assert.Equal("de", parsed.locale);
        Assert.Equal("en-US", parsed.guild_locale);
        Assert.Equal(InteractionContextTypes.GUILD, parsed.context);
        Assert.Equal(10485760, parsed.attachment_size_limit);
        Assert.Equal("99", parsed.authorizing_integration_owners["0"]);
    }
}
