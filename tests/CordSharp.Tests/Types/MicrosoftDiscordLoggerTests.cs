using CordSharp.Logging;
using Microsoft.Extensions.Logging;
using LogLevel = CordSharp.Logging.LogLevel;
using MsLogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace CordSharp.Tests.Types;

public class MicrosoftDiscordLoggerTests
{
    private sealed class ListLogger(MsLogLevel minimum) : ILogger
    {
        public readonly List<(MsLogLevel Level, string Message)> Lines = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(MsLogLevel logLevel) => logLevel >= minimum;

        public void Log<TState>(MsLogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Lines.Add((logLevel, formatter(state, exception)));
        }
    }

    [Theory]
    [InlineData(LogLevel.Error, MsLogLevel.Error)]
    [InlineData(LogLevel.Warning, MsLogLevel.Warning)]
    [InlineData(LogLevel.Information, MsLogLevel.Information)]
    [InlineData(LogLevel.Debug, MsLogLevel.Debug)]
    [InlineData(LogLevel.DebugSpam, MsLogLevel.Trace)]
    public async Task LevelsMap(LogLevel level, MsLogLevel expected)
    {
        ListLogger inner = new(MsLogLevel.Trace);

        await inner.ToDiscordLogger().WriteLog("braces {stay} as text", level);

        (MsLogLevel Level, string Message) line = Assert.Single(inner.Lines);
        Assert.Equal(expected, line.Level);
        Assert.Equal("braces {stay} as text", line.Message);
    }

    [Fact]
    public async Task DisabledLevelsAreSkipped()
    {
        ListLogger inner = new(MsLogLevel.Information);

        await inner.ToDiscordLogger().WriteLog("heartbeat", LogLevel.DebugSpam);

        Assert.Empty(inner.Lines);
    }
}
