using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes.Voice
{
    public class VoiceModifyState
    {
        [JsonConverter(typeof(SnowflakeConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? channel_id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string request_to_speak_timestamp;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? supress;

        public VoiceModifyState(ulong? channel_id = null, bool? supress = null,
            string? request_to_speak_timestamp = null)
        {
            this.channel_id = channel_id;
            this.supress = supress;
            this.request_to_speak_timestamp = request_to_speak_timestamp;
        }
    }
}