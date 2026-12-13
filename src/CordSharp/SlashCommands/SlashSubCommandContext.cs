using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CordSharp.Builders;
using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json;

namespace CordSharp.SlashCommands
{
    public class SlashSubCommandContext
    {
        public string description;

        [JsonIgnore] public Func<SlashCommandData, Task> func;

        public bool isRequired;
        public List<SlashCommandOption> options;
        public bool publishOnDiscord = true;
        public string subCommand;


        public SlashSubCommandContext(string subCommand, string description, List<SlashCommandOption> options,
            Func<SlashCommandData, Task> func, bool isRequired = true, bool publishOnDiscord = true)
        {
            this.subCommand = subCommand;
            this.func = func;
            this.description = description;
            this.isRequired = isRequired;
            this.options = options;
            this.publishOnDiscord = publishOnDiscord;
        }

        public SlashSubCommandContext()
        {
            options = new List<SlashCommandOption>();
        }

        public SlashCommandOptionBuilder ToDiscordType()
        {
            SlashCommandOptionBuilder? builder = new();

            builder.Name = subCommand;
            builder.Description = description;
            builder.Type = CommandOptionType.SUB_COMMAND;
            builder.IsRequired = isRequired;

            builder.Options = new List<SlashCommandOptionBuilder>();
            if (options != null)
            {
                List<SlashCommandOption>? orderedOptions = options.OrderByDescending(a => a.isRequired).ToList();
                foreach (SlashCommandOption? c in orderedOptions)
                {
                    builder.Options.Add(c.ToDiscordType());
                }
            }

            return builder;
        }

        public void WithName(string name)
        {
            subCommand = name;
        }

        public void WithDescription(string description)
        {
            this.description = description;
        }

        public void AddOption(string name, CommandOptionType type, string description,
            Dictionary<string, string>? choises = null, bool isRequired = true)
        {
            options.Add(new SlashCommandOption(name, type, description, choises, isRequired));
        }

        private Dictionary<string, string> EnumToOptions<aType>()
        {
            Dictionary<string, string> choises = new();
            Array? values = Enum.GetValues(typeof(aType));
            foreach (object? value in values)
            {
                choises.Add(value.ToString(), value.ToString());
            }

            return choises;
        }

        private Dictionary<string, string> EnumToOptionsInt<aType>()
        {
            Dictionary<string, string> choises = new();
            Array? values = Enum.GetValues(typeof(aType));
            foreach (object? value in values)
            {
                choises.Add(value.ToString(), ((int)value).ToString());
            }

            return choises;
        }

        public void AddOption<OptionType>(string name, CommandOptionType type, string description,
            bool isRequired = true)
        {
            if (type == CommandOptionType.INTEGER)
            {
                options.Add(new SlashCommandOption(name, type, description, EnumToOptionsInt<OptionType>(),
                    isRequired));
            }
            else
            {
                options.Add(new SlashCommandOption(name, type, description, EnumToOptions<OptionType>(), isRequired));
            }
        }
    }
}