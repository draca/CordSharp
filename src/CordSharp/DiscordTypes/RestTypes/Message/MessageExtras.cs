using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public enum MessageType
    {
        DEFAULT = 0,
        RECIPIENT_ADD = 1,
        RECIPIENT_REMOVE = 2,
        CALL = 3,
        CHANNEL_NAME_CHANGE = 4,
        CHANNEL_ICON_CHANGE = 5,
        CHANNEL_PINNED_MESSAGE = 6,
        USER_JOIN = 7,
        GUILD_BOOST = 8,
        GUILD_BOOST_TIER_1 = 9,
        GUILD_BOOST_TIER_2 = 10,
        GUILD_BOOST_TIER_3 = 11,
        CHANNEL_FOLLOW_ADD = 12,
        GUILD_DISCOVERY_DISQUALIFIED = 14,
        GUILD_DISCOVERY_REQUALIFIED = 15,
        GUILD_DISCOVERY_GRACE_PERIOD_INITIAL_WARNING = 16,
        GUILD_DISCOVERY_GRACE_PERIOD_FINAL_WARNING = 17,
        THREAD_CREATED = 18,
        REPLY = 19,
        CHAT_INPUT_COMMAND = 20,
        THREAD_STARTER_MESSAGE = 21,
        GUILD_INVITE_REMINDER = 22,
        CONTEXT_MENU_COMMAND = 23,
        AUTO_MODERATION_ACTION = 24,
        ROLE_SUBSCRIPTION_PURCHASE = 25,
        INTERACTION_PREMIUM_UPSELL = 26,
        STAGE_START = 27,
        STAGE_END = 28,
        STAGE_SPEAKER = 29,
        STAGE_TOPIC = 31,
        GUILD_APPLICATION_PREMIUM_SUBSCRIPTION = 32,
        GUILD_INCIDENT_ALERT_MODE_ENABLED = 36,
        GUILD_INCIDENT_ALERT_MODE_DISABLED = 37,
        GUILD_INCIDENT_REPORT_RAID = 38,
        GUILD_INCIDENT_REPORT_FALSE_ALARM = 39,
        PURCHASE_NOTIFICATION = 44,
        POLL_RESULT = 46
    }

    public class ReactionCountDetails
    {
        public int burst;
        public int normal;
    }

    /// <summary>One emoji's reactions on a message</summary>
    public class Reaction
    {
        public List<string> burst_colors;
        public int count;
        public ReactionCountDetails count_details;
        public Emoji emoji;
        public bool me;
        public bool me_burst;
    }

    /// <summary>A forwarded message. Only a subset of the message fields are filled in.</summary>
    public class MessageSnapshot
    {
        public Message message;
    }

    /// <summary>The interaction a message answers (replaces the deprecated message.interaction)</summary>
    public class MessageInteractionMetadata
    {
        public Dictionary<string, string> authorizing_integration_owners;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? interacted_message_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? original_response_message_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? target_message_id;

        public User target_user;
        public InteractionType type;
        public User user;
    }

    public class ChannelMention
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;
        public ChannelType type;
    }
}
