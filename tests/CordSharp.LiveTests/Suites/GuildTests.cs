using CordSharp.LiveTests.Framework;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.LiveTests.Suites;

[LiveSuite("Guild", 6)]
public sealed class GuildTests
{
    [LiveTest("Get guild, no-op modify (GUILD_UPDATE), list own guilds")]
    public async Task Guild(LiveContext ctx)
    {
        Guild guild = Check.NotNull(await ctx.Rest.GetGuildAsync(ctx.GuildId), "GetGuild");
        Check.Equal(ctx.Guild.name, guild.name, "name");

        // A modify that changes nothing sends no GUILD_UPDATE, so flip the AFK timeout and put it back
        int oldAfk = ctx.Guild.afk_timeout ?? 300;
        int newAfk = oldAfk == 300 ? 900 : 300; // allowed: 60, 300, 900, 1800, 3600
        ctx.Cleanup("afk timeout", async () => await ctx.Rest.ModifyGuildAsync(ctx.GuildId, new { afk_timeout = oldAfk }));
        long mark = ctx.Events.Mark();
        Check.Ok(await ctx.Rest.ModifyGuildAsync(ctx.GuildId, new { afk_timeout = newAfk }, "live test"));
        await ctx.Events.WaitAsync<GuildCreate>(nameof(EventRecorder.GuildUpdated),
            g => g.id == ctx.GuildId && g.afk_timeout == newAfk, since: mark);
        Check.Equal(newAfk, ctx.Guild.afk_timeout, "cached afk_timeout");
        Check.Ok(await ctx.Rest.ModifyGuildAsync(ctx.GuildId, new { afk_timeout = oldAfk }, "live test"));

        List<PartialGuild> mine = Check.NotNull(await ctx.Rest.GetCurrentUserGuildsAsync(with_counts: true), "own guilds");
        Check.True(mine.Any(g => g.id == ctx.GuildId), "test guild not in /users/@me/guilds");
    }

    [LiveTest("Roles: create, modify, reorder, assign to the bot, delete (with events)")]
    public async Task Roles(LiveContext ctx)
    {
        Role created = Check.Ok(await ctx.Rest.CreateRoleAsync(ctx.GuildId,
            new Role(ctx.Name("role"), color: 0xE67E22, mentionable: false), "live test"));
        bool deleted = false;
        ctx.Cleanup("role", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteRoleAsync(ctx.GuildId, created.id);
            }
        });
        await ctx.Events.WaitAsync<RoleUpdate>(nameof(EventRecorder.RoleCreated), r => r.role.id == created.id);
        Check.NotNull(ctx.Client.GetCachedRole(created.id), "role in cache");

        Role modified = Check.Ok(await ctx.Rest.ModifyGuildRoleAsync(ctx.GuildId, created.id,
            new { name = ctx.Name("role-renamed"), hoist = true }, "live test"));
        Check.Equal(ctx.Name("role-renamed"), modified.name, "renamed");
        await ctx.Events.WaitAsync<RoleUpdate>(nameof(EventRecorder.RoleUpdated),
            r => r.role.id == created.id && r.role.name == ctx.Name("role-renamed"));
        Check.Equal(ctx.Name("role-renamed"), ctx.Client.GetCachedRole(created.id)?.name, "cached name");

        Check.NotNull(await ctx.Rest.GetGuildRoleAsync(ctx.GuildId, created.id), "GetGuildRole");
        Check.True((await ctx.Rest.GetGuildRolesAsync(ctx.GuildId)).Any(r => r.id == created.id), "GetGuildRoles");
        Check.Ok(await ctx.Rest.ModifyGuildRolePositionsAsync(ctx.GuildId,
            new List<PositionUpdate> { new(created.id, 1) }, "live test"));

        long mark = ctx.Events.Mark();
        Check.Ok(await ctx.Rest.AddGuildMemberRoleAsync(ctx.GuildId, ctx.Me.id, created.id, "live test"));
        await ctx.Events.WaitAsync<GuildMember>(nameof(EventRecorder.GuildMemberUpdated),
            m => m.user.id == ctx.Me.id && m.roles.Contains(created.id), since: mark);
        Check.Ok(await ctx.Rest.RemoveGuildMemberRoleAsync(ctx.GuildId, ctx.Me.id, created.id, "live test"));
        await ctx.Events.WaitAsync<GuildMember>(nameof(EventRecorder.GuildMemberUpdated),
            m => m.user.id == ctx.Me.id && !m.roles.Contains(created.id), since: mark);

        Check.Ok(await ctx.Rest.DeleteRoleAsync(ctx.GuildId, created.id, "live test"));
        deleted = true;
        await ctx.Events.WaitAsync<RoleDelete>(nameof(EventRecorder.RoleDeleted), r => r.role_id == created.id);
        Check.True(ctx.Client.GetCachedRole(created.id) == null, "deleted role still cached");
    }

    [LiveTest("Members: get, search, list all, change own nickname")]
    public async Task Members(LiveContext ctx)
    {
        GuildMember me = Check.NotNull(await ctx.Rest.GetGuildMemberAsync(ctx.GuildId, ctx.Me.id), "GetGuildMember");
        string oldNick = me.nick;

        List<GuildMember> found = Check.NotNull(
            await ctx.Rest.SearchGuildMembersAsync(ctx.GuildId, ctx.Me.username[..Math.Min(3, ctx.Me.username.Length)]),
            "SearchGuildMembers");
        Check.True(found.Any(m => m.user.id == ctx.Me.id), "search did not find the bot");

        List<GuildMember> all = Check.NotNull(await ctx.Rest.GetAllGuildMembersAsync(ctx.GuildId), "all members");
        Check.True(all.Count >= 1 && all.Any(m => m.user.id == ctx.Me.id), "bot not in member list");

        ctx.Cleanup("nickname", async () => await ctx.Rest.ModifyCurrentMemberAsync(ctx.GuildId, oldNick));
        long mark = ctx.Events.Mark();
        GuildMember renamed = Check.Ok(await ctx.Rest.ModifyCurrentMemberAsync(ctx.GuildId, $"lt {ctx.RunId}"));
        Check.Equal($"lt {ctx.RunId}", renamed.nick, "nick");
        await ctx.Events.WaitAsync<GuildMember>(nameof(EventRecorder.GuildMemberUpdated),
            m => m.user.id == ctx.Me.id && m.nick == $"lt {ctx.RunId}", since: mark);
        Check.Ok(await ctx.Rest.ModifyCurrentMemberAsync(ctx.GuildId, oldNick));
    }

    [LiveTest("Audit log and AUDIT_LOG_ENTRY_CREATE")]
    public async Task AuditLog(LiveContext ctx)
    {
        long mark = ctx.Events.Mark();
        Channel channel = await ctx.CreateChannelAsync("audit");
        AuditLogEntry entry = await ctx.Events.WaitAsync<AuditLogEntry>(nameof(EventRecorder.AuditLogEntryCreated),
            e => e.target_id == channel.id.ToString(), since: mark);
        Check.Equal("live test", entry.reason, "audit log reason (X-Audit-Log-Reason)");

        AuditLog log = Check.NotNull(await ctx.Rest.GetGuildAuditLogAsync(ctx.GuildId, limit: 10), "audit log");
        Check.True(log.audit_log_entries.Any(e => e.target_id == channel.id.ToString()), "entry not in audit log");
    }

    [LiveTest("Read-only moderation endpoints: bans, prune count, widget, onboarding")]
    public async Task ReadOnlyModeration(LiveContext ctx)
    {
        Check.NotNull(await ctx.Rest.GetGuildBansAsync(ctx.GuildId, limit: 10), "bans");
        Check.True(await ctx.Rest.GetGuildBanAsync(ctx.GuildId, ctx.Me.id) == null, "bot is banned?");
        Check.True((await ctx.Rest.GetGuildPruneCountAsync(ctx.GuildId, 30)).HasValue, "prune count missing");
        Check.NotNull(await ctx.Rest.GetGuildWidgetSettingsAsync(ctx.GuildId), "widget settings");
        Check.NotNull(await ctx.Rest.GetGuildOnboardingAsync(ctx.GuildId), "onboarding");
    }

    [LiveTest("Scheduled events: create, list, get, users, modify, delete (with events)")]
    public async Task ScheduledEvents(LiveContext ctx)
    {
        DateTimeOffset start = DateTimeOffset.UtcNow.AddDays(1);
        GuildScheduledEvent created = Check.NotNull(await ctx.Rest.CreateGuildScheduledEventAsync(ctx.GuildId,
            new GuildScheduledEvent(0, ctx.GuildId, ctx.Name("event"), "created by the live tests", start,
                start.AddHours(1), location: "live test")), "CreateGuildScheduledEvent");
        bool deleted = false;
        ctx.Cleanup("scheduled event", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteGuildScheduledEventAsync(ctx.GuildId, created.id);
            }
        });
        await ctx.Events.WaitAsync<GuildScheduledEvent>(nameof(EventRecorder.GuildScheduledEventCreated),
            e => e.id == created.id);

        Check.True((await ctx.Rest.ListGuildScheduledEventsAsync(ctx.GuildId, true)).Any(e => e.id == created.id),
            "event not listed");
        Check.NotNull(await ctx.Rest.GetGuildScheduledEventAsync(ctx.GuildId, created.id, true), "GetGuildScheduledEvent");
        Check.NotNull(await ctx.Rest.GetGuildScheduledEventUsersAsync(ctx.GuildId, created.id), "event users");

        created.description = "modified by the live tests";
        GuildScheduledEvent modified = Check.NotNull(await ctx.Rest.ModifyGuildScheduledEventAsync(ctx.GuildId, created),
            "ModifyGuildScheduledEvent");
        Check.Equal("modified by the live tests", modified.description, "description");
        await ctx.Events.WaitAsync<GuildScheduledEvent>(nameof(EventRecorder.GuildScheduledEventUpdated),
            e => e.id == created.id);

        Check.Ok(await ctx.Rest.DeleteGuildScheduledEventAsync(ctx.GuildId, created.id));
        deleted = true;
        await ctx.Events.WaitAsync<GuildScheduledEvent>(nameof(EventRecorder.GuildScheduledEventCancelled),
            e => e.id == created.id);
    }

    [LiveTest("Auto moderation: keyword rule create, modify, delete (with events)")]
    public async Task AutoModeration(LiveContext ctx)
    {
        AutoModerationRule rule = new()
        {
            name = ctx.Name("automod"),
            event_type = 1,
            trigger_type = AutoModerationTriggerType.KEYWORD,
            trigger_metadata = new AutoModerationTriggerMetadata { keyword_filter = new List<string> { "livetestblockedword" } },
            actions = new List<AutoModerationAction> { new() { type = AutoModerationActionType.BLOCK_MESSAGE } },
            enabled = true
        };
        var response = await ctx.Rest.CreateAutoModerationRuleAsync(ctx.GuildId, rule, "live test");
        Check.SkipIfUnsupported(response.Response, "another keyword rule (guild at its limit)", 30035);
        AutoModerationRule created = Check.Ok(response);
        bool deleted = false;
        ctx.Cleanup("automod rule", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteAutoModerationRuleAsync(ctx.GuildId, created.id!.Value);
            }
        });
        await ctx.Events.WaitAsync<AutoModerationRule>(nameof(EventRecorder.AutoModerationRuleCreated),
            r => r.id == created.id);

        Check.True((await ctx.Rest.ListAutoModerationRulesAsync(ctx.GuildId)).Any(r => r.id == created.id), "rule not listed");
        Check.NotNull(await ctx.Rest.GetAutoModerationRuleAsync(ctx.GuildId, created.id!.Value), "GetAutoModerationRule");
        AutoModerationRule modified = Check.Ok(await ctx.Rest.ModifyAutoModerationRuleAsync(ctx.GuildId, created.id.Value,
            new { enabled = false }));
        Check.True(!modified.enabled, "rule still enabled");
        await ctx.Events.WaitAsync<AutoModerationRule>(nameof(EventRecorder.AutoModerationRuleUpdated),
            r => r.id == created.id && !r.enabled);

        Check.Ok(await ctx.Rest.DeleteAutoModerationRuleAsync(ctx.GuildId, created.id.Value));
        deleted = true;
        await ctx.Events.WaitAsync<AutoModerationRule>(nameof(EventRecorder.AutoModerationRuleDeleted),
            r => r.id == created.id);
    }
}

[LiveSuite("Expressions", 7)]
public sealed class ExpressionTests
{
    [LiveTest("Guild emoji: create, get, rename, react with it, delete (GUILD_EMOJIS_UPDATE)")]
    public async Task GuildEmoji(LiveContext ctx)
    {
        string name = $"livetest_{ctx.RunId}";
        var response = await ctx.Rest.CreateGuildEmojiAsync(ctx.GuildId, name, TestAssets.PngFile(64, 64), reason: "live test");
        Check.SkipIfUnsupported(response.Response, "another emoji (guild at its limit)", 30008);
        Emoji emoji = Check.Ok(response);
        bool deleted = false;
        ctx.Cleanup("emoji", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteGuildEmojiAsync(ctx.GuildId, emoji.id);
            }
        });
        await ctx.Events.WaitAsync<GuildEmojisUpdate>(nameof(EventRecorder.GuildEmojisUpdated),
            u => u.emojis.Any(e => e.id == emoji.id));

        Check.NotNull(await ctx.Rest.GetGuildEmojiAsync(ctx.GuildId, emoji.id), "GetGuildEmoji");
        Check.True((await ctx.Rest.ListGuildEmojisAsync(ctx.GuildId)).Any(e => e.id == emoji.id), "emoji not listed");
        Emoji renamed = Check.Ok(await ctx.Rest.ModifyGuildEmojiAsync(ctx.GuildId, emoji.id, new { name = name + "_r" }));
        Check.Equal(name + "_r", renamed.name, "renamed");

        Message message = await ctx.SendAsync($"custom emoji {renamed}");
        Check.Ok(await ctx.Rest.CreateReactionAsync(ctx.Channel.id, message.id!.Value, renamed));

        Check.Ok(await ctx.Rest.DeleteGuildEmojiAsync(ctx.GuildId, emoji.id, "live test"));
        deleted = true;
        await ctx.Events.WaitAsync<GuildEmojisUpdate>(nameof(EventRecorder.GuildEmojisUpdated),
            u => u.emojis.All(e => e.id != emoji.id));
    }

    [LiveTest("Guild sticker: create, send, modify, delete (GUILD_STICKERS_UPDATE)")]
    public async Task GuildSticker(LiveContext ctx)
    {
        var response = await ctx.Rest.CreateGuildStickerAsync(ctx.GuildId, ctx.Name("sticker"), "live test sticker",
            "robot", TestAssets.PngFile(320, 320), "live test");
        Check.SkipIfUnsupported(response.Response, "another sticker (guild at its limit)", 30039);
        Sticker sticker = Check.Ok(response);
        bool deleted = false;
        ctx.Cleanup("sticker", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteGuildStickerAsync(ctx.GuildId, sticker.id);
            }
        });
        await ctx.Events.WaitAsync<GuildStickersUpdate>(nameof(EventRecorder.GuildStickersUpdated),
            u => u.stickers.Any(s => s.id == sticker.id));

        Check.NotNull(await ctx.Rest.GetGuildStickerAsync(ctx.GuildId, sticker.id), "GetGuildSticker");
        Message sent = Check.Ok(await ctx.Rest.SendMessageAsync(ctx.Channel.id,
            new Message(sticker_ids: new List<ulong> { sticker.id })));
        Check.True(sent.sticker_items?.Any(s => s.id == sticker.id) == true, "sticker not on message");

        Check.Ok(await ctx.Rest.ModifyGuildStickerAsync(ctx.GuildId, sticker.id, new { description = "modified" }));
        Check.Ok(await ctx.Rest.DeleteGuildStickerAsync(ctx.GuildId, sticker.id, "live test"));
        deleted = true;
    }

    [LiveTest("Sticker packs and a standard sticker")]
    public async Task StickerPacks(LiveContext ctx)
    {
        List<StickerPack> packs = Check.NotNull(await ctx.Rest.ListStickerPacksAsync(), "sticker packs");
        Check.True(packs.Count > 0, "no sticker packs");
        Check.NotNull(await ctx.Rest.GetStickerAsync(packs[0].cover_sticker_id), "GetSticker");
    }

    [LiveTest("Soundboard: default sounds, guild sounds, create/modify/delete with SoundFile")]
    public async Task Soundboard(LiveContext ctx)
    {
        List<SoundboardSound> defaults = Check.NotNull(await ctx.Rest.ListDefaultSoundboardSoundsAsync(), "default sounds");
        Check.True(defaults.Count > 0, "no default sounds");
        Check.NotNull(await ctx.Rest.ListGuildSoundboardSoundsAsync(ctx.GuildId), "guild sounds");

        if (string.IsNullOrEmpty(ctx.Config.SoundFile))
        {
            Check.Skip("read-only part passed; set SoundFile to test create/modify/delete");
        }

        string file = await TestAssets.SoundboardClipAsync(ctx.Config.SoundFile);
        SoundboardSound sound = Check.Ok(await ctx.Rest.CreateGuildSoundboardSoundAsync(ctx.GuildId, ctx.Name("sound"),
            file, 0.5, "🔔", "live test"));
        ctx.Cleanup("sound", async () => await ctx.Rest.DeleteGuildSoundboardSoundAsync(ctx.GuildId, sound.sound_id));
        await ctx.Events.WaitAsync<SoundboardSound>(nameof(EventRecorder.SoundboardSoundCreated),
            s => s.sound_id == sound.sound_id);
        Check.NotNull(await ctx.Rest.GetGuildSoundboardSoundAsync(ctx.GuildId, sound.sound_id), "GetGuildSoundboardSound");
        Check.Ok(await ctx.Rest.ModifyGuildSoundboardSoundAsync(ctx.GuildId, sound.sound_id, new { volume = 0.8 }));
        await ctx.Events.WaitAsync<SoundboardSound>(nameof(EventRecorder.SoundboardSoundUpdated),
            s => s.sound_id == sound.sound_id);
        Check.Ok(await ctx.Rest.DeleteGuildSoundboardSoundAsync(ctx.GuildId, sound.sound_id));
        await ctx.Events.WaitAsync<SoundboardSoundDelete>(nameof(EventRecorder.SoundboardSoundDeleted),
            s => s.sound_id == sound.sound_id);
    }
}

[LiveSuite("Application", 8)]
public sealed class ApplicationTests
{
    [LiveTest("Current application")]
    public async Task Application(LiveContext ctx)
    {
        Application app = Check.NotNull(await ctx.Rest.GetCurrentApplicationAsync(), "application");
        Check.True(app.id != 0, "application id is 0");
    }

    [LiveTest("Guild command: create, list, edit, permissions, delete")]
    public async Task GuildCommand(LiveContext ctx)
    {
        ApplicationCommand created = Check.NotNull(await ctx.Rest.CreateGuildCommandAsync(new ApplicationCommand(null,
            $"livetest_{ctx.RunId}", "Created by the live tests", ApplicationCommandTypes.CHAT_INPUT,
            new List<ApplicationCommandOption>
            {
                new("text", "Some text", CommandOptionType.STRING, null, null, false),
                new("count", "A number", CommandOptionType.INTEGER, null, null, false,
                    new List<CommandOptionChoice> { new("one", 1), new("two", 2) })
            }), ctx.GuildId), "CreateGuildCommand");
        bool deleted = false;
        ctx.Cleanup("guild command", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteGuildCommandAsync(ctx.GuildId, created.id!.Value);
            }
        });
        Check.Equal(2, created.options?.Count ?? 0, "option count");

        Check.True((await ctx.Rest.GetGuildCommandsAsync(ctx.GuildId)).Any(c => c.id == created.id), "command not listed");
        ApplicationCommand edited = Check.Ok(await ctx.Rest.EditGuildCommandAsync(ctx.GuildId, created.id!.Value,
            new { description = "Edited by the live tests" }));
        Check.Equal("Edited by the live tests", edited.description, "description");
        Check.NotNull(await ctx.Rest.GetGuildCommandPermissionsAsync(ctx.GuildId), "command permissions");

        Check.Ok(await ctx.Rest.DeleteGuildCommandAsync(ctx.GuildId, created.id.Value));
        deleted = true;
    }

    [LiveTest("Global commands can be read (none are changed)")]
    public async Task GlobalCommands(LiveContext ctx)
    {
        Check.NotNull(await ctx.Rest.GetGlobalCommandsAsync(), "global commands");
    }

    [LiveTest("Application emoji: create, get, rename, delete")]
    public async Task ApplicationEmoji(LiveContext ctx)
    {
        string name = $"livetest_app_{ctx.RunId}";
        Emoji emoji = Check.Ok(await ctx.Rest.CreateApplicationEmojiAsync(name, TestAssets.PngFile(64, 64, 20, 120, 220)));
        bool deleted = false;
        ctx.Cleanup("application emoji", async () =>
        {
            if (!deleted)
            {
                await ctx.Rest.DeleteApplicationEmojiAsync(emoji.id);
            }
        });
        List<Emoji> list = Check.Ok(await ctx.Rest.ListApplicationEmojisAsync());
        Check.True(list.Any(e => e.id == emoji.id), "emoji not listed");
        Check.NotNull(await ctx.Rest.GetApplicationEmojiAsync(emoji.id), "GetApplicationEmoji");
        Emoji renamed = Check.Ok(await ctx.Rest.ModifyApplicationEmojiAsync(emoji.id, name + "_r"));
        Check.Equal(name + "_r", renamed.name, "renamed");

        // Application emojis work in any guild without the bot needing guild permissions for them
        await ctx.SendAsync($"app emoji {renamed}");
        Check.Ok(await ctx.Rest.DeleteApplicationEmojiAsync(emoji.id));
        deleted = true;
    }

    [LiveTest("Monetization and linked roles can be read")]
    public async Task ReadOnlyApplicationData(LiveContext ctx)
    {
        Check.NotNull(await ctx.Rest.ListSkusAsync(), "SKUs");
        Check.NotNull(await ctx.Rest.ListEntitlementsAsync(), "entitlements");
        Check.NotNull(await ctx.Rest.GetApplicationRoleConnectionMetadataAsync(), "role connection metadata");
    }
}
