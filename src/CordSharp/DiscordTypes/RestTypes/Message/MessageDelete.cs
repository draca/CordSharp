using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class MessageDelete
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;
    }
}