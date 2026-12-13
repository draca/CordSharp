using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Testing;
using Newtonsoft.Json;

namespace CordSharp.Tests.Gateway;

/// <summary>Ways around the models: the raw gateway stream and fields the models do not have.</summary>
public class EscapeHatchTests
{
    [Fact]
    public async Task RawGatewayReceivedSeesThePacketBeforeTheHandlers()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        RecordingHandler handler = new();
        client.AddClientHandler(handler);
        List<string> raw = new();
        client.RawGatewayReceived += raw.Add;
        string packet = """{"op":0,"s":1,"t":"SOMETHING_NEW","d":{"x":1}}""";

        client.Receive(packet);

        Assert.Equal([packet], raw);
        await handler.WaitFor(nameof(ClientHandler.UnhandledEvent));
    }

    [Fact]
    public async Task AFailingRawObserverDoesNotStopDispatch()
    {
        DiscordClient client = FakeDiscord.CreateClient();
        RecordingHandler handler = new();
        client.AddClientHandler(handler);
        client.RawGatewayReceived += _ => throw new InvalidOperationException("observer bug");

        client.Receive("""{"op":0,"s":1,"t":"SOMETHING_NEW","d":{}}""");

        await handler.WaitFor(nameof(ClientHandler.UnhandledEvent));
    }

    [Fact]
    public void UnmodelledFieldsAreKept()
    {
        Message message = JsonConvert.DeserializeObject<Message>(
            """{"id":"1","content":"hi","brand_new_field":{"a":[1,2]},"author":{"id":"2","username":"u","shiny":true}}""")!;

        Assert.Equal("hi", message.content);
        Assert.Equal(2, (int)message.ExtensionData!["brand_new_field"]["a"]![1]!);
        Assert.True((bool)message.author.ExtensionData!["shiny"]);
        Assert.False(message.ExtensionData.ContainsKey("content"));
    }

    [Fact]
    public void ModelledOnlyObjectsHaveNoExtensionData()
    {
        User user = JsonConvert.DeserializeObject<User>("""{"id":"2","username":"u"}""")!;

        Assert.Null(user.ExtensionData);
    }

    [Fact]
    public void UnmodelledFieldsAreWrittenBack()
    {
        Embed embed = JsonConvert.DeserializeObject<Embed>("""{"title":"t","future":"kept"}""")!;

        Assert.Contains("\"future\":\"kept\"", JsonConvert.SerializeObject(embed));
    }
}
