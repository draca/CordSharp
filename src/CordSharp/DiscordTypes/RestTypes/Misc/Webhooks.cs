using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class Webhook : DiscordObject
    {
        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? application_id;

        public string avatar;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? channel_id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        public string name;

        /// <summary>Only for incoming webhooks; anyone with it can post as the webhook</summary>
        public string token;

        /// <summary>1 incoming, 2 channel follower, 3 application</summary>
        public int type;

        public string url;
        public User user;
    }

    /// <summary>The body of Execute Webhook: a message plus an optional name/avatar override</summary>
    public class WebhookMessage : Message
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string avatar_url;

        /// <summary>Forum/media webhooks: creates a post with this title</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string thread_name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string username;

        public WebhookMessage(string? content = null) : base(content: content)
        {
        }
    }
}
