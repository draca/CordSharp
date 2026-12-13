using System.Collections.Generic;
using CordSharp.Builders;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.SlashCommands
{
    public class SlashCommandContext
    {
        public List<InteractionContextTypes> allowedContexts = null;
        public string description;
        public ulong guildId;
        public string module;
        public string name;
        public List<SlashSubCommandContext> subCommands;

        public SlashCommandContext(ulong guildId, string module, string description,
            List<InteractionContextTypes>? allowedContexts = null)
        {
            this.module = module;
            name = module.ToLower();
            subCommands = new List<SlashSubCommandContext>();
            this.guildId = guildId;
            this.description = description;
        }

        public SlashCommandBuilder GetDiscordType()
        {
            SlashCommandBuilder? builder = new();

            builder.Name = name;
            builder.Description = description;
            builder.contexts = allowedContexts;

            builder.Options = new List<SlashCommandOptionBuilder>();
            if (subCommands.Count == 1 && subCommands[0].subCommand == null)
            {
                foreach (SlashCommandOption? option in subCommands[0].options)
                {
                    builder.Options.Add(option.ToDiscordType());
                }
            }
            else
            {
                foreach (SlashSubCommandContext? subcommand in subCommands)
                {
                    if (subcommand.publishOnDiscord)
                    {
                        builder.Options.Add(subcommand.ToDiscordType());
                    }
                }
            }

            return builder;
        }
    }
}