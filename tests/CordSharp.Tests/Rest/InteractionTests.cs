using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;
using Newtonsoft.Json.Linq;

namespace CordSharp.Tests.Rest;

public class InteractionTests
{
    private const int Ephemeral = 1 << 6;
    private readonly FakeDiscordHandler http = new();
    private readonly Interaction interaction;

    public InteractionTests()
    {
        DiscordClient client = FakeDiscord.CreateClient(http);
        interaction = new Interaction { id = 8, token = "tok", client = client };
    }

    private JObject SingleBody(string path)
    {
        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(path, request.Path);
        return JObject.Parse(request.Body);
    }

    private static int? Flags(JObject body)
    {
        JToken? flags = body["data"]?["flags"];
        return flags == null || flags.Type == JTokenType.Null ? null : flags.Value<int>();
    }

    [Fact]
    public async Task DeferIsEphemeralByDefault()
    {
        await interaction.DeferAsync();

        JObject body = SingleBody("/interactions/8/tok/callback");
        Assert.Equal((int)InteractionCallbackType.DEFERRED_CHANNEL_MESSAGE_WITH_SOURCE, body["type"]!.Value<int>());
        Assert.Equal(Ephemeral, Flags(body));
    }

    [Fact]
    public async Task DeferCanBePublic()
    {
        await interaction.DeferAsync(false);

        Assert.Null(Flags(SingleBody("/interactions/8/tok/callback")));
    }

    [Fact]
    public async Task RespondSendsContent()
    {
        Assert.True(await interaction.RespondAsync("hello", true));

        JObject body = SingleBody("/interactions/8/tok/callback");
        Assert.Equal((int)InteractionCallbackType.CHANNEL_MESSAGE_WITH_SOURCE, body["type"]!.Value<int>());
        Assert.Equal("hello", body["data"]!["content"]!.ToString());
        Assert.Equal(Ephemeral, Flags(body));
    }

    [Fact]
    public async Task RespondWithoutTokenSendsNothing()
    {
        interaction.token = null!;

        Assert.False(await interaction.RespondAsync("hello"));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task EditOriginalPatchesWebhookMessage()
    {
        await interaction.EditOriginalInteractionResponse("done");

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Patch, request.Method);
        Assert.Equal($"/webhooks/{FakeDiscord.BotId}/tok/messages/@original", request.Path);
        Assert.Equal("done", JObject.Parse(request.Body)["content"]!.ToString());
    }

    [Fact]
    public async Task DeleteOriginalDeletesWebhookMessage()
    {
        await interaction.DeleteOriginalResponseAsync();

        RecordedRequest request = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Delete, request.Method);
        Assert.Equal($"/webhooks/{FakeDiscord.BotId}/tok/messages/@original", request.Path);
    }
}
