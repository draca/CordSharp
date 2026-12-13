using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.DiscordTypes;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Collections;
using CordSharp.Logging;
using CordSharp.Gateway;
using CordSharp.SlashCommands;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using Thread = System.Threading.Thread;

namespace CordSharp
{
    public class DiscordClient : IDiscordClient, IAsyncDisposable
    {
        private readonly List<ClientHandler> ClientHandlers = new();
        private readonly DiscordGateway discordGateway;
        private GatewayInfo gatewayInfoOauth;
        private readonly string token;

        private readonly
            Dictionary<(GatewayOpCode, DiscordEventTypes), Action<string>>
            gatewayOpCodeHandlers = new();

        private Uri gatewayUri;

        private readonly IDiscordLogger logger;

        // Written from the gateway thread and from player threads, so these must be thread safe.
        private readonly ConcurrentDictionary<ulong, IVoiceConnection> voiceClients = new();
        private readonly ConcurrentDictionary<ulong, VoiceServerUpdate> voiceServerList = new();
        public User CurrentUser;

        /// <summary>
        ///     Every gateway packet as Discord sent it (JSON, after decompression), before the client handles it. For
        ///     events and fields the library does not model yet. Runs on the receive thread: keep it short, an exception
        ///     is logged and does not stop the connection.
        /// </summary>
        public event Action<string> RawGatewayReceived;

        /// <summary>For the voice package, which creates its connections with the client's logger</summary>
        internal IDiscordLogger Logger => logger;
        private CancellationTokenSource cts = new();
        private CancellationTokenSource heartbeatCts = new();

        // Lifetime of the gateway thread. Separate from cts, which is replaced on every connect, so Stop and fatal
        // close codes can actually end the reconnect loop.
        private CancellationTokenSource runCts = new();

        private int heartbeat_interval;
        private DateTime lastHeartbeat;

        // Cleared when a heartbeat is sent, set again by its ACK. Still false when the next heartbeat is due means
        // the connection is dead even though the socket looks open (a "zombie" connection).
        private volatile bool heartbeatAcked = true;

        // The caches are copy-on-write: writers take cacheLock, build a new list and swap it in, readers just read
        // the current reference. A list that has been published is never changed again, so enumerating it is safe
        // from any thread. guild.channels, guild.threads and guild.roles follow the same rule.
        private readonly object cacheLock = new();
        private volatile List<GuildCreate> guildCache = new();
        private volatile List<GuildMember> memberCache = new();
        private DateTime lastconnect = DateTime.MinValue;

        private readonly GatewaySendLimiter sendLimiter = new();
        private ZlibStreamDecoder decoder;
        // Shared by all shards of a DiscordShardManager, otherwise this client's own
        private IdentifyGate identifyGate;

        // Set when Connect already took this connection's identify turn, so SendIdentify doesn't take a second one
        private volatile bool identifyTurnTaken;

        /// <summary>Identify quota from /gateway/bot, counted down locally. Null when unknown.</summary>
        public SessionStartLimit SessionStartLimit => identifyGate?.Limit;

        /// <summary>The shard count Discord recommends for this bot (from /gateway/bot)</summary>
        public int RecommendedShardCount => gatewayInfoOauth?.shards ?? 1;

        /// <summary>
        ///     Set both before <see cref="Start" /> to run this client as one shard. Discord requires sharding from
        ///     2500 guilds; run one DiscordClient per shard id (0..ShardCount-1).
        /// </summary>
        public int? ShardId { get; set; }

        public int? ShardCount { get; set; }

        /// <summary>
        ///     Use zlib-stream transport compression for the gateway. Saves bandwidth, costs some CPU. Set before
        ///     <see cref="Start" />.
        /// </summary>
        public bool UseCompression { get; set; }

        /// <summary>The gateway intents sent on identify. Defaults to everything except presences and invites.</summary>
        public GatewayIntents Intents { get; set; } =
            GatewayIntents.All - GatewayIntents.GuildPresences - GatewayIntents.GuildInvites;
        /// <summary>Logs in with the bot token: fetches the bot user and the gateway url. Call <see cref="StartAsync" /> to connect.</summary>
        public static Task<DiscordClient> CreateAsync(string token, IDiscordLogger logger, uint messagesToCache = 400)
        {
            return CreateAsync(token, new DiscordClientOptions { Logger = logger, MessagesToCache = messagesToCache });
        }

        /// <summary>Logs in with the bot token: fetches the bot user and the gateway url. Call <see cref="StartAsync" /> to connect.</summary>
        public static async Task<DiscordClient> CreateAsync(string token, DiscordClientOptions options,
            CancellationToken ct = default)
        {
            options ??= new DiscordClientOptions();
            DiscordClient client = new(token, options.Logger, options.MessagesToCache, options.HttpHandler)
            {
                Intents = options.Intents,
                UseCompression = options.UseCompression
            };
            await client.LoginAsync(ct);
            return client;
        }

        /// <summary>Fetches GET /gateway/bot. Shared by <see cref="LoginAsync" /> and <see cref="DiscordShardManager" />.</summary>
        internal static async Task<GatewayInfo> GetGatewayInfoAsync(DiscordRest rest, CancellationToken ct = default)
        {
            DiscordResponse<GatewayInfo> gateway =
                await rest.RequestAsync<GatewayInfo>(HttpMethod.Get, "/gateway/bot", ct: ct);
            if (!gateway.IsSuccess || gateway.Value == null)
            {
                throw new Exception("Unable to get gateway routes");
            }

            return gateway.Value;
        }

        /// <summary>A gate whose quota refresh goes through <paramref name="rest" />. Called on the gateway thread.</summary>
        internal static IdentifyGate CreateIdentifyGate(DiscordRest rest, IDiscordLogger logger)
        {
            return new IdentifyGate(
                () => rest.RequestAsync<GatewayInfo>(HttpMethod.Get, "/gateway/bot").GetAwaiter().GetResult().Value
                    ?.session_start_limit, logger);
        }

        /// <summary>Uses a login done elsewhere (by <see cref="DiscordShardManager" />) instead of <see cref="LoginAsync" />.</summary>
        internal void UseLogin(User me, GatewayInfo info, IdentifyGate gate)
        {
            CurrentUser = me;
            gatewayInfoOauth = info;
            gatewayUri = new Uri($"{info.url}?v={DiscordConstants.ApiVersion}&encoding=json");
            identifyGate = gate;
        }

        internal async Task LoginAsync(CancellationToken ct = default)
        {
            // Independent requests, one round trip instead of two at every start
            Task<DiscordResponse<User>> meRequest = discordRest.RequestAsync<User>(HttpMethod.Get, "/users/@me", ct: ct);
            Task<GatewayInfo> gatewayRequest = GetGatewayInfoAsync(discordRest, ct);
            try
            {
                await Task.WhenAll(meRequest, gatewayRequest);
            }
            catch
            {
                // The user check below reports first, as before; the gateway failure is rethrown after it
            }

            DiscordResponse<User> me = await meRequest;
            if (!me.IsSuccess || me.Value == null)
            {
                throw new Exception("Unable to get user");
            }

            CurrentUser = me.Value;

            GatewayInfo info = await gatewayRequest;
            IdentifyGate gate = CreateIdentifyGate(discordRest, logger);
            gate.SetLimit(info.session_start_limit);
            UseLogin(me.Value, info, gate);
        }

        /// <summary>Sets up the client without touching the network. Tests use it with a fake HTTP handler.</summary>
        /// <param name="sharedRest">
        ///     REST client to use instead of a new one. Shards share one so they share the rate limits, which are per
        ///     bot and not per connection.
        /// </param>
        /// <param name="sharedCommands">Command registry to use instead of a new one, so a command added once runs on every shard</param>
        internal DiscordClient(string token, IDiscordLogger? logger, uint messagesToCache, HttpMessageHandler? httpHandler,
            DiscordRest? sharedRest = null, SlashCommandManager? sharedCommands = null)
        {
            this.token = token;
            this.logger = logger ?? NullDiscordLogger.Instance;

            discordRest = sharedRest ?? new DiscordRest(token, this, this.logger, httpHandler);
            messages = new ConcurrentList<Message>(messagesToCache);
            session = new SessionData();
            Commands = sharedCommands ?? new SlashCommandManager(this.logger, this);

            discordGateway = new DiscordGateway(this, this.logger, HandleDisconnect);
            state = new StateMachine<ClientState>(this.logger);

            RegisterGatewayHandlers();
        }

        /// <summary>
        ///     Every gateway message the client understands. Three ways in, by what the message is for:
        ///     <list type="bullet">
        ///         <item><see cref="OnGateway(GatewayOpCode, Action)" />: the connection itself (hello, heartbeat, session)</item>
        ///         <item><see cref="On{T}(DiscordEventTypes, Action{T})" />: events the client handles itself</item>
        ///         <item><see cref="On{T}(DiscordEventTypes, string, Func{ClientHandler, T, Task}, Func{T, bool})" />: events passed to the <see cref="ClientHandler" />s</item>
        ///     </list>
        ///     Unregistered dispatch events go to <see cref="ClientHandler.UnhandledEvent" />.
        /// </summary>
        private void RegisterGatewayHandlers()
        {
            // ---- Connection ----
            OnGateway<Hello>(GatewayOpCode.Hello, HandleHello);
            OnGateway(GatewayOpCode.Heartbeat, HandleHeartbeatRequest);
            OnGateway(GatewayOpCode.Heartbeat_ACK, HandleHeartbeatAck);
            OnGateway(GatewayOpCode.Reconnect, HandleReconnect);
            OnGateway<bool>(GatewayOpCode.Invalid_Session, HandleInvalidSession);
            OnGateway<Ready>(DiscordEventTypes.READY, HandleReady);
            OnGateway<Resumed>(DiscordEventTypes.RESUMED, HandleResumed);

            // ---- Voice, the voice clients need them before the handlers ----
            On<VoiceState>(DiscordEventTypes.VOICE_STATE_UPDATE, HandleVoiceStateUpdate);
            On<VoiceServerUpdate>(DiscordEventTypes.VOICE_SERVER_UPDATE, HandleVoiceServerUpdate);

            // ---- Messages ----
            On<Message>(DiscordEventTypes.MESSAGE_CREATE, nameof(ClientHandler.MessageReceived),
                (h, d) => h.MessageReceived(d), CacheMessage);
            On<Message>(DiscordEventTypes.MESSAGE_UPDATE, nameof(ClientHandler.MessageUpdated),
                (h, d) => h.MessageUpdated(d), CacheMessage);
            On<MessageDelete>(DiscordEventTypes.MESSAGE_DELETE, nameof(ClientHandler.MessageDeleted),
                (h, d) => h.MessageDeleted(d), d => RemoveMessages(d.channel_id, id => id == d.id));
            On<MessageDeleteBulk>(DiscordEventTypes.MESSAGE_DELETE_BULK, nameof(ClientHandler.MessagesBulkDeleted),
                (h, d) => h.MessagesBulkDeleted(d), d => RemoveMessages(d.channel_id, id => d.ids?.Contains(id) == true));
            On<MessageReactionAdd>(DiscordEventTypes.MESSAGE_REACTION_ADD, nameof(ClientHandler.ReactionAdded),
                (h, d) => h.ReactionAdded(d));
            On<MessageReactionRemove>(DiscordEventTypes.MESSAGE_REACTION_REMOVE, nameof(ClientHandler.ReactionRemoved),
                (h, d) => h.ReactionRemoved(d));
            On<MessageReactionClear>(DiscordEventTypes.MESSAGE_REACTION_REMOVE_ALL,
                nameof(ClientHandler.ReactionsCleared), (h, d) => h.ReactionsCleared(d));
            On<MessageReactionClear>(DiscordEventTypes.MESSAGE_REACTION_REMOVE_EMOJI,
                nameof(ClientHandler.ReactionEmojiCleared), (h, d) => h.ReactionEmojiCleared(d));
            On<PollVote>(DiscordEventTypes.MESSAGE_POLL_VOTE_ADD, nameof(ClientHandler.PollVoteAdded),
                (h, d) => h.PollVoteAdded(d));
            On<PollVote>(DiscordEventTypes.MESSAGE_POLL_VOTE_REMOVE, nameof(ClientHandler.PollVoteRemoved),
                (h, d) => h.PollVoteRemoved(d));
            On<TypingStart>(DiscordEventTypes.TYPING_START, nameof(ClientHandler.TypingStarted),
                (h, d) => h.TypingStarted(d));
            On<Interaction>(DiscordEventTypes.INTERACTION_CREATE, nameof(ClientHandler.InteractionReceived),
                (h, d) => h.InteractionReceived(d), d =>
                {
                    d.client = this;
                    return !Commands.TryRun(d);
                });

            // ---- Guilds ----
            On<GuildCreate>(DiscordEventTypes.GUILD_CREATE, nameof(ClientHandler.JoinedGuild),
                (h, d) => h.JoinedGuild(d), CacheGuildCreate);
            On<GuildCreate>(DiscordEventTypes.GUILD_UPDATE, nameof(ClientHandler.GuildUpdated),
                (h, d) => h.GuildUpdated(d), CacheGuildUpdate);
            On<GuildUnavailable>(DiscordEventTypes.GUILD_DELETE, nameof(ClientHandler.LeftGuild),
                (h, d) => h.LeftGuild(d), CacheGuildDelete);
            On<GuildBanEvent>(DiscordEventTypes.GUILD_BAN_ADD, nameof(ClientHandler.GuildBanAdded),
                (h, d) => h.GuildBanAdded(d));
            On<GuildBanEvent>(DiscordEventTypes.GUILD_BAN_REMOVE, nameof(ClientHandler.GuildBanRemoved),
                (h, d) => h.GuildBanRemoved(d));
            On<GuildEmojisUpdate>(DiscordEventTypes.GUILD_EMOJIS_UPDATE, nameof(ClientHandler.GuildEmojisUpdated),
                (h, d) => h.GuildEmojisUpdated(d), d => PatchGuild(d.guild_id, g => g.emojis = d.emojis));
            On<GuildStickersUpdate>(DiscordEventTypes.GUILD_STICKERS_UPDATE,
                nameof(ClientHandler.GuildStickersUpdated), (h, d) => h.GuildStickersUpdated(d),
                d => PatchGuild(d.guild_id, g => g.stickers = d.stickers));
            On<GuildChannelEvent>(DiscordEventTypes.GUILD_INTEGRATIONS_UPDATE,
                nameof(ClientHandler.GuildIntegrationsUpdated), (h, d) => h.GuildIntegrationsUpdated(d));
            On<AuditLogEntry>(DiscordEventTypes.GUILD_AUDIT_LOG_ENTRY_CREATE,
                nameof(ClientHandler.AuditLogEntryCreated), (h, d) => h.AuditLogEntryCreated(d));

            // ---- Members ----
            On<GuildMember>(DiscordEventTypes.GUILD_MEMBER_ADD, nameof(ClientHandler.UserJoined),
                (h, d) => h.UserJoined(d), CacheMemberAdd);
            On<GuildMember>(DiscordEventTypes.GUILD_MEMBER_UPDATE, nameof(ClientHandler.GuildMemberUpdated),
                (h, d) => h.GuildMemberUpdated(d), CacheMemberUpdate);
            // GUILD_MEMBER_REMOVE only carries guild_id and user
            On<GuildMember>(DiscordEventTypes.GUILD_MEMBER_REMOVE, nameof(ClientHandler.UserLeft),
                (h, d) => h.UserLeft(d), CacheMemberRemove);
            On<GuildMembersChunk>(DiscordEventTypes.GUILD_MEMBERS_CHUNK, nameof(ClientHandler.GuildMembersChunk),
                (h, d) => h.GuildMembersChunk(d), CacheMembersChunk);
            On<User>(DiscordEventTypes.USER_UPDATE, nameof(ClientHandler.UserUpdated),
                (h, d) => h.UserUpdated(d), CacheUser);
            On<PresenceUpdate>(DiscordEventTypes.PRESENCE_UPDATE, nameof(ClientHandler.PresenceUpdated),
                (h, d) => h.PresenceUpdated(d));

            // ---- Roles ----
            On<RoleUpdate>(DiscordEventTypes.GUILD_ROLE_CREATE, nameof(ClientHandler.RoleCreated),
                (h, d) => h.RoleCreated(d), CacheRole);
            On<RoleUpdate>(DiscordEventTypes.GUILD_ROLE_UPDATE, nameof(ClientHandler.RoleUpdated),
                (h, d) => h.RoleUpdated(d), CacheRole);
            On<RoleDelete>(DiscordEventTypes.GUILD_ROLE_DELETE, nameof(ClientHandler.RoleDeleted),
                (h, d) => h.RoleDeleted(d), CacheRoleDelete);

            // ---- Channels and threads ----
            On<Channel>(DiscordEventTypes.CHANNEL_CREATE, nameof(ClientHandler.ChannelCreated),
                (h, d) => h.ChannelCreated(d), d => CacheChannel(d, false, false));
            On<Channel>(DiscordEventTypes.CHANNEL_UPDATE, nameof(ClientHandler.ChannelUpdated),
                (h, d) => h.ChannelUpdated(d), d => CacheChannel(d, false, false));
            On<Channel>(DiscordEventTypes.CHANNEL_DELETE, nameof(ClientHandler.ChannelDeleted),
                (h, d) => h.ChannelDeleted(d), d => CacheChannel(d, false, true));
            On<ChannelPinsUpdate>(DiscordEventTypes.CHANNEL_PINS_UPDATE, nameof(ClientHandler.ChannelPinsUpdated),
                (h, d) => h.ChannelPinsUpdated(d));
            On<Channel>(DiscordEventTypes.THREAD_CREATE, nameof(ClientHandler.ThreadCreated),
                (h, d) => h.ThreadCreated(d), d => CacheChannel(d, true, false));
            On<Channel>(DiscordEventTypes.THREAD_UPDATE, nameof(ClientHandler.ThreadUpdated),
                (h, d) => h.ThreadUpdated(d), d => CacheChannel(d, true, false));
            On<Channel>(DiscordEventTypes.THREAD_DELETE, nameof(ClientHandler.ThreadDeleted),
                (h, d) => h.ThreadDeleted(d), d => CacheChannel(d, true, true));
            On<ThreadListSync>(DiscordEventTypes.THREAD_LIST_SYNC, nameof(ClientHandler.ThreadListSynced),
                (h, d) => h.ThreadListSynced(d), CacheThreadListSync);
            On<ThreadMember>(DiscordEventTypes.THREAD_MEMBER_UPDATE, nameof(ClientHandler.ThreadMemberUpdated),
                (h, d) => h.ThreadMemberUpdated(d));
            On<ThreadMembersUpdate>(DiscordEventTypes.THREAD_MEMBERS_UPDATE,
                nameof(ClientHandler.ThreadMembersUpdated), (h, d) => h.ThreadMembersUpdated(d));

            // ---- Scheduled events ----
            On<GuildScheduledEvent>(DiscordEventTypes.GUILD_SCHEDULED_EVENT_CREATE,
                nameof(ClientHandler.GuildScheduledEventCreated), (h, d) => h.GuildScheduledEventCreated(d));
            On<GuildScheduledEvent>(DiscordEventTypes.GUILD_SCHEDULED_EVENT_UPDATE,
                nameof(ClientHandler.GuildScheduledEventUpdated), (h, d) => h.GuildScheduledEventUpdated(d));
            On<GuildScheduledEvent>(DiscordEventTypes.GUILD_SCHEDULED_EVENT_DELETE,
                nameof(ClientHandler.GuildScheduledEventCancelled), (h, d) => h.GuildScheduledEventCancelled(d));
            On<GuildScheduledEventUser>(DiscordEventTypes.GUILD_SCHEDULED_EVENT_USER_ADD,
                nameof(ClientHandler.GuildScheduledEventUserAdd), (h, d) => h.GuildScheduledEventUserAdd(d));
            On<GuildScheduledEventUser>(DiscordEventTypes.GUILD_SCHEDULED_EVENT_USER_REMOVE,
                nameof(ClientHandler.GuildScheduledEventUserRemove), (h, d) => h.GuildScheduledEventUserRemove(d));

            // ---- Soundboard, stages and voice channels ----
            On<SoundboardSound>(DiscordEventTypes.GUILD_SOUNDBOARD_SOUND_CREATE,
                nameof(ClientHandler.SoundboardSoundCreated), (h, d) => h.SoundboardSoundCreated(d));
            On<SoundboardSound>(DiscordEventTypes.GUILD_SOUNDBOARD_SOUND_UPDATE,
                nameof(ClientHandler.SoundboardSoundUpdated), (h, d) => h.SoundboardSoundUpdated(d));
            On<SoundboardSoundDelete>(DiscordEventTypes.GUILD_SOUNDBOARD_SOUND_DELETE,
                nameof(ClientHandler.SoundboardSoundDeleted), (h, d) => h.SoundboardSoundDeleted(d));
            On<SoundboardSoundsEvent>(DiscordEventTypes.GUILD_SOUNDBOARD_SOUNDS_UPDATE,
                nameof(ClientHandler.SoundboardSoundsUpdated), (h, d) => h.SoundboardSoundsUpdated(d));
            On<SoundboardSoundsEvent>(DiscordEventTypes.SOUNDBOARD_SOUNDS, nameof(ClientHandler.SoundboardSounds),
                (h, d) => h.SoundboardSounds(d));
            On<StageInstance>(DiscordEventTypes.STAGE_INSTANCE_CREATE, nameof(ClientHandler.StageInstanceCreated),
                (h, d) => h.StageInstanceCreated(d));
            On<StageInstance>(DiscordEventTypes.STAGE_INSTANCE_UPDATE, nameof(ClientHandler.StageInstanceUpdated),
                (h, d) => h.StageInstanceUpdated(d));
            On<StageInstance>(DiscordEventTypes.STAGE_INSTANCE_DELETE, nameof(ClientHandler.StageInstanceDeleted),
                (h, d) => h.StageInstanceDeleted(d));
            On<VoiceChannelEffect>(DiscordEventTypes.VOICE_CHANNEL_EFFECT_SEND,
                nameof(ClientHandler.VoiceChannelEffectSent), (h, d) => h.VoiceChannelEffectSent(d));
            On<VoiceChannelStatusUpdate>(DiscordEventTypes.VOICE_CHANNEL_STATUS_UPDATE,
                nameof(ClientHandler.VoiceChannelStatusUpdated), (h, d) => h.VoiceChannelStatusUpdated(d));
            On<VoiceChannelStartTimeUpdate>(DiscordEventTypes.VOICE_CHANNEL_START_TIME_UPDATE,
                nameof(ClientHandler.VoiceChannelStartTimeUpdated), (h, d) => h.VoiceChannelStartTimeUpdated(d));

            // ---- Invites, webhooks, integrations, commands, auto moderation, entitlements ----
            On<InviteEvent>(DiscordEventTypes.INVITE_CREATE, nameof(ClientHandler.InviteCreated),
                (h, d) => h.InviteCreated(d));
            On<InviteEvent>(DiscordEventTypes.INVITE_DELETE, nameof(ClientHandler.InviteDeleted),
                (h, d) => h.InviteDeleted(d));
            On<GuildChannelEvent>(DiscordEventTypes.WEBHOOKS_UPDATE, nameof(ClientHandler.WebhooksUpdated),
                (h, d) => h.WebhooksUpdated(d));
            On<JObject>(DiscordEventTypes.INTEGRATION_CREATE, nameof(ClientHandler.IntegrationCreated),
                (h, d) => h.IntegrationCreated(d));
            On<JObject>(DiscordEventTypes.INTEGRATION_UPDATE, nameof(ClientHandler.IntegrationUpdated),
                (h, d) => h.IntegrationUpdated(d));
            On<JObject>(DiscordEventTypes.INTEGRATION_DELETE, nameof(ClientHandler.IntegrationDeleted),
                (h, d) => h.IntegrationDeleted(d));
            On<GuildApplicationCommandPermissions>(DiscordEventTypes.APPLICATION_COMMAND_PERMISSIONS_UPDATE,
                nameof(ClientHandler.ApplicationCommandPermissionsUpdated),
                (h, d) => h.ApplicationCommandPermissionsUpdated(d));
            On<AutoModerationRule>(DiscordEventTypes.AUTO_MODERATION_RULE_CREATE,
                nameof(ClientHandler.AutoModerationRuleCreated), (h, d) => h.AutoModerationRuleCreated(d));
            On<AutoModerationRule>(DiscordEventTypes.AUTO_MODERATION_RULE_UPDATE,
                nameof(ClientHandler.AutoModerationRuleUpdated), (h, d) => h.AutoModerationRuleUpdated(d));
            On<AutoModerationRule>(DiscordEventTypes.AUTO_MODERATION_RULE_DELETE,
                nameof(ClientHandler.AutoModerationRuleDeleted), (h, d) => h.AutoModerationRuleDeleted(d));
            On<AutoModerationActionExecution>(DiscordEventTypes.AUTO_MODERATION_ACTION_EXECUTION,
                nameof(ClientHandler.AutoModerationActionExecuted), (h, d) => h.AutoModerationActionExecuted(d));
            On<Entitlement>(DiscordEventTypes.ENTITLEMENT_CREATE, nameof(ClientHandler.EntitlementCreated),
                (h, d) => h.EntitlementCreated(d));
            On<Entitlement>(DiscordEventTypes.ENTITLEMENT_UPDATE, nameof(ClientHandler.EntitlementUpdated),
                (h, d) => h.EntitlementUpdated(d));
            On<Entitlement>(DiscordEventTypes.ENTITLEMENT_DELETE, nameof(ClientHandler.EntitlementDeleted),
                (h, d) => h.EntitlementDeleted(d));

            // ---- Webhook events, only over HTTP (ReceiveWebhookEvent) ----
            On<ApplicationAuthorized>(DiscordEventTypes.APPLICATION_AUTHORIZED,
                nameof(ClientHandler.ApplicationAuthorized), (h, d) => h.ApplicationAuthorized(d));
            On<ApplicationDeauthorized>(DiscordEventTypes.APPLICATION_DEAUTHORIZED,
                nameof(ClientHandler.ApplicationDeauthorized), (h, d) => h.ApplicationDeauthorized(d));
        }

        /// <summary>A connection opcode without payload.</summary>
        private void OnGateway(GatewayOpCode op, Action handle)
        {
            gatewayOpCodeHandlers.Add((op, DiscordEventTypes.UNKNOWN), _ => handle());
        }

        /// <summary>A connection opcode, the payload is default when Discord sent none.</summary>
        private void OnGateway<T>(GatewayOpCode op, Action<T> handle)
        {
            gatewayOpCodeHandlers.Add((op, DiscordEventTypes.UNKNOWN), data => handle(Parse<T>(data)));
        }

        /// <summary>A dispatch event that changes the session (READY, RESUMED), handled even without payload.</summary>
        private void OnGateway<T>(DiscordEventTypes type, Action<T> handle) where T : class
        {
            gatewayOpCodeHandlers.Add((GatewayOpCode.Dispatch, type), data => handle(Parse<T>(data)));
        }

        /// <summary>A dispatch event the client handles itself, dropped without payload.</summary>
        private void On<T>(DiscordEventTypes type, Action<T> handle) where T : class
        {
            gatewayOpCodeHandlers.Add((GatewayOpCode.Dispatch, type), data =>
            {
                T payload = Parse<T>(data);
                if (payload != null)
                {
                    handle(payload);
                }
            });
        }

        /// <summary>
        ///     A dispatch event for the <see cref="ClientHandler" />s: parsed, applied to the cache, then passed to
        ///     every handler.
        /// </summary>
        /// <param name="name">The handler method, for the log when it fails</param>
        /// <param name="apply">Updates the cache before the handlers run, false skips the handlers (nothing changed)</param>
        private void On<T>(DiscordEventTypes type, string name, Func<ClientHandler, T, Task> call,
            Func<T, bool>? apply = null) where T : class
        {
            On<T>(type, payload =>
            {
                if (apply == null || apply(payload))
                {
                    RunHandlers(name, h => call(h, payload));
                }
            });
        }

        private static T Parse<T>(string data)
        {
            GatewayPacketD<T> packet = JsonConvert.DeserializeObject<GatewayPacketD<T>>(data);
            return packet == null ? default : packet.d;
        }

        /// <summary>Changes a cached guild in place (the fields it sets must be replaced, not mutated)</summary>
        private bool PatchGuild(ulong? guildId, Action<GuildCreate> change)
        {
            lock (cacheLock)
            {
                GuildCreate guild = guildCache.Find(x => x.id == guildId);
                if (guild != null)
                {
                    change(guild);
                }
            }

            return true;
        }

        public SessionData session { get; private set; }
        public StateMachine<ClientState> state { get; }
        /// <summary>Snapshot of the cached guilds. Safe to enumerate from any thread; it never changes after it is returned.</summary>
        public IReadOnlyList<GuildCreate> guilds => guildCache;

        /// <summary>Snapshot of the cached members of all guilds. Safe to enumerate from any thread.</summary>
        public IReadOnlyList<GuildMember> members => memberCache;

        internal bool HeartbeatAcked => heartbeatAcked;
        internal DateTime LastHeartbeatSent => lastHeartbeat;
        public ConcurrentList<Message> messages { get; }
        public DiscordRest discordRest { get; }

        /// <summary>
        ///     The slash command registry. A command added here runs when Discord sends it, and does not reach
        ///     <see cref="ClientHandler.InteractionReceived" />; other interactions and unknown commands still do.
        /// </summary>
        public SlashCommandManager Commands { get; }
        public ConcurrentDictionary<(ulong, ulong), VoiceState> voiseList { get; } = new();

        public int? GetSequenceNumber()
        {
            return session.sequence_number;
        }


        /// <summary>Replaces the guild cache with a changed copy</summary>
        private void UpdateGuilds(Action<List<GuildCreate>> change)
        {
            lock (cacheLock)
            {
                List<GuildCreate> copy = new(guildCache);
                change(copy);
                guildCache = copy;
            }
        }

        /// <summary>Replaces the member cache with a changed copy</summary>
        internal void UpdateMembers(Action<List<GuildMember>> change)
        {
            lock (cacheLock)
            {
                List<GuildMember> copy = new(memberCache);
                change(copy);
                memberCache = copy;
            }
        }

        /// <summary>
        ///     An interaction that came over HTTP (Interactions Endpoint URL) instead of the gateway, already checked
        ///     by <see cref="DiscordHttpReceiver" />: it goes the same way as INTERACTION_CREATE.
        /// </summary>
        internal void ReceiveHttpInteraction(Interaction interaction)
        {
            interaction.client = this;
            if (!Commands.TryRun(interaction))
            {
                RunHandlers(nameof(ClientHandler.InteractionReceived), h => h.InteractionReceived(interaction));
            }
        }

        /// <summary>
        ///     A webhook event (Event Webhooks URL), already checked by <see cref="DiscordHttpReceiver" />. Goes
        ///     through the same table as gateway dispatches, as a packet without sequence: entitlements reach the
        ///     handlers they have on the gateway, unknown types <see cref="ClientHandler.UnhandledEvent" /> with the
        ///     packet, and events without data are dropped.
        /// </summary>
        internal void ReceiveWebhookEvent(WebhookEventBody body)
        {
            JObject packet = new()
            {
                ["op"] = (int)GatewayOpCode.Dispatch,
                ["t"] = body.type,
                ["d"] = body.data
            };
            Dispatch(packet.ToString(Formatting.None));
        }

        /// <summary>
        ///     Calls every registered handler on the thread pool. Exceptions are logged instead of being lost in an
        ///     unobserved task.
        /// </summary>
        private void RunHandlers(string name, Func<ClientHandler, Task> call)
        {
            ClientHandler[] handlers;
            lock (ClientHandlers)
            {
                handlers = ClientHandlers.ToArray();
            }

            foreach (ClientHandler handler in handlers)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await call(handler);
                    }
                    catch (Exception e)
                    {
                        _ = logger.WriteLog($"{handler.GetType().Name}.{name} failed: {e}", LogLevel.Error);
                    }
                });
            }
        }

        private void HandleReconnect()
        {
            _ = logger.WriteLog("Discord Reconnect");
            state.SetState(ClientState.Disconnected);
        }

        internal void HandleDisconnect(object? sender, WebSocketCloseStatus closeStatus)
        {
            int closeCode = (int)closeStatus;
            _ = logger.WriteLog($"HandleDisconnect close code {closeCode}", LogLevel.Debug);

            // Authentication failed, invalid shard, sharding required, invalid API version,
            // invalid intents, disallowed intents: reconnecting can never succeed.
            if (GatewayCloseCodes.IsFatal(closeCode))
            {
                _ = logger.WriteLog(
                    $"Discord closed the gateway with fatal code {closeCode} ({(GatewayCloseCode)closeCode}), not reconnecting",
                    LogLevel.Error);
                heartbeatCts.Cancel();
                runCts.Cancel();
                state.SetState(ClientState.Idle);
                return;
            }

            // Invalid sequence, session timed out: the session can't be resumed, identify again.
            if (GatewayCloseCodes.RequiresNewSession(closeCode))
            {
                session = new SessionData();
            }

            // The next Hello starts a new heartbeat
            heartbeatCts.Cancel();
            state.SetState(ClientState.Disconnected);
        }

        /// <summary>
        ///     Joins a voice channel with <paramref name="connection" />, which replaces (and stops) the guild's
        ///     previous one. Starts it, then asks Discord to join; when the bot is already in the channel the cached
        ///     session is passed on at once instead. CordSharp.Voice's <c>CreateVoice</c> calls this with a
        ///     <c>VoiceClient</c>.
        /// </summary>
        /// <param name="selfDeaf">Join deafened: Discord then sends no audio to the bot</param>
        /// <param name="forceRejoin">Ignore the cached voice session and ask Discord for a fresh one by leaving and rejoining.</param>
        public void JoinVoice(Channel channel, IVoiceConnection connection, bool selfDeaf = true,
            bool forceRejoin = false)
        {
            if (voiceClients.TryGetValue(channel.guild_id, out IVoiceConnection oldClient))
            {
                try
                {
                    oldClient.Stop();
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"Stopping old voice client failed: {e}", LogLevel.Warning);
                }
            }

            IVoiceConnection voiceClient = connection;
            voiceClient.Start(channel, CurrentUser.id);
            voiceClients[channel.guild_id] = voiceClient;

            bool connected = false;
            voiseList.TryGetValue((channel.guild_id, CurrentUser.id), out VoiceState voiceState);
            voiceServerList.TryGetValue(channel.guild_id, out VoiceServerUpdate voiceServer);

            if (voiceState != null)
            {
                connected = voiceState.channel_id.HasValue && voiceState.channel_id.Value == channel.id &&
                            voiceServer != null;
            }

            if (connected && !forceRejoin)
            {
                // Already in the channel: reuse the current session instead of waiting for events that won't come.
                voiceClient.VoiceStateUpdate(voiceState);
                voiceClient.VoiceServerUpdate(voiceServer);
                if (voiceState.self_deaf != selfDeaf)
                {
                    // Joined with the other deaf state before; only the flag changes, the session stays
                    SendVoiceStateUpdate(new VoiceConnect(channel.guild_id, channel.id, false, selfDeaf));
                }
            }
            else
            {
                voiceServerList.TryRemove(channel.guild_id, out _);
                if (forceRejoin && voiceState?.channel_id != null)
                {
                    SendVoiceStateUpdate(new VoiceConnect(channel.guild_id, null, false, selfDeaf));
                }

                SendVoiceStateUpdate(new VoiceConnect(channel.guild_id, channel.id, false, selfDeaf));
            }
        }

        private void HandleVoiceStateUpdate(VoiceState voiceState)
        {
            ulong guildid = voiceState.guild_id;
            if (voiceClients.TryGetValue(guildid, out IVoiceConnection voiceClient))
            {
                try
                {
                    voiceClient.VoiceStateUpdate(voiceState);
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"VoiceStateUpdate handling failed: {e}", LogLevel.Error);
                }
            }

            if (voiceState.user_id == CurrentUser?.id && voiceState.channel_id == null)
            {
                // The bot left voice, the cached voice server is no longer valid
                voiceServerList.TryRemove(guildid, out _);
            }

            voiseList.TryGetValue((voiceState.guild_id, voiceState.user_id.Value), out VoiceState old);
            HandleVoiceStateChanged(old, voiceState);
        }

        private void HandleVoiceServerUpdate(VoiceServerUpdate server)
        {
            ulong guildid = server.guild_id;

            if (!string.IsNullOrEmpty(server.endpoint))
            {
                // Cache so a reconnect while still in the channel can reuse the session (see CreateVoice)
                voiceServerList[guildid] = server;
            }

            if (voiceClients.TryGetValue(guildid, out IVoiceConnection voiceClient))
            {
                try
                {
                    voiceClient.VoiceServerUpdate(server);
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"VoiceServerUpdate handling failed: {e}", LogLevel.Error);
                }
            }
        }

        public void AddClientHandler(ClientHandler handler)
        {
            lock (ClientHandlers)
            {
                ClientHandlers.Add(handler);
            }
        }

        private bool SendHeartbeat()
        {
            _ = logger.WriteLog("SendHeartbeat  ", LogLevel.DebugSpam);
            GatewayPacketD<int?> packet = new();
            lastHeartbeat = DateTime.UtcNow;
            heartbeatAcked = false;
            packet.op = GatewayOpCode.Heartbeat;
            packet.d = session.sequence_number != -1 ? session.sequence_number : null;
            return Send(packet, true);
        }

        /// <returns>false when the client was stopped while waiting</returns>
        private bool TakeIdentifyTurn()
        {
            return identifyGate == null || identifyGate.WaitTurn(ShardId ?? 0, runCts.Token);
        }

        private void SendIdentify()
        {
            _ = logger.WriteLog("SendIdentify  ", LogLevel.Debug);
            GatewayPacketD<Identify> packet = new();
            packet.op = GatewayOpCode.Identify;

            Dictionary<string, string> properties = new();

            properties["os"] = Environment.OSVersion.ToString();
            properties["browser"] = "CordSharp";
            properties["device"] = "CordSharp";

            int[] shard = ShardId.HasValue && ShardCount.HasValue ? new[] { ShardId.Value, ShardCount.Value } : null;

            // Normally Connect took the turn before opening the socket. Identifies without a new connection (an
            // invalid session that can't be resumed) take it here.
            if (!identifyTurnTaken && !TakeIdentifyTurn())
            {
                return;
            }

            identifyTurnTaken = false;

            Presence presence = new();
            Identify id = new(token, properties, null, null, shard, presence, (int)Intents);

            packet.d = id;
            Send(packet, true);

            state.SetState(ClientState.Identify);
        }

        /// <summary>Sets the bot's status and, optionally, an activity (e.g. <see cref="Activity.CustomStatus" />)</summary>
        public bool SetPresence(StatusTypes status, Activity? activity = null)
        {
            _ = logger.WriteLog($"SendPresence {status} {activity?.name}", LogLevel.Debug);
            GatewayPacketD<Presence> presencePacket = new();
            presencePacket.op = GatewayOpCode.Presence_Update;

            presencePacket.s = session.sequence_number;
            presencePacket.d = new Presence(status, activity != null ? new List<Activity> { activity } : null);

            return Send(presencePacket);
        }

        private void SendResume()
        {
            _ = logger.WriteLog("SendResume", LogLevel.Debug);
            GatewayPacketD<Resume> resumePacket = new();
            resumePacket.op = GatewayOpCode.Resume;

            resumePacket.s = session.sequence_number;
            resumePacket.d = new Resume(token, session.session_id, session.sequence_number);

            state.SetState(ClientState.Resume);

            Send(resumePacket, true);
        }

        public void SendVoiceStateUpdate(VoiceConnect voiceConnect)
        {
            _ = logger.WriteLog(
                $"SendVoiceStateUpdate guild_id {voiceConnect.guild_id} channel_id {voiceConnect.channel_id}",
                LogLevel.Debug);
            GatewayPacketD<VoiceConnect> statePacket = new();
            statePacket.op = GatewayOpCode.Voice_State_Update;

            statePacket.s = session.sequence_number;
            statePacket.d = voiceConnect;

            Send(statePacket);
        }

        /// <summary>
        ///     Sends a gateway packet inside Discord's 120 per minute limit. Ordinary sends wait for a free slot;
        ///     priority sends (heartbeat, identify, resume) use the reserved slots and never wait.
        /// </summary>
        private bool Send<T>(GatewayPacketD<T> packet, bool priority = false)
        {
            CancellationToken token = cts.Token;
            if (!sendLimiter.Acquire(priority, token))
            {
                return false;
            }

            return discordGateway.SendPacket(packet, token);
        }

        /// <summary>
        ///     Asks Discord for guild members over the gateway (op 8). They arrive as GUILD_MEMBERS_CHUNK events, are
        ///     added to the member cache and passed to <see cref="ClientHandler.GuildMembersChunk" />. Cheaper than
        ///     REST for big guilds.
        /// </summary>
        /// <param name="query">Username prefix, "" with limit 0 for all members</param>
        /// <param name="userIds">Specific users instead of a query (max 100)</param>
        public bool RequestGuildMembers(ulong guildId, string query = "", int limit = 0, IEnumerable<ulong>? userIds = null,
            bool presences = false, string? nonce = null)
        {
            RequestGuildMembers request = new()
            {
                guild_id = guildId.ToString(),
                limit = limit,
                nonce = nonce,
                presences = presences ? true : null
            };
            if (userIds != null)
            {
                request.user_ids = userIds.Select(id => id.ToString()).ToList();
            }
            else
            {
                request.query = query ?? "";
            }

            return Send(new GatewayPacketD<RequestGuildMembers>
                { op = GatewayOpCode.Request_Guild_Members, d = request });
        }

        /// <summary>Asks for the soundboard sounds of guilds (op 31), answered with ClientHandler.SoundboardSounds</summary>
        public bool RequestSoundboardSounds(IEnumerable<ulong> guildIds)
        {
            return Send(new GatewayPacketD<RequestSoundboardSounds>
            {
                op = GatewayOpCode.Request_Soundboard_Sounds,
                d = new RequestSoundboardSounds { guild_ids = guildIds.Select(id => id.ToString()).ToList() }
            });
        }

        private void HandleHello(Hello hello)
        {
            _ = logger.WriteLog("Received Hello", LogLevel.Debug);

            if (state.state != ClientState.Connecting)
            {
                _ = logger.WriteLog("Unexpected Hello", LogLevel.Debug);
            }

            state.SetState(ClientState.Hello);

            if (hello == null || hello.heartbeat_interval <= 0)
            {
                _ = logger.WriteLog("Hello without heartbeat interval, reconnecting", LogLevel.Warning);
                discordGateway.Abort();
                state.SetState(ClientState.Disconnected);
                return;
            }

            heartbeat_interval = hello.heartbeat_interval;
            StartHeartbeat();

            // Identify/resume right away, the heartbeat runs on its own thread
            if (session.session_id != "")
            {
                SendResume();
            }
            else
            {
                SendIdentify();
            }
        }

        /// <summary>Starts a new heartbeat thread. The first beat is sent after heartbeat_interval * jitter, as Discord asks.</summary>
        private void StartHeartbeat()
        {
            heartbeatCts.Cancel();
            heartbeatCts = new CancellationTokenSource();
            heartbeatAcked = true;
            CancellationToken token = heartbeatCts.Token;
            int firstDelay = (int)(heartbeat_interval * Random.Shared.NextDouble());
            new Thread(() => HeartBeatThread(token, firstDelay)) { IsBackground = true, Name = "Discord heartbeat" }
                .Start();
        }

        private void HandleReady(Ready ready)
        {
            _ = logger.WriteLog("Received READY", LogLevel.Debug);
            state.SetState(ClientState.Ready);
            if (ready == null)
            {
                return;
            }

            session.resume_gateway = ready.resume_gateway_url;
            session.session_id = ready.session_id;
            CurrentUser = ready.user;

            RunHandlers(nameof(ClientHandler.Ready), h => h.Ready());
        }

        private void HandleResumed(Resumed resumed)
        {
            _ = logger.WriteLog("Received RESUMED", LogLevel.Debug);

            if (resumed?._trace != null)
            {
                _ = logger.WriteLog($"Resumed Missed {resumed._trace.Count} events");
            }

            state.SetState(ClientState.Ready);
            RunHandlers(nameof(ClientHandler.Resumed), h => h.Resumed());
        }

        /// <param name="resumable">Discord allows resuming the session, otherwise identify again</param>
        private void HandleInvalidSession(bool resumable)
        {
            _ = logger.WriteLog("Received Invalid_Session", LogLevel.Debug);

            // Discord requires a random 1-5 second wait before resuming or identifying again
            Thread.Sleep(Random.Shared.Next(1000, 5001));

            if (resumable)
            {
                SendResume();
            }
            else
            {
                session = new SessionData();
                SendIdentify();
            }
        }

        private void Connect()
        {
            if (state.state == ClientState.Starting || state.state == ClientState.Disconnected)
            {
                Uri uriToConnect = gatewayUri;
                if ((DateTime.Now - lastconnect).TotalSeconds < 30)
                {
                    Thread.Sleep(new TimeSpan(0, 0, 30));
                }

                lastconnect = DateTime.Now;

                if (session.resume_gateway != "")
                {
                    uriToConnect = new Uri($"{session.resume_gateway}?v={DiscordConstants.ApiVersion}&encoding=json");
                }

                // This connection will identify: wait for the quota and the shard's concurrency bucket before
                // opening the socket, so it doesn't sit idle after Hello
                identifyTurnTaken = session.session_id == "" && TakeIdentifyTurn();
                if (runCts.IsCancellationRequested)
                {
                    return;
                }

                if (UseCompression)
                {
                    uriToConnect = new Uri($"{uriToConnect}&compress=zlib-stream");
                }

                // A new connection is a new zlib stream
                decoder?.Dispose();
                decoder = UseCompression ? new ZlibStreamDecoder() : null;
                sendLimiter.Reset();

                cts = new CancellationTokenSource();
                try
                {
                    state.SetState(ClientState.Connecting);
                    discordGateway.Connect(uriToConnect, cts.Token);
                }
                catch (Exception e)
                {
                    state.SetState(ClientState.Disconnected);
                    _ = logger.WriteLog($"connect failed with:\n {e}");
                    Thread.Sleep(new TimeSpan(0, 0, 10));
                }
            }
        }

        private void HeartBeatThread(CancellationToken heartbeatCt, int firstDelay)
        {
            _ = logger.WriteLog($"Heartbeat Start interval {heartbeat_interval} first in {firstDelay} ms", LogLevel.Debug);

            // Sleeps wake up on cancel, so Stop and reconnects end this thread right away
            int delay = firstDelay;
            while (!heartbeatCt.WaitHandle.WaitOne(Math.Max(delay, 0)))
            {
                if (!CheckHeartbeatAcked() || !SendHeartbeat())
                {
                    break;
                }

                // Measured from the last heartbeat, which may have been a server requested one (op 1)
                delay = (int)(heartbeat_interval - (DateTime.UtcNow - lastHeartbeat).TotalMilliseconds);
            }

            _ = logger.WriteLog($"Heartbeat Stop isCancel {heartbeatCt.IsCancellationRequested}", LogLevel.Debug);
        }

        /// <summary>
        ///     Called when the next heartbeat is due. If the last one was never ACKed the connection is a zombie: drop
        ///     it without a clean close so the session can be resumed, and let the gateway thread reconnect.
        /// </summary>
        /// <returns>false when the connection was dropped</returns>
        internal bool CheckHeartbeatAcked()
        {
            if (heartbeatAcked)
            {
                return true;
            }

            _ = logger.WriteLog("No heartbeat ACK since the last heartbeat, reconnecting", LogLevel.Warning);
            discordGateway.Abort();
            state.SetState(ClientState.Disconnected);
            return false;
        }

        private void HandleHeartbeatAck()
        {
            _ = logger.WriteLog("Received Heartbeat_ACK", LogLevel.DebugSpam);
            heartbeatAcked = true;
        }

        /// <summary>Discord can ask for a heartbeat right away (op 1)</summary>
        private void HandleHeartbeatRequest()
        {
            _ = logger.WriteLog("Discord requested a heartbeat", LogLevel.Debug);
            SendHeartbeat();
        }

        public VoiceState GetVoiceState(ulong guild_id, ulong user_id)
        {
            voiseList.TryGetValue((guild_id, user_id), out VoiceState state);
            return state;
        }

        private (GatewayOpCode, DiscordEventTypes) GetOpCode(string data, out string eventName)
        {
            GatewayPacket packet = null;
            eventName = null;
            try
            {
                packet = JsonConvert.DeserializeObject<GatewayPacket>(data);

                if (packet != null)
                {
                    // Only dispatches carry a sequence. Heartbeat ACK, Hello, etc. have s == null and must not reset it,
                    // or heartbeats and resumes would send a lost sequence.
                    if (packet.s != null)
                    {
                        session.sequence_number = packet.s.Value;
                    }
                    DiscordEventTypes parsedType = DiscordEventTypes.UNKNOWN;
                    eventName = packet.t;
                    if (packet.t != null)
                    {
                        bool success = Enum.TryParse(packet.t, out parsedType);
                        if (!success)
                        {
                            _ = logger.WriteLog($"Unknown event type: {packet.t}", LogLevel.Debug);
                            parsedType = DiscordEventTypes.UNKNOWN;
                        }
                    }

                    return (packet.op, parsedType);
                }
            }
            catch
            {
                _ = logger.WriteLog($"Cannot convert: {data}");
            }

            return (GatewayOpCode.Unknown, DiscordEventTypes.UNKNOWN);
        }

        private void GateWayThread(object istate)
        {
            CancellationToken ct = (CancellationToken)istate;
            while (!ct.IsCancellationRequested)
            {
                Connect();

                byte[] buffer = discordGateway.Receive(ct).GetAwaiter().GetResult();

                if (ct.IsCancellationRequested)
                {
                    break;
                }

                string ev = null;
                if (buffer != null)
                {
                    if (decoder != null)
                    {
                        try
                        {
                            ev = decoder.Decode(buffer);
                        }
                        catch (Exception e)
                        {
                            _ = logger.WriteLog($"Decompressing a gateway message failed, reconnecting: {e.Message}",
                                LogLevel.Warning);
                            discordGateway.Abort();
                            state.SetState(ClientState.Disconnected);
                            continue;
                        }

                        if (ev == null)
                        {
                            // Part of a payload, the rest comes in the next message
                            continue;
                        }
                    }
                    else
                    {
                        ev = Encoding.UTF8.GetString(buffer);
                    }
                }

                if (string.IsNullOrEmpty(ev))
                {
                    _ = logger.WriteLog("Received empty event", LogLevel.Debug);
                    state.SetState(ClientState.Disconnected);
                    continue;
                }

                Receive(ev);
            }
        }

        /// <summary>One gateway message off the socket: <see cref="RawGatewayReceived" />, then <see cref="Dispatch" /></summary>
        internal void Receive(string ev)
        {
            if (RawGatewayReceived != null)
            {
                try
                {
                    RawGatewayReceived(ev);
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"RawGatewayReceived failed: {e}", LogLevel.Error);
                }
            }

            Dispatch(ev);
        }

        /// <summary>Handles one gateway message (JSON text): updates the sequence and runs the opcode/event handler.</summary>
        internal void Dispatch(string ev)
        {
            (GatewayOpCode, DiscordEventTypes) ty = GetOpCode(ev, out string eventName);
            bool success =
                gatewayOpCodeHandlers.TryGetValue(ty, out Action<string> handler);
            if (success)
            {
                try
                {
                    handler(ev);
                }
                catch (Exception e)
                {
                    // A payload that doesn't parse must not kill the gateway thread
                    _ = logger.WriteLog($"Handling {ty.Item1} {eventName ?? ty.Item2.ToString()} failed: {e}",
                        LogLevel.Error);
                }
            }
            else
            {
                _ = logger.WriteLog($"No handler for {ty.Item1} {eventName ?? ty.Item2.ToString()}", LogLevel.Debug);
                if (ty.Item1 == GatewayOpCode.Dispatch && eventName != null)
                {
                    RunHandlers(nameof(ClientHandler.UnhandledEvent), h => h.UnhandledEvent(eventName, ev));
                }
            }
        }

        public Channel GetCachedChannel(ulong id)
        {
            foreach (GuildCreate? guild in guilds)
            {
                Channel channel = guild.channels?.FirstOrDefault(c => c.id == id);
                if (channel != null)
                {
                    channel.guild_id = guild.id;
                    return channel;
                }

                Channel thread = guild.threads?.FirstOrDefault(c => c.id == id);
                if (thread != null)
                {
                    thread.guild_id = guild.id;
                    return thread;
                }
            }

            return null;
        }

        public GuildCreate GetCachedGuild(ulong id)
        {
            return guilds.FirstOrDefault(x => x.id == id);
        }

        /// <summary>The member from the cache, fetched from Discord when it isn't cached or has no nickname</summary>
        public async Task<GuildMember> GetMemberAsync(ulong guild_id, ulong user_id)
        {
            GuildMember member = (await GetMembersAsync(guild_id)).Find(x => x?.user?.id == user_id);
            if (!string.IsNullOrWhiteSpace(member?.nick))
            {
                return member;
            }

            GuildMember fetchedMember = await discordRest.GetGuildMemberAsync(guild_id, user_id);
            if (fetchedMember?.user != null)
            {
                fetchedMember.guild_id = guild_id;
                UpdateMembers(list =>
                {
                    list.RemoveAll(x => x?.guild_id == guild_id && x.user?.id == user_id);
                    list.Add(fetchedMember);
                });
                return fetchedMember;
            }

            return member;
        }

        /// <summary>The guild's members from the cache, all of them are fetched from Discord when none are cached</summary>
        public async Task<List<GuildMember>> GetMembersAsync(ulong guild_id)
        {
            List<GuildMember> tempmembers = members.Where(x => x?.guild_id == guild_id).ToList();

            if (tempmembers.Count == 0)
            {
                List<GuildMember>? newmembers = await discordRest.GetAllGuildMembersAsync(guild_id);

                if (newmembers != null)
                {
                    foreach (GuildMember? member in newmembers)
                    {
                        member.guild_id = guild_id;
                    }

                    UpdateMembers(list =>
                    {
                        list.RemoveAll(x => x?.guild_id == guild_id);
                        list.AddRange(newmembers);
                    });
                }

                tempmembers = members.Where(x => x?.guild_id == guild_id).ToList();
            }

            return tempmembers;
        }

        public User GetUser(ulong user_id)
        {
            GuildMember member = members.FirstOrDefault(x => x?.user?.id == user_id);
            return member?.user;
        }

        /// <summary>Connects in the background and returns at once. <see cref="StartAsync" /> waits for READY.</summary>
        public void Start()
        {
            started = true;
            session = new SessionData();
            runCts = new CancellationTokenSource();
            state.SetState(ClientState.Starting);
            CancellationToken runToken = runCts.Token;
            TaskCompletionSource stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
            gatewayStopped = stopped.Task;
            // A dedicated thread: the loop runs for the lifetime of the client and would hold a pool thread forever
            new Thread(() =>
            {
                try
                {
                    GateWayThread(runToken);
                }
                finally
                {
                    stopped.TrySetResult();
                }
            }) { IsBackground = true, Name = "Discord gateway" }.Start();
        }

        // Completes when the gateway thread of the last Start has ended
        private Task gatewayStopped = Task.CompletedTask;

        // Between Start and Stop
        private volatile bool started;

        /// <summary>
        ///     Connects and waits until the session is READY (guilds then arrive as <see cref="ClientHandler.JoinedGuild" />).
        ///     Throws when Discord refuses the connection for good (bad token, disallowed intents); cancelling stops the client.
        /// </summary>
        public async Task StartAsync(CancellationToken ct = default)
        {
            TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Action<ClientState, ClientState> watch = (_, now) =>
            {
                if (now == ClientState.Ready)
                {
                    ready.TrySetResult();
                }
                else if (now == ClientState.Idle)
                {
                    ready.TrySetException(new InvalidOperationException(
                        "Discord closed the gateway with a fatal code (see the log): the client will not connect"));
                }
            };
            state.Changed += watch;
            try
            {
                Start();
                await using (ct.Register(() => ready.TrySetCanceled(ct)))
                {
                    try
                    {
                        await ready.Task;
                    }
                    catch (OperationCanceledException)
                    {
                        await StopAsync();
                        throw;
                    }
                }
            }
            finally
            {
                state.Changed -= watch;
            }
        }

        /// <summary>Disconnects, leaves voice and waits (up to <paramref name="timeout" />, 5 s by default) for the gateway thread to end</summary>
        public async Task StopAsync(TimeSpan? timeout = null)
        {
            Stop();
            await Task.WhenAny(gatewayStopped, Task.Delay(timeout ?? TimeSpan.FromSeconds(5)));
        }

        /// <summary>Same as <see cref="StopAsync" /> when the client was started</summary>
        public async ValueTask DisposeAsync()
        {
            if (started)
            {
                await StopAsync();
            }

            GC.SuppressFinalize(this);
        }

        public void Stop()
        {
            started = false;
            heartbeatCts.Cancel();
            SetPresence(StatusTypes.offline);

            foreach (KeyValuePair<ulong, IVoiceConnection> voiceClient in voiceClients)
            {
                voiceClient.Value.Stop();
                voiceClients.TryRemove(voiceClient.Key, out _);
            }

            // Cancel the gateway loop before closing, otherwise the close is seen as a disconnect and it reconnects
            runCts.Cancel();
            discordGateway.Disconnect(cts.Token);
            cts.Cancel();
        }

        public Role GetCachedRole(ulong roleId)
        {
            foreach (GuildCreate? guild in guilds)
            {
                Role role = guild.roles?.FirstOrDefault(r => r.id == roleId);
                if (role != null)
                {
                    return role;
                }
            }

            return null;
        }

        /// <summary>The message from the cache, fetched from Discord when it isn't cached</summary>
        public async Task<Message> GetMessageAsync(ulong channel_id, ulong message_id)
        {
            Message message = messages.FirstOrDefault(x => x.id == message_id && x.channel_id == channel_id);

            if (message == null && channel_id != 0 && message_id != 0)
            {
                DiscordResponse<Message> fetched = await discordRest.GetMessageAsync(channel_id, message_id);
                message = fetched.Value;
                if (message != null)
                {
                    messages.Add(message);
                }
            }

            return message;
        }

        /// <summary>
        ///     The cached messages of the channel that match, or when none are cached, the matching ones among the last
        ///     50 from Discord. Null when Discord did not answer.
        /// </summary>
        public async Task<List<Message>> GetMessagesAsync(ulong channel_id, Predicate<Message> predicate)
        {
            List<Message> outmessages = messages.FindAll(message =>
                message != null && message.channel_id == channel_id && predicate(message)).ToList();

            if (outmessages.Count > 0)
            {
                return outmessages;
            }

            List<Message> fetchedMessages = (await discordRest.GetMessagesAsync(channel_id)).Value;
            if (fetchedMessages == null)
            {
                return null;
            }

            return fetchedMessages.FindAll(message =>
                message != null && message.channel_id == channel_id && predicate(message));
        }

        // ---- Cache updates of the dispatch events, true runs the handlers ----

        /// <summary>MESSAGE_CREATE and MESSAGE_UPDATE, an update replaces the cached message</summary>
        private bool CacheMessage(Message message)
        {
            messages.RemoveAll(x => x.id == message.id && x.channel_id == message.channel_id);
            messages.Add(message);
            return true;
        }

        private bool RemoveMessages(ulong channelId, Predicate<ulong> deleted)
        {
            messages.RemoveAll(x => x.channel_id == channelId && x.id.HasValue && deleted(x.id.Value));
            return true;
        }

        /// <summary>Only a guild the client did not know yet is a join, the handlers skip reconnects</summary>
        private bool CacheGuildCreate(GuildCreate guild)
        {
            _ = logger.WriteLog($"Guild {guild.name} connected", LogLevel.Debug);

            guild.channels ??= new List<Channel>();
            guild.threads ??= new List<Channel>();
            guild.roles ??= new List<Role>();

            bool known = false;
            UpdateGuilds(list =>
            {
                known = list.RemoveAll(x => x.id == guild.id) > 0;
                list.Add(guild);
            });

            if (known)
            {
                _ = logger.WriteLog($"Replaced old instance of {guild.name}", LogLevel.Debug);
            }

            foreach (VoiceState state in guild.voice_states ?? Array.Empty<VoiceState>())
            {
                voiseList[(guild.id, state.user_id.Value)] = state;
            }

            return !known;
        }

        /// <summary>GUILD_UPDATE has the guild fields only, keeps what only GUILD_CREATE sends</summary>
        private bool CacheGuildUpdate(GuildCreate update)
        {
            UpdateGuilds(list =>
            {
                int index = list.FindIndex(x => x.id == update.id);
                if (index < 0)
                {
                    return;
                }

                GuildCreate old = list[index];
                update.channels = old.channels;
                update.threads = old.threads;
                update.members = old.members;
                update.voice_states = old.voice_states;
                update.presences = old.presences;
                update.joined_at = old.joined_at;
                update.large = old.large;
                update.member_count = old.member_count;
                update.unavailable = old.unavailable;
                update.roles ??= old.roles;
                update.emojis ??= old.emojis;
                update.stickers ??= old.stickers;
                list[index] = update;
            });
            return true;
        }

        /// <summary>An outage also deletes the guild, only a delete without unavailable means the bot left</summary>
        private bool CacheGuildDelete(GuildUnavailable guild)
        {
            UpdateGuilds(list => list.RemoveAll(x => guild.id == x.id));
            return guild.unavailable == null;
        }

        private bool CacheMemberAdd(GuildMember member)
        {
            if (member.user == null)
            {
                return false;
            }

            UpdateMembers(list =>
            {
                // Only add to a guild that is already cached. GetUsers fetches the whole guild when it has no
                // members cached, so adding one here would make it think the guild is loaded.
                if (list.Exists(x => x?.guild_id == member.guild_id))
                {
                    list.RemoveAll(x => x?.guild_id == member.guild_id && x.user?.id == member.user.id);
                    list.Add(member);
                }
            });
            return true;
        }

        private bool CacheMemberUpdate(GuildMember member)
        {
            // Only refresh members that are already cached, the update can be partial
            UpdateMembers(list =>
            {
                if (list.RemoveAll(x => x?.guild_id == member.guild_id && x.user?.id == member.user?.id) > 0)
                {
                    list.Add(member);
                }
            });
            return true;
        }

        private bool CacheMemberRemove(GuildMember member)
        {
            if (member.user == null)
            {
                return false;
            }

            UpdateMembers(list =>
                list.RemoveAll(x => x?.guild_id == member.guild_id && x.user?.id == member.user.id));
            return true;
        }

        private bool CacheMembersChunk(GuildMembersChunk chunk)
        {
            List<GuildMember> received = chunk.members?.Where(m => m?.user != null).ToList() ?? new List<GuildMember>();
            foreach (GuildMember member in received)
            {
                member.guild_id = chunk.guild_id;
            }

            UpdateMembers(list =>
            {
                HashSet<ulong> ids = received.Select(m => m.user.id).ToHashSet();
                list.RemoveAll(x => x?.guild_id == chunk.guild_id && x.user != null && ids.Contains(x.user.id));
                list.AddRange(received);
            });
            return true;
        }

        private bool CacheUser(User user)
        {
            if (CurrentUser == null || CurrentUser.id == user.id)
            {
                CurrentUser = user;
            }

            return true;
        }

        /// <summary>GUILD_ROLE_CREATE and GUILD_ROLE_UPDATE, both replace the role by id</summary>
        private bool CacheRole(RoleUpdate update)
        {
            if (update.role == null)
            {
                return false;
            }

            // Copy-on-write, see cacheLock
            return PatchGuild(update.guild_id, guild =>
            {
                List<Role> roles = guild.roles?.Where(x => x.id != update.role.id).ToList() ?? new List<Role>();
                roles.Add(update.role);
                guild.roles = roles;
            });
        }

        private bool CacheRoleDelete(RoleDelete delete)
        {
            return PatchGuild(delete.guild_id, guild =>
            {
                if (guild.roles != null)
                {
                    guild.roles = guild.roles.Where(x => x.id != delete.role_id).ToList();
                }
            });
        }

        /// <summary>Channel and thread create, update and delete, all replace or remove the channel by id</summary>
        private bool CacheChannel(Channel channel, bool isThread, bool isDelete)
        {
            // Copy-on-write, see cacheLock. DM channels have no guild and are not cached
            return PatchGuild(channel.guild_id, guild =>
            {
                List<Channel> current = (isThread ? guild.threads : guild.channels) ?? new List<Channel>();
                List<Channel> updated = current.Where(x => x.id != channel.id).ToList();
                if (!isDelete)
                {
                    updated.Add(channel);
                }

                if (isThread)
                {
                    guild.threads = updated;
                }
                else
                {
                    guild.channels = updated;
                }
            });
        }

        /// <summary>The sync replaces all active threads of the listed parent channels (all channels when null)</summary>
        private bool CacheThreadListSync(ThreadListSync sync)
        {
            return PatchGuild(sync.guild_id, guild =>
            {
                List<Channel> threads = (guild.threads ?? new List<Channel>()).Where(t =>
                        sync.channel_ids != null &&
                        (t.parent_id == null || !sync.channel_ids.Contains(t.parent_id.Value)))
                    .ToList();
                threads.AddRange(sync.threads ?? new List<Channel>());
                guild.threads = threads;
            });
        }

        private void HandleVoiceStateChanged(VoiceState old, VoiceState @new)
        {
            if (old != null)
            {
                voiseList.TryRemove((old.guild_id, old.user_id.Value), out _);
            }

            if (@new != null)
            {
                voiseList[(@new.guild_id, @new.user_id.Value)] = @new;
            }

            RunHandlers(nameof(ClientHandler.UserVoiceStateUpdated), h => h.UserVoiceStateUpdated(old, @new));
        }
    }
}
