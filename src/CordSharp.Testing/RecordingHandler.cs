using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json.Linq;

namespace CordSharp.Testing;

/// <summary>
///     Records every <see cref="ClientHandler" /> callback with its argument (a tuple for two, the event type for
///     <see cref="ClientHandler.UnhandledEvent" />), so tests can wait for the fire-and-forget dispatch.
/// </summary>
public sealed class RecordingHandler : ClientHandler
{
    private readonly object gate = new();
    private readonly List<(string Name, object? Arg)> calls = new();
    private TaskCompletionSource signal = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public IReadOnlyList<(string Name, object? Arg)> Calls
    {
        get
        {
            lock (gate)
            {
                return calls.ToList();
            }
        }
    }

    private Task Record(string name, object? arg)
    {
        lock (gate)
        {
            calls.Add((name, arg));
            signal.TrySetResult();
        }

        return Task.CompletedTask;
    }

    /// <summary>Waits until a callback named <paramref name="name" /> arrived, or fails after 5 seconds.</summary>
    public Task<object?> WaitFor(string name)
    {
        return WaitFor(name, _ => true);
    }

    /// <summary>
    ///     Waits until a callback named <paramref name="name" /> arrived whose argument matches, or fails after 5 seconds.
    ///     Handlers run concurrently, so with two events of one kind the order of the calls is not the dispatch order.
    /// </summary>
    public async Task<object?> WaitFor(string name, Func<object?, bool> match)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (true)
        {
            Task wait;
            lock (gate)
            {
                (string Name, object? Arg) hit = calls.FirstOrDefault(c => c.Name == name && match(c.Arg));
                if (hit.Name != null)
                {
                    return hit.Arg;
                }

                signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                wait = signal.Task;
            }

            TimeSpan left = deadline - DateTime.UtcNow;
            if (left <= TimeSpan.Zero || await Task.WhenAny(wait, Task.Delay(left)) != wait)
            {
                throw new TimeoutException($"{name} was not called, got: {string.Join(", ", Calls.Select(c => c.Name))}");
            }
        }
    }

    public override Task Ready() => Record(nameof(Ready), null);
    public override Task MessageReceived(Message message) => Record(nameof(MessageReceived), message);
    public override Task MessageUpdated(Message message) => Record(nameof(MessageUpdated), message);
    public override Task InteractionReceived(Interaction interaction) => Record(nameof(InteractionReceived), interaction);
    public override Task MessageDeleted(MessageDelete messageDelete) => Record(nameof(MessageDeleted), messageDelete);
    public override Task ReactionAdded(MessageReactionAdd messageReactionAdd) => Record(nameof(ReactionAdded), messageReactionAdd);
    public override Task ReactionRemoved(MessageReactionRemove messageReactionRemove) => Record(nameof(ReactionRemoved), messageReactionRemove);
    public override Task JoinedGuild(GuildCreate guildCreate) => Record(nameof(JoinedGuild), guildCreate);
    public override Task LeftGuild(GuildUnavailable guildCreate) => Record(nameof(LeftGuild), guildCreate);
    public override Task GuildMemberUpdated(GuildMember guildMember) => Record(nameof(GuildMemberUpdated), guildMember);
    public override Task GuildScheduledEventCreated(GuildScheduledEvent guildScheduledEvent) => Record(nameof(GuildScheduledEventCreated), guildScheduledEvent);
    public override Task GuildScheduledEventCancelled(GuildScheduledEvent guildScheduledEvent) => Record(nameof(GuildScheduledEventCancelled), guildScheduledEvent);
    public override Task GuildScheduledEventUpdated(GuildScheduledEvent guildScheduledEvent) => Record(nameof(GuildScheduledEventUpdated), guildScheduledEvent);
    public override Task GuildScheduledEventUserAdd(GuildScheduledEventUser guildScheduledEventUser) => Record(nameof(GuildScheduledEventUserAdd), guildScheduledEventUser);
    public override Task GuildScheduledEventUserRemove(GuildScheduledEventUser guildScheduledEventUser) => Record(nameof(GuildScheduledEventUserRemove), guildScheduledEventUser);
    public override Task UserLeft(GuildMember member) => Record(nameof(UserLeft), member);
    public override Task UserJoined(GuildMember member) => Record(nameof(UserJoined), member);
    public override Task UserVoiceStateUpdated(VoiceState old, VoiceState @new) => Record(nameof(UserVoiceStateUpdated), (old, @new));
    public override Task Resumed() => Record(nameof(Resumed), null);
    public override Task UnhandledEvent(string type, string json) => Record(nameof(UnhandledEvent), type);
    public override Task GuildUpdated(GuildCreate guild) => Record(nameof(GuildUpdated), guild);
    public override Task GuildBanAdded(GuildBanEvent ban) => Record(nameof(GuildBanAdded), ban);
    public override Task GuildBanRemoved(GuildBanEvent ban) => Record(nameof(GuildBanRemoved), ban);
    public override Task GuildEmojisUpdated(GuildEmojisUpdate update) => Record(nameof(GuildEmojisUpdated), update);
    public override Task GuildStickersUpdated(GuildStickersUpdate update) => Record(nameof(GuildStickersUpdated), update);
    public override Task GuildIntegrationsUpdated(GuildChannelEvent update) => Record(nameof(GuildIntegrationsUpdated), update);
    public override Task AuditLogEntryCreated(AuditLogEntry entry) => Record(nameof(AuditLogEntryCreated), entry);
    public override Task GuildMembersChunk(GuildMembersChunk chunk) => Record(nameof(GuildMembersChunk), chunk);
    public override Task RoleCreated(RoleUpdate role) => Record(nameof(RoleCreated), role);
    public override Task RoleUpdated(RoleUpdate role) => Record(nameof(RoleUpdated), role);
    public override Task RoleDeleted(RoleDelete role) => Record(nameof(RoleDeleted), role);
    public override Task SoundboardSoundCreated(SoundboardSound sound) => Record(nameof(SoundboardSoundCreated), sound);
    public override Task SoundboardSoundUpdated(SoundboardSound sound) => Record(nameof(SoundboardSoundUpdated), sound);
    public override Task SoundboardSoundDeleted(SoundboardSoundDelete sound) => Record(nameof(SoundboardSoundDeleted), sound);
    public override Task SoundboardSoundsUpdated(SoundboardSoundsEvent sounds) => Record(nameof(SoundboardSoundsUpdated), sounds);
    public override Task SoundboardSounds(SoundboardSoundsEvent sounds) => Record(nameof(SoundboardSounds), sounds);
    public override Task ChannelCreated(Channel channel) => Record(nameof(ChannelCreated), channel);
    public override Task ChannelUpdated(Channel channel) => Record(nameof(ChannelUpdated), channel);
    public override Task ChannelDeleted(Channel channel) => Record(nameof(ChannelDeleted), channel);
    public override Task ChannelPinsUpdated(ChannelPinsUpdate update) => Record(nameof(ChannelPinsUpdated), update);
    public override Task ThreadCreated(Channel thread) => Record(nameof(ThreadCreated), thread);
    public override Task ThreadUpdated(Channel thread) => Record(nameof(ThreadUpdated), thread);
    public override Task ThreadDeleted(Channel thread) => Record(nameof(ThreadDeleted), thread);
    public override Task ThreadListSynced(ThreadListSync sync) => Record(nameof(ThreadListSynced), sync);
    public override Task ThreadMemberUpdated(ThreadMember member) => Record(nameof(ThreadMemberUpdated), member);
    public override Task ThreadMembersUpdated(ThreadMembersUpdate update) => Record(nameof(ThreadMembersUpdated), update);
    public override Task StageInstanceCreated(StageInstance stage) => Record(nameof(StageInstanceCreated), stage);
    public override Task StageInstanceUpdated(StageInstance stage) => Record(nameof(StageInstanceUpdated), stage);
    public override Task StageInstanceDeleted(StageInstance stage) => Record(nameof(StageInstanceDeleted), stage);
    public override Task VoiceChannelEffectSent(VoiceChannelEffect effect) => Record(nameof(VoiceChannelEffectSent), effect);
    public override Task VoiceChannelStatusUpdated(VoiceChannelStatusUpdate update) => Record(nameof(VoiceChannelStatusUpdated), update);
    public override Task VoiceChannelStartTimeUpdated(VoiceChannelStartTimeUpdate update) => Record(nameof(VoiceChannelStartTimeUpdated), update);
    public override Task MessagesBulkDeleted(MessageDeleteBulk deleted) => Record(nameof(MessagesBulkDeleted), deleted);
    public override Task ReactionsCleared(MessageReactionClear clear) => Record(nameof(ReactionsCleared), clear);
    public override Task ReactionEmojiCleared(MessageReactionClear clear) => Record(nameof(ReactionEmojiCleared), clear);
    public override Task PollVoteAdded(PollVote vote) => Record(nameof(PollVoteAdded), vote);
    public override Task PollVoteRemoved(PollVote vote) => Record(nameof(PollVoteRemoved), vote);
    public override Task TypingStarted(TypingStart typing) => Record(nameof(TypingStarted), typing);
    public override Task InviteCreated(InviteEvent invite) => Record(nameof(InviteCreated), invite);
    public override Task InviteDeleted(InviteEvent invite) => Record(nameof(InviteDeleted), invite);
    public override Task WebhooksUpdated(GuildChannelEvent update) => Record(nameof(WebhooksUpdated), update);
    public override Task IntegrationCreated(JObject integration) => Record(nameof(IntegrationCreated), integration);
    public override Task IntegrationUpdated(JObject integration) => Record(nameof(IntegrationUpdated), integration);
    public override Task IntegrationDeleted(JObject integration) => Record(nameof(IntegrationDeleted), integration);
    public override Task ApplicationCommandPermissionsUpdated(GuildApplicationCommandPermissions permissions) => Record(nameof(ApplicationCommandPermissionsUpdated), permissions);
    public override Task AutoModerationRuleCreated(AutoModerationRule rule) => Record(nameof(AutoModerationRuleCreated), rule);
    public override Task AutoModerationRuleUpdated(AutoModerationRule rule) => Record(nameof(AutoModerationRuleUpdated), rule);
    public override Task AutoModerationRuleDeleted(AutoModerationRule rule) => Record(nameof(AutoModerationRuleDeleted), rule);
    public override Task AutoModerationActionExecuted(AutoModerationActionExecution execution) => Record(nameof(AutoModerationActionExecuted), execution);
    public override Task EntitlementCreated(Entitlement entitlement) => Record(nameof(EntitlementCreated), entitlement);
    public override Task EntitlementUpdated(Entitlement entitlement) => Record(nameof(EntitlementUpdated), entitlement);
    public override Task EntitlementDeleted(Entitlement entitlement) => Record(nameof(EntitlementDeleted), entitlement);
    public override Task ApplicationAuthorized(ApplicationAuthorized authorized) => Record(nameof(ApplicationAuthorized), authorized);
    public override Task ApplicationDeauthorized(ApplicationDeauthorized deauthorized) => Record(nameof(ApplicationDeauthorized), deauthorized);
    public override Task UserUpdated(User user) => Record(nameof(UserUpdated), user);
    public override Task PresenceUpdated(PresenceUpdate presence) => Record(nameof(PresenceUpdated), presence);
}
