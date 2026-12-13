using System.Collections.Generic;
using CordSharp.Builders;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.SlashCommands
{
    public class SlashCommandOption
    {
        public Dictionary<string, string> choices;
        public string description;
        public bool isRequired;
        public string name;
        public CommandOptionType type;

        public SlashCommandOption(string name, CommandOptionType type, string description,
            Dictionary<string, string>? choices = null, bool isRequired = true)
        {
            this.name = name;
            this.description = description;
            this.type = type;
            this.choices = choices;
            this.isRequired = isRequired;
        }

        public SlashCommandOptionBuilder ToDiscordType()
        {
            SlashCommandOptionBuilder? builder = new();

            builder.Name = name;
            builder.Description = description;
            builder.Type = type;
            builder.IsRequired = isRequired;

            if (choices != null)
            {
                foreach (KeyValuePair<string, string> c in choices)
                {
                    builder.AddChoice(c.Key, c.Value);
                }
            }

            return builder;
        }
    }
}