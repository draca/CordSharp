using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class GuildScheduledEventUser
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_scheduled_event_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;
    }

    /// <summary>A user subscribed to a scheduled event, from Get Guild Scheduled Event Users</summary>
    public class ScheduledEventSubscriber
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_scheduled_event_id;

        /// <summary>Only with with_member=true</summary>
        public GuildMember member;

        public User user;
    }
}
