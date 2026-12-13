using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Logging;
using CordSharp.SlashCommands;
using Newtonsoft.Json;

namespace CordSharp
{
    /// <summary>The answer to a request Discord sent, for the web server to send back.</summary>
    /// <param name="StatusCode">HTTP status</param>
    /// <param name="Body">Json body, null for none</param>
    public sealed record HttpReceiveResult(int StatusCode, string? Body = null);

    /// <summary>
    ///     Takes the requests Discord POSTs to the bot's web server, for an app that has an Interactions Endpoint URL
    ///     or an Event Webhooks URL in the Developer Portal. The web server passes the raw body and the two signature
    ///     headers and sends back the result; this class checks the Ed25519 signature against the app's public key
    ///     (fetched from Discord) and hands the payload to the client's <see cref="ClientHandler" />s.
    ///     <list type="bullet">
    ///         <item>
    ///             Interactions: once the endpoint URL is set Discord no longer sends INTERACTION_CREATE on the
    ///             gateway. The request waits up to <see cref="InlineResponseWait" /> for the handlers' first
    ///             response and sends it back as its answer. A response with files, one that asks for the result,
    ///             or one after the wait uses the callback endpoint as on the gateway, and the request gets 202
    ///             without a body, as Discord's docs say for that case.
    ///         </item>
    ///         <item>
    ///             Webhook events: APPLICATION_AUTHORIZED/DEAUTHORIZED and entitlements, answered with 204. They
    ///             don't come over the gateway at all.
    ///         </item>
    ///     </list>
    ///     Discord sends requests with bad signatures now and then and removes the URL unless they get 401.
    ///     <para>
    ///         Without a gateway connection (serverless, command-only apps) use the REST-only constructor: payloads
    ///         go to callbacks instead of a client's handlers, and responses through the given <see cref="DiscordRest" />.
    ///     </para>
    /// </summary>
    public sealed class DiscordHttpReceiver
    {
        public const string SignatureHeader = "X-Signature-Ed25519";
        public const string TimestampHeader = "X-Signature-Timestamp";

        /// <summary>Interactions signed longer ago (or that far ahead) are refused as replays</summary>
        public static readonly TimeSpan MaxClockDifference = TimeSpan.FromMinutes(5);

        /// <summary>How long a handled interaction id is kept to refuse a second delivery (tokens live 15 min)</summary>
        private static readonly TimeSpan RememberIds = TimeSpan.FromMinutes(20);

        /// <summary>Wait between tries to fetch the public key while Discord can't be reached</summary>
        private static readonly TimeSpan KeyRetry = TimeSpan.FromSeconds(10);

        private const int MaxRememberedIds = 10_000;

        private static readonly HttpReceiveResult Accepted = new(202);
        private static readonly HttpReceiveResult NoContent = new(204);
        private static readonly HttpReceiveResult Unauthorized = new(401);
        private static readonly HttpReceiveResult BadRequest = new(400);
        private static readonly HttpReceiveResult Unavailable = new(503);
        private static readonly HttpReceiveResult Pong = new(200, """{"type":1}""");

        /// <summary>The client for a guild id, null for DMs and webhook events (any client then). Null in REST-only mode.</summary>
        private readonly Func<ulong?, DiscordClient> clientFor;

        // REST-only mode: no client, payloads go to these
        private readonly DiscordRest restOnly;
        private readonly SlashCommandManager restOnlyCommands;
        private readonly Func<Interaction, Task> interactionReceived;
        private readonly Func<WebhookEventBody, Task> eventReceived;

        private readonly SemaphoreSlim keyLock = new(1, 1);
        private readonly IDiscordLogger logger;
        private readonly ConcurrentDictionary<ulong, DateTime> handledIds = new();
        private DateTime nextKeyTry = DateTime.MinValue;
        private volatile byte[] publicKey;

        /// <param name="clientFor">The client that handles a guild (shard), null asks for any; null when none is connected</param>
        /// <param name="publicKeyHex">
        ///     The app's public key (Developer Portal, General Information), null to fetch it from Discord. With it the
        ///     first request doesn't wait for Discord; <see cref="LoadKeyAsync()" /> still replaces it with Discord's.
        /// </param>
        /// <exception cref="ArgumentException">The key is not 64 hex digits</exception>
        public DiscordHttpReceiver(Func<ulong?, DiscordClient?> clientFor, IDiscordLogger? logger = null,
            string? publicKeyHex = null)
        {
            this.clientFor = clientFor;
            this.logger = logger ?? NullDiscordLogger.Instance;
            if (!string.IsNullOrWhiteSpace(publicKeyHex))
            {
                publicKey = ParseKey(publicKeyHex.Trim()) ??
                            throw new ArgumentException("The public key must be 64 hex digits", nameof(publicKeyHex));
            }
        }

        /// <summary>
        ///     How long an interaction request waits for the first response to send it back as the answer. Discord
        ///     wants the answer within 3 seconds; after the wait the request gets 202 and the response, if it still
        ///     comes, uses the callback endpoint. Zero always answers 202 at once.
        /// </summary>
        public TimeSpan InlineResponseWait { get; set; } = TimeSpan.FromSeconds(2.5);

        /// <summary>
        ///     REST-only mode, for an app without a gateway connection. A slash command registered on
        ///     <see cref="Commands" /> runs there; every other interaction goes to <paramref name="interactionReceived" />,
        ///     webhook events to <paramref name="eventReceived" />. Both run on the thread pool; an exception is logged.
        ///     Responses (<c>Interaction.RespondAsync</c> and the rest) go through <paramref name="rest" />.
        /// </summary>
        /// <param name="rest">REST client with the bot token, e.g. <c>new DiscordRest(token)</c></param>
        /// <param name="interactionReceived">Interactions that are not a registered command, null to drop them</param>
        /// <param name="eventReceived">Webhook events (APPLICATION_AUTHORIZED, entitlements, ...), null to drop them</param>
        /// <param name="publicKeyHex">As in the other constructor: null fetches it from Discord</param>
        /// <exception cref="ArgumentNullException"><paramref name="rest" /> is null</exception>
        public DiscordHttpReceiver(DiscordRest rest, Func<Interaction, Task> interactionReceived,
            Func<WebhookEventBody, Task>? eventReceived = null, IDiscordLogger? logger = null,
            string? publicKeyHex = null) : this((Func<ulong?, DiscordClient>)null, logger, publicKeyHex)
        {
            restOnly = rest ?? throw new ArgumentNullException(nameof(rest));
            restOnlyCommands = new SlashCommandManager(this.logger, rest);
            this.interactionReceived = interactionReceived;
            this.eventReceived = eventReceived;
        }

        /// <summary>
        ///     The slash command registry interactions are checked against: the receiver's own in REST-only mode, else
        ///     the client's (<see cref="DiscordClient.Commands" />); null while no client is connected.
        /// </summary>
        public SlashCommandManager Commands => restOnly != null ? restOnlyCommands : clientFor(null)?.Commands;

        public static DiscordHttpReceiver For(DiscordClient client, IDiscordLogger? logger = null)
        {
            return new DiscordHttpReceiver(_ => client, logger);
        }

        public static DiscordHttpReceiver For(DiscordShardManager shards, IDiscordLogger? logger = null)
        {
            return new DiscordHttpReceiver(
                guildId => guildId is > 0 ? shards.GetShard(guildId.Value) : shards.Shards.FirstOrDefault(), logger);
        }

        /// <summary>The app as Discord returned it with the key, null before; has the endpoint URLs set in the portal</summary>
        public Application Application { get; private set; }

        public bool HasKey => publicKey != null;

        /// <summary>
        ///     Fetches the app's public key (and its endpoint settings into <see cref="Application" />). Requests
        ///     fetch it themselves when it is missing; calling this at start saves the first one the wait.
        /// </summary>
        /// <returns>False when no client is connected or Discord didn't answer</returns>
        public Task<bool> LoadKeyAsync()
        {
            return LoadKeyAsync(true);
        }

        /// <param name="refresh">False: done when a key is there, also one another request just fetched</param>
        private async Task<bool> LoadKeyAsync(bool refresh)
        {
            await keyLock.WaitAsync();
            try
            {
                if (!refresh && publicKey != null)
                {
                    return true;
                }

                DiscordRest rest = restOnly ?? clientFor(null)?.discordRest;
                if (rest == null)
                {
                    return false;
                }

                Application application = await rest.GetCurrentApplicationAsync();
                byte[] key = ParseKey(application?.verify_key);
                if (key == null)
                {
                    _ = logger.WriteLog("Could not get the application's public key from Discord", LogLevel.Warning);
                    return false;
                }

                if (publicKey != null && !publicKey.AsSpan().SequenceEqual(key))
                {
                    _ = logger.WriteLog("The configured Discord public key is not the application's, using Discord's",
                        LogLevel.Warning);
                }

                publicKey = key;
                Application = application;
                return true;
            }
            finally
            {
                keyLock.Release();
            }
        }

        /// <summary>The 32 key bytes, null when <paramref name="hex" /> isn't 64 hex digits</summary>
        private static byte[] ParseKey(string hex)
        {
            if (hex == null || hex.Length != Ed25519.PublicKeyBytes * 2)
            {
                return null;
            }

            try
            {
                return Convert.FromHexString(hex);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        /// <summary>A POST to the Interactions Endpoint URL</summary>
        /// <param name="body">The raw body, exactly as received: the signature covers its bytes</param>
        public async Task<HttpReceiveResult> HandleInteractionAsync(string signature, string timestamp,
            ReadOnlyMemory<byte> body)
        {
            HttpReceiveResult refused = await CheckSignatureAsync(signature, timestamp, body);
            if (refused != null)
            {
                return refused;
            }

            if (!long.TryParse(timestamp, out long seconds) ||
                (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(seconds)).Duration() > MaxClockDifference)
            {
                _ = logger.WriteLog($"Refused an interaction signed at {timestamp}, check the clock", LogLevel.Warning);
                return Unauthorized;
            }

            Interaction interaction;
            try
            {
                interaction = JsonConvert.DeserializeObject<Interaction>(Encoding.UTF8.GetString(body.Span));
            }
            catch (JsonException e)
            {
                _ = logger.WriteLog($"Interaction over HTTP did not parse: {e.Message}", LogLevel.Warning);
                return BadRequest;
            }

            if (interaction == null)
            {
                return BadRequest;
            }

            if (interaction.type == InteractionType.PING)
            {
                return Pong;
            }

            DiscordClient client = null;
            if (restOnly == null)
            {
                client = clientFor(interaction.guild_id == 0 ? null : interaction.guild_id);
                if (client == null)
                {
                    return Unavailable;
                }
            }

            if (!Remember(interaction.id))
            {
                // A replay of a signed request; the first one was handled
                return Accepted;
            }

            Task<InteractionResponse> response = interaction.ExpectHttpResponse();
            if (client != null)
            {
                client.ReceiveHttpInteraction(interaction);
            }
            else
            {
                interaction.Rest = restOnly;
                if (!restOnlyCommands.TryRun(interaction))
                {
                    RunCallback(interactionReceived, interaction, "Interaction");
                }
            }
            try
            {
                await response.WaitAsync(InlineResponseWait);
            }
            catch (TimeoutException)
            {
                interaction.ReleaseHttpResponse();
            }

            // A response that came just as the wait ended still wins: the release then does nothing
            InteractionResponse inline = await response;
            return inline == null ? Accepted : new HttpReceiveResult(200, JsonConvert.SerializeObject(inline));
        }

        /// <summary>A POST to the Event Webhooks URL</summary>
        /// <param name="body">The raw body, exactly as received: the signature covers its bytes</param>
        public async Task<HttpReceiveResult> HandleEventAsync(string signature, string timestamp,
            ReadOnlyMemory<byte> body)
        {
            // No age check: Discord retries an event for up to 10 minutes and doesn't say it signs it again
            HttpReceiveResult refused = await CheckSignatureAsync(signature, timestamp, body);
            if (refused != null)
            {
                return refused;
            }

            WebhookEventPayload payload;
            try
            {
                payload = JsonConvert.DeserializeObject<WebhookEventPayload>(Encoding.UTF8.GetString(body.Span));
            }
            catch (JsonException e)
            {
                _ = logger.WriteLog($"Webhook event did not parse: {e.Message}", LogLevel.Warning);
                return BadRequest;
            }

            if (payload == null)
            {
                return BadRequest;
            }

            if (payload.type == WebhookEventPayloadType.PING)
            {
                return NoContent;
            }

            if (payload.Event?.type == null)
            {
                return BadRequest;
            }

            if (restOnly != null)
            {
                _ = logger.WriteLog($"Webhook event {payload.Event.type}", LogLevel.Debug);
                RunCallback(eventReceived, payload.Event, $"Webhook event {payload.Event.type}");
                return NoContent;
            }

            DiscordClient client = clientFor(null);
            if (client == null)
            {
                // Discord tries again for 10 minutes
                return Unavailable;
            }

            _ = logger.WriteLog($"Webhook event {payload.Event.type}", LogLevel.Debug);
            client.ReceiveWebhookEvent(payload.Event);
            return NoContent;
        }

        /// <summary>REST-only mode: runs a callback on the thread pool and logs what it throws</summary>
        private void RunCallback<T>(Func<T, Task> callback, T payload, string what)
        {
            if (callback == null)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await callback(payload);
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"{what} handler failed: {e}", LogLevel.Error);
                }
            });
        }

        /// <summary>Null when the request is signed by the app's key, else the answer: 401, or 503 without a key</summary>
        private async Task<HttpReceiveResult> CheckSignatureAsync(string signature, string timestamp,
            ReadOnlyMemory<byte> body)
        {
            if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(timestamp))
            {
                return Unauthorized;
            }

            if (publicKey == null && DateTime.UtcNow >= nextKeyTry)
            {
                nextKeyTry = DateTime.UtcNow + KeyRetry;
                await LoadKeyAsync(false);
            }

            byte[] key = publicKey;
            if (key == null)
            {
                return Unavailable;
            }

            byte[] signatureBytes;
            try
            {
                signatureBytes = Convert.FromHexString(signature);
            }
            catch (FormatException)
            {
                return Unauthorized;
            }

            // Signed is the timestamp header followed by the body
            byte[] signed = new byte[Encoding.UTF8.GetByteCount(timestamp) + body.Length];
            int written = Encoding.UTF8.GetBytes(timestamp, signed);
            body.Span.CopyTo(signed.AsSpan(written));
            if (!Ed25519.Verify(signatureBytes, signed, key))
            {
                _ = logger.WriteLog("Refused a request with a bad Discord signature", LogLevel.Debug);
                return Unauthorized;
            }

            return null;
        }

        /// <summary>False when the id was handled already</summary>
        private bool Remember(ulong id)
        {
            DateTime now = DateTime.UtcNow;
            if (handledIds.Count >= MaxRememberedIds)
            {
                foreach ((ulong old, DateTime at) in handledIds)
                {
                    if (now - at > RememberIds)
                    {
                        handledIds.TryRemove(old, out _);
                    }
                }
            }

            return handledIds.TryAdd(id, now);
        }
    }
}
