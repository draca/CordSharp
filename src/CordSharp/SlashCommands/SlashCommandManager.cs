using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CordSharp;
using CordSharp.Builders;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Logging;
using CordSharp.SlashCommands;

namespace CordSharp.SlashCommands
{
    public class SlashCommandManager
    {
        private readonly List<SlashCommandContext> commandList;
        private readonly object lockobj;
        private readonly IDiscordLogger logger;
        public DiscordClient _client;

        /// <summary>
        ///     After every command run by a user: the command, its name ("/module sub", or <see cref="UnknownCommand" />
        ///     when it does not exist) and whether it succeeded. The bot records it as activity.
        /// </summary>
        public event Action<SlashCommandData, string, bool> CommandRan;

        /// <summary>A registry for an app without a gateway connection, it publishes commands through <paramref name="rest" /></summary>
        public SlashCommandManager(IDiscordLogger logger, DiscordRest rest) : this(logger, (DiscordClient)null)
        {
            restOnly = rest;
        }

        private readonly DiscordRest restOnly;

        private DiscordRest Rest => _client?.discordRest ?? restOnly;

        public SlashCommandManager(IDiscordLogger logger, DiscordClient _client)
        {
            lockobj = new object();
            commandList = new List<SlashCommandContext>();
            this.logger = logger;
            this._client = _client;
        }

        /// <summary>Guilds whose commands are kept by the bot but not published on Discord</summary>
        private readonly ConcurrentDictionary<ulong, bool> hiddenGuilds = new();

        public bool IsGuildHidden(ulong guildId)
        {
            return hiddenGuilds.ContainsKey(guildId);
        }

        /// <summary>Only changes the state, call UpdateDiscord(guildId) to publish it</summary>
        public void SetGuildHidden(ulong guildId, bool hidden)
        {
            if (hidden)
            {
                hiddenGuilds[guildId] = true;
            }
            else
            {
                hiddenGuilds.TryRemove(guildId, out _);
            }
        }

        /// <summary>
        ///     Runs a slash command Discord sent, when a command of that name is registered for its guild or globally.
        ///     False for anything else (other interaction types, context menu commands, unknown names): the client then
        ///     passes it to <see cref="ClientHandler.InteractionReceived" />. The command runs on the thread pool.
        /// </summary>
        public bool TryRun(Interaction interaction)
        {
            if (interaction?.type != InteractionType.APPLICATION_COMMAND || interaction.data?.name == null ||
                (interaction.data.type ?? ApplicationCommandTypes.CHAT_INPUT) != ApplicationCommandTypes.CHAT_INPUT)
            {
                return false;
            }

            ulong guildId = interaction.guild_id != 0 ? interaction.guild_id : interaction.channel?.guild_id ?? 0;
            bool registered;
            lock (lockobj)
            {
                registered = commandList.Exists(x =>
                    x != null && x.name == interaction.data.name && (x.guildId == guildId || x.guildId == 0) &&
                    x.subCommands?.Count > 0);
            }

            if (!registered)
            {
                return false;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    await RunCommand(new SlashCommandData(interaction));
                }
                catch (Exception exception)
                {
                    _ = logger.WriteLog($"Command /{interaction.data.name} failed: {exception}", LogLevel.Error);
                }
            });
            return true;
        }

        /// <summary>A copy of the registered commands, safe to read while modules register theirs</summary>
        public List<SlashCommandContext> SnapshotCommands()
        {
            lock (lockobj)
            {
                return commandList.ToList();
            }
        }

        public void AddCommand(Guild guild, string name, string description, List<SlashCommandOption> options,
            Func<SlashCommandData, Task> func, string module)
        {
            try
            {
                SlashCommandContext slashCommandContext;
                lock (lockobj)
                {
                    slashCommandContext = new SlashCommandContext(guild.id, module, description);
                    slashCommandContext.name = name;
                    slashCommandContext.subCommands.Add(new SlashSubCommandContext(null, null, options, func));
                    // Modules register again on reconnects and re-registration, replace instead of adding a twin
                    commandList.RemoveAll(x => x.guildId == guild.id && x.name == name);
                    commandList.Add(slashCommandContext);
                }
            }
            catch (Exception exception)
            {
                _ = logger.WriteLog(exception.ToString(), LogLevel.Error);
            }
        }

        /// <summary>Publishes one command (by name or module) of the guild</summary>
        public async Task UpdateDiscord(ulong guild_id, string name)
        {
            SlashCommandContext slashCommandContext =
                commandList.Find(x => (x.name == name || x.module == name) && x.guildId == guild_id);
            if (slashCommandContext != null && !IsGuildHidden(guild_id))
            {
                await DiscordRegister(guild_id, slashCommandContext.GetDiscordType());
            }
        }

        /// <summary>Publishes all of the guild's commands, replacing what Discord has. False when Discord refused them.</summary>
        public async Task<bool> UpdateDiscord(ulong guild_id)
        {
            int numcommands;
            lock (lockobj)
            {
                numcommands = commandList.FindAll(x => x.guildId == guild_id).Count;
            }

            // A hidden guild is overwritten with an empty list, that removes what Discord still has
            if (numcommands > 0 || IsGuildHidden(guild_id))
            {
                return await DiscordRegister(guild_id);
            }

            return true;
        }

        /// <summary>Publishes the global commands, false when Discord refused them</summary>
        public async Task<bool> UpdateDiscord()
        {
            List<SlashCommandContext> slashCommandContexts;
            lock (lockobj)
            {
                slashCommandContexts = commandList.FindAll(x => x.guildId == 0);
            }

            List<ApplicationCommand> applicationCommandProperties = new();
            foreach (SlashCommandContext command in UniqueByName(slashCommandContexts, 0))
            {
                applicationCommandProperties.Add(command.GetDiscordType().Build());
            }

            // With Activities enabled Discord adds an Entry Point command ("Launch" in the app launcher). A bulk
            // overwrite without it is refused, so the one Discord has is sent back unchanged.
            List<ApplicationCommand> registered = await Rest.GetGlobalCommandsAsync();
            if (registered != null)
            {
                applicationCommandProperties.AddRange(registered.Where(x =>
                    x.type == ApplicationCommandTypes.PRIMARY_ENTRY_POINT &&
                    applicationCommandProperties.All(y => y.name != x.name)));
            }

            List<ApplicationCommand> result =
                await Rest.BulkOverwriteGlobalCommandsAsync(applicationCommandProperties);
            if (result == null)
            {
                _ = logger.WriteLog("Discord refused the global slash commands, none of them were updated",
                    LogLevel.Error);
                return false;
            }

            return true;
        }

        public void AddSubCommand(ulong guild_id, SlashSubCommandContext context,
            Func<SlashCommandData, Task> func, string module, bool publishOnDiscord = true)
        {
            lock (lockobj)
            {
                SlashCommandContext slashCommandContext =
                    commandList.Find(x => x.module == module && x.guildId == guild_id);
                if (slashCommandContext == null)
                {
                    slashCommandContext = new SlashCommandContext(guild_id, module, module);
                    commandList.Add(slashCommandContext);
                }

                slashCommandContext.subCommands.RemoveAll(x => x.subCommand == context.subCommand);

                context.func = func;
                context.publishOnDiscord = publishOnDiscord;
                slashCommandContext.subCommands.Add(context);
            }
        }

        public void AddGlobalCommand(string name, string description, List<SlashCommandOption> options,
            Func<SlashCommandData, Task> func, string module, List<InteractionContextTypes>? allowedContexts = null)
        {
            SlashCommandContext slashCommandContext;
            lock (lockobj)
            {
                slashCommandContext = new SlashCommandContext(0, module, description);
                slashCommandContext.name = name;
                slashCommandContext.description = description;
                slashCommandContext.allowedContexts = allowedContexts;
                slashCommandContext.subCommands.Add(new SlashSubCommandContext(null, null, options, func));
                commandList.RemoveAll(x => x.guildId == 0 && x.name == name);
                commandList.Add(slashCommandContext);
            }
        }

        public void AddGlobalSubCommand(SlashSubCommandContext context, Func<SlashCommandData, Task> func,
            string module, bool publishOnDiscord = true, List<InteractionContextTypes>? allowedContexts = null)
        {
            SlashCommandContext slashCommandContext = null;
            lock (lockobj)
            {
                slashCommandContext = commandList.Find(x => x.module == module && x.guildId == 0);
                if (slashCommandContext == null)
                {
                    slashCommandContext = new SlashCommandContext(0, module, module, allowedContexts);

                    commandList.Add(slashCommandContext);
                }

                slashCommandContext.subCommands.RemoveAll(x => x.subCommand == context.subCommand);

                context.func = func;
                context.publishOnDiscord = publishOnDiscord;
                slashCommandContext.subCommands.Add(context);
            }
        }

        private async Task DiscordRegister(ulong guild_id, SlashCommandBuilder command)
        {
            try
            {
                await Rest.CreateGuildCommandAsync(command.Build(), guild_id);
            }
            catch (Exception exception)
            {
                _ = logger.WriteLog(exception.ToString(), LogLevel.Error);
            }
        }

        private async Task<bool> DiscordRegister(ulong guild_id)
        {
            List<SlashCommandContext> list;
            lock (lockobj)
            {
                list = IsGuildHidden(guild_id)
                    ? new List<SlashCommandContext>()
                    : UniqueByName(commandList.FindAll(x => x.guildId == guild_id), guild_id);
            }

            List<ApplicationCommand>? discordnew = new();

            foreach (SlashCommandContext? command in list)
            {
                discordnew.Add(command.GetDiscordType().Build());
            }

            // Discord applies all or nothing: one invalid command keeps every other change off Discord too
            List<ApplicationCommand> result = await Rest.BulkOverwriteGuildCommandsAsync(discordnew, guild_id);
            if (result == null)
            {
                _ = logger.WriteLog(
                    $"Discord refused the slash commands of guild {guild_id}, none of them were updated",
                    LogLevel.Error);
                return false;
            }

            return true;
        }

        /// <summary>
        ///     One command per name, the last registered wins. Discord refuses a whole bulk overwrite when two commands
        ///     share a name, so a slip in registration costs one command instead of all of them.
        /// </summary>
        private List<SlashCommandContext> UniqueByName(List<SlashCommandContext> commands, ulong guild_id)
        {
            List<SlashCommandContext> unique = commands.GroupBy(x => x.name).Select(x => x.Last()).ToList();
            if (unique.Count != commands.Count)
            {
                string names = string.Join(", ",
                    commands.GroupBy(x => x.name).Where(x => x.Count() > 1).Select(x => x.Key));
                _ = logger.WriteLog($"Duplicate slash commands in {(guild_id == 0 ? "global" : guild_id)}: {names}",
                    LogLevel.Warning);
            }

            return unique;
        }

        public async Task ClearCommands(ulong guild_id)
        {
            await Rest.BulkOverwriteGuildCommandsAsync(new List<ApplicationCommand>(), guild_id);
            lock (lockobj)
            {
                commandList.RemoveAll(x => x.guildId == guild_id);
            }
        }

        /// <summary>How the activity tracker names a command that does not exist</summary>
        public const string UnknownCommand = "unknown command";

        /// <summary>The module and subcommand exist for the command's guild, whatever its options</summary>
        private bool IsKnownCommand(SlashCommandData command)
        {
            if (command?.moduleName == null)
            {
                return false;
            }

            ulong guildId = command.GuildId != 0 ? command.GuildId : command.Channel?.guild_id ?? 0;
            lock (lockobj)
            {
                SlashCommandContext module = commandList.Find(x =>
                    x != null && x.name == command.moduleName && (x.guildId == guildId || x.guildId == 0));
                return module != null && (command.command == null
                    ? module.subCommands?.Count > 0
                    : module.subCommands?.Exists(x => x != null && x.subCommand == command.command) == true);
            }
        }

        public bool ValidateAndGetFunction(SlashCommandData command, out Func<SlashCommandData, Task> func)
        {
            func = null;
            if (command == null || command.Channel == null)
            {
                if (command != null)
                {
                    command.result = "Command channel not found";
                    command.error = CommandError.NotFound;
                }

                return false;
            }

            SlashCommandContext slashCommand = commandList.Find(x =>
                x != null && x.name == command.moduleName && (x.guildId == command.Channel.guild_id || x.guildId == 0));

            SlashSubCommandContext slashSubCommandContext = null;
            if (slashCommand != null)
            {
                if (command.command != null)
                {
                    slashSubCommandContext =
                        slashCommand.subCommands?.Find(x => x != null && x.subCommand == command.command);
                }
                else
                {
                    slashSubCommandContext = slashCommand.subCommands?.FirstOrDefault();
                }

                if (slashSubCommandContext == null || slashSubCommandContext.func == null)
                {
                    command.result = "Command not found";
                    command.error = CommandError.NotFound;
                    return false;
                }

                func = slashSubCommandContext.func;
            }
            else
            {
                command.result = "Command not found";
                return false;
            }

            foreach (SlashCommandOption? option in slashSubCommandContext.options ?? new List<SlashCommandOption>())
            {
                if (option != null && option.isRequired)
                {
                    SlashCommandDataOption? op = command.Options?.Find(x => option.name == x.Key);
                    if (op == null)
                    {
                        func = null;
                        command.error = CommandError.NotFound;
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Runs the command's handler and waits for it. False when the command or a parameter is missing.</summary>
        public async Task<bool> RunCommand(SlashCommandData command)
        {
            Func<SlashCommandData, Task> func;

            bool valid = ValidateAndGetFunction(command, out func);
            string name = $"/{command?.moduleName} {command?.command}".TrimEnd();
            _ = logger.WriteLog($"Command {name} from {command?.User?.user?.id} in channel {command?.Channel?.id}",
                LogLevel.Debug);

            bool ok = false;
            try
            {
                if (valid)
                {
                    await func(command);
                    ok = true;
                    return true;
                }

                _ = logger.WriteLog(
                    $"Command {name} from {command?.User?.user?.id} rejected: {command?.result ?? "missing required parameter"}",
                    LogLevel.Warning);
                command.result ??= "Missing reqiured parameter";
                if (command.error == CommandError.NoError)
                {
                    command.error = CommandError.MissingParameter;
                }
                return false;
            }
            catch (Exception ex)
            {
                _ = logger.WriteLog($"Command {name} failed: {ex}", LogLevel.Error);
                return false;
            }
            finally
            {
                if (command?.User?.user != null)
                {
                    // Names from the web api are the client's, only a command that exists gets its own area
                    CommandRan?.Invoke(command, IsKnownCommand(command) ? name : UnknownCommand, ok);
                }
            }
        }

        public async Task RemoveCommand(ulong guildId, string module, bool removeDiscord = false)
        {
            int numRemoved = 0;
            lock (lockobj)
            {
                numRemoved = commandList.RemoveAll(x => x.guildId == guildId && x.module == module);
            }

            if (numRemoved > 0 && removeDiscord)
            {
                await UpdateDiscord(guildId);
            }
        }


        /// <summary>A command run from the web API: resolves the user and channel, replies land in result</summary>
        public async Task<SlashCommandData> CreateApiCommand(ulong guildId, ulong userId, ulong channelId,
            string moduleName, string command, List<SlashCommandDataOption>? options)
        {
            if (_client == null)
            {
                throw new InvalidOperationException("Commands from the web API need the gateway client's cache");
            }

            GuildCreate guild = _client.GetCachedGuild(guildId);
            SlashCommandData slashCommandData = new() { GuildId = guildId };

            slashCommandData.User = await _client.GetMemberAsync(guildId, userId);
            // Only channels of this guild: the api passes channel ids from the request, a lookup over all cached
            // guilds would let a member of this guild post into another guild's channels
            slashCommandData.Channel = guild?.channels?.FirstOrDefault(x => x.id == channelId);
            if (slashCommandData.Channel != null)
            {
                slashCommandData.Channel.guild_id = guildId;
            }

            slashCommandData.moduleName = moduleName;
            slashCommandData.command = command;

            if (options != null)
            {
                slashCommandData.Options.AddRange(options);
            }

            return slashCommandData;
        }
    }
}