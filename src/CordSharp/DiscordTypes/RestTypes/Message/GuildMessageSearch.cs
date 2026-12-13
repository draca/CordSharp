using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>
    ///     Filters for DiscordRest.SearchGuildMessagesAsync. Every filter is optional; list filters match any of their
    ///     values. Values in AuthorTypes and Has can be negated with a leading "-", e.g. "-bot".
    /// </summary>
    public class GuildMessageSearch
    {
        public const int MaxLimit = 25;
        public const int MaxOffset = 9975;

        /// <summary>user, bot or webhook</summary>
        public List<string> AuthorTypes = new();

        public List<ulong> AuthorIds = new();
        public List<ulong> ChannelIds = new();

        /// <summary>Full-text search on the message content, at most 1024 characters</summary>
        public string Content;

        /// <summary>image, sound, video, file, sticker, embed, link, poll or snapshot</summary>
        public List<string> Has = new();

        public bool? IncludeNsfw;

        /// <summary>1-25 results per page</summary>
        public int Limit = MaxLimit;

        public bool? MentionsEveryone;
        public List<ulong> MentionedRoleIds = new();
        public List<ulong> MentionedUserIds = new();

        /// <summary>Only messages with an id below / above this, e.g. a snowflake made from a date</summary>
        public ulong? MaxId, MinId;

        /// <summary>Skips this many results to page through them, at most 9975</summary>
        public int? Offset;

        public bool? Pinned;
        public List<ulong> RepliedToMessageIds = new();
        public List<ulong> RepliedToUserIds = new();

        /// <summary>How many words may sit between the words of Content, at most 100</summary>
        public int? Slop;

        /// <summary>true sorts oldest first; Discord's default is newest first</summary>
        public bool? SortAscending;

        /// <summary>true sorts by relevance instead of by time</summary>
        public bool? SortByRelevance;

        internal string ToQuery()
        {
            List<(string Name, object Value)> values = new()
            {
                ("limit", Math.Clamp(Limit, 1, MaxLimit)),
                ("offset", Offset is { } offset ? Math.Clamp(offset, 0, MaxOffset) : null),
                ("max_id", MaxId),
                ("min_id", MinId),
                ("slop", Slop),
                ("content", Content),
                ("mention_everyone", MentionsEveryone),
                ("pinned", Pinned),
                ("include_nsfw", IncludeNsfw),
                ("sort_by", SortByRelevance is { } relevance ? relevance ? "relevance" : "timestamp" : null),
                ("sort_order", SortAscending is { } ascending ? ascending ? "asc" : "desc" : null)
            };
            values.AddRange(AuthorTypes.Select(v => ("author_type", (object)v)));
            values.AddRange(AuthorIds.Select(v => ("author_id", (object)v)));
            values.AddRange(ChannelIds.Select(v => ("channel_id", (object)v)));
            values.AddRange(Has.Select(v => ("has", (object)v)));
            values.AddRange(MentionedUserIds.Select(v => ("mentions", (object)v)));
            values.AddRange(MentionedRoleIds.Select(v => ("mentions_role_id", (object)v)));
            values.AddRange(RepliedToUserIds.Select(v => ("replied_to_user_id", (object)v)));
            values.AddRange(RepliedToMessageIds.Select(v => ("replied_to_message_id", (object)v)));

            List<string> parts = values.Where(v => v.Value != null)
                .Select(v => $"{v.Name}={Uri.EscapeDataString(v.Value is bool b ? b ? "true" : "false" : v.Value.ToString())}")
                .ToList();
            return "?" + string.Join("&", parts);
        }
    }

    /// <summary>
    ///     One page of guild message search results. While Discord is still indexing the guild it answers 202 with
    ///     IndexNotReady set and retry_after instead of results.
    /// </summary>
    public class GuildMessageSearchResult
    {
        /// <summary>110000 while the search index is not ready</summary>
        public int? code;

        public bool? doing_deep_historical_index;
        public int? documents_indexed;

        /// <summary>Threads the found messages are in, and the bot's membership of them</summary>
        public List<ThreadMember> members;

        /// <summary>Each match is wrapped in its own array, see <see cref="Messages" /></summary>
        [JsonProperty("messages")]
        public List<List<Message>> nested_messages;

        /// <summary>Seconds to wait before searching again while the index is not ready</summary>
        public double? retry_after;

        public List<Channel> threads;
        public int? total_results;

        [JsonIgnore]
        public bool IndexNotReady => code == 110000;

        [JsonIgnore]
        public IEnumerable<Message> Messages => nested_messages?.SelectMany(m => m) ?? Enumerable.Empty<Message>();
    }
}
