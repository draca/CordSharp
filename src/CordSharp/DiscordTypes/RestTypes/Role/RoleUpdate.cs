using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class RoleUpdate
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id = 0;

        public Role role;
    }
}