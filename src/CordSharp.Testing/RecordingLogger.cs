using CordSharp.Logging;

namespace CordSharp.Testing;

/// <summary>Keeps every log line so tests can check what was reported.</summary>
public sealed class RecordingLogger : IDiscordLogger
{
    private readonly object gate = new();
    private readonly List<(string Message, LogLevel Level)> lines = new();

    public IReadOnlyList<(string Message, LogLevel Level)> Lines
    {
        get
        {
            lock (gate)
            {
                return lines.ToList();
            }
        }
    }

    public Task WriteLog(string message, LogLevel level = LogLevel.Information)
    {
        lock (gate)
        {
            lines.Add((message, level));
        }

        return Task.CompletedTask;
    }
}
