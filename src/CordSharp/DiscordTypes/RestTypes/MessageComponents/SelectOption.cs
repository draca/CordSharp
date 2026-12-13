using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class SelectOption
    {
        [JsonProperty("default")] public bool? Default;

        public string? description;
        public Emoji? emoji;
        public string label;
        public string value;

        public SelectOption(string label, string value, string? description = null, Emoji? emoji = null,
            bool? @default = null)
        {
            this.label = label;
            this.value = value;
            this.description = description;
            this.emoji = emoji;
            Default = @default;
        }
    }
}