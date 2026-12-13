using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class RoleDelete
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id = 0;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong role_id = 0;
    }
}