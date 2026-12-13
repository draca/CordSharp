using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CordSharp.DiscordTypes.RestTypes;
using Newtonsoft.Json;

namespace CordSharp.SlashCommands
{
    public class SlashCommandData
    {
        [JsonIgnore] private readonly Interaction arg;

        /// <summary>True for a real Discord interaction, false when run from the web API (replies land in <see cref="result" />).</summary>
        [JsonIgnore] public bool FromDiscord => arg != null;

        [JsonIgnore] public Channel Channel;

        /// <summary>The guild the command runs in, 0 in a DM. Set also when the web request names no channel.</summary>
        [JsonIgnore] public ulong GuildId;

        public List<SlashCommandDataOption> Options;

        [JsonIgnore] public GuildMember User;

        public string command;
        private bool defered;
        public CommandError error = CommandError.NoError;
        public string moduleName;
        public string result = "";

        public SlashCommandData()
        {
            Options = new List<SlashCommandDataOption>();
        }

        public SlashCommandData(Interaction arg)
        {
            User = arg.member == null ? new GuildMember(user: arg.User) : arg.member;

            this.arg = arg;

            command = arg.data.options.FirstOrDefault(x =>
                x.type == CommandOptionType.SUB_COMMAND || x.type == CommandOptionType.SUB_COMMAND_GROUP)?.name;

            List<ApplicationCommandOption>? options = arg.data.options;
            if (command != null)
            {
                options = arg.data.options.First().options;
            }

            Options = new List<SlashCommandDataOption>();


            foreach (ApplicationCommandOption option in options)
            {
                Options.Add(new SlashCommandDataOption(option.name, option.value, option.type));
            }

            Channel = arg.channel;
            // The partial channel of an interaction can lack the guild, the interaction has it
            GuildId = arg.guild_id != 0 ? arg.guild_id : arg.channel?.guild_id ?? 0;
            moduleName = arg.data.name;
        }

        /// <summary>
        ///     A command filled in from a form (modal submit) instead of slash command options. Replies go to the modal
        ///     submit interaction.
        /// </summary>
        public SlashCommandData(Interaction arg, string moduleName, List<SlashCommandDataOption> options)
        {
            User = arg.member == null ? new GuildMember(user: arg.User) : arg.member;
            this.arg = arg;
            this.moduleName = moduleName;
            Options = options;
            Channel = arg.channel;
            GuildId = arg.guild_id != 0 ? arg.guild_id : arg.channel?.guild_id ?? 0;
        }

        public Task RespondAsync(string? message = null, bool ephemeral = false,
            MessageComponent? components = null, Embed? embed = null)
        {
            return RespondAsync(message, ephemeral, components == null ? null : [components], embed);
        }

        /// <summary>A response with several component rows</summary>
        public async Task RespondAsync(string message, bool ephemeral, List<MessageComponent> componentsList,
            Embed? embed = null)
        {
            if (arg != null)
            {
                if (!defered)
                {
                    await arg.RespondAsync(message, ephemeral, components: componentsList, embed: embed);
                }
                else
                {
                    await FollowupAsync(message, ephemeral, componentsList, embed);
                }
            }
            else
            {
                result += message;
            }
        }

        /// <summary>Opens a modal for the user; false for the web GUI, which has no modals</summary>
        public async Task<bool> RespondWithModalAsync(ModalSubmit modal)
        {
            return arg != null && await arg.RespondWithModalAsync(modal);
        }

        /// <summary>Opens the bot's Discord Activity; false for the web GUI or when Discord refused it</summary>
        public async Task<bool> LaunchActivityAsync()
        {
            return arg != null && await arg.LaunchActivityAsync();
        }

        public async Task DeferAsync(bool ephemeral = true)
        {
            if (arg != null)
            {
                defered = true;
                await arg.DeferAsync(ephemeral);
            }
        }

        public async Task DeleteOriginalResponseAsync()
        {
            if (arg != null)
            {
                await arg.DeleteOriginalResponseAsync();
            }
        }

        public async Task FollowupAsync(string? message = null, bool ephemeral = true,
            List<MessageComponent>? components = null, Embed? embed = null)
        {
            if (arg != null)
            {
                await arg.EditOriginalInteractionResponse(message, ephemeral, components: components, embed: embed);
            }
            else
            {
                result += message;
            }
        }
    }
}