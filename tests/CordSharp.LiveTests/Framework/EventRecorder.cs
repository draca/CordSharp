using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json.Linq;

namespace CordSharp.LiveTests.Framework;

/// <summary>
///     A ClientHandler that records every callback. Tests wait for an event with <see cref="WaitAsync{T}" />, which
///     also looks at events that arrived before the wait started, so there is no race between the REST call and the
///     gateway event it causes.
/// </summary>
public sealed class EventRecorder : ClientHandler
{
    public sealed record Recorded(string Name, object Payload, DateTime At, long Index);

    private sealed class Waiter
    {
        public Func<Recorded, bool> Match;
        public TaskCompletionSource<Recorded> Done;
    }

    private readonly object gate = new();
    private readonly List<Recorded> history = new();
    private readonly List<Waiter> waiters = new();
    private long counter;

    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Index of the next event, use as <c>since</c> to only look at events from now on</summary>
    public long Mark()
    {
        lock (gate)
        {
            return counter;
        }
    }

    public int Count(string name, long since = 0)
    {
        lock (gate)
        {
            return history.Count(r => r.Name == name && r.Index >= since);
        }
    }

    public IReadOnlyList<Recorded> All()
    {
        lock (gate)
        {
            return history.ToList();
        }
    }

    /// <summary>Waits for an event called <paramref name="name" /> (the ClientHandler method name) whose payload matches</summary>
    public async Task<T> WaitAsync<T>(string name, Func<T, bool> match = null, TimeSpan? timeout = null, long since = 0)
    {
        Func<Recorded, bool> predicate = r =>
            r.Name == name && r.Index >= since && r.Payload is T t && (match == null || match(t));

        Waiter waiter;
        lock (gate)
        {
            Recorded existing = history.FirstOrDefault(predicate);
            if (existing != null)
            {
                return (T)existing.Payload;
            }

            waiter = new Waiter
            {
                Match = predicate,
                Done = new TaskCompletionSource<Recorded>(TaskCreationOptions.RunContinuationsAsynchronously)
            };
            waiters.Add(waiter);
        }

        TimeSpan wait = timeout ?? DefaultTimeout;
        Task finished = await Task.WhenAny(waiter.Done.Task, Task.Delay(wait));
        lock (gate)
        {
            waiters.Remove(waiter);
        }

        if (finished != waiter.Done.Task)
        {
            throw new LiveTestFailure($"Timed out after {wait.TotalSeconds:0}s waiting for gateway event {name}");
        }

        return (T)(await waiter.Done.Task).Payload;
    }

    /// <summary>Fails if a matching event arrives within <paramref name="window" /></summary>
    public async Task ExpectNoneAsync<T>(string name, Func<T, bool> match, TimeSpan window, long since)
    {
        try
        {
            await WaitAsync(name, match, window, since);
        }
        catch (LiveTestFailure)
        {
            return;
        }

        throw new LiveTestFailure($"Did not expect gateway event {name}");
    }

    private Task Record(string name, object payload)
    {
        lock (gate)
        {
            Recorded recorded = new(name, payload, DateTime.UtcNow, counter++);
            history.Add(recorded);
            if (history.Count > 5000)
            {
                history.RemoveRange(0, 1000);
            }

            foreach (Waiter waiter in waiters.ToList())
            {
                if (waiter.Match(recorded))
                {
                    waiter.Done.TrySetResult(recorded);
                    waiters.Remove(waiter);
                }
            }
        }

        return Task.CompletedTask;
    }

    // Every callback ClientHandler has. Keep in sync when the library adds one.
    public override Task Ready() => Record(nameof(Ready), true);
    public override Task MessageReceived(Message m) => Record(nameof(MessageReceived), m);
    public override Task MessageUpdated(Message m) => Record(nameof(MessageUpdated), m);
    public override Task InteractionReceived(Interaction i) => Record(nameof(InteractionReceived), i);
    public override Task MessageDeleted(MessageDelete m) => Record(nameof(MessageDeleted), m);
    public override Task ReactionAdded(MessageReactionAdd r) => Record(nameof(ReactionAdded), r);
    public override Task ReactionRemoved(MessageReactionRemove r) => Record(nameof(ReactionRemoved), r);
    public override Task JoinedGuild(GuildCreate g) => Record(nameof(JoinedGuild), g);
    public override Task LeftGuild(GuildUnavailable g) => Record(nameof(LeftGuild), g);
    public override Task GuildMemberUpdated(GuildMember m) => Record(nameof(GuildMemberUpdated), m);
    public override Task GuildScheduledEventCreated(GuildScheduledEvent e) => Record(nameof(GuildScheduledEventCreated), e);
    public override Task GuildScheduledEventCancelled(GuildScheduledEvent e) => Record(nameof(GuildScheduledEventCancelled), e);
    public override Task GuildScheduledEventUpdated(GuildScheduledEvent e) => Record(nameof(GuildScheduledEventUpdated), e);
    public override Task GuildScheduledEventUserAdd(GuildScheduledEventUser u) => Record(nameof(GuildScheduledEventUserAdd), u);
    public override Task GuildScheduledEventUserRemove(GuildScheduledEventUser u) => Record(nameof(GuildScheduledEventUserRemove), u);
    public override Task UserLeft(GuildMember m) => Record(nameof(UserLeft), m);
    public override Task UserJoined(GuildMember m) => Record(nameof(UserJoined), m);
    public override Task UserVoiceStateUpdated(VoiceState old, VoiceState @new) => Record(nameof(UserVoiceStateUpdated), @new);
    public override Task Resumed() => Record(nameof(Resumed), true);
    public override Task UnhandledEvent(string type, string json) => Record(nameof(UnhandledEvent), type);
    public override Task GuildUpdated(GuildCreate g) => Record(nameof(GuildUpdated), g);
    public override Task GuildBanAdded(GuildBanEvent b) => Record(nameof(GuildBanAdded), b);
    public override Task GuildBanRemoved(GuildBanEvent b) => Record(nameof(GuildBanRemoved), b);
    public override Task GuildEmojisUpdated(GuildEmojisUpdate u) => Record(nameof(GuildEmojisUpdated), u);
    public override Task GuildStickersUpdated(GuildStickersUpdate u) => Record(nameof(GuildStickersUpdated), u);
    public override Task GuildIntegrationsUpdated(GuildChannelEvent u) => Record(nameof(GuildIntegrationsUpdated), u);
    public override Task AuditLogEntryCreated(AuditLogEntry e) => Record(nameof(AuditLogEntryCreated), e);
    public override Task GuildMembersChunk(GuildMembersChunk c) => Record(nameof(GuildMembersChunk), c);
    public override Task RoleCreated(RoleUpdate r) => Record(nameof(RoleCreated), r);
    public override Task RoleUpdated(RoleUpdate r) => Record(nameof(RoleUpdated), r);
    public override Task RoleDeleted(RoleDelete r) => Record(nameof(RoleDeleted), r);
    public override Task SoundboardSoundCreated(SoundboardSound s) => Record(nameof(SoundboardSoundCreated), s);
    public override Task SoundboardSoundUpdated(SoundboardSound s) => Record(nameof(SoundboardSoundUpdated), s);
    public override Task SoundboardSoundDeleted(SoundboardSoundDelete s) => Record(nameof(SoundboardSoundDeleted), s);
    public override Task SoundboardSoundsUpdated(SoundboardSoundsEvent s) => Record(nameof(SoundboardSoundsUpdated), s);
    public override Task SoundboardSounds(SoundboardSoundsEvent s) => Record(nameof(SoundboardSounds), s);
    public override Task ChannelCreated(Channel c) => Record(nameof(ChannelCreated), c);
    public override Task ChannelUpdated(Channel c) => Record(nameof(ChannelUpdated), c);
    public override Task ChannelDeleted(Channel c) => Record(nameof(ChannelDeleted), c);
    public override Task ChannelPinsUpdated(ChannelPinsUpdate u) => Record(nameof(ChannelPinsUpdated), u);
    public override Task ThreadCreated(Channel t) => Record(nameof(ThreadCreated), t);
    public override Task ThreadUpdated(Channel t) => Record(nameof(ThreadUpdated), t);
    public override Task ThreadDeleted(Channel t) => Record(nameof(ThreadDeleted), t);
    public override Task ThreadListSynced(ThreadListSync s) => Record(nameof(ThreadListSynced), s);
    public override Task ThreadMemberUpdated(ThreadMember m) => Record(nameof(ThreadMemberUpdated), m);
    public override Task ThreadMembersUpdated(ThreadMembersUpdate u) => Record(nameof(ThreadMembersUpdated), u);
    public override Task StageInstanceCreated(StageInstance s) => Record(nameof(StageInstanceCreated), s);
    public override Task StageInstanceUpdated(StageInstance s) => Record(nameof(StageInstanceUpdated), s);
    public override Task StageInstanceDeleted(StageInstance s) => Record(nameof(StageInstanceDeleted), s);
    public override Task VoiceChannelEffectSent(VoiceChannelEffect e) => Record(nameof(VoiceChannelEffectSent), e);
    public override Task VoiceChannelStatusUpdated(VoiceChannelStatusUpdate u) => Record(nameof(VoiceChannelStatusUpdated), u);
    public override Task VoiceChannelStartTimeUpdated(VoiceChannelStartTimeUpdate u) => Record(nameof(VoiceChannelStartTimeUpdated), u);
    public override Task MessagesBulkDeleted(MessageDeleteBulk d) => Record(nameof(MessagesBulkDeleted), d);
    public override Task ReactionsCleared(MessageReactionClear c) => Record(nameof(ReactionsCleared), c);
    public override Task ReactionEmojiCleared(MessageReactionClear c) => Record(nameof(ReactionEmojiCleared), c);
    public override Task PollVoteAdded(PollVote v) => Record(nameof(PollVoteAdded), v);
    public override Task PollVoteRemoved(PollVote v) => Record(nameof(PollVoteRemoved), v);
    public override Task TypingStarted(TypingStart t) => Record(nameof(TypingStarted), t);
    public override Task InviteCreated(InviteEvent i) => Record(nameof(InviteCreated), i);
    public override Task InviteDeleted(InviteEvent i) => Record(nameof(InviteDeleted), i);
    public override Task WebhooksUpdated(GuildChannelEvent u) => Record(nameof(WebhooksUpdated), u);
    public override Task IntegrationCreated(JObject i) => Record(nameof(IntegrationCreated), i);
    public override Task IntegrationUpdated(JObject i) => Record(nameof(IntegrationUpdated), i);
    public override Task IntegrationDeleted(JObject i) => Record(nameof(IntegrationDeleted), i);
    public override Task ApplicationCommandPermissionsUpdated(GuildApplicationCommandPermissions p) => Record(nameof(ApplicationCommandPermissionsUpdated), p);
    public override Task AutoModerationRuleCreated(AutoModerationRule r) => Record(nameof(AutoModerationRuleCreated), r);
    public override Task AutoModerationRuleUpdated(AutoModerationRule r) => Record(nameof(AutoModerationRuleUpdated), r);
    public override Task AutoModerationRuleDeleted(AutoModerationRule r) => Record(nameof(AutoModerationRuleDeleted), r);
    public override Task AutoModerationActionExecuted(AutoModerationActionExecution e) => Record(nameof(AutoModerationActionExecuted), e);
    public override Task EntitlementCreated(Entitlement e) => Record(nameof(EntitlementCreated), e);
    public override Task EntitlementUpdated(Entitlement e) => Record(nameof(EntitlementUpdated), e);
    public override Task EntitlementDeleted(Entitlement e) => Record(nameof(EntitlementDeleted), e);
    public override Task UserUpdated(User u) => Record(nameof(UserUpdated), u);
    public override Task PresenceUpdated(PresenceUpdate p) => Record(nameof(PresenceUpdated), p);
}
