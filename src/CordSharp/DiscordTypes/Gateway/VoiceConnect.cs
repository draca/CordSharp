using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.Gateway
{
    public class VoiceConnect
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? channel_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong guild_id;

        public bool self_deaf;
        public bool self_mute;

        public VoiceConnect(ulong guild_id, ulong? channel_id, bool self_mute, bool self_deaf)
        {
            this.guild_id = guild_id;
            this.channel_id = channel_id;
            this.self_mute = self_mute;
            this.self_deaf = self_deaf;
        }
    }
}