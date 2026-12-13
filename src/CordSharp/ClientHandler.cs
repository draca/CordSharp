using System.Threading.Tasks;
using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json.Linq;

namespace CordSharp
{
    public abstract class ClientHandler
    {
        public virtual async Task Ready()
        {
        }

        public virtual async Task MessageReceived(Message message)
        {
        }

        public virtual async Task MessageUpdated(Message message)
        {
        }

        public virtual async Task InteractionReceived(Interaction interaction)
        {
        }

        public virtual async Task MessageDeleted(MessageDelete messageDelete)
        {
        }

        public virtual async Task ReactionAdded(MessageReactionAdd messageReactionAdd)
        {
        }

        public virtual async Task ReactionRemoved(MessageReactionRemove messageReactionRemove)
        {
        }

        public virtual async Task JoinedGuild(GuildCreate guildCreate)
        {
        }

        public virtual async Task LeftGuild(GuildUnavailable guildCreate)
        {
        }

        public virtual async Task GuildMemberUpdated(GuildMember guildMember)
        {
        }

        public virtual async Task GuildScheduledEventCreated(GuildScheduledEvent guildScheduledEvent)
        {
        }

        public virtual async Task GuildScheduledEventCancelled(GuildScheduledEvent guildScheduledEvent)
        {
        }

        public virtual async Task GuildScheduledEventUpdated(GuildScheduledEvent guildScheduledEvent)
        {
        }

        public virtual async Task GuildScheduledEventUserAdd(GuildScheduledEventUser guildScheduledEventUser)
        {
        }

        public virtual async Task GuildScheduledEventUserRemove(GuildScheduledEventUser guildScheduledEventUser)
        {
        }

        public virtual async Task UserLeft(GuildMember member)
        {
        }

        public virtual async Task UserJoined(GuildMember member)
        {
        }

        public virtual async Task UserVoiceStateUpdated(VoiceState old, VoiceState @new)
        {
        }

        // ------------------------------------------------------------ Connection

        /// <summary>The session was resumed after a reconnect, events missed in between were replayed</summary>
        public virtual Task Resumed() => Task.CompletedTask;

        /// <summary>A dispatch event this library has no handler for. <paramref name="json" /> is the whole packet.</summary>
        public virtual Task UnhandledEvent(string type, string json) => Task.CompletedTask;

        // ------------------------------------------------------------ Guild

        /// <summary>Guild settings changed. The cache is already updated.</summary>
        public virtual Task GuildUpdated(GuildCreate guild) => Task.CompletedTask;

        public virtual Task GuildBanAdded(GuildBanEvent ban) => Task.CompletedTask;
        public virtual Task GuildBanRemoved(GuildBanEvent ban) => Task.CompletedTask;
        public virtual Task GuildEmojisUpdated(GuildEmojisUpdate update) => Task.CompletedTask;
        public virtual Task GuildStickersUpdated(GuildStickersUpdate update) => Task.CompletedTask;
        public virtual Task GuildIntegrationsUpdated(GuildChannelEvent update) => Task.CompletedTask;

        /// <summary>Needs the VIEW_AUDIT_LOG permission</summary>
        public virtual Task AuditLogEntryCreated(AuditLogEntry entry) => Task.CompletedTask;

        /// <summary>Members requested with DiscordClient.RequestGuildMembers. They are added to the cache first.</summary>
        public virtual Task GuildMembersChunk(GuildMembersChunk chunk) => Task.CompletedTask;

        public virtual Task RoleCreated(RoleUpdate role) => Task.CompletedTask;
        public virtual Task RoleUpdated(RoleUpdate role) => Task.CompletedTask;
        public virtual Task RoleDeleted(RoleDelete role) => Task.CompletedTask;

        public virtual Task SoundboardSoundCreated(SoundboardSound sound) => Task.CompletedTask;
        public virtual Task SoundboardSoundUpdated(SoundboardSound sound) => Task.CompletedTask;
        public virtual Task SoundboardSoundDeleted(SoundboardSoundDelete sound) => Task.CompletedTask;
        public virtual Task SoundboardSoundsUpdated(SoundboardSoundsEvent sounds) => Task.CompletedTask;

        /// <summary>The answer to DiscordClient.RequestSoundboardSounds</summary>
        public virtual Task SoundboardSounds(SoundboardSoundsEvent sounds) => Task.CompletedTask;

        // ------------------------------------------------------------ Channels and threads

        public virtual Task ChannelCreated(Channel channel) => Task.CompletedTask;
        public virtual Task ChannelUpdated(Channel channel) => Task.CompletedTask;
        public virtual Task ChannelDeleted(Channel channel) => Task.CompletedTask;
        public virtual Task ChannelPinsUpdated(ChannelPinsUpdate update) => Task.CompletedTask;
        public virtual Task ThreadCreated(Channel thread) => Task.CompletedTask;
        public virtual Task ThreadUpdated(Channel thread) => Task.CompletedTask;
        public virtual Task ThreadDeleted(Channel thread) => Task.CompletedTask;
        public virtual Task ThreadListSynced(ThreadListSync sync) => Task.CompletedTask;

        /// <summary>The bot's own thread member changed</summary>
        public virtual Task ThreadMemberUpdated(ThreadMember member) => Task.CompletedTask;

        public virtual Task ThreadMembersUpdated(ThreadMembersUpdate update) => Task.CompletedTask;
        public virtual Task StageInstanceCreated(StageInstance stage) => Task.CompletedTask;
        public virtual Task StageInstanceUpdated(StageInstance stage) => Task.CompletedTask;
        public virtual Task StageInstanceDeleted(StageInstance stage) => Task.CompletedTask;
        public virtual Task VoiceChannelEffectSent(VoiceChannelEffect effect) => Task.CompletedTask;

        /// <summary>A voice channel's status text changed (undocumented event)</summary>
        public virtual Task VoiceChannelStatusUpdated(VoiceChannelStatusUpdate update) => Task.CompletedTask;

        /// <summary>A call started in a voice channel, or the channel emptied (undocumented event)</summary>
        public virtual Task VoiceChannelStartTimeUpdated(VoiceChannelStartTimeUpdate update) => Task.CompletedTask;

        // ------------------------------------------------------------ Messages

        public virtual Task MessagesBulkDeleted(MessageDeleteBulk deleted) => Task.CompletedTask;
        public virtual Task ReactionsCleared(MessageReactionClear clear) => Task.CompletedTask;
        public virtual Task ReactionEmojiCleared(MessageReactionClear clear) => Task.CompletedTask;
        public virtual Task PollVoteAdded(PollVote vote) => Task.CompletedTask;
        public virtual Task PollVoteRemoved(PollVote vote) => Task.CompletedTask;
        public virtual Task TypingStarted(TypingStart typing) => Task.CompletedTask;

        // ------------------------------------------------------------ Other

        public virtual Task InviteCreated(InviteEvent invite) => Task.CompletedTask;
        public virtual Task InviteDeleted(InviteEvent invite) => Task.CompletedTask;
        public virtual Task WebhooksUpdated(GuildChannelEvent update) => Task.CompletedTask;
        public virtual Task IntegrationCreated(JObject integration) => Task.CompletedTask;
        public virtual Task IntegrationUpdated(JObject integration) => Task.CompletedTask;
        public virtual Task IntegrationDeleted(JObject integration) => Task.CompletedTask;
        public virtual Task ApplicationCommandPermissionsUpdated(GuildApplicationCommandPermissions permissions) => Task.CompletedTask;
        public virtual Task AutoModerationRuleCreated(AutoModerationRule rule) => Task.CompletedTask;
        public virtual Task AutoModerationRuleUpdated(AutoModerationRule rule) => Task.CompletedTask;
        public virtual Task AutoModerationRuleDeleted(AutoModerationRule rule) => Task.CompletedTask;
        public virtual Task AutoModerationActionExecuted(AutoModerationActionExecution execution) => Task.CompletedTask;
        public virtual Task EntitlementCreated(Entitlement entitlement) => Task.CompletedTask;
        public virtual Task EntitlementUpdated(Entitlement entitlement) => Task.CompletedTask;
        public virtual Task EntitlementDeleted(Entitlement entitlement) => Task.CompletedTask;

        // ------------------------------------------------------------ Webhook events (HTTP only, see DiscordHttpReceiver)

        /// <summary>Someone added the app to a guild or their account</summary>
        public virtual Task ApplicationAuthorized(ApplicationAuthorized authorized) => Task.CompletedTask;

        /// <summary>A user removed the app from their account</summary>
        public virtual Task ApplicationDeauthorized(ApplicationDeauthorized deauthorized) => Task.CompletedTask;

        /// <summary>The bot's own user changed. DiscordClient.CurrentUser is already updated.</summary>
        public virtual Task UserUpdated(User user) => Task.CompletedTask;

        /// <summary>Only arrives when the GUILD_PRESENCES intent is enabled</summary>
        public virtual Task PresenceUpdated(PresenceUpdate presence) => Task.CompletedTask;
    }
}