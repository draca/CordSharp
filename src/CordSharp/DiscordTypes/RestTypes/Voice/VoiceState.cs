using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class VoiceState : DiscordObject
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong guild_id;

        public string session_id;

        public bool deaf;
        public bool mute;
        public bool self_deaf;
        public bool self_mute;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? user_id;
    }
}