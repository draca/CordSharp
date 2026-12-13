using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class InteractionCallbackData
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public AllowedMentions allowed_mentions;

        /// <summary>Attachment metadata for files sent with the response (see Interaction.RespondAsync files)</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Attachment> attachments;

        /// <summary>Autocomplete results (max 25), only for APPLICATION_COMMAND_AUTOCOMPLETE_RESULT</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<CommandOptionChoice> choices;

        [JsonConverter(typeof(ComponentConverter))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<MessageComponent> components;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string content;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<Embed> embeds;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? flags;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Poll poll;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? tts;

        public InteractionCallbackData(bool? tts = null, string? content = null,
            List<MessageComponent>? components = null, List<Embed>? embeds = null, int? flags = null,
            List<Attachment>? attachments = null, AllowedMentions? allowed_mentions = null, Poll? poll = null)
        {
            this.tts = tts;
            this.content = content == null || content.Length < DiscordConstants.MaxMessageLength
                ? content
                : content.Substring(0, DiscordConstants.MaxMessageLength);
            this.components = components;
            this.embeds = embeds;
            this.flags = flags;
            this.attachments = attachments;
            this.allowed_mentions = allowed_mentions;
            this.poll = poll;
        }
    }

    /// <summary>What Discord returns for a callback sent with ?with_response=true</summary>
    public class InteractionCallbackResponse
    {
        public InteractionCallbackInfo interaction;
        public InteractionCallbackResource resource;
    }

    public class InteractionCallbackInfo
    {
        public string activity_instance_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong? response_message_id;

        public bool? response_message_ephemeral;
        public bool? response_message_loading;
        public InteractionType type;
    }

    public class InteractionCallbackResource
    {
        /// <summary>The message the response created or updated</summary>
        public Message message;

        public InteractionCallbackType type;
    }
}
