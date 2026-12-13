using System.Text.Json.Serialization;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Voice.Gateway
{
    public class VoiceClientConnects
    {
        [JsonConverter(typeof(SnowflakeListConverter))]
        public ulong[] user_ids;
    }
}