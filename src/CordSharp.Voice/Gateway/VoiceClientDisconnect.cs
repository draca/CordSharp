using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json;

namespace CordSharp.Voice.Gateway
{
    public class VoiceClientDisconnect
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong user_id;
    }
}