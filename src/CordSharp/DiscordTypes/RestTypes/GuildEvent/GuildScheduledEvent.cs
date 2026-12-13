using System;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class GuildScheduledEvent
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? channel_id;

        public User? creator;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? creator_id;

        public string? description;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong? entity_id;

        public EventEntityMetadata entity_metadata;
        public GuildEventEntityTypes entity_type;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;
        public int privacy_level = 2;
        public string scheduled_end_time;
        public string scheduled_start_time;


        [JsonConstructor]
        public GuildScheduledEvent(ulong id, ulong guild_id, ulong? channel_id, ulong? creator_id, string name,
            string description, int privacy_level, GuildEventEntityTypes entity_type, ulong? entity_id, User creator,
            string scheduled_start_time, string scheduled_end_time, EventEntityMetadata entity_metadata)
        {
            this.id = id;
            this.guild_id = guild_id;
            this.channel_id = channel_id;
            this.creator_id = creator_id;
            this.name = name;
            this.description = description;
            this.privacy_level = privacy_level;
            this.entity_type = entity_type;
            this.entity_id = entity_id;
            this.creator = creator;
            this.scheduled_start_time = scheduled_start_time;
            this.scheduled_end_time = scheduled_end_time;
            this.entity_metadata = entity_metadata;
        }

        public GuildScheduledEvent(ulong id, ulong guild_id, string name, string description,
            DateTimeOffset scheduled_start_time, DateTimeOffset scheduled_end_time, ulong? channel_id = null,
            ulong? creator_id = null, GuildEventEntityTypes entity_type = GuildEventEntityTypes.EXTERNAL,
            ulong? entity_id = null, User? creator = null, string location = "discord")
        {
            this.id = id;
            this.guild_id = guild_id;
            this.channel_id = channel_id;
            this.creator_id = creator_id;
            this.name = name;
            this.description = description;
            this.entity_type = entity_type;
            this.entity_id = entity_id;
            this.creator = creator;
            this.scheduled_start_time = scheduled_start_time.ToString("o");
            this.scheduled_end_time = scheduled_end_time.ToString("o");
            entity_metadata = new EventEntityMetadata(location);
        }
    }
}