using System.Collections.Generic;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Builders
{
    public class SlashCommandOptionBuilder
    {
        public List<CommandOptionChoice> Choises;
        public string Name { get; set; }
        public string Description { get; set; }
        public CommandOptionType Type { get; set; }
        public bool IsRequired { get; set; }
        public List<SlashCommandOptionBuilder> Options { get; set; }

        public void AddChoice(string key, string value)
        {
            if (Choises == null)
            {
                Choises = new List<CommandOptionChoice>();
            }

            Choises.Add(new CommandOptionChoice(key, value));
        }

        public ApplicationCommandOption Build()
        {
            List<ApplicationCommandOption> options = null;

            if (Options != null)
            {
                options = new List<ApplicationCommandOption>();
                foreach (SlashCommandOptionBuilder? op in Options)
                {
                    options.Add(op.Build());
                }
            }

            return new ApplicationCommandOption(Name, Description, Type, null, options, IsRequired, Choises);
        }
    }
}