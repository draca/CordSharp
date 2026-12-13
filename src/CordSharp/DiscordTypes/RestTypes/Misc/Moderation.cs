using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Ban
    {
        public string reason;
        public User user;
    }

    public class BulkBanResult
    {
        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> banned_users;

        [JsonConverter(typeof(SnowflakeListConverter))]
        public List<ulong> failed_users;
    }

    public class PruneResult
    {
        /// <summary>Null when compute_prune_count was false</summary>
        public int? pruned;
    }

    public class AuditLogChange
    {
        public string key;
        public JToken new_value;
        public JToken old_value;
    }

    public class AuditLogEntry : DiscordObject
    {
        public int action_type;
        public List<AuditLogChange> changes;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public JObject options;
        public string reason;
        public string target_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? user_id;
    }

    public class AuditLog
    {
        public List<AuditLogEntry> audit_log_entries;
        public List<AutoModerationRule> auto_moderation_rules;
        public List<GuildScheduledEvent> guild_scheduled_events;
        public List<JObject> integrations;
        public List<Channel> threads;
        public List<User> users;
        public List<Webhook> webhooks;
    }

    public enum AutoModerationTriggerType
    {
        KEYWORD = 1,
        SPAM = 3,
        KEYWORD_PRESET = 4,
        MENTION_SPAM = 5,
        MEMBER_PROFILE = 6
    }

    public enum AutoModerationActionType
    {
        BLOCK_MESSAGE = 1,
        SEND_ALERT_MESSAGE = 2,
        TIMEOUT = 3,
        BLOCK_MEMBER_INTERACTION = 4
    }

    public class AutoModerationTriggerMetadata
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> allow_list;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> keyword_filter;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? mention_raid_protection_enabled;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? mention_total_limit;

        /// <summary>1 profanity, 2 sexual content, 3 slurs</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<int> presets;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> regex_patterns;
    }

    public class AutoModerationActionMetadata
    {
        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? channel_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string custom_message;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? duration_seconds;
    }

    public class AutoModerationAction
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public AutoModerationActionMetadata metadata;

        public AutoModerationActionType type;
    }

    public class AutoModerationRule : DiscordObject
    {
        public List<AutoModerationAction> actions;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? creator_id;

        public bool enabled;

        /// <summary>1 MESSAGE_SEND, 2 MEMBER_UPDATE</summary>
        public int event_type = 1;

        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> exempt_channels;

        [JsonConverter(typeof(SnowflakeListConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ulong> exempt_roles;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? id;

        public string name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public AutoModerationTriggerMetadata trigger_metadata;

        public AutoModerationTriggerType trigger_type;
    }

    /// <summary>AUTO_MODERATION_ACTION_EXECUTION</summary>
    public class AutoModerationActionExecution
    {
        public AutoModerationAction action;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? alert_system_message_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? channel_id;

        public string content;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public string matched_content;
        public string matched_keyword;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? message_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong rule_id;

        public AutoModerationTriggerType rule_trigger_type;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;
    }
}
