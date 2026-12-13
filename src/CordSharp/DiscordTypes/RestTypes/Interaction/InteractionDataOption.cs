using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class InteractionDataOption
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<CommandOptionChoice>? choices;

        public string name;
        public List<InteractionDataOption>? options;
        public bool? required;
        public CommandOptionType type;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string? value;

        public InteractionDataOption(string name, CommandOptionType type, string? value,
            List<InteractionDataOption>? options, bool? required = false, List<CommandOptionChoice>? choices = null)
        {
            this.name = name;
            this.type = type;
            this.value = value;
            this.options = options;
            this.required = required;
            this.choices = choices;
        }
    }
}