using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public enum ChannelType
    {
        GUILD_TEXT = 0,
        DM,
        GUILD_VOICE,
        GROUP_DM,
        GUILD_CATEGORY,
        GUILD_ANNOUNCEMENT,
        ANNOUNCEMENT_THREAD = 10,
        PUBLIC_THREAD,
        PRIVATE_THREAD,
        GUILD_STAGE_VOICE,
        GUILD_DIRECTORY,
        GUILD_FORUM,
        GUILD_MEDIA
    }

    public enum OverwriteType
    {
        Role = 0,
        Member = 1
    }

    /// <summary>Allows or denies permissions for one role or member in a channel</summary>
    public class PermissionOverwrite
    {
        /// <summary>Permission bits as a decimal string</summary>
        public string allow;

        public string deny;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public OverwriteType type;

        [JsonConstructor]
        public PermissionOverwrite(ulong id, OverwriteType type, string allow = "0", string deny = "0")
        {
            this.id = id;
            this.type = type;
            this.allow = allow ?? "0";
            this.deny = deny ?? "0";
        }

        public PermissionOverwrite(ulong id, OverwriteType type, Permissions allow, Permissions deny)
            : this(id, type, ((ulong)allow).ToString(), ((ulong)deny).ToString())
        {
        }
    }

    public class ThreadMetadata
    {
        public bool archived;
        public string archive_timestamp;
        public int auto_archive_duration;
        public string create_timestamp;
        public bool? invitable;
        public bool locked;
    }

    /// <summary>A tag that can be applied to posts in a forum or media channel</summary>
    public class ForumTag
    {
        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? emoji_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string emoji_name;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? id;

        public bool moderated;
        public string name;
    }

    public class Channel : DiscordObject
    {
        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> applied_tags;

        public List<ForumTag> available_tags;
        public int? bitrate;
        public int? default_auto_archive_duration;
        public int? default_thread_rate_limit_per_user;
        public int? flags;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? last_message_id;

        public string last_pin_timestamp;

        /// <summary>Thread member count, stops counting at 50</summary>
        public int? member_count;

        public int? message_count;
        public string name;
        public bool? nsfw;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? owner_id;

        /// <summary>The category of a channel, or the parent channel of a thread</summary>
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? parent_id;

        public List<PermissionOverwrite> permission_overwrites;
        public int? position;

        /// <summary>Slowmode in seconds</summary>
        public int? rate_limit_per_user;

        public List<User> recipients;
        public string rtc_region;
        public ThreadMetadata thread_metadata;
        public string topic;
        public int? total_message_sent;
        public ChannelType type;
        public int? user_limit;
        public int? video_quality_mode;

        public Channel(ulong id, ChannelType type, ulong? guild_id, string name, int? bitrate)
        {
            this.type = type;
            this.id = id;
            this.name = name;
            this.bitrate = bitrate;
            this.guild_id = guild_id ?? 0;
        }

        public bool IsThread()
        {
            return type == ChannelType.ANNOUNCEMENT_THREAD || type == ChannelType.PUBLIC_THREAD ||
                   type == ChannelType.PRIVATE_THREAD;
        }

        public bool IsVoice()
        {
            return type == ChannelType.GUILD_VOICE || type == ChannelType.GUILD_STAGE_VOICE;
        }
    }
}
