using CordSharp.Logging;

namespace CordSharp.LiveTests.Framework;

/// <summary>
///     Prints library logs at or above <see cref="Level" />. Errors and warnings logged while a test runs are also
///     collected so the summary can show them next to the test.
/// </summary>
public sealed class ConsoleLogger : IDiscordLogger
{
    private readonly object gate = new();
    private List<string> capture;

    public LogLevel Level { get; set; } = LogLevel.Warning;

    public Task WriteLog(string logentry, LogLevel traceLevel = LogLevel.Information)
    {
        lock (gate)
        {
            if (traceLevel <= LogLevel.Warning)
            {
                capture?.Add($"{traceLevel}: {logentry}");
            }

            if (traceLevel <= Level)
            {
                Console.ForegroundColor = traceLevel switch
                {
                    LogLevel.Error => ConsoleColor.Red,
                    LogLevel.Warning => ConsoleColor.Yellow,
                    _ => ConsoleColor.DarkGray
                };
                Console.WriteLine($"      [{traceLevel}] {logentry}");
                Console.ResetColor();
            }
        }

        return Task.CompletedTask;
    }

    public void BeginCapture()
    {
        lock (gate)
        {
            capture = new List<string>();
        }
    }

    public List<string> EndCapture()
    {
        lock (gate)
        {
            List<string> result = capture ?? new List<string>();
            capture = null;
            return result;
        }
    }
}
