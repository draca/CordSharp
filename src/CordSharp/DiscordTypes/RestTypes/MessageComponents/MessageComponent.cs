using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public abstract class MessageComponent
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string? custom_id;

        /// <summary>Optional numeric id, unique within the message. Discord fills it in when it is left out.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? id;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ComponentTypes? type;

        public MessageComponent(string? custom_id, ComponentTypes? type)
        {
            this.custom_id = custom_id;
            this.type = type;
        }
    }
}
