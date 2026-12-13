using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Logging;

namespace CordSharp.Testing;

/// <summary>
///     A <see cref="DiscordClient" /> without network for unit tests: REST goes to a <see cref="FakeDiscordHandler" />,
///     and gateway events are fed in as JSON with <see cref="Receive" /> or <see cref="Dispatch" />. Handlers run as
///     they do live (on the thread pool), <see cref="RecordingHandler.WaitFor(string)" /> waits for them.
/// </summary>
public static class FakeDiscord
{
    public const ulong BotId = 1000;

    /// <summary>A client that never touches the network: REST goes to <paramref name="handler" />, the gateway is never connected.</summary>
    public static DiscordClient CreateClient(FakeDiscordHandler? handler = null, IDiscordLogger? logger = null)
    {
        DiscordClient client = new("test-token", logger, 50, handler ?? new FakeDiscordHandler());
        client.CurrentUser = new User(BotId, "testbot");
        // Retries and rate limit waits don't really sleep in tests
        client.discordRest.Delay = (_, _) => Task.CompletedTask;
        return client;
    }

    /// <summary>A gateway packet as Discord sends it (op, s, t, d), handled as if it came off the socket</summary>
    public static void Receive(DiscordClient client, string packetJson)
    {
        client.Receive(packetJson);
    }

    /// <summary>A dispatch event (op 0) of <paramref name="eventType" />, e.g. MESSAGE_CREATE, with its data JSON</summary>
    public static void Dispatch(DiscordClient client, string eventType, string dataJson, int sequence = 1)
    {
        client.Receive($$"""{"op":0,"s":{{sequence}},"t":"{{eventType}}","d":{{dataJson}}}""");
    }
}
