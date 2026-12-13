using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    /// <summary>The fields Discord accepts when editing a message</summary>
    public class MessageEdit
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public AllowedMentions allowed_mentions;

        /// <summary>The attachments to keep plus new ones. Leaving it out keeps all existing attachments.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Attachment> attachments;

        [JsonConverter(typeof(ComponentConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<MessageComponent> components;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string content;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Embed> embeds;

        /// <summary>Only SUPPRESS_EMBEDS (and IS_COMPONENTS_V2, which can't be removed) can be changed</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? flags;
    }
}
