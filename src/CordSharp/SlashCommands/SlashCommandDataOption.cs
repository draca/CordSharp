using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.SlashCommands
{
    public class SlashCommandDataOption
    {
        public string Key;
        public CommandOptionType Type;
        public object Value;

        public SlashCommandDataOption(string key, object value, CommandOptionType type)
        {
            Key = key;
            Value = value;
            Type = type;
        }
    }
}