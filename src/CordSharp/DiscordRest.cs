using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using CordSharp.DiscordTypes;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.DiscordTypes.RestTypes.ChannelTypes;
using CordSharp.Logging;
using CordSharp.Rest;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace CordSharp
{
    public partial class DiscordRest
    {
        private readonly string accessToken;
        private readonly DiscordClient discordClient;
        private readonly ConcurrentDictionary<ulong, Channel> dmchannels;
        private readonly HttpClient httpClient;
        private readonly IDiscordLogger logger;

        /// <summary>
        ///     A REST client on its own, without a gateway connection: for apps that only answer interactions over
        ///     HTTP (see <see cref="DiscordHttpReceiver(DiscordRest, Func{Interaction, Task}, Func{WebhookEventBody, Task}, IDiscordLogger, string)" />).
        /// </summary>
        /// <param name="accessToken">The bot token</param>
        /// <param name="httpHandler">Optional handler for the HttpClient, tests use it to fake Discord.</param>
        public DiscordRest(string accessToken, IDiscordLogger? logger = null, HttpMessageHandler? httpHandler = null)
            : this(accessToken, null, logger, httpHandler)
        {
        }

        /// <param name="httpHandler">Optional handler for the HttpClient, tests use it to fake Discord.</param>
        public DiscordRest(string accessToken, DiscordClient? client, IDiscordLogger? logger,
            HttpMessageHandler? httpHandler = null)
        {
            this.accessToken = accessToken;
            discordClient = client;
            this.logger = logger ?? NullDiscordLogger.Instance;
            dmchannels = new ConcurrentDictionary<ulong, Channel>();
            // One client for the lifetime of the bot, a new HttpClient per request exhausts sockets
            httpClient = httpHandler != null ? new HttpClient(httpHandler) : new HttpClient();
            RateLimiter = new RestRateLimiter(delay: (t, ct) => Delay(t, ct));
        }

        private oType Deserialize<oType>(string content)
        {
            try
            {
                return JsonConvert.DeserializeObject<oType>(content);
            }
            catch
            {
                return default;
            }
        }

        private const int MaxRateLimitRetries = 5;

        /// <summary>
        ///     How long to wait after a 429. Discord puts retry_after in the JSON body, but a 429 from Cloudflare has an
        ///     HTML body, so fall back to the Retry-After header and then to one second.
        /// </summary>
        internal static async Task<TimeSpan> GetRetryAfterAsync(HttpResponseMessage response)
        {
            try
            {
                RateLimit rateLimit =
                    JsonConvert.DeserializeObject<RateLimit>(await response.Content.ReadAsStringAsync());
                if (rateLimit != null && rateLimit.retry_after > 0)
                {
                    return TimeSpan.FromSeconds(rateLimit.retry_after);
                }
            }
            catch
            {
                // Not JSON, use the header
            }

            if (response.Headers.RetryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero)
            {
                return delta;
            }

            if (response.Headers.RetryAfter?.Date is DateTimeOffset date && date > DateTimeOffset.UtcNow)
            {
                return date - DateTimeOffset.UtcNow;
            }

            return TimeSpan.FromSeconds(1);
        }

        private static List<FormPart> GetFiles(Message message)
        {
            List<FormPart> files = new();
            if (message.attachments != null)
            {
                foreach (Attachment? attachment in message.attachments)
                {
                    if (attachment?.fileData != null)
                    {
                        files.Add(attachment.fileData);
                    }
                }
            }

            return files;
        }

        /// <summary>
        ///     Sends one request through the rate limiter. Retries 429s, 502/503/504 and network errors. Never returns
        ///     null: a request that could not be sent at all comes back as a 503 with the exception in ReasonPhrase.
        /// </summary>
        /// <param name="reason">Shown in the guild's audit log (X-Audit-Log-Reason)</param>
        private async Task<HttpResponseMessage> SendRequestAsync(HttpMethod method, string resourceRoute,
            string body, List<FormPart> files, string reason, CancellationToken ct)
        {
            HttpResponseMessage response = null;
            string resourceUrl = $"{DiscordConstants.ApiUri}{resourceRoute}";
            int rateLimitRetries = 0;
            int serverRetries = 0;

            while (true)
            {
                long waitStart = System.Diagnostics.Stopwatch.GetTimestamp();
                await RateLimiter.WaitTurnAsync(method, resourceRoute, ct);
                TimeSpan waited = System.Diagnostics.Stopwatch.GetElapsedTime(waitStart);
                if (waited >= TimeSpan.FromSeconds(1))
                {
                    // A used up bucket is waited out before sending, without a 429 nothing else would show it
                    _ = logger.WriteLog($"{method} {resourceRoute} waited {waited.TotalSeconds:0.#}s for its rate limit",
                        LogLevel.Debug);
                }

                HttpRequestMessage httpRequestMessage = new(method, resourceUrl);

                if (method != HttpMethod.Get)
                {
                    if (files != null && files.Count > 0)
                    {
                        MultipartFormDataContent form = new();

                        if (!string.IsNullOrEmpty(body))
                        {
                            // Discord only reads the JSON part of a multipart request when it is named payload_json
                            form.Add(new StringContent(body, Encoding.UTF8, "application/json"), "payload_json");
                        }

                        foreach (FormPart? file in files)
                        {
                            if (string.IsNullOrEmpty(file.fileName))
                            {
                                form.Add(file.httpContent, file.name);
                            }
                            else
                            {
                                form.Add(file.httpContent, file.name, file.fileName);
                            }
                        }

                        httpRequestMessage.Content = form;
                    }
                    else if (!string.IsNullOrEmpty(body))
                    {
                        httpRequestMessage.Content = new StringContent(body, Encoding.UTF8, "application/json");
                    }
                }

                httpRequestMessage.Headers.Authorization = new AuthenticationHeaderValue("Bot", accessToken);
                httpRequestMessage.Headers.TryAddWithoutValidation("User-Agent", DiscordConstants.UserAgent);
                if (!string.IsNullOrEmpty(reason))
                {
                    httpRequestMessage.Headers.TryAddWithoutValidation("X-Audit-Log-Reason",
                        Uri.EscapeDataString(reason));
                }

                try
                {
                    response = await httpClient.SendAsync(httpRequestMessage, ct);
                }
                catch (Exception e) when ((e is HttpRequestException || e is TaskCanceledException ||
                                           e is IOException) && !ct.IsCancellationRequested)
                {
                    if (serverRetries < MaxServerRetries)
                    {
                        _ = logger.WriteLog($"{method} {resourceRoute} failed ({e.Message}), retrying", LogLevel.Warning);
                        await Delay(ServerRetryDelay(serverRetries++), ct);
                        continue;
                    }

                    _ = logger.WriteLog($"{method} {resourceRoute} failed: {e}", LogLevel.Error);
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        ReasonPhrase = e.Message, Content = new StringContent("")
                    };
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"{method} {resourceRoute} failed: {e}", LogLevel.Error);
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    {
                        ReasonPhrase = e.Message, Content = new StringContent("")
                    };
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    TimeSpan wait = await GetRetryAfterAsync(response);
                    RateLimiter.Update(method, resourceRoute, response, wait);
                    if (rateLimitRetries++ < MaxRateLimitRetries)
                    {
                        _ = logger.WriteLog(
                            $"{method} {resourceRoute} rate limited, retrying in {wait.TotalSeconds:0.##}s",
                            LogLevel.Debug);
                        // WaitTurn sleeps until the bucket (or the global limit) resets
                        continue;
                    }
                }
                else
                {
                    RateLimiter.Update(method, resourceRoute, response);
                }

                if (IsTransient(response.StatusCode) && serverRetries < MaxServerRetries)
                {
                    _ = logger.WriteLog($"{method} {resourceRoute} got {(int)response.StatusCode}, retrying",
                        LogLevel.Debug);
                    await Delay(ServerRetryDelay(serverRetries++), ct);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    _ = logger.WriteLog($"{method} {resourceRoute}, {response.GetDiscordError()}");
                }

                return response;
            }
        }

        private const int MaxServerRetries = 3;

        /// <summary>Replaced by tests so retries and rate limits don't actually wait</summary>
        internal Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

        /// <summary>
        ///     Used for messages that don't set allowed_mentions. The default pings users, roles and replied authors but
        ///     never @everyone/@here, so text that happens to contain them can't ping a whole server. Null sends
        ///     nothing, which makes Discord ping everything in the text.
        /// </summary>
        public AllowedMentions DefaultAllowedMentions { get; set; } = AllowedMentions.NoEveryone;

        private Message WithDefaults(Message message)
        {
            if (message != null && message.allowed_mentions == null)
            {
                message.allowed_mentions = DefaultAllowedMentions;
            }

            if (message?.content != null && message.content.Length > DiscordConstants.MaxMessageLength)
            {
                message.content = message.content.Substring(0, DiscordConstants.MaxMessageLength);
            }

            return message;
        }

        /// <summary>The limiter every request goes through</summary>
        public RestRateLimiter RateLimiter { get; }

        private static bool IsTransient(HttpStatusCode status)
        {
            return status == HttpStatusCode.BadGateway || status == HttpStatusCode.ServiceUnavailable ||
                   status == HttpStatusCode.GatewayTimeout;
        }

        private static TimeSpan ServerRetryDelay(int attempt)
        {
            return TimeSpan.FromMilliseconds(500 * (1 << attempt));
        }

        private static string Serialize<inType>(inType body)
        {
            return body == null ? "" : JsonConvert.SerializeObject(body);
        }

        /// <summary>Only the editable fields: a message read from Discord also carries type, poll, reactions etc.</summary>
        private static MessageEdit ToEdit(Message message)
        {
            return new MessageEdit
            {
                content = message.content,
                embeds = message.embeds,
                flags = message.flags & (int)(MessageFlags.SUPPRESS_EMBEDS | MessageFlags.IS_COMPONENTS_V2),
                allowed_mentions = message.allowed_mentions,
                components = message.components,
                attachments = message.attachments
            };
        }

        // ---------------------------------------------------------------- Channels, guilds and users

        public async Task<Channel> GetChannelAsync(ulong id, CancellationToken ct = default)
        {
            return (await RequestAsync<Channel>(HttpMethod.Get, $"/channels/{id}", ct: ct)).Value;
        }

        public Task<HttpResponseMessage> DeleteChannelAsync(ulong id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{id}", null, null, reason, ct: ct);
        }

        public async Task<Guild> GetGuildAsync(ulong id, CancellationToken ct = default)
        {
            return (await RequestAsync<Guild>(HttpMethod.Get, $"/guilds/{id}", ct: ct)).Value;
        }

        public Task<DiscordResponse<User>> GetMeAsync(CancellationToken ct = default)
        {
            return RequestAsync<User>(HttpMethod.Get, "/users/@me", ct: ct);
        }

        public Task<DiscordResponse<User>> GetUserAsync(ulong id, CancellationToken ct = default)
        {
            return RequestAsync<User>(HttpMethod.Get, $"/users/{id}", ct: ct);
        }

        public Task<HttpResponseMessage> LeaveGuildAsync(ulong guild_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/users/@me/guilds/{guild_id}", ct: ct);
        }

        // ---------------------------------------------------------------- Messages

        public Task<DiscordResponse<Message>> GetMessageAsync(ulong channel_id, ulong message_id, CancellationToken ct = default)
        {
            return RequestAsync<Message>(HttpMethod.Get, $"/channels/{channel_id}/messages/{message_id}", ct: ct);
        }

        public Task<DiscordResponse<Message>> SendMessageAsync(ulong channelId, Message message,
            CancellationToken ct = default)
        {
            WithDefaults(message);
            return RequestAsync<Message>(HttpMethod.Post, $"/channels/{channelId}/messages", message,
                GetFiles(message), null, ct);
        }

        /// <summary>Sends a DM, opening the DM channel first if the bot hasn't talked to the user yet</summary>
        public async Task<DiscordResponse<Message>> SendDmMessageAsync(ulong userId, Message message,
            CancellationToken ct = default)
        {
            DiscordResponse<Channel> dm = await OpenDmChannelAsync(userId, ct);
            if (dm.Value == null)
            {
                return new DiscordResponse<Message>(dm.Response, null);
            }

            return await SendMessageAsync(dm.Value.id, message, ct);
        }

        /// <summary>The DM channel with the user, opened (or fetched) from Discord the first time and cached after</summary>
        public async Task<DiscordResponse<Channel>> OpenDmChannelAsync(ulong userId, CancellationToken ct = default)
        {
            if (dmchannels.TryGetValue(userId, out Channel dmChannel))
            {
                return new DiscordResponse<Channel>(new HttpResponseMessage(System.Net.HttpStatusCode.OK), dmChannel);
            }

            DiscordResponse<Channel> dm =
                await RequestAsync<Channel>(HttpMethod.Post, "/users/@me/channels", new DmCreate(userId), ct: ct);
            if (dm.Value == null)
            {
                return dm;
            }

            return new DiscordResponse<Channel>(dm.Response, dmchannels.GetOrAdd(userId, dm.Value));
        }

        public Task<HttpResponseMessage> DeleteMessageAsync(ulong channelId, ulong messageId, string? reason = null,
            CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channelId}/messages/{messageId}", null, null, reason,
                ct);
        }

        public Task<HttpResponseMessage> DeleteMessageAsync(Message message, string? reason = null, CancellationToken ct = default)
        {
            return DeleteMessageAsync(message.channel_id ?? 0, message.id ?? 0, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteBulkMessageAsync(ulong channel_id, MessageBulkDelete payload,
            string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Post, $"/channels/{channel_id}/messages/bulk-delete", payload, null, reason, ct: ct);
        }

        /// <summary>Edits a message the bot sent. Only the editable fields of <paramref name="message" /> are sent.</summary>
        public Task<DiscordResponse<Message>> ModifyMessageAsync(Message message, CancellationToken ct = default)
        {
            WithDefaults(message);
            return RequestAsync<Message>(HttpMethod.Patch, $"/channels/{message.channel_id}/messages/{message.id}",
                ToEdit(message), GetFiles(message), null, ct);
        }

        public Task<HttpResponseMessage> PinMessageAsync(ulong channel_id, ulong message_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/channels/{channel_id}/messages/pins/{message_id}", null, null,
                reason, ct: ct);
        }

        public async Task<ChannelPinResponce> GetPinsAsync(ulong channel_id, CancellationToken ct = default)
        {
            return (await RequestAsync<ChannelPinResponce>(HttpMethod.Get, $"/channels/{channel_id}/messages/pins", ct: ct))
                .Value;
        }

        public Task<HttpResponseMessage> CreateReactionAsync(ulong channelId, ulong messageId, Emoji emoji,
            CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put,
                $"/channels/{channelId}/messages/{messageId}/reactions/{emoji.ToUrlEncode()}/@me", ct: ct);
        }

        // ---------------------------------------------------------------- Application commands

        /// <summary>Replaces all of the guild's commands, null when Discord did not answer</summary>
        public async Task<List<ApplicationCommand>> BulkOverwriteGuildCommandsAsync(List<ApplicationCommand> commands,
            ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<ApplicationCommand>>(HttpMethod.Put,
                $"/applications/{AppId}/guilds/{guild_id}/commands", commands, ct: ct)).Value;
        }

        /// <summary>Replaces all global commands, null when Discord did not answer</summary>
        public async Task<List<ApplicationCommand>> BulkOverwriteGlobalCommandsAsync(List<ApplicationCommand> commands, CancellationToken ct = default)
        {
            return (await RequestAsync<List<ApplicationCommand>>(HttpMethod.Put, $"/applications/{AppId}/commands",
                commands, ct: ct)).Value;
        }

        /// <summary>The global commands Discord has registered for the bot, null when Discord did not answer</summary>
        public async Task<List<ApplicationCommand>> GetGlobalCommandsAsync(CancellationToken ct = default)
        {
            return (await RequestAsync<List<ApplicationCommand>>(HttpMethod.Get, $"/applications/{AppId}/commands", ct: ct))
                .Value;
        }

        /// <summary>The commands Discord has registered for the bot in the guild, null when Discord did not answer</summary>
        public async Task<List<ApplicationCommand>> GetGuildCommandsAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<ApplicationCommand>>(HttpMethod.Get,
                $"/applications/{AppId}/guilds/{guild_id}/commands", ct: ct)).Value;
        }

        public async Task<ApplicationCommand> CreateGlobalCommandAsync(ApplicationCommand command, CancellationToken ct = default)
        {
            return (await RequestAsync<ApplicationCommand>(HttpMethod.Post, $"/applications/{AppId}/commands",
                command, ct: ct)).Value;
        }

        public async Task<ApplicationCommand> CreateGuildCommandAsync(ApplicationCommand command, ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<ApplicationCommand>(HttpMethod.Post,
                $"/applications/{AppId}/guilds/{guild_id}/commands", command, ct: ct)).Value;
        }

        // ---------------------------------------------------------------- Members and roles

        /// <summary>The member, null when the user isn't in the guild or Discord did not answer</summary>
        public async Task<GuildMember> GetGuildMemberAsync(ulong guildId, ulong userId, CancellationToken ct = default)
        {
            return (await RequestAsync<GuildMember>(HttpMethod.Get, $"/guilds/{guildId}/members/{userId}", ct: ct))
                .Value;
        }

        public Task<DiscordResponse<GuildMember>> ModifyGuildMemberAsync(ulong guildId, ulong userId,
            ModifyGuildMember modify, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<GuildMember>(HttpMethod.Patch, $"/guilds/{guildId}/members/{userId}", modify, null,
                reason, ct: ct);
        }

        /// <summary>Replaces all of the member's roles</summary>
        public Task<HttpResponseMessage> SetRolesAsync(ulong guild_id, ulong user_id, ulong[] roles,
            string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Patch, $"/guilds/{guild_id}/members/{user_id}",
                new Dictionary<string, object> { ["roles"] = roles }, null, reason, ct: ct);
        }

        public Task<DiscordResponse<Role>> CreateRoleAsync(ulong guild_id, Role role, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Role>(HttpMethod.Post, $"/guilds/{guild_id}/roles", role, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteRoleAsync(ulong guild_id, ulong role_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/roles/{role_id}", null, null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Scheduled events

        public async Task<GuildScheduledEvent> CreateGuildScheduledEventAsync(ulong guild_id,
            GuildScheduledEvent @event, CancellationToken ct = default)
        {
            return (await RequestAsync<GuildScheduledEvent>(HttpMethod.Post, $"/guilds/{guild_id}/scheduled-events",
                @event, ct: ct)).Value;
        }

        public async Task<GuildScheduledEvent> ModifyGuildScheduledEventAsync(ulong guild_id,
            GuildScheduledEvent @event, CancellationToken ct = default)
        {
            return (await RequestAsync<GuildScheduledEvent>(HttpMethod.Patch,
                $"/guilds/{guild_id}/scheduled-events/{@event.id}", @event, ct: ct)).Value;
        }

        public Task<HttpResponseMessage> DeleteGuildScheduledEventAsync(ulong guild_id, ulong event_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/scheduled-events/{event_id}", ct: ct);
        }

        // ---------------------------------------------------------------- Application emojis and stickers

        public async Task<DiscordResponse<List<Emoji>>> ListApplicationEmojisAsync(CancellationToken ct = default)
        {
            DiscordResponse<Dictionary<string, List<Emoji>>> response =
                await RequestAsync<Dictionary<string, List<Emoji>>>(HttpMethod.Get, $"/applications/{AppId}/emojis", ct: ct);
            List<Emoji> emojis = response.Value != null && response.Value.TryGetValue("items", out List<Emoji> items)
                ? items
                : new List<Emoji>();
            return new DiscordResponse<List<Emoji>>(response.Response, emojis);
        }

        /// <summary>Uploads an application emoji (max 256 KiB, png, jpeg, gif or webp).</summary>
        public Task<DiscordResponse<Emoji>> CreateApplicationEmojiAsync(string name, string filepath, CancellationToken ct = default)
        {
            return RequestAsync<Emoji>(HttpMethod.Post, $"/applications/{AppId}/emojis",
                new Dictionary<string, object> { ["name"] = name, ["image"] = ImageDataUri(filepath) }, ct: ct);
        }

        /// <summary>Uploads an application emoji from memory (max 256 KiB), mimeType e.g. image/png.</summary>
        public Task<DiscordResponse<Emoji>> CreateApplicationEmojiAsync(string name, byte[] image, string mimeType, CancellationToken ct = default)
        {
            return RequestAsync<Emoji>(HttpMethod.Post, $"/applications/{AppId}/emojis",
                new Dictionary<string, object> { ["name"] = name, ["image"] = ImageDataUri(image, mimeType) }, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteApplicationEmojiAsync(ulong emoji_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/applications/{AppId}/emojis/{emoji_id}", ct: ct);
        }

        public async Task<List<StickerPack>> ListStickerPacksAsync(CancellationToken ct = default)
        {
            // Discord wraps the list: {"sticker_packs": [...]}
            return (await RequestAsync<Dictionary<string, List<StickerPack>>>(HttpMethod.Get, "/sticker-packs", ct: ct)).Value
                ?.GetValueOrDefault("sticker_packs");
        }

        public async Task<Sticker> GetStickerAsync(ulong sticker_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Sticker>(HttpMethod.Get, $"/stickers/{sticker_id}", ct: ct)).Value;
        }

        // ---------------------------------------------------------------- Threads and voice channels

        public async Task<Channel> CreateThreadAsync(ulong channel_id, DiscordThread thread, string? reason = null, CancellationToken ct = default)
        {
            return (await RequestAsync<Channel>(HttpMethod.Post, $"/channels/{channel_id}/threads", thread, null,
                reason, ct: ct)).Value;
        }

        public Task<HttpResponseMessage> AddThreadMemberAsync(ulong channel_id, ulong user_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/channels/{channel_id}/thread-members/{user_id}", ct: ct);
        }

        public Task<HttpResponseMessage> RemoveThreadMemberAsync(ulong channel_id, ulong user_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channel_id}/thread-members/{user_id}", ct: ct);
        }

        /// <summary>
        ///     Sets the status text shown under a voice channel. Needs the SET_VOICE_CHANNEL_STATUS permission
        ///     and the bot has to be connected to that channel. An empty status clears it.
        /// </summary>
        public Task<HttpResponseMessage> SetVoiceChannelStatusAsync(ulong channel_id, string status, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/channels/{channel_id}/voice-status",
                new Dictionary<string, object> { ["status"] = status ?? "" }, ct: ct);
        }
    }
}