using System.Collections.Generic;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Builders
{
    public class SlashCommandBuilder
    {
        public List<InteractionContextTypes> contexts;


        public string Name { get; set; }
        public string Description { get; set; }
        public List<SlashCommandOptionBuilder> Options { get; set; }

        public ApplicationCommand Build()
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

            return new ApplicationCommand(null, Name, Description, ApplicationCommandTypes.CHAT_INPUT, options,
                contexts: contexts);
        }
    }
}