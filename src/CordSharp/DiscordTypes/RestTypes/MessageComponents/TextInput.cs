using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public enum TextInputStyles
    {
        Short = 1,
        Paragraph = 2
    }

    public class TextInput : MessageComponent
    {
        /// <summary>Null inside a Label component, which carries the label itself</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string label;
        public int? max_length;
        public int? min_length;
        public string? placeholder;
        public bool? required;
        public TextInputStyles style;
        public string? value;

        public TextInput(string custom_id, TextInputStyles style, string label, int? min_length = null,
            int? max_length = null, bool? required = null, string? value = null, string? placeholder = null) : base(
            custom_id, ComponentTypes.TextInput)
        {
            this.style = style;
            this.label = label;
            this.min_length = min_length;
            this.max_length = max_length;
            this.required = required;
            this.value = value;
            this.placeholder = placeholder;
        }
    }
}