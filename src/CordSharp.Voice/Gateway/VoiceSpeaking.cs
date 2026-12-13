using Newtonsoft.Json;

namespace CordSharp.Voice.Gateway
{
    internal class VoiceSpeaking
    {
        public VoiceSpeaking(int speaking, int? delay, uint? sSRC, ulong? userId)
        {
            Speaking = speaking;
            Delay = delay;
            SSRC = sSRC;
            UserId = userId;
        }

        [JsonProperty("speaking")] public int Speaking { get; set; }

        [JsonProperty("delay", NullValueHandling = NullValueHandling.Ignore)]
        public int? Delay { get; set; }

        [JsonProperty("ssrc", NullValueHandling = NullValueHandling.Ignore)]
        public uint? SSRC { get; set; }

        [JsonProperty("user_id", NullValueHandling = NullValueHandling.Ignore)]
        public ulong? UserId { get; set; }
    }
}