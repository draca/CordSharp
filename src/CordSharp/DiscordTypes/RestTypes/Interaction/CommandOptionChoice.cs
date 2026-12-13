using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class CommandOptionChoice
    {
        public string name;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> name_localizations;

        public object value;

        public CommandOptionChoice(string name, object value)
        {
            this.name = name;
            this.value = value;
        }
    }
}