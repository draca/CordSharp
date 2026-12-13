using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class EmbedField
    {
        [JsonProperty("inline")] public bool? IsInline;

        [JsonProperty("name")] public string Name;

        [JsonProperty("value")] public string Value;

        public EmbedField()
        {
        }

        public EmbedField(string name, string value, bool? inline)
        {
            Name = name;
            Value = value;
            IsInline = inline;
        }
    }
}