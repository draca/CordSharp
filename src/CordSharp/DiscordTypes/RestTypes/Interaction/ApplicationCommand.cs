using System.Collections.Generic;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public class ApplicationCommand : DiscordObject
    {
        public List<InteractionContextTypes> contexts;
        public string description;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> description_localizations;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? guild_id;

        [JsonConverter(typeof(SnowflakeConverterNull))] [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public ulong? id;

        public string name;

        /// <summary>
        ///     PRIMARY_ENTRY_POINT commands only: 1 the app handles the interaction, 2 Discord launches the activity
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? handler;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> name_localizations;

        public bool? nsfw = false;
        public List<ApplicationCommandOption> options;
        public ApplicationCommandTypes type;

        public ApplicationCommand(ulong? id, string name, string description, ApplicationCommandTypes type,
            List<ApplicationCommandOption> options, ulong? guild_id = null,
            List<InteractionContextTypes>? contexts = null)
        {
            this.id = id;
            this.name = name;
            this.type = type;
            this.options = options;
            this.guild_id = guild_id;
            this.description = description;
            this.contexts = contexts;
        }
    }
}