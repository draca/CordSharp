using CordSharp.LiveTests.Framework;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.LiveTests.Suites;

[LiveSuite("Channels", 3)]
public sealed class ChannelTests
{
    [LiveTest("Create, modify (CHANNEL_UPDATE) and delete (CHANNEL_DELETE) a channel")]
    public async Task Lifecycle(LiveContext ctx)
    {
        Channel channel = Check.Ok(await ctx.Rest.CreateGuildChannelAsync(ctx.GuildId,
            new ChannelCreate(ctx.Name("lifecycle")) { parent_id = ctx.Category.id, topic = "created" }));
        bool deleted = false;
        ctx.Cleanup("lifecycle channel", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteChannelAsync(channel.id);
            }
        });
        Check.Equal(ctx.Category.id, channel.parent_id ?? 0, "parent_id");
        await ctx.Events.WaitAsync<Channel>(nameof(EventRecorder.ChannelCreated), c => c.id == channel.id);

        Channel modified = Check.Ok(await ctx.Rest.ModifyChannelAsync(channel.id,
            new { topic = "modified", rate_limit_per_user = 5 }, "live test"));
        Check.Equal("modified", modified.topic, "topic");
        Check.Equal(5, modified.rate_limit_per_user ?? 0, "slowmode");
        await ctx.Events.WaitAsync<Channel>(nameof(EventRecorder.ChannelUpdated),
            c => c.id == channel.id && c.topic == "modified");
        Check.Equal("modified", ctx.Client.GetCachedChannel(channel.id)?.topic, "cached topic");

        Channel fetched = Check.NotNull(await ctx.Rest.GetChannelAsync(channel.id), "GetChannel");
        Check.Equal(5, fetched.rate_limit_per_user ?? 0, "fetched slowmode");

        Check.Ok(await ctx.Rest.DeleteChannelAsync(channel.id, "live test"));
        deleted = true;
        await ctx.Events.WaitAsync<Channel>(nameof(EventRecorder.ChannelDeleted), c => c.id == channel.id);
        Check.True(ctx.Client.GetCachedChannel(channel.id) == null, "deleted channel still cached");
    }

    [LiveTest("List guild channels")]
    public async Task List(LiveContext ctx)
    {
        List<Channel> channels = Check.NotNull(await ctx.Rest.GetGuildChannelsAsync(ctx.GuildId), "channels");
        Check.True(channels.Any(c => c.id == ctx.Channel.id), "scratch channel not listed");
    }

    [LiveTest("Permission overwrite: edit, compute, delete")]
    public async Task PermissionOverwrites(LiveContext ctx)
    {
        Channel channel = await ctx.CreateChannelAsync("perms");
        ulong everyone = ctx.GuildId;
        Check.Ok(await ctx.Rest.EditChannelPermissionsAsync(channel.id,
            new PermissionOverwrite(everyone, OverwriteType.Role, Permissions.ADD_REACTIONS,
                Permissions.SEND_MESSAGES_IN_THREADS), "live test"));

        Channel updated = await ctx.Events.WaitAsync<Channel>(nameof(EventRecorder.ChannelUpdated),
            c => c.id == channel.id && c.permission_overwrites?.Any(o => o.id == everyone) == true);
        PermissionOverwrite ow = updated.permission_overwrites.First(o => o.id == everyone);
        Check.Equal(((ulong)Permissions.SEND_MESSAGES_IN_THREADS).ToString(), ow.deny, "deny bits");

        GuildMember me = await ctx.Client.GetMemberAsync(ctx.GuildId, ctx.Me.id);
        Permissions computed = ctx.Guild.GetPermissions(me, updated);
        Check.True(computed.HasFlag(Permissions.VIEW_CHANNEL), "computed permissions lack VIEW_CHANNEL");

        Check.Ok(await ctx.Rest.DeleteChannelPermissionAsync(channel.id, everyone, "live test"));
        Channel after = await ctx.Rest.GetChannelAsync(channel.id);
        Check.True(after.permission_overwrites == null || after.permission_overwrites.All(o => o.id != everyone),
            "overwrite still present");
    }

    [LiveTest("Reorder channels")]
    public async Task Positions(LiveContext ctx)
    {
        Channel a = await ctx.CreateChannelAsync("pos-a");
        Channel b = await ctx.CreateChannelAsync("pos-b");
        int posA = a.position ?? 0, posB = b.position ?? 0;
        Check.Ok(await ctx.Rest.ModifyGuildChannelPositionsAsync(ctx.GuildId, new List<PositionUpdate>
        {
            new(a.id, posB),
            new(b.id, posA)
        }));
        Channel newA = await ctx.Rest.GetChannelAsync(a.id);
        Check.True(newA.position != posA || posA == posB, "position of a did not change");
    }

    [LiveTest("Invites: create, list, get with counts, delete")]
    public async Task Invites(LiveContext ctx)
    {
        Invite invite = Check.Ok(await ctx.Rest.CreateChannelInviteAsync(ctx.Channel.id,
            new InviteCreate { max_age = 300, max_uses = 1, unique = true }, "live test"));
        Check.NotNull(invite.code, "invite code");

        List<Invite> channelInvites = Check.NotNull(await ctx.Rest.GetChannelInvitesAsync(ctx.Channel.id), "channel invites");
        Check.True(channelInvites.Any(i => i.code == invite.code), "invite not in channel list");
        List<Invite> guildInvites = Check.NotNull(await ctx.Rest.GetGuildInvitesAsync(ctx.GuildId), "guild invites");
        Check.True(guildInvites.Any(i => i.code == invite.code), "invite not in guild list");

        Invite fetched = Check.NotNull(await ctx.Rest.GetInviteAsync(invite.code, true), "GetInvite");
        Check.True(fetched.approximate_member_count > 0, "approximate_member_count missing");

        Check.Ok(await ctx.Rest.DeleteInviteAsync(invite.code, "live test"));
        Check.True(await ctx.Rest.GetInviteAsync(invite.code) == null, "invite still resolves after delete");
    }

    [LiveTest("Voice channel with bitrate and user limit")]
    public async Task VoiceChannel(LiveContext ctx)
    {
        Channel voice = await ctx.CreateChannelAsync("voice-create", ChannelType.GUILD_VOICE, c =>
        {
            c.bitrate = 64000;
            c.user_limit = 5;
        });
        Check.Equal(ChannelType.GUILD_VOICE, voice.type, "type");
        Check.Equal(64000, voice.bitrate ?? 0, "bitrate");
        Check.Equal(5, voice.user_limit ?? 0, "user_limit");
    }

    [LiveTest("Stage channel and stage instance (needs a Community guild)")]
    public async Task Stage(LiveContext ctx)
    {
        var created = await ctx.Rest.CreateGuildChannelAsync(ctx.GuildId,
            new ChannelCreate(ctx.Name("stage"), ChannelType.GUILD_STAGE_VOICE) { parent_id = ctx.Category.id });
        Check.SkipIfUnsupported(created.Response, "stage channels", 50024, 50035);
        Channel stage = Check.Ok(created);
        ctx.Cleanup("stage channel", async () => await ctx.Rest.DeleteChannelAsync(stage.id));

        StageInstance instance = Check.Ok(await ctx.Rest.CreateStageInstanceAsync(stage.id, "Live test stage"));
        await ctx.Events.WaitAsync<StageInstance>(nameof(EventRecorder.StageInstanceCreated),
            s => s.channel_id == stage.id);
        Check.Ok(await ctx.Rest.ModifyStageInstanceAsync(stage.id, "Live test stage (modified)"));
        await ctx.Events.WaitAsync<StageInstance>(nameof(EventRecorder.StageInstanceUpdated),
            s => s.channel_id == stage.id);
        Check.NotNull(await ctx.Rest.GetStageInstanceAsync(stage.id), "GetStageInstance");
        Check.Ok(await ctx.Rest.DeleteStageInstanceAsync(stage.id));
        await ctx.Events.WaitAsync<StageInstance>(nameof(EventRecorder.StageInstanceDeleted),
            s => s.id == instance.id);
    }
}

[LiveSuite("Threads", 4)]
public sealed class ThreadTests
{
    [LiveTest("Create a public thread, post in it, archive it")]
    public async Task PublicThread(LiveContext ctx)
    {
        Channel thread = Check.NotNull(await ctx.Rest.CreateThreadAsync(ctx.Channel.id,
            new DiscordThread(ctx.Name("thread"), auto_archive_duration: 60, type: ChannelType.PUBLIC_THREAD)),
            "CreateThread");
        ctx.Cleanup("thread", async () => await ctx.Rest.DeleteChannelAsync(thread.id));
        await ctx.Events.WaitAsync<Channel>(nameof(EventRecorder.ThreadCreated), t => t.id == thread.id);

        Message inThread = await ctx.SendAsync("in a thread", thread.id);
        await ctx.Events.WaitAsync<Message>(nameof(EventRecorder.MessageReceived), m => m.id == inThread.id);

        ThreadList active = Check.NotNull(await ctx.Rest.ListActiveGuildThreadsAsync(ctx.GuildId), "active threads");
        Check.True(active.threads.Any(t => t.id == thread.id), "thread not in active list");

        Check.Ok(await ctx.Rest.ModifyChannelAsync(thread.id, new { archived = true }));
        await ctx.Events.WaitAsync<Channel>(nameof(EventRecorder.ThreadUpdated),
            t => t.id == thread.id && t.thread_metadata?.archived == true);
        ThreadList archived = Check.NotNull(await ctx.Rest.ListPublicArchivedThreadsAsync(ctx.Channel.id),
            "archived threads");
        Check.True(archived.threads.Any(t => t.id == thread.id), "thread not in archived list");
    }

    [LiveTest("Start a thread from a message")]
    public async Task FromMessage(LiveContext ctx)
    {
        Message starter = await ctx.SendAsync("thread starter");
        Channel thread = Check.Ok(await ctx.Rest.StartThreadFromMessageAsync(ctx.Channel.id, starter.id!.Value,
            ctx.Name("from-message"), 60));
        ctx.Cleanup("thread", async () => await ctx.Rest.DeleteChannelAsync(thread.id));
        Check.Equal(starter.id, thread.id, "thread id equals starter message id");
    }

    [LiveTest("Thread members: list, leave, join, get")]
    public async Task Members(LiveContext ctx)
    {
        Channel thread = Check.NotNull(await ctx.Rest.CreateThreadAsync(ctx.Channel.id,
            new DiscordThread(ctx.Name("members"), auto_archive_duration: 60, type: ChannelType.PUBLIC_THREAD)),
            "CreateThread");
        ctx.Cleanup("thread", async () => await ctx.Rest.DeleteChannelAsync(thread.id));

        List<ThreadMember> members = Check.NotNull(await ctx.Rest.ListThreadMembersAsync(thread.id), "members");
        Check.True(members.Any(m => m.user_id == ctx.Me.id), "creator not a thread member");

        long mark = ctx.Events.Mark();
        Check.Ok(await ctx.Rest.LeaveThreadAsync(thread.id));
        await ctx.Events.WaitAsync<ThreadMembersUpdate>(nameof(EventRecorder.ThreadMembersUpdated),
            u => u.id == thread.id && u.removed_member_ids?.Contains(ctx.Me.id) == true, since: mark);
        // Discord announces a join as THREAD_MEMBERS_UPDATE with added_members (plus THREAD_CREATE), not
        // THREAD_MEMBER_UPDATE; that one only comes when the bot creates the thread
        Check.Ok(await ctx.Rest.JoinThreadAsync(thread.id));
        await ctx.Events.WaitAsync<ThreadMembersUpdate>(nameof(EventRecorder.ThreadMembersUpdated),
            u => u.id == thread.id && u.added_members?.Any(m => m.user_id == ctx.Me.id) == true, since: mark);

        ThreadMember me = Check.NotNull(await ctx.Rest.GetThreadMemberAsync(thread.id, ctx.Me.id, true), "GetThreadMember");
        Check.Equal(ctx.Me.id, me.user_id ?? 0, "thread member id");

        if (ctx.HasTester)
        {
            Check.Ok(await ctx.Rest.AddThreadMemberAsync(thread.id, ctx.Config.TesterUserId));
            Check.Ok(await ctx.Rest.RemoveThreadMemberAsync(thread.id, ctx.Config.TesterUserId));
        }
    }

    [LiveTest("Private thread")]
    public async Task PrivateThread(LiveContext ctx)
    {
        Channel thread = await ctx.Rest.CreateThreadAsync(ctx.Channel.id,
            new DiscordThread(ctx.Name("private"), auto_archive_duration: 60, invitable: false,
                type: ChannelType.PRIVATE_THREAD));
        Check.NotNull(thread, "CreateThread (private)");
        ctx.Cleanup("thread", async () => await ctx.Rest.DeleteChannelAsync(thread.id));
        Check.Equal(ChannelType.PRIVATE_THREAD, thread.type, "thread type");
        Check.Ok(await ctx.Rest.ModifyChannelAsync(thread.id, new { archived = true }));
        ThreadList joined = Check.NotNull(await ctx.Rest.ListJoinedPrivateArchivedThreadsAsync(ctx.Channel.id),
            "joined private archived");
        Check.True(joined.threads.Any(t => t.id == thread.id), "private thread not listed");
    }

    [LiveTest("Forum channel and forum post")]
    public async Task Forum(LiveContext ctx)
    {
        var created = await ctx.Rest.CreateGuildChannelAsync(ctx.GuildId,
            new ChannelCreate(ctx.Name("forum"), ChannelType.GUILD_FORUM)
            {
                parent_id = ctx.Category.id,
                available_tags = new List<ForumTag> { new() { name = "test" } }
            });
        Check.SkipIfUnsupported(created.Response, "forum channels", 50024, 50035);
        Channel forum = Check.Ok(created);
        ctx.Cleanup("forum", async () => await ctx.Rest.DeleteChannelAsync(forum.id));

        ulong tag = forum.available_tags?.FirstOrDefault()?.id ?? 0;
        Channel post = Check.Ok(await ctx.Rest.CreateForumPostAsync(forum.id,
            new ForumPostCreate(ctx.Name("post"), new Message(content: "forum post body"),
                tag != 0 ? new List<ulong> { tag } : null)));
        Check.Equal(forum.id, post.parent_id ?? 0, "post parent");
        if (tag != 0)
        {
            Check.True(post.applied_tags?.Contains(tag) == true, "tag not applied");
        }
    }
}

[LiveSuite("Webhooks", 5)]
public sealed class WebhookTests
{
    [LiveTest("Create, list, modify, execute, edit/get/delete message, delete webhook")]
    public async Task Lifecycle(LiveContext ctx)
    {
        Channel channel = await ctx.CreateChannelAsync("webhooks");
        long mark = ctx.Events.Mark();
        Webhook hook = Check.Ok(await ctx.Rest.CreateWebhookAsync(channel.id, ctx.Name("hook"),
            TestAssets.PngFile(128, 128), "live test"));
        ctx.Cleanup("webhook", async () => await ctx.Rest.DeleteWebhookAsync(hook.id));
        Check.NotNull(hook.token, "webhook token");
        await ctx.Events.WaitAsync<GuildChannelEvent>(nameof(EventRecorder.WebhooksUpdated),
            e => e.channel_id == channel.id, since: mark);

        Check.True((await ctx.Rest.GetChannelWebhooksAsync(channel.id)).Any(w => w.id == hook.id), "channel webhooks");
        Check.True((await ctx.Rest.GetGuildWebhooksAsync(ctx.GuildId)).Any(w => w.id == hook.id), "guild webhooks");
        Check.NotNull(await ctx.Rest.GetWebhookAsync(hook.id), "GetWebhook");
        Webhook renamed = Check.Ok(await ctx.Rest.ModifyWebhookAsync(hook.id, new { name = ctx.Name("hook2") }));
        Check.Equal(ctx.Name("hook2"), renamed.name, "renamed");

        WebhookMessage outgoing = new("from a webhook") { username = "Live Test Hook" };
        Message sent = Check.Ok(await ctx.Rest.ExecuteWebhookAsync(hook.id, hook.token, outgoing));
        Check.Equal(hook.id, sent.webhook_id ?? 0, "webhook_id");
        Check.Equal("Live Test Hook", sent.author?.username, "username override");

        byte[] file = TestAssets.Text("webhook file");
        WebhookMessage withFile = new("with a file")
        {
            attachments = new List<Attachment> { new(0, "hook.txt", null, file.Length, file) }
        };
        Message fileMessage = Check.Ok(await ctx.Rest.ExecuteWebhookAsync(hook.id, hook.token, withFile));
        Check.Equal(1, fileMessage.attachments?.Count ?? 0, "webhook attachment");

        Message got = Check.NotNull(await ctx.Rest.GetWebhookMessageAsync(hook.id, hook.token, sent.id!.Value),
            "GetWebhookMessage");
        Check.Equal("from a webhook", got.content, "content");
        Message edited = Check.Ok(await ctx.Rest.EditWebhookMessageAsync(hook.id, hook.token, sent.id.Value,
            new Message(content: "edited by webhook")));
        Check.Equal("edited by webhook", edited.content, "edited content");
        Check.Ok(await ctx.Rest.DeleteWebhookMessageAsync(hook.id, hook.token, sent.id.Value));

        Check.Ok(await ctx.Rest.DeleteWebhookAsync(hook.id, "live test"));
        Check.True(await ctx.Rest.GetWebhookAsync(hook.id) == null, "webhook still exists");
    }
}
