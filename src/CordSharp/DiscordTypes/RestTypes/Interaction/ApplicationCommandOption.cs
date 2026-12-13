using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class ApplicationCommandOption
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<CommandOptionChoice> choices;

        public string description;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> description_localizations;

        public string name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> name_localizations;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<ApplicationCommandOption> options;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public bool? required;

        public CommandOptionType type;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public object? value;

        public ApplicationCommandOption(string name, string description, CommandOptionType type, object value,
            List<ApplicationCommandOption> options, bool? required, List<CommandOptionChoice>? choices = null)
        {
            this.name = name;
            this.type = type;
            this.description = description;


            if (type == CommandOptionType.SUB_COMMAND || type == CommandOptionType.SUB_COMMAND_GROUP)
            {
                required = null;
            }
            else
            {
                this.required = required;
            }

            if (type == CommandOptionType.SUB_COMMAND || type == CommandOptionType.SUB_COMMAND_GROUP)
            {
                this.options = options;
            }
            else
            {
                this.options = null;
            }

            this.choices = choices;
            this.value = value;
        }
    }
}