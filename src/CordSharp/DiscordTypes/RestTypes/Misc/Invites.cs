using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Invite : DiscordObject
    {
        public int? approximate_member_count;
        public int? approximate_presence_count;
        public Channel channel;
        public string code;
        public string created_at;
        public string expires_at;
        public Guild guild;
        public User inviter;
        public int? max_age;
        public int? max_uses;
        public bool? temporary;
        public int? type;
        public int? uses;
    }

    public class InviteCreate
    {
        /// <summary>Seconds until it expires, 0 never. Default 86400.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? max_age;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? max_uses;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? temporary;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? unique;
    }

    /// <summary>INVITE_CREATE / INVITE_DELETE</summary>
    public class InviteEvent
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        public string code;
        public string created_at;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        public User inviter;
        public int? max_age;
        public int? max_uses;
        public bool? temporary;
        public int? uses;
    }

    public class FollowedChannel
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong webhook_id;
    }
}
