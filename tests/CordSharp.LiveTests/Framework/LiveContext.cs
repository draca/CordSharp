using CordSharp;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.LiveTests.Framework;

/// <summary>
///     What a test gets: the connected client, the test guild, a scratch channel and an event recorder. Everything a
///     test creates should go through <see cref="Cleanup" /> (or the Create helpers) so the guild is left as it was.
/// </summary>
public sealed class LiveContext
{
    /// <summary>Everything the runner creates is named with this prefix, so --cleanup can find leftovers</summary>
    public const string Prefix = "livetest";

    private readonly Stack<(string what, Func<Task> undo)> cleanup = new();

    public LiveContext(LiveConfig config, DiscordClient client, EventRecorder events, ConsoleLogger logger)
    {
        Config = config;
        Client = client;
        Events = events;
        Logger = logger;
        RunId = DateTime.UtcNow.ToString("MMddHHmmss");
    }

    public LiveConfig Config { get; }
    public DiscordClient Client { get; }
    public DiscordRest Rest => Client.discordRest;
    public EventRecorder Events { get; }
    public ConsoleLogger Logger { get; }

    /// <summary>Null when recording is off (--no-record)</summary>
    public VectorRecorder Vectors { get; init; }
    public string RunId { get; }
    public User Me => Client.CurrentUser;
    public ulong GuildId => Config.GuildId;
    public GuildCreate Guild => Client.GetCachedGuild(GuildId);

    /// <summary>The category all test channels go into</summary>
    public Channel Category { get; internal set; }

    /// <summary>A text channel shared by the tests that don't need their own</summary>
    public Channel Channel { get; internal set; }

    public bool HasTester => Config.TesterUserId != 0;
    public TimeSpan Timeout => TimeSpan.FromSeconds(Config.TimeoutSeconds);
    public TimeSpan InteractiveTimeout => TimeSpan.FromSeconds(Config.InteractiveTimeoutSeconds);

    public string Name(string what)
    {
        return $"{Prefix}-{what}";
    }

    /// <summary>Registers an undo step. Steps run in reverse order after all tests, even when tests fail.</summary>
    public void Cleanup(string what, Func<Task> undo)
    {
        lock (cleanup)
        {
            cleanup.Push((what, undo));
        }
    }

    public async Task<Channel> CreateChannelAsync(string name, ChannelType type = ChannelType.GUILD_TEXT,
        Action<ChannelCreate> configure = null, bool inCategory = true)
    {
        ChannelCreate create = new(Name(name), type) { parent_id = inCategory ? Category?.id : null };
        configure?.Invoke(create);
        Channel channel = Check.Ok(await Rest.CreateGuildChannelAsync(GuildId, create, "live test"));
        Cleanup($"channel {channel.name}", async () => await Rest.DeleteChannelAsync(channel.id, "live test cleanup"));
        return channel;
    }

    /// <summary>Sends a plain message to <paramref name="channelId" /> (default: the scratch channel)</summary>
    public async Task<Message> SendAsync(string content, ulong? channelId = null)
    {
        return Check.Ok(await Rest.SendMessageAsync(channelId ?? Channel.id, new Message(content: content)));
    }

    /// <summary>Asks the human tester to do something, in the scratch channel and on the console</summary>
    public async Task<Message> AskTesterAsync(string instruction, ulong? channelId = null)
    {
        if (!HasTester)
        {
            Check.Skip("no TesterUserId configured");
        }

        Console.ForegroundColor = ConsoleColor.Magenta;
        Console.WriteLine($"      >> {instruction}");
        Console.ResetColor();
        return await SendAsync($"<@{Config.TesterUserId}> {instruction}", channelId);
    }

    internal async Task RunCleanupAsync()
    {
        List<(string what, Func<Task> undo)> steps;
        lock (cleanup)
        {
            steps = cleanup.ToList();
            cleanup.Clear();
        }

        foreach ((string what, Func<Task> undo) in steps)
        {
            try
            {
                await undo();
            }
            catch (Exception e)
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine($"  cleanup of {what} failed: {e.Message}");
                Console.ResetColor();
            }
        }
    }
}
