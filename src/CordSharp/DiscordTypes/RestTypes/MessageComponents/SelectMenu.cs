using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class SelectMenu : MessageComponent
    {
        public List<ChannelType>? channel_types;
        public List<SelectDefaultValue>? default_values;
        public bool? disabled;
        public int? max_values;
        public int? min_values;
        public List<SelectOption>? options;
        public string? placeholder;

        /// <summary>Modals only: whether a choice must be made (Discord's default is true)</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? required;

        /// <summary>The chosen values in a modal submit</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string>? values;

        public SelectMenu(string custom_id, ComponentTypes component_type, List<SelectOption>? options = null,
            List<ChannelType>? channel_types = null, string? placeholder = null,
            List<SelectDefaultValue>? default_values = null, int? min_values = null, int? max_values = null,
            bool? disabled = null) : base(custom_id, component_type)
        {
            this.options = options;
            this.channel_types = channel_types;
            this.placeholder = placeholder;
            this.default_values = default_values;
            this.min_values = min_values;
            this.max_values = max_values;
            this.disabled = disabled;
        }
    }
}