using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.DiscordTypes;
using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json;

namespace CordSharp
{
    /// <summary>
    ///     The less common REST endpoints. Methods that change something take an optional audit log
    ///     <c>reason</c>. "Modify" methods take an object with only the fields to change, for example
    ///     <c>new { name = "general", topic = "hi" }</c> or a Dictionary, so unset fields are left alone.
    /// </summary>
    public partial class DiscordRest
    {
        private ulong AppId => ApplicationId;

        private ulong? applicationId;

        /// <summary>
        ///     The application id for the command routes. Set it, or it is the gateway client's bot user, or without a
        ///     client the id in the bot token (a bot's user id is its application id).
        /// </summary>
        public ulong ApplicationId
        {
            get => applicationId ?? discordClient?.CurrentUser?.id ?? IdFromToken(accessToken);
            set => applicationId = value;
        }

        /// <summary>The user id a bot token starts with (base64 before the first dot), 0 when it has none</summary>
        internal static ulong IdFromToken(string token)
        {
            string first = token?.Split('.')[0];
            if (string.IsNullOrEmpty(first))
            {
                return 0;
            }

            string base64 = first.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            try
            {
                return ulong.TryParse(System.Text.Encoding.ASCII.GetString(Convert.FromBase64String(base64)),
                    out ulong id)
                    ? id
                    : 0;
            }
            catch (FormatException)
            {
                return 0;
            }
        }

        /// <summary>Builds "?a=1&amp;b=2", skipping null values</summary>
        private static string Query(params (string Name, object Value)[] values)
        {
            List<string> parts = values.Where(v => v.Value != null)
                .Select(v => $"{v.Name}={Uri.EscapeDataString(v.Value is bool b ? b ? "true" : "false" : v.Value.ToString())}")
                .ToList();
            return parts.Count == 0 ? "" : "?" + string.Join("&", parts);
        }

        // ---------------------------------------------------------------- Messages

        /// <summary>
        ///     Up to <paramref name="limit" /> (max 100) messages. Pass at most one of before/after/around to page
        ///     through the history.
        /// </summary>
        public Task<DiscordResponse<List<Message>>> GetMessagesAsync(ulong channel_id, int limit = 50, ulong? before = null, ulong? after = null, ulong? around = null, CancellationToken ct = default)
        {
            return RequestAsync<List<Message>>(HttpMethod.Get, $"/channels/{channel_id}/messages{Query(("limit", Math.Clamp(limit, 1, 100)), ("before", before), ("after", after), ("around", around))}", ct: ct);
        }

        /// <summary>
        ///     Searches messages across the guild's channels. Needs READ_MESSAGE_HISTORY in the searched channels.
        ///     Check <see cref="GuildMessageSearchResult.IndexNotReady" />: a guild that is still being indexed gets
        ///     no results and a retry_after.
        /// </summary>
        public Task<DiscordResponse<GuildMessageSearchResult>> SearchGuildMessagesAsync(ulong guild_id, GuildMessageSearch search, CancellationToken ct = default)
        {
            return RequestAsync<GuildMessageSearchResult>(HttpMethod.Get, $"/guilds/{guild_id}/messages/search{search.ToQuery()}", ct: ct);
        }

        public Task<HttpResponseMessage> UnpinMessageAsync(ulong channel_id, ulong message_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channel_id}/messages/pins/{message_id}", null, null, reason, ct: ct);
        }

        /// <summary>Publishes a message in an announcement channel to the channels following it</summary>
        public Task<DiscordResponse<Message>> CrosspostMessageAsync(ulong channel_id, ulong message_id, CancellationToken ct = default)
        {
            return RequestAsync<Message>(HttpMethod.Post, $"/channels/{channel_id}/messages/{message_id}/crosspost", ct: ct);
        }

        /// <summary>Forwards a message to another channel</summary>
        public Task<DiscordResponse<Message>> ForwardMessageAsync(ulong to_channel_id, ulong from_channel_id, ulong message_id, CancellationToken ct = default)
        {
            Message forward = new(messageReference: new MessageReference(message_id, null, from_channel_id, false)
                { type = MessageReference.Forward });
            return SendMessageAsync(to_channel_id, forward);
        }

        /// <summary>Starts a thread on an existing message</summary>
        public Task<DiscordResponse<Channel>> StartThreadFromMessageAsync(ulong channel_id, ulong message_id, string name, int? auto_archive_duration = null, string? reason = null, CancellationToken ct = default)
        {
            Dictionary<string, object> body = new() { ["name"] = name };
            if (auto_archive_duration.HasValue)
            {
                body["auto_archive_duration"] = auto_archive_duration.Value;
            }

            return RequestAsync<Channel>(HttpMethod.Post, $"/channels/{channel_id}/messages/{message_id}/threads", body, null, reason, ct: ct);
        }

        /// <summary>Ends a poll early. Only works on the bot's own polls.</summary>
        public Task<DiscordResponse<Message>> EndPollAsync(ulong channel_id, ulong message_id, CancellationToken ct = default)
        {
            return RequestAsync<Message>(HttpMethod.Post, $"/channels/{channel_id}/polls/{message_id}/expire", ct: ct);
        }

        /// <summary>The users that voted for an answer (max 100 per page, page with after)</summary>
        public async Task<List<User>> GetAnswerVotersAsync(ulong channel_id, ulong message_id, int answer_id, ulong? after = null, int limit = 100, CancellationToken ct = default)
        {
            Dictionary<string, List<User>> result = (await RequestAsync<Dictionary<string, List<User>>>(HttpMethod.Get, $"/channels/{channel_id}/polls/{message_id}/answers/{answer_id}{Query(("after", after), ("limit", limit))}", ct: ct)).Value;
            return result != null && result.TryGetValue("users", out List<User> users) ? users : null;
        }

        // ---------------------------------------------------------------- Reactions

        public Task<HttpResponseMessage> DeleteOwnReactionAsync(ulong channel_id, ulong message_id, Emoji emoji, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channel_id}/messages/{message_id}/reactions/{emoji.ToUrlEncode()}/@me", ct: ct);
        }

        public Task<HttpResponseMessage> DeleteUserReactionAsync(ulong channel_id, ulong message_id, Emoji emoji, ulong user_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channel_id}/messages/{message_id}/reactions/{emoji.ToUrlEncode()}/{user_id}", ct: ct);
        }

        /// <summary>The users that reacted with an emoji. <paramref name="type" /> 0 normal, 1 super reactions.</summary>
        public async Task<List<User>> GetReactionsAsync(ulong channel_id, ulong message_id, Emoji emoji, ulong? after = null, int limit = 25, int type = 0, CancellationToken ct = default)
        {
            return (await RequestAsync<List<User>>(HttpMethod.Get, $"/channels/{channel_id}/messages/{message_id}/reactions/{emoji.ToUrlEncode()}{Query(("type", type), ("after", after), ("limit", Math.Clamp(limit, 1, 100)))}", ct: ct)).Value;
        }

        public Task<HttpResponseMessage> DeleteAllReactionsAsync(ulong channel_id, ulong message_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channel_id}/messages/{message_id}/reactions", ct: ct);
        }

        public Task<HttpResponseMessage> DeleteAllReactionsForEmojiAsync(ulong channel_id, ulong message_id, Emoji emoji, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channel_id}/messages/{message_id}/reactions/{emoji.ToUrlEncode()}", ct: ct);
        }

        // ---------------------------------------------------------------- Channels

        public Task<DiscordResponse<Channel>> CreateGuildChannelAsync(ulong guild_id, ChannelCreate channel, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Channel>(HttpMethod.Post, $"/guilds/{guild_id}/channels", channel, null, reason, ct: ct);
        }

        public Task<DiscordResponse<Channel>> ModifyChannelAsync(ulong channel_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Channel>(HttpMethod.Patch, $"/channels/{channel_id}", changes, null, reason, ct: ct);
        }

        public async Task<List<Channel>> GetGuildChannelsAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Channel>>(HttpMethod.Get, $"/guilds/{guild_id}/channels", ct: ct)).Value;
        }

        public Task<HttpResponseMessage> ModifyGuildChannelPositionsAsync(ulong guild_id, List<PositionUpdate> positions, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Patch, $"/guilds/{guild_id}/channels", positions, ct: ct);
        }

        /// <summary>Creates or replaces the overwrite for one role or member</summary>
        public Task<HttpResponseMessage> EditChannelPermissionsAsync(ulong channel_id, PermissionOverwrite overwrite, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/channels/{channel_id}/permissions/{overwrite.id}", new { overwrite.allow, overwrite.deny, type = (int)overwrite.type }, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteChannelPermissionAsync(ulong channel_id, ulong overwrite_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{channel_id}/permissions/{overwrite_id}", null, null, reason, ct: ct);
        }

        public async Task<List<Invite>> GetChannelInvitesAsync(ulong channel_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Invite>>(HttpMethod.Get, $"/channels/{channel_id}/invites", ct: ct)).Value;
        }

        public Task<DiscordResponse<Invite>> CreateChannelInviteAsync(ulong channel_id, InviteCreate invite, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Invite>(HttpMethod.Post, $"/channels/{channel_id}/invites", invite ?? new InviteCreate(), null, reason, ct: ct);
        }

        /// <summary>Shows "bot is typing..." for about 10 seconds, or until the bot sends a message</summary>
        public Task<HttpResponseMessage> TriggerTypingIndicatorAsync(ulong channel_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Post, $"/channels/{channel_id}/typing", ct: ct);
        }

        /// <summary>Follows an announcement channel, its posts get crossposted into <paramref name="target_channel_id" /></summary>
        public Task<DiscordResponse<FollowedChannel>> FollowAnnouncementChannelAsync(ulong channel_id, ulong target_channel_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<FollowedChannel>(HttpMethod.Post, $"/channels/{channel_id}/followers", new Dictionary<string, string> { ["webhook_channel_id"] = target_channel_id.ToString() }, null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Threads

        public Task<HttpResponseMessage> JoinThreadAsync(ulong thread_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/channels/{thread_id}/thread-members/@me", ct: ct);
        }

        public Task<HttpResponseMessage> LeaveThreadAsync(ulong thread_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/channels/{thread_id}/thread-members/@me", ct: ct);
        }

        public async Task<ThreadMember> GetThreadMemberAsync(ulong thread_id, ulong user_id, bool with_member = false, CancellationToken ct = default)
        {
            return (await RequestAsync<ThreadMember>(HttpMethod.Get, $"/channels/{thread_id}/thread-members/{user_id}{Query(("with_member", with_member))}", ct: ct)).Value;
        }

        public async Task<List<ThreadMember>> ListThreadMembersAsync(ulong thread_id, bool with_member = false, ulong? after = null, int limit = 100, CancellationToken ct = default)
        {
            return (await RequestAsync<List<ThreadMember>>(HttpMethod.Get, $"/channels/{thread_id}/thread-members{Query(("with_member", with_member), ("after", after), ("limit", limit))}", ct: ct)).Value;
        }

        /// <summary>All active threads in the guild the bot can see</summary>
        public async Task<ThreadList> ListActiveGuildThreadsAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<ThreadList>(HttpMethod.Get, $"/guilds/{guild_id}/threads/active", ct: ct)).Value;
        }

        /// <param name="before">ISO8601 timestamp, for paging</param>
        public async Task<ThreadList> ListPublicArchivedThreadsAsync(ulong channel_id, string? before = null, int? limit = null, CancellationToken ct = default)
        {
            return (await RequestAsync<ThreadList>(HttpMethod.Get, $"/channels/{channel_id}/threads/archived/public{Query(("before", before), ("limit", limit))}", ct: ct)).Value;
        }

        public async Task<ThreadList> ListPrivateArchivedThreadsAsync(ulong channel_id, string? before = null, int? limit = null, CancellationToken ct = default)
        {
            return (await RequestAsync<ThreadList>(HttpMethod.Get, $"/channels/{channel_id}/threads/archived/private{Query(("before", before), ("limit", limit))}", ct: ct)).Value;
        }

        public async Task<ThreadList> ListJoinedPrivateArchivedThreadsAsync(ulong channel_id, ulong? before = null, int? limit = null, CancellationToken ct = default)
        {
            return (await RequestAsync<ThreadList>(HttpMethod.Get, $"/channels/{channel_id}/users/@me/threads/archived/private{Query(("before", before), ("limit", limit))}", ct: ct)).Value;
        }

        /// <summary>Creates a post in a forum or media channel. Attachments with file data are uploaded.</summary>
        public Task<DiscordResponse<Channel>> CreateForumPostAsync(ulong channel_id, ForumPostCreate post, string? reason = null, CancellationToken ct = default)
        {
            WithDefaults(post.message);
            return RequestAsync<Channel>(HttpMethod.Post, $"/channels/{channel_id}/threads", post, post.message != null ? GetFiles(post.message) : null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Guild

        public Task<DiscordResponse<Guild>> ModifyGuildAsync(ulong guild_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Guild>(HttpMethod.Patch, $"/guilds/{guild_id}", changes, null, reason, ct: ct);
        }

        public async Task<List<Role>> GetGuildRolesAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Role>>(HttpMethod.Get, $"/guilds/{guild_id}/roles", ct: ct)).Value;
        }

        public async Task<Role> GetGuildRoleAsync(ulong guild_id, ulong role_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Role>(HttpMethod.Get, $"/guilds/{guild_id}/roles/{role_id}", ct: ct)).Value;
        }

        /// <summary>Changes a role, e.g. <c>new { name = "Mods", color = 0xff0000 }</c></summary>
        public Task<DiscordResponse<Role>> ModifyGuildRoleAsync(ulong guild_id, ulong role_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Role>(HttpMethod.Patch, $"/guilds/{guild_id}/roles/{role_id}", changes, null, reason, ct: ct);
        }

        public Task<DiscordResponse<List<Role>>> ModifyGuildRolePositionsAsync(ulong guild_id, List<PositionUpdate> positions, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<List<Role>>(HttpMethod.Patch, $"/guilds/{guild_id}/roles", positions, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> AddGuildMemberRoleAsync(ulong guild_id, ulong user_id, ulong role_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/guilds/{guild_id}/members/{user_id}/roles/{role_id}", null, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> RemoveGuildMemberRoleAsync(ulong guild_id, ulong user_id, ulong role_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/members/{user_id}/roles/{role_id}", null, null, reason, ct: ct);
        }

        /// <summary>Kicks a member</summary>
        public Task<HttpResponseMessage> RemoveGuildMemberAsync(ulong guild_id, ulong user_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/members/{user_id}", null, null, reason, ct: ct);
        }

        /// <summary>Members whose username or nickname starts with <paramref name="query" /></summary>
        public async Task<List<GuildMember>> SearchGuildMembersAsync(ulong guild_id, string query, int limit = 100, CancellationToken ct = default)
        {
            return (await RequestAsync<List<GuildMember>>(HttpMethod.Get, $"/guilds/{guild_id}/members/search{Query(("query", query), ("limit", Math.Clamp(limit, 1, 1000)))}", ct: ct)).Value;
        }

        /// <summary>Changes the bot's own member, e.g. its nickname</summary>
        public Task<DiscordResponse<GuildMember>> ModifyCurrentMemberAsync(ulong guild_id, string nick, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<GuildMember>(HttpMethod.Patch, $"/guilds/{guild_id}/members/@me", new Dictionary<string, object> { ["nick"] = nick }, null, reason, ct: ct);
        }

        public async Task<List<Ban>> GetGuildBansAsync(ulong guild_id, ulong? after = null, ulong? before = null, int limit = 1000, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Ban>>(HttpMethod.Get, $"/guilds/{guild_id}/bans{Query(("limit", limit), ("after", after), ("before", before))}", ct: ct)).Value;
        }

        public async Task<Ban> GetGuildBanAsync(ulong guild_id, ulong user_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Ban>(HttpMethod.Get, $"/guilds/{guild_id}/bans/{user_id}", ct: ct)).Value;
        }

        /// <param name="delete_message_seconds">Also deletes the user's messages from this far back (max 604800, 7 days)</param>
        public Task<HttpResponseMessage> CreateGuildBanAsync(ulong guild_id, ulong user_id, int delete_message_seconds = 0, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/guilds/{guild_id}/bans/{user_id}", new Dictionary<string, object> { ["delete_message_seconds"] = delete_message_seconds }, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> RemoveGuildBanAsync(ulong guild_id, ulong user_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/bans/{user_id}", null, null, reason, ct: ct);
        }

        /// <summary>Bans up to 200 users at once</summary>
        public Task<DiscordResponse<BulkBanResult>> BulkGuildBanAsync(ulong guild_id, List<ulong> user_ids, int delete_message_seconds = 0, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<BulkBanResult>(HttpMethod.Post, $"/guilds/{guild_id}/bulk-ban", new Dictionary<string, object>
                {
                    ["user_ids"] = user_ids.Select(id => id.ToString()).ToList(),
                    ["delete_message_seconds"] = delete_message_seconds
                }, null, reason, ct: ct);
        }

        /// <summary>How many members a prune would remove</summary>
        public async Task<int?> GetGuildPruneCountAsync(ulong guild_id, int days = 7, List<ulong>? include_roles = null, CancellationToken ct = default)
        {
            PruneResult result = (await RequestAsync<PruneResult>(HttpMethod.Get, $"/guilds/{guild_id}/prune{Query(("days", days), ("include_roles", include_roles != null ? string.Join(",", include_roles) : null))}", ct: ct)).Value;
            return result?.pruned;
        }

        public Task<DiscordResponse<PruneResult>> BeginGuildPruneAsync(ulong guild_id, int days = 7, bool compute_prune_count = true, List<ulong>? include_roles = null, string? reason = null, CancellationToken ct = default)
        {
            Dictionary<string, object> body = new()
            {
                ["days"] = days, ["compute_prune_count"] = compute_prune_count
            };
            if (include_roles != null)
            {
                body["include_roles"] = include_roles.Select(id => id.ToString()).ToList();
            }

            return RequestAsync<PruneResult>(HttpMethod.Post, $"/guilds/{guild_id}/prune", body, null, reason, ct: ct);
        }

        public async Task<AuditLog> GetGuildAuditLogAsync(ulong guild_id, ulong? user_id = null, int? action_type = null, ulong? before = null, ulong? after = null, int limit = 50, CancellationToken ct = default)
        {
            return (await RequestAsync<AuditLog>(HttpMethod.Get, $"/guilds/{guild_id}/audit-logs{Query(("user_id", user_id), ("action_type", action_type), ("before", before), ("after", after), ("limit", Math.Clamp(limit, 1, 100)))}", ct: ct)).Value;
        }

        public async Task<List<Invite>> GetGuildInvitesAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Invite>>(HttpMethod.Get, $"/guilds/{guild_id}/invites", ct: ct)).Value;
        }

        public async Task<Invite> GetInviteAsync(string code, bool with_counts = false, CancellationToken ct = default)
        {
            return (await RequestAsync<Invite>(HttpMethod.Get, $"/invites/{Uri.EscapeDataString(code)}{Query(("with_counts", with_counts))}", ct: ct)).Value;
        }

        public Task<HttpResponseMessage> DeleteInviteAsync(string code, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/invites/{Uri.EscapeDataString(code)}", null, null, reason, ct: ct);
        }

        /// <summary>Widget settings: enabled and channel_id</summary>
        public async Task<Dictionary<string, object>> GetGuildWidgetSettingsAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Dictionary<string, object>>(HttpMethod.Get, $"/guilds/{guild_id}/widget", ct: ct)).Value;
        }

        public Task<HttpResponseMessage> ModifyGuildWidgetAsync(ulong guild_id, bool enabled, ulong? channel_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Patch, $"/guilds/{guild_id}/widget", new Dictionary<string, object> { ["enabled"] = enabled, ["channel_id"] = channel_id?.ToString() }, null, reason, ct: ct);
        }

        /// <summary>The onboarding flow (prompts, default channels) as raw JSON</summary>
        public async Task<Newtonsoft.Json.Linq.JObject> GetGuildOnboardingAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Newtonsoft.Json.Linq.JObject>(HttpMethod.Get, $"/guilds/{guild_id}/onboarding", ct: ct)).Value;
        }

        public Task<HttpResponseMessage> ModifyGuildOnboardingAsync(ulong guild_id, object onboarding, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Put, $"/guilds/{guild_id}/onboarding", onboarding, null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Members

        /// <summary>Every member of the guild, fetched 1000 at a time. Needs the GUILD_MEMBERS intent.</summary>
        public async Task<List<GuildMember>> GetAllGuildMembersAsync(ulong guild_id, CancellationToken ct = default)
        {
            List<GuildMember> all = new();
            ulong after = 0;
            while (true)
            {
                DiscordResponse<List<GuildMember>> response = await RequestAsync<List<GuildMember>>(HttpMethod.Get, $"/guilds/{guild_id}/members{Query(("limit", 1000), ("after", after))}", ct: ct);
                List<GuildMember> page = response.Value;
                if (!response.IsSuccess || page == null)
                {
                    // A failed first page is a failure, a failed later page returns what was read so far
                    return all.Count == 0 ? null : all;
                }

                all.AddRange(page);
                if (page.Count < 1000)
                {
                    return all;
                }

                after = page.Max(m => m.user?.id ?? 0);
            }
        }

        // ---------------------------------------------------------------- Emojis and stickers

        public async Task<List<Emoji>> ListGuildEmojisAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Emoji>>(HttpMethod.Get, $"/guilds/{guild_id}/emojis", ct: ct)).Value;
        }

        public async Task<Emoji> GetGuildEmojiAsync(ulong guild_id, ulong emoji_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Emoji>(HttpMethod.Get, $"/guilds/{guild_id}/emojis/{emoji_id}", ct: ct)).Value;
        }

        private static string ImageDataUri(string filepath)
        {
            string mimeType = Path.GetExtension(filepath).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".gif" => "image/gif",
                ".webp" => "image/webp",
                _ => "image/png"
            };
            return ImageDataUri(File.ReadAllBytes(filepath), mimeType);
        }

        private static string ImageDataUri(byte[] image, string mimeType)
        {
            return $"data:{mimeType};base64,{Convert.ToBase64String(image)}";
        }

        /// <summary>Uploads a guild emoji (max 256 KiB)</summary>
        public Task<DiscordResponse<Emoji>> CreateGuildEmojiAsync(ulong guild_id, string name, string filepath, List<ulong>? roles = null, string? reason = null, CancellationToken ct = default)
        {
            Dictionary<string, object> body = new() { ["name"] = name, ["image"] = ImageDataUri(filepath) };
            if (roles != null)
            {
                body["roles"] = roles.Select(r => r.ToString()).ToList();
            }

            return RequestAsync<Emoji>(HttpMethod.Post, $"/guilds/{guild_id}/emojis", body, null, reason, ct: ct);
        }

        public Task<DiscordResponse<Emoji>> ModifyGuildEmojiAsync(ulong guild_id, ulong emoji_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Emoji>(HttpMethod.Patch, $"/guilds/{guild_id}/emojis/{emoji_id}", changes, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteGuildEmojiAsync(ulong guild_id, ulong emoji_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/emojis/{emoji_id}", null, null, reason, ct: ct);
        }

        public async Task<Emoji> GetApplicationEmojiAsync(ulong emoji_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Emoji>(HttpMethod.Get, $"/applications/{AppId}/emojis/{emoji_id}", ct: ct)).Value;
        }

        public Task<DiscordResponse<Emoji>> ModifyApplicationEmojiAsync(ulong emoji_id, string name, CancellationToken ct = default)
        {
            return RequestAsync<Emoji>(HttpMethod.Patch, $"/applications/{AppId}/emojis/{emoji_id}", new Dictionary<string, object> { ["name"] = name }, ct: ct);
        }

        public async Task<List<Sticker>> ListGuildStickersAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Sticker>>(HttpMethod.Get, $"/guilds/{guild_id}/stickers", ct: ct)).Value;
        }

        public async Task<Sticker> GetGuildStickerAsync(ulong guild_id, ulong sticker_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Sticker>(HttpMethod.Get, $"/guilds/{guild_id}/stickers/{sticker_id}", ct: ct)).Value;
        }

        /// <summary>Uploads a guild sticker (png, apng, gif or lottie json, max 512 KiB)</summary>
        /// <param name="tags">The related unicode emoji name, used for autocomplete</param>
        public Task<DiscordResponse<Sticker>> CreateGuildStickerAsync(ulong guild_id, string name, string description, string tags, string filepath, string? reason = null, CancellationToken ct = default)
        {
            // Sticker uploads are plain form fields, not payload_json
            List<FormPart> parts = new()
            {
                new FormPart(new StringContent(name), "name", null),
                new FormPart(new StringContent(description ?? ""), "description", null),
                new FormPart(new StringContent(tags ?? ""), "tags", null),
                new FormPart(StickerFile(filepath), "file", Path.GetFileName(filepath))
            };
            return RequestAsync<Sticker>(HttpMethod.Post, $"/guilds/{guild_id}/stickers", null, parts, reason, ct: ct);
        }

        /// <summary>Discord identifies the sticker format by the part's content type, without one it says Invalid Asset</summary>
        private static ByteArrayContent StickerFile(string filepath)
        {
            ByteArrayContent content = new(File.ReadAllBytes(filepath));
            string type = Path.GetExtension(filepath).ToLowerInvariant() switch
            {
                ".png" or ".apng" => "image/png",
                ".gif" => "image/gif",
                ".json" => "application/json",
                _ => "application/octet-stream"
            };
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return content;
        }

        public Task<DiscordResponse<Sticker>> ModifyGuildStickerAsync(ulong guild_id, ulong sticker_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Sticker>(HttpMethod.Patch, $"/guilds/{guild_id}/stickers/{sticker_id}", changes, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteGuildStickerAsync(ulong guild_id, ulong sticker_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/stickers/{sticker_id}", null, null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Scheduled events

        public async Task<List<GuildScheduledEvent>> ListGuildScheduledEventsAsync(ulong guild_id, bool with_user_count = false, CancellationToken ct = default)
        {
            return (await RequestAsync<List<GuildScheduledEvent>>(HttpMethod.Get, $"/guilds/{guild_id}/scheduled-events{Query(("with_user_count", with_user_count))}", ct: ct)).Value;
        }

        public async Task<GuildScheduledEvent> GetGuildScheduledEventAsync(ulong guild_id, ulong event_id, bool with_user_count = false, CancellationToken ct = default)
        {
            return (await RequestAsync<GuildScheduledEvent>(HttpMethod.Get, $"/guilds/{guild_id}/scheduled-events/{event_id}{Query(("with_user_count", with_user_count))}", ct: ct)).Value;
        }

        /// <summary>Users subscribed to an event (max 100 per page)</summary>
        public async Task<List<ScheduledEventSubscriber>> GetGuildScheduledEventUsersAsync(ulong guild_id, ulong event_id, bool with_member = false, ulong? after = null, ulong? before = null, int limit = 100, CancellationToken ct = default)
        {
            return (await RequestAsync<List<ScheduledEventSubscriber>>(HttpMethod.Get, $"/guilds/{guild_id}/scheduled-events/{event_id}/users{Query(("limit", limit), ("with_member", with_member), ("before", before), ("after", after))}", ct: ct)).Value;
        }

        // ---------------------------------------------------------------- Commands

        public Task<DiscordResponse<ApplicationCommand>> EditGlobalCommandAsync(ulong command_id, object changes, CancellationToken ct = default)
        {
            return RequestAsync<ApplicationCommand>(HttpMethod.Patch, $"/applications/{AppId}/commands/{command_id}", changes, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteGlobalCommandAsync(ulong command_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/applications/{AppId}/commands/{command_id}", ct: ct);
        }

        public Task<DiscordResponse<ApplicationCommand>> EditGuildCommandAsync(ulong guild_id, ulong command_id, object changes, CancellationToken ct = default)
        {
            return RequestAsync<ApplicationCommand>(HttpMethod.Patch, $"/applications/{AppId}/guilds/{guild_id}/commands/{command_id}", changes, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteGuildCommandAsync(ulong guild_id, ulong command_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/applications/{AppId}/guilds/{guild_id}/commands/{command_id}", ct: ct);
        }

        /// <summary>
        ///     Command permission overrides in a guild. Reading works with the bot token; changing them needs a user's
        ///     OAuth2 token, so there is no edit method here.
        /// </summary>
        public async Task<List<GuildApplicationCommandPermissions>> GetGuildCommandPermissionsAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<GuildApplicationCommandPermissions>>(HttpMethod.Get, $"/applications/{AppId}/guilds/{guild_id}/commands/permissions", ct: ct)).Value;
        }

        public async Task<GuildApplicationCommandPermissions> GetCommandPermissionsAsync(ulong guild_id, ulong command_id, CancellationToken ct = default)
        {
            return (await RequestAsync<GuildApplicationCommandPermissions>(HttpMethod.Get, $"/applications/{AppId}/guilds/{guild_id}/commands/{command_id}/permissions", ct: ct)).Value;
        }

        // ---------------------------------------------------------------- Webhooks

        public Task<DiscordResponse<Webhook>> CreateWebhookAsync(ulong channel_id, string name, string? avatarFile = null, string? reason = null, CancellationToken ct = default)
        {
            Dictionary<string, object> body = new() { ["name"] = name };
            if (avatarFile != null)
            {
                body["avatar"] = ImageDataUri(avatarFile);
            }

            return RequestAsync<Webhook>(HttpMethod.Post, $"/channels/{channel_id}/webhooks", body, null, reason, ct: ct);
        }

        public async Task<List<Webhook>> GetChannelWebhooksAsync(ulong channel_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Webhook>>(HttpMethod.Get, $"/channels/{channel_id}/webhooks", ct: ct)).Value;
        }

        public async Task<List<Webhook>> GetGuildWebhooksAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Webhook>>(HttpMethod.Get, $"/guilds/{guild_id}/webhooks", ct: ct)).Value;
        }

        public async Task<Webhook> GetWebhookAsync(ulong webhook_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Webhook>(HttpMethod.Get, $"/webhooks/{webhook_id}", ct: ct)).Value;
        }

        /// <summary>Changes name, avatar or channel_id</summary>
        public Task<DiscordResponse<Webhook>> ModifyWebhookAsync(ulong webhook_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<Webhook>(HttpMethod.Patch, $"/webhooks/{webhook_id}", changes, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteWebhookAsync(ulong webhook_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/webhooks/{webhook_id}", null, null, reason, ct: ct);
        }

        /// <summary>Posts as the webhook. With <paramref name="wait" /> Discord returns the created message.</summary>
        /// <param name="thread_id">Post into a thread of the webhook's channel</param>
        public Task<DiscordResponse<Message>> ExecuteWebhookAsync(ulong webhook_id, string webhook_token, WebhookMessage message, bool wait = true, ulong? thread_id = null, CancellationToken ct = default)
        {
            WithDefaults(message);
            return RequestAsync<Message>(HttpMethod.Post, $"/webhooks/{webhook_id}/{webhook_token}{Query(("wait", wait), ("thread_id", thread_id))}", message, GetFiles(message), ct: ct);
        }

        public async Task<Message> GetWebhookMessageAsync(ulong webhook_id, string webhook_token, ulong message_id, ulong? thread_id = null, CancellationToken ct = default)
        {
            return (await RequestAsync<Message>(HttpMethod.Get, $"/webhooks/{webhook_id}/{webhook_token}/messages/{message_id}{Query(("thread_id", thread_id))}", ct: ct)).Value;
        }

        public Task<DiscordResponse<Message>> EditWebhookMessageAsync(ulong webhook_id, string webhook_token, ulong message_id, Message message, ulong? thread_id = null, CancellationToken ct = default)
        {
            WithDefaults(message);
            MessageEdit edit = new()
            {
                content = message.content,
                embeds = message.embeds,
                flags = message.flags,
                allowed_mentions = message.allowed_mentions,
                components = message.components,
                attachments = message.attachments
            };
            return RequestAsync<Message>(HttpMethod.Patch, $"/webhooks/{webhook_id}/{webhook_token}/messages/{message_id}{Query(("thread_id", thread_id))}", edit, GetFiles(message), ct: ct);
        }

        public Task<HttpResponseMessage> DeleteWebhookMessageAsync(ulong webhook_id, string webhook_token, ulong message_id, ulong? thread_id = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/webhooks/{webhook_id}/{webhook_token}/messages/{message_id}{Query(("thread_id", thread_id))}", ct: ct);
        }

        // ---------------------------------------------------------------- Auto moderation

        public async Task<List<AutoModerationRule>> ListAutoModerationRulesAsync(ulong guild_id, CancellationToken ct = default)
        {
            return (await RequestAsync<List<AutoModerationRule>>(HttpMethod.Get, $"/guilds/{guild_id}/auto-moderation/rules", ct: ct)).Value;
        }

        public async Task<AutoModerationRule> GetAutoModerationRuleAsync(ulong guild_id, ulong rule_id, CancellationToken ct = default)
        {
            return (await RequestAsync<AutoModerationRule>(HttpMethod.Get, $"/guilds/{guild_id}/auto-moderation/rules/{rule_id}", ct: ct)).Value;
        }

        public Task<DiscordResponse<AutoModerationRule>> CreateAutoModerationRuleAsync(ulong guild_id, AutoModerationRule rule, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<AutoModerationRule>(HttpMethod.Post, $"/guilds/{guild_id}/auto-moderation/rules", rule, null, reason, ct: ct);
        }

        public Task<DiscordResponse<AutoModerationRule>> ModifyAutoModerationRuleAsync(ulong guild_id, ulong rule_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<AutoModerationRule>(HttpMethod.Patch, $"/guilds/{guild_id}/auto-moderation/rules/{rule_id}", changes, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteAutoModerationRuleAsync(ulong guild_id, ulong rule_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/auto-moderation/rules/{rule_id}", null, null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Users

        /// <summary>Changes the bot's username, avatar or banner, e.g. <c>new { username = "bot" }</c></summary>
        public Task<DiscordResponse<User>> ModifyCurrentUserAsync(object changes, CancellationToken ct = default)
        {
            return RequestAsync<User>(HttpMethod.Patch, "/users/@me", changes, ct: ct);
        }

        /// <summary>The guilds the bot is in, 200 per page</summary>
        public async Task<List<PartialGuild>> GetCurrentUserGuildsAsync(ulong? after = null, ulong? before = null, int limit = 200, bool with_counts = false, CancellationToken ct = default)
        {
            return (await RequestAsync<List<PartialGuild>>(HttpMethod.Get, $"/users/@me/guilds{Query(("before", before), ("after", after), ("limit", limit), ("with_counts", with_counts))}", ct: ct)).Value;
        }

        public async Task<Application> GetCurrentApplicationAsync(CancellationToken ct = default)
        {
            return (await RequestAsync<Application>(HttpMethod.Get, "/applications/@me", ct: ct)).Value;
        }

        // ---------------------------------------------------------------- Voice and stage

        /// <summary>
        ///     Stage channels: <paramref name="suppress" /> false makes the bot a speaker, true moves it to the
        ///     audience. <paramref name="requestToSpeak" /> raises its hand instead.
        /// </summary>
        public Task<HttpResponseMessage> ModifyCurrentUserVoiceStateAsync(ulong guild_id, ulong channel_id, bool? suppress = null, bool requestToSpeak = false, CancellationToken ct = default)
        {
            Dictionary<string, object> body = new() { ["channel_id"] = channel_id.ToString() };
            if (suppress.HasValue)
            {
                body["suppress"] = suppress.Value;
            }

            if (requestToSpeak)
            {
                body["request_to_speak_timestamp"] = DateTime.UtcNow.ToString("o");
            }

            return RequestAsync(HttpMethod.Patch, $"/guilds/{guild_id}/voice-states/@me", body, ct: ct);
        }

        /// <summary>The bot's voice state in the guild. Fails with 404 (Unknown Voice State) when it isn't in a voice channel.</summary>
        public Task<DiscordResponse<VoiceState>> GetCurrentUserVoiceStateAsync(ulong guild_id, CancellationToken ct = default)
        {
            return RequestAsync<VoiceState>(HttpMethod.Get, $"/guilds/{guild_id}/voice-states/@me", ct: ct);
        }

        /// <summary>A user's voice state in the guild. Fails with 404 (Unknown Voice State) when they aren't in a voice channel.</summary>
        public Task<DiscordResponse<VoiceState>> GetUserVoiceStateAsync(ulong guild_id, ulong user_id, CancellationToken ct = default)
        {
            return RequestAsync<VoiceState>(HttpMethod.Get, $"/guilds/{guild_id}/voice-states/{user_id}", ct: ct);
        }

        /// <summary>Stage channels: invite a user to speak (suppress false) or move them to the audience</summary>
        public Task<HttpResponseMessage> ModifyUserVoiceStateAsync(ulong guild_id, ulong user_id, ulong channel_id, bool suppress, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Patch, $"/guilds/{guild_id}/voice-states/{user_id}", new Dictionary<string, object> { ["channel_id"] = channel_id.ToString(), ["suppress"] = suppress }, ct: ct);
        }

        public Task<DiscordResponse<StageInstance>> CreateStageInstanceAsync(ulong channel_id, string topic, bool send_start_notification = false, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<StageInstance>(HttpMethod.Post, "/stage-instances", new Dictionary<string, object>
                {
                    ["channel_id"] = channel_id.ToString(), ["topic"] = topic,
                    ["send_start_notification"] = send_start_notification
                }, null, reason, ct: ct);
        }

        public async Task<StageInstance> GetStageInstanceAsync(ulong channel_id, CancellationToken ct = default)
        {
            return (await RequestAsync<StageInstance>(HttpMethod.Get, $"/stage-instances/{channel_id}", ct: ct)).Value;
        }

        public Task<DiscordResponse<StageInstance>> ModifyStageInstanceAsync(ulong channel_id, string topic, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<StageInstance>(HttpMethod.Patch, $"/stage-instances/{channel_id}", new Dictionary<string, object> { ["topic"] = topic }, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteStageInstanceAsync(ulong channel_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/stage-instances/{channel_id}", null, null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Soundboard

        /// <summary>
        ///     Plays a soundboard sound in the voice channel the bot is connected to. Sounds from another guild need
        ///     <paramref name="source_guild_id" />.
        /// </summary>
        public Task<HttpResponseMessage> SendSoundboardSoundAsync(ulong channel_id, ulong sound_id, ulong? source_guild_id = null, CancellationToken ct = default)
        {
            Dictionary<string, object> body = new() { ["sound_id"] = sound_id.ToString() };
            if (source_guild_id.HasValue)
            {
                body["source_guild_id"] = source_guild_id.Value.ToString();
            }

            return RequestAsync(HttpMethod.Post, $"/channels/{channel_id}/send-soundboard-sound", body, ct: ct);
        }

        public async Task<List<SoundboardSound>> ListDefaultSoundboardSoundsAsync(CancellationToken ct = default)
        {
            return (await RequestAsync<List<SoundboardSound>>(HttpMethod.Get, "/soundboard-default-sounds", ct: ct)).Value;
        }

        public async Task<List<SoundboardSound>> ListGuildSoundboardSoundsAsync(ulong guild_id, CancellationToken ct = default)
        {
            Dictionary<string, List<SoundboardSound>> result = (await RequestAsync<Dictionary<string, List<SoundboardSound>>>(HttpMethod.Get, $"/guilds/{guild_id}/soundboard-sounds", ct: ct)).Value;
            return result != null && result.TryGetValue("items", out List<SoundboardSound> items) ? items : null;
        }

        public async Task<SoundboardSound> GetGuildSoundboardSoundAsync(ulong guild_id, ulong sound_id, CancellationToken ct = default)
        {
            return (await RequestAsync<SoundboardSound>(HttpMethod.Get, $"/guilds/{guild_id}/soundboard-sounds/{sound_id}", ct: ct)).Value;
        }

        /// <summary>Uploads a sound (mp3 or ogg, max 512 KiB, max 5.2 s)</summary>
        public Task<DiscordResponse<SoundboardSound>> CreateGuildSoundboardSoundAsync(ulong guild_id, string name, string filepath, double? volume = null, string? emoji_name = null, string? reason = null, CancellationToken ct = default)
        {
            string mime = Path.GetExtension(filepath).ToLowerInvariant() == ".ogg" ? "audio/ogg" : "audio/mpeg";
            Dictionary<string, object> body = new()
            {
                ["name"] = name,
                ["sound"] = $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(filepath))}"
            };
            if (volume.HasValue)
            {
                body["volume"] = volume.Value;
            }

            if (emoji_name != null)
            {
                body["emoji_name"] = emoji_name;
            }

            return RequestAsync<SoundboardSound>(HttpMethod.Post, $"/guilds/{guild_id}/soundboard-sounds", body, null, reason, ct: ct);
        }

        public Task<DiscordResponse<SoundboardSound>> ModifyGuildSoundboardSoundAsync(ulong guild_id, ulong sound_id, object changes, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync<SoundboardSound>(HttpMethod.Patch, $"/guilds/{guild_id}/soundboard-sounds/{sound_id}", changes, null, reason, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteGuildSoundboardSoundAsync(ulong guild_id, ulong sound_id, string? reason = null, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/guilds/{guild_id}/soundboard-sounds/{sound_id}", null, null, reason, ct: ct);
        }

        // ---------------------------------------------------------------- Monetization and linked roles

        public async Task<List<Sku>> ListSkusAsync(CancellationToken ct = default)
        {
            return (await RequestAsync<List<Sku>>(HttpMethod.Get, $"/applications/{AppId}/skus", ct: ct)).Value;
        }

        public async Task<List<Entitlement>> ListEntitlementsAsync(ulong? user_id = null, ulong? guild_id = null, bool exclude_ended = false, ulong? after = null, int limit = 100, CancellationToken ct = default)
        {
            return (await RequestAsync<List<Entitlement>>(HttpMethod.Get, $"/applications/{AppId}/entitlements{Query(("user_id", user_id), ("guild_id", guild_id), ("exclude_ended", exclude_ended), ("after", after), ("limit", limit))}", ct: ct)).Value;
        }

        public async Task<Entitlement> GetEntitlementAsync(ulong entitlement_id, CancellationToken ct = default)
        {
            return (await RequestAsync<Entitlement>(HttpMethod.Get, $"/applications/{AppId}/entitlements/{entitlement_id}", ct: ct)).Value;
        }

        /// <summary>Marks a one-time purchase as used up</summary>
        public Task<HttpResponseMessage> ConsumeEntitlementAsync(ulong entitlement_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Post, $"/applications/{AppId}/entitlements/{entitlement_id}/consume", ct: ct);
        }

        /// <param name="owner_type">1 guild, 2 user</param>
        public Task<DiscordResponse<Entitlement>> CreateTestEntitlementAsync(ulong sku_id, ulong owner_id, int owner_type, CancellationToken ct = default)
        {
            return RequestAsync<Entitlement>(HttpMethod.Post, $"/applications/{AppId}/entitlements", new Dictionary<string, object>
                {
                    ["sku_id"] = sku_id.ToString(), ["owner_id"] = owner_id.ToString(), ["owner_type"] = owner_type
                }, ct: ct);
        }

        public Task<HttpResponseMessage> DeleteTestEntitlementAsync(ulong entitlement_id, CancellationToken ct = default)
        {
            return RequestAsync(HttpMethod.Delete, $"/applications/{AppId}/entitlements/{entitlement_id}", ct: ct);
        }

        public async Task<List<ApplicationRoleConnectionMetadata>> GetApplicationRoleConnectionMetadataAsync(CancellationToken ct = default)
        {
            return (await RequestAsync<List<ApplicationRoleConnectionMetadata>>(HttpMethod.Get, $"/applications/{AppId}/role-connections/metadata", ct: ct)).Value;
        }

        public Task<DiscordResponse<List<ApplicationRoleConnectionMetadata>>> UpdateApplicationRoleConnectionMetadataAsync(List<ApplicationRoleConnectionMetadata> metadata, CancellationToken ct = default)
        {
            return RequestAsync<List<ApplicationRoleConnectionMetadata>>(HttpMethod.Put, $"/applications/{AppId}/role-connections/metadata", metadata, ct: ct);
        }
    }
}
