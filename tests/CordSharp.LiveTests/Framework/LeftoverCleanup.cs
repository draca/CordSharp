using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.LiveTests.Framework;

/// <summary>--cleanup: deletes everything named livetest* that a crashed or --keep run left in the guild</summary>
public static class LeftoverCleanup
{
    public static async Task RunAsync(LiveContext ctx)
    {
        ulong g = ctx.GuildId;
        int deleted = 0;

        async Task Delete(string what, string name, Func<Task<HttpResponseMessage>> call)
        {
            HttpResponseMessage response = await call();
            Console.WriteLine($"  {(response.IsSuccessStatusCode ? "deleted" : $"FAILED ({(int)response.StatusCode})")} {what} {name}");
            if (response.IsSuccessStatusCode)
            {
                deleted++;
            }
        }

        bool Ours(string name) => name != null && name.StartsWith(LiveContext.Prefix, StringComparison.OrdinalIgnoreCase);

        // Children before their categories
        foreach (Channel c in (await ctx.Rest.GetGuildChannelsAsync(g) ?? new List<Channel>())
                 .Where(c => Ours(c.name)).OrderBy(c => c.type == ChannelType.GUILD_CATEGORY))
        {
            await Delete("channel", c.name, () => ctx.Rest.DeleteChannelAsync(c.id, "live test cleanup"));
        }

        foreach (Role r in (await ctx.Rest.GetGuildRolesAsync(g) ?? new List<Role>()).Where(r => Ours(r.name)))
        {
            await Delete("role", r.name, () => ctx.Rest.DeleteRoleAsync(g, r.id, "live test cleanup"));
        }

        foreach (Emoji e in (await ctx.Rest.ListGuildEmojisAsync(g) ?? new List<Emoji>()).Where(e => Ours(e.name)))
        {
            await Delete("emoji", e.name, () => ctx.Rest.DeleteGuildEmojiAsync(g, e.id, "live test cleanup"));
        }

        foreach (Sticker s in (await ctx.Rest.ListGuildStickersAsync(g) ?? new List<Sticker>()).Where(s => Ours(s.name)))
        {
            await Delete("sticker", s.name, () => ctx.Rest.DeleteGuildStickerAsync(g, s.id, "live test cleanup"));
        }

        foreach (GuildScheduledEvent e in (await ctx.Rest.ListGuildScheduledEventsAsync(g) ?? new List<GuildScheduledEvent>())
                 .Where(e => Ours(e.name)))
        {
            await Delete("scheduled event", e.name, () => ctx.Rest.DeleteGuildScheduledEventAsync(g, e.id));
        }

        foreach (AutoModerationRule r in (await ctx.Rest.ListAutoModerationRulesAsync(g) ?? new List<AutoModerationRule>())
                 .Where(r => Ours(r.name)))
        {
            await Delete("automod rule", r.name, () => ctx.Rest.DeleteAutoModerationRuleAsync(g, r.id!.Value, "live test cleanup"));
        }

        foreach (Webhook w in (await ctx.Rest.GetGuildWebhooksAsync(g) ?? new List<Webhook>()).Where(w => Ours(w.name)))
        {
            await Delete("webhook", w.name, () => ctx.Rest.DeleteWebhookAsync(w.id, "live test cleanup"));
        }

        foreach (SoundboardSound s in (await ctx.Rest.ListGuildSoundboardSoundsAsync(g) ?? new List<SoundboardSound>())
                 .Where(s => Ours(s.name)))
        {
            await Delete("soundboard sound", s.name, () => ctx.Rest.DeleteGuildSoundboardSoundAsync(g, s.sound_id, "live test cleanup"));
        }

        foreach (ApplicationCommand c in (await ctx.Rest.GetGuildCommandsAsync(g) ?? new List<ApplicationCommand>())
                 .Where(c => Ours(c.name)))
        {
            await Delete("guild command", c.name, () => ctx.Rest.DeleteGuildCommandAsync(g, c.id!.Value));
        }

        foreach (Emoji e in (await ctx.Rest.ListApplicationEmojisAsync()).Value?.Where(e => Ours(e.name)) ?? Enumerable.Empty<Emoji>())
        {
            await Delete("application emoji", e.name, () => ctx.Rest.DeleteApplicationEmojiAsync(e.id));
        }

        Console.WriteLine($"Removed {deleted} leftover object(s).");
    }
}
