using System.Net.Http;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.Logging;

namespace CordSharp
{
    /// <summary>Settings for <see cref="DiscordClient.CreateAsync(string, DiscordClientOptions, System.Threading.CancellationToken)" /></summary>
    public sealed class DiscordClientOptions
    {
        /// <summary>Where the library logs to; nothing is logged when null. <see cref="MicrosoftDiscordLogger" /> for ILogger.</summary>
        public IDiscordLogger Logger { get; init; }

        /// <summary>How many messages the client keeps for <see cref="ClientHandler.MessageUpdated" /> and deletes</summary>
        public uint MessagesToCache { get; init; } = 400;

        /// <summary>The gateway intents sent on identify. Defaults to everything except presences and invites.</summary>
        public GatewayIntents Intents { get; init; } =
            GatewayIntents.All - GatewayIntents.GuildPresences - GatewayIntents.GuildInvites;

        /// <summary>zlib-stream compression of the gateway connection</summary>
        public bool UseCompression { get; init; }

        /// <summary>The HTTP handler for REST calls, e.g. a proxy or a recording handler; the default handler when null</summary>
        public HttpMessageHandler HttpHandler { get; init; }
    }
}
