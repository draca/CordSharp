using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class VoiceServerUpdate
    {
        public string endpoint = "";

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public string token = "";

        public VoiceServerUpdate(string token, ulong guild_id, string endpoint)
        {
            this.token = token;
            this.guild_id = guild_id;
            this.endpoint = endpoint;
        }
    }
}