using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CordSharp.DiscordTypes.RestTypes
{
    public enum WebhookEventPayloadType
    {
        /// <summary>Sent when the URL is saved in the Developer Portal, answered with 204</summary>
        PING = 0,
        EVENT = 1
    }

    /// <summary>What Discord POSTs to the application's Event Webhooks URL</summary>
    public class WebhookEventPayload
    {
        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong application_id;

        [JsonProperty("event")] public WebhookEventBody Event;

        public WebhookEventPayloadType type;

        /// <summary>Always 1 so far</summary>
        public int version;
    }

    public class WebhookEventBody
    {
        /// <summary>Shape depends on <see cref="type" /></summary>
        public JObject data;

        /// <summary>ISO 8601</summary>
        public string timestamp;

        /// <summary>APPLICATION_AUTHORIZED, ENTITLEMENT_CREATE, ...</summary>
        public string type;
    }

    /// <summary>Someone added the app to a guild (integration_type 0) or to their account (1)</summary>
    public class ApplicationAuthorized
    {
        /// <summary>Only for guild installs</summary>
        public Guild guild;

        /// <summary>0 guild install, 1 user install</summary>
        public int? integration_type;

        public List<string> scopes;

        /// <summary>The user who added the app</summary>
        public User user;
    }

    /// <summary>A user removed the app from their account</summary>
    public class ApplicationDeauthorized
    {
        public User user;
    }
}
