using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.SlashCommands;
using CordSharp.Testing;
using Newtonsoft.Json;

namespace CordSharp.Tests.Gateway;

/// <summary>Slash commands registered on <see cref="DiscordClient.Commands" /> run there instead of reaching the handlers.</summary>
public class SlashCommandDispatchTests
{
    private const ulong GuildId = 10;

    private readonly DiscordClient client = FakeDiscord.CreateClient();
    private readonly RecordingHandler handler = new();
    private readonly TaskCompletionSource<SlashCommandData> ran = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public SlashCommandDispatchTests()
    {
        client.AddClientHandler(handler);
    }

    private Task Run(SlashCommandData command)
    {
        ran.TrySetResult(command);
        return Task.CompletedTask;
    }

    private static string Command(string name, ulong guildId = GuildId, int type = 2, int commandType = 1)
    {
        return $$$"""
                 {"id":"8","application_id":"1000","type":{{{type}}},"token":"tok","guild_id":"{{{guildId}}}",
                  "channel":{"id":"20","guild_id":"{{{guildId}}}","type":0},
                  "member":{"user":{"id":"5","username":"user"},"roles":[]},
                  "data":{"id":"30","name":"{{{name}}}","type":{{{commandType}}},"options":[]}}
                 """;
    }

    private static string Dispatch(string data)
    {
        return $$"""{"op":0,"s":1,"t":"INTERACTION_CREATE","d":{{data}}}""";
    }

    private async Task<SlashCommandData> WaitForRun()
    {
        Task done = await Task.WhenAny(ran.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.True(done == ran.Task, "the command did not run");
        return await ran.Task;
    }

    private async Task AssertNotRun()
    {
        // Commands and handlers run on the thread pool, give a wrong route time to show up
        await Task.Delay(200);
        Assert.False(ran.Task.IsCompleted);
    }

    [Fact]
    public async Task RegisteredGuildCommandRunsWithoutReachingTheHandlers()
    {
        client.Commands.AddCommand(new Guild(GuildId, "g"), "dice", "", new List<SlashCommandOption>(), Run, "Misc");

        client.Dispatch(Dispatch(Command("dice")));

        SlashCommandData command = await WaitForRun();
        Assert.Equal("dice", command.moduleName);
        Assert.Equal(5UL, command.User.user.id);
        await Task.Delay(200);
        Assert.DoesNotContain(handler.Calls, c => c.Name == nameof(ClientHandler.InteractionReceived));
    }

    [Fact]
    public async Task GlobalCommandRunsInAnyGuild()
    {
        client.Commands.AddGlobalCommand("ping", "", new List<SlashCommandOption>(), Run, "Misc");

        client.Dispatch(Dispatch(Command("ping", GuildId + 5)));

        await WaitForRun();
    }

    [Fact]
    public async Task UnknownCommandGoesToTheHandlers()
    {
        client.Commands.AddCommand(new Guild(GuildId, "g"), "dice", "", new List<SlashCommandOption>(), Run, "Misc");

        client.Dispatch(Dispatch(Command("roll")));

        await handler.WaitFor(nameof(ClientHandler.InteractionReceived));
        await AssertNotRun();
    }

    [Fact]
    public async Task CommandOfAnotherGuildGoesToTheHandlers()
    {
        client.Commands.AddCommand(new Guild(GuildId, "g"), "dice", "", new List<SlashCommandOption>(), Run, "Misc");

        client.Dispatch(Dispatch(Command("dice", GuildId + 1)));

        await handler.WaitFor(nameof(ClientHandler.InteractionReceived));
        await AssertNotRun();
    }

    [Theory]
    [InlineData(3, 1)] // a button
    [InlineData(2, 2)] // a user context menu command with the same name
    public async Task OtherInteractionsGoToTheHandlers(int type, int commandType)
    {
        client.Commands.AddCommand(new Guild(GuildId, "g"), "dice", "", new List<SlashCommandOption>(), Run, "Misc");

        client.Dispatch(Dispatch(Command("dice", type: type, commandType: commandType)));

        await handler.WaitFor(nameof(ClientHandler.InteractionReceived));
        await AssertNotRun();
    }

    [Fact]
    public async Task HttpInteractionRunsTheRegisteredCommand()
    {
        client.Commands.AddCommand(new Guild(GuildId, "g"), "dice", "", new List<SlashCommandOption>(), Run, "Misc");

        client.ReceiveHttpInteraction(JsonConvert.DeserializeObject<Interaction>(Command("dice"))!);

        await WaitForRun();
    }
}
