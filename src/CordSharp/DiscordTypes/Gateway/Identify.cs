using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.Gateway
{
    public class Identify
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? compress;

        public int intents;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? large_threshold;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Presence presence;

        public object properties;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int[] shard;

        public string token;

        public Identify(string token, object properties, bool? compress, int? large_threshold, int[] shard,
            Presence presence, int intents)
        {
            this.token = token;
            this.properties = properties;
            this.compress = compress;
            this.large_threshold = large_threshold;
            this.shard = shard;
            this.presence = presence;
            this.intents = intents;
        }
    }
}