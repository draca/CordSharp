using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class GuildUnavailable
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public bool? unavailable;
    }
}