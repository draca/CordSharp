using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class ThreadMember : DiscordObject
    {
        public int flags;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        /// <summary>The thread id</summary>
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? id;

        public string join_timestamp;

        /// <summary>Only with with_member=true</summary>
        public GuildMember member;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? user_id;
    }

    public class ThreadList
    {
        public bool has_more;
        public List<ThreadMember> members;
        public List<Channel> threads;
    }

    /// <summary>THREAD_LIST_SYNC</summary>
    public class ThreadListSync
    {
        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> channel_ids;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public List<ThreadMember> members;
        public List<Channel> threads;
    }

    /// <summary>THREAD_MEMBERS_UPDATE</summary>
    public class ThreadMembersUpdate
    {
        public List<ThreadMember> added_members;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public int member_count;

        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> removed_member_ids;
    }

    /// <summary>Creates a post in a forum or media channel</summary>
    public class ForumPostCreate
    {
        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> applied_tags;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? auto_archive_duration;

        public Message message;
        public string name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? rate_limit_per_user;

        public ForumPostCreate(string name, Message message, List<ulong>? applied_tags = null)
        {
            this.name = name;
            this.message = message;
            this.applied_tags = applied_tags;
        }
    }

    /// <summary>The fields for creating a guild channel. Leave a field null to use Discord's default.</summary>
    public class ChannelCreate
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ForumTag> available_tags;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? bitrate;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? default_auto_archive_duration;

        public string name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? nsfw;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? parent_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<PermissionOverwrite> permission_overwrites;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? position;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? rate_limit_per_user;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string topic;

        public ChannelType type;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? user_limit;

        public ChannelCreate(string name, ChannelType type = ChannelType.GUILD_TEXT)
        {
            this.name = name;
            this.type = type;
        }
    }

    /// <summary>One entry for Modify Guild Channel/Role Positions</summary>
    public class PositionUpdate
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? lock_permissions;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? parent_id;

        public int? position;

        public PositionUpdate(ulong id, int? position)
        {
            this.id = id;
            this.position = position;
        }
    }

    /// <summary>CHANNEL_PINS_UPDATE</summary>
    public class ChannelPinsUpdate
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        public string last_pin_timestamp;
    }
}
