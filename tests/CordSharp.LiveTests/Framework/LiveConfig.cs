using Newtonsoft.Json;

namespace CordSharp.LiveTests.Framework;

/// <summary>
///     Settings for a live run. Read from livetest.json, then overridden by DISCORD_LIVE_* environment variables.
///     The token is never written anywhere by the runner.
/// </summary>
public sealed class LiveConfig
{
    public const string FileName = "livetest.json";

    /// <summary>Bot token. Env: DISCORD_LIVE_TOKEN</summary>
    public string Token { get; set; }

    /// <summary>The guild the tests run in. Use a throwaway test guild. Env: DISCORD_LIVE_GUILD_ID</summary>
    public ulong GuildId { get; set; }

    /// <summary>A human who runs the interactive tests and receives the test DM. Env: DISCORD_LIVE_TESTER_ID</summary>
    public ulong TesterUserId { get; set; }

    /// <summary>Optional .mp3/.ogg (max 512 KB, 5.2 s) for the soundboard tests. Env: DISCORD_LIVE_SOUND_FILE</summary>
    public string SoundFile { get; set; }

    /// <summary>How long a test waits for a gateway event</summary>
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>How long an interactive test waits for the tester</summary>
    public int InteractiveTimeoutSeconds { get; set; } = 180;

    [JsonIgnore] public string LoadedFrom { get; private set; }

    public static LiveConfig Load(string explicitPath)
    {
        LiveConfig config = new();
        string path = explicitPath ?? FindConfigFile();
        if (path != null)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException($"Config file not found: {path}");
            }

            config = JsonConvert.DeserializeObject<LiveConfig>(File.ReadAllText(path)) ?? new LiveConfig();
            config.LoadedFrom = Path.GetFullPath(path);
        }

        config.Token = Env("DISCORD_LIVE_TOKEN") ?? config.Token;
        if (ulong.TryParse(Env("DISCORD_LIVE_GUILD_ID"), out ulong guild))
        {
            config.GuildId = guild;
        }

        if (ulong.TryParse(Env("DISCORD_LIVE_TESTER_ID"), out ulong tester))
        {
            config.TesterUserId = tester;
        }

        config.SoundFile = Env("DISCORD_LIVE_SOUND_FILE") ?? config.SoundFile;
        if (!string.IsNullOrEmpty(config.SoundFile) && !Path.IsPathRooted(config.SoundFile) &&
            config.LoadedFrom != null && !File.Exists(config.SoundFile))
        {
            // Relative to the config file; the build copies livetest.json into bin/, so also look further up
            string relative = config.SoundFile;
            for (DirectoryInfo d = new(Path.GetDirectoryName(config.LoadedFrom)!); d != null; d = d.Parent)
            {
                string candidate = Path.Combine(d.FullName, relative);
                if (File.Exists(candidate))
                {
                    config.SoundFile = candidate;
                    break;
                }
            }
        }
        config.Token = config.Token?.Trim();
        if (config.Token != null && config.Token.StartsWith("Bot ", StringComparison.OrdinalIgnoreCase))
        {
            config.Token = config.Token[4..];
        }

        return config;
    }

    /// <summary>livetest.json in the current directory, then next to the project (walking up from the exe)</summary>
    private static string FindConfigFile()
    {
        string cwd = Path.Combine(Directory.GetCurrentDirectory(), FileName);
        if (File.Exists(cwd))
        {
            return cwd;
        }

        DirectoryInfo dir = new(AppContext.BaseDirectory);
        while (dir != null)
        {
            string candidate = Path.Combine(dir.FullName, FileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }

    private static string Env(string name)
    {
        string value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>Reads the token from the terminal without echoing it</summary>
    public static string PromptForToken()
    {
        if (Console.IsInputRedirected)
        {
            return null;
        }

        Console.Write("Bot token (input hidden): ");
        System.Text.StringBuilder sb = new();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(true);
            if (key.Key == ConsoleKey.Enter)
            {
                break;
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (sb.Length > 0)
                {
                    sb.Length--;
                }

                continue;
            }

            sb.Append(key.KeyChar);
        }

        Console.WriteLine();
        return sb.ToString().Trim();
    }
}
