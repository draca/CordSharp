using CordSharp.LiveTests.Framework;
using CordSharp;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Logging;

namespace CordSharp.LiveTests;

public static class Program
{
    private const string Usage = """
        Live tests for the Discord library. Runs against the real Discord API with your bot token.

        Usage: dotnet run --project CordSharp.LiveTests -- [options]

          --list               List the tests and exit (no token needed)
          --filter <text>      Only run tests whose id (Suite.Test) contains <text>. Repeatable.
          --interactive        Also run tests that need a human (TesterUserId) to click/type in Discord
          --slow               Also run tests that use extra gateway identifies (compression, sharding)
          --all                --interactive and --slow
          --yes                Don't ask before running in the guild
          --keep               Don't delete what the tests created (to look at it in Discord)
          --cleanup            Delete everything named livetest* left behind by earlier runs, then exit
          --config <path>      Config file (default: livetest.json in the current or project directory)
          --verbose            Print library debug logs
          --no-record          Don't write test vectors
          --record-dir <dir>   Where to write test vectors (default: tests/CordSharp.Tests/Vectors/Live)
          --anonymize-vectors  Replace user ids, names and guild names in an existing vector set, then exit

        Token and guild come from livetest.json or the environment:
          DISCORD_LIVE_TOKEN, DISCORD_LIVE_GUILD_ID, DISCORD_LIVE_TESTER_ID, DISCORD_LIVE_SOUND_FILE
        If no token is set and the console is interactive, you are asked for it.
        See CordSharp.LiveTests/README.md for setting up a bot and test guild.
        """;

    public static async Task<int> Main(string[] args)
    {
        Options options;
        try
        {
            options = Options.Parse(args);
        }
        catch (ArgumentException e)
        {
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine(Usage);
            return 2;
        }

        if (options.Help)
        {
            Console.WriteLine(Usage);
            return 0;
        }

        List<LiveTestCase> tests = LiveRunner.Discover()
            .Where(t => options.Filters.Count == 0 ||
                        options.Filters.Any(f => t.Id.Contains(f, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (options.List)
        {
            foreach (LiveTestCase t in tests)
            {
                string tags = (t.Info.Interactive ? " [interactive]" : "") + (t.Info.Slow ? " [slow]" : "");
                Console.WriteLine($"{t.Id,-55} {t.Info.Description}{tags}");
            }

            return 0;
        }

        tests = tests.Where(t => (!t.Info.Interactive || options.Interactive) && (!t.Info.Slow || options.Slow))
            .ToList();
        bool fullRun = options.Filters.Count == 0 && options.Interactive && options.Slow;

        LiveConfig config = LiveConfig.Load(options.ConfigPath);
        VectorAnonymizer anonymizer = VectorAnonymizer.Load();
        anonymizer.AddUserId(config.TesterUserId);
        anonymizer.AddGuildId(config.GuildId);

        if (options.AnonymizeVectors)
        {
            return VectorRecorder.AnonymizeExisting(options.RecordDir ?? VectorRecorder.DefaultDirectory(), anonymizer)
                ? 0
                : 1;
        }
        if (string.IsNullOrEmpty(config.Token))
        {
            config.Token = LiveConfig.PromptForToken();
        }

        if (string.IsNullOrEmpty(config.Token) || config.GuildId == 0)
        {
            Console.Error.WriteLine(string.IsNullOrEmpty(config.Token)
                ? "No bot token. Set DISCORD_LIVE_TOKEN or copy livetest.example.json to livetest.json and fill it in."
                : "No GuildId. Set DISCORD_LIVE_GUILD_ID or GuildId in livetest.json.");
            return 2;
        }

        if (options.Interactive && config.TesterUserId == 0)
        {
            Console.WriteLine("Note: no TesterUserId set, interactive tests will be skipped.");
        }

        ConsoleLogger logger = new() { Level = options.Verbose ? LogLevel.Debug : LogLevel.Warning };
        EventRecorder events = new() { DefaultTimeout = TimeSpan.FromSeconds(config.TimeoutSeconds) };

        Console.WriteLine($"Config: {config.LoadedFrom ?? "environment"}");
        VectorRecorder vectors = options.NoRecord || options.Cleanup
            ? null
            : new VectorRecorder(options.RecordDir ?? VectorRecorder.DefaultDirectory(), config.Token, anonymizer);
        if (vectors != null)
        {
            Console.WriteLine($"Recording test vectors to {vectors.Directory}");
        }

        CheckSoundFile(config);

        Console.WriteLine("Logging in...");
        DiscordClient client;
        try
        {
            client = await DiscordClient.CreateAsync(config.Token,
                new DiscordClientOptions { Logger = logger, HttpHandler = vectors?.CreateHttpHandler() });
            if (vectors != null)
            {
                anonymizer.AddUserId(client.CurrentUser.id);
                vectors.Attach(client);
            }
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Login failed (is the token right?): {e.Message}");
            return 1;
        }

        client.AddClientHandler(events);
        try
        {
            // READY before the first test; a fatal close (bad token, intents) ends the run here
            using CancellationTokenSource startTimeout = new(TimeSpan.FromSeconds(60));
            await client.StartAsync(startTimeout.Token);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Connecting to the gateway failed: {e.Message}");
            return 1;
        }

        LiveContext ctx = new(config, client, events, logger) { Vectors = vectors };
        using CancellationTokenSource cts = new();
        Console.CancelKeyPress += (_, e) =>
        {
            // First Ctrl+C stops after the current test and still cleans up
            if (!cts.IsCancellationRequested)
            {
                e.Cancel = true;
                Console.WriteLine("\nStopping after the current test, then cleaning up (Ctrl+C again to abort)...");
                cts.Cancel();
            }
        };

        try
        {
            if (!await WaitForGuildAsync(ctx))
            {
                Console.Error.WriteLine($"The bot is not in guild {config.GuildId}, or it never became available. " +
                                        "Invite it first (see README.md).");
                return 1;
            }

            GuildCreate guild = ctx.Guild;
            Console.WriteLine($"Connected as {ctx.Me.username} ({ctx.Me.id}) to '{guild.name}' " +
                              $"({guild.member_count} members, {guild.channels?.Count ?? 0} channels)");

            if (options.Cleanup)
            {
                await LeftoverCleanup.RunAsync(ctx);
                return 0;
            }

            if (!options.Yes && !Confirm(guild))
            {
                Console.WriteLine("Aborted.");
                return 1;
            }

            await SetUpAsync(ctx);
            List<LiveTestResult> results = await LiveRunner.RunAsync(ctx, tests, cts.Token);
            vectors?.Finish();

            if (options.Keep)
            {
                Console.WriteLine("\n--keep: leaving test channels and objects in place. Run with --cleanup to remove them.");
            }
            else
            {
                Console.WriteLine("\nCleaning up...");
                await ctx.RunCleanupAsync();
            }

            LiveRunner.PrintSummary(results);
            return results.Any(r => r.Outcome == Outcome.Failed) ? 1 : 0;
        }
        finally
        {
            try
            {
                await client.StopAsync();
            }
            catch
            {
                // shutting down anyway
            }

            if (vectors != null)
            {
                // Only a full run replaces the whole vector set, anything narrower merges into it
                vectors.Flush(fullRun);
                Console.WriteLine($"Test vectors written to {vectors.Directory}");
            }
        }
    }

    private static void CheckSoundFile(LiveConfig config)
    {
        if (string.IsNullOrEmpty(config.SoundFile))
        {
            return;
        }

        if (!File.Exists(config.SoundFile))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"SoundFile '{config.SoundFile}' does not exist, the soundboard create test will skip.");
            Console.ResetColor();
            config.SoundFile = null;
        }
    }

    private static async Task<bool> WaitForGuildAsync(LiveContext ctx)
    {
        DateTime until = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < until)
        {
            if (ctx.Guild != null && ctx.Guild.unavailable != true && ctx.Me != null)
            {
                return true;
            }

            await Task.Delay(250);
        }

        return false;
    }

    private static bool Confirm(GuildCreate guild)
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Not interactive: pass --yes to run without confirmation.");
            return false;
        }

        if (guild.member_count > 25)
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"Warning: '{guild.name}' has {guild.member_count} members. The tests create and " +
                              "delete channels, roles, emojis and events and post messages. Use a test guild.");
            Console.ResetColor();
        }

        Console.Write($"Run live tests in '{guild.name}'? [y/N] ");
        string answer = Console.ReadLine();
        return answer != null && answer.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A category for this run and a scratch text channel in it</summary>
    private static async Task SetUpAsync(LiveContext ctx)
    {
        DiscordResponse<Channel> category = await ctx.Rest.CreateGuildChannelAsync(ctx.GuildId,
            new ChannelCreate(ctx.Name($"run-{ctx.RunId}"), ChannelType.GUILD_CATEGORY), "live test");
        ctx.Category = Check.Ok(category);
        ctx.Cleanup("category", async () => await ctx.Rest.DeleteChannelAsync(ctx.Category.id, "live test cleanup"));
        ctx.Channel = await ctx.CreateChannelAsync("scratch");
        Console.WriteLine($"Test channel: #{ctx.Channel.name} (https://discord.com/channels/{ctx.GuildId}/{ctx.Channel.id})");
    }

    private sealed class Options
    {
        public List<string> Filters { get; } = new();
        public bool List, Interactive, Slow, Yes, Keep, Cleanup, Verbose, Help;
        public string ConfigPath, RecordDir;
        public bool NoRecord, AnonymizeVectors;

        public static Options Parse(string[] args)
        {
            Options o = new();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--list": o.List = true; break;
                    case "--interactive": o.Interactive = true; break;
                    case "--slow": o.Slow = true; break;
                    case "--all": o.Interactive = o.Slow = true; break;
                    case "--yes" or "-y": o.Yes = true; break;
                    case "--keep": o.Keep = true; break;
                    case "--cleanup": o.Cleanup = true; break;
                    case "--verbose" or "-v": o.Verbose = true; break;
                    case "--help" or "-h": o.Help = true; break;
                    case "--filter" or "-f":
                        o.Filters.Add(i + 1 < args.Length ? args[++i] : throw new ArgumentException("--filter needs a value"));
                        break;
                    case "--no-record": o.NoRecord = true; break;
                    case "--anonymize-vectors": o.AnonymizeVectors = true; break;
                    case "--record-dir":
                        o.RecordDir = i + 1 < args.Length ? args[++i] : throw new ArgumentException("--record-dir needs a path");
                        break;
                    case "--config":
                        o.ConfigPath = i + 1 < args.Length ? args[++i] : throw new ArgumentException("--config needs a path");
                        break;
                    default: throw new ArgumentException($"Unknown option {args[i]}");
                }
            }

            return o;
        }
    }
}
