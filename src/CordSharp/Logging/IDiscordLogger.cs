using System.Threading.Tasks;

namespace CordSharp.Logging
{
    public enum LogLevel
    {
        Error,
        Warning,
        Information,
        Debug,
        DebugSpam
    }

    /// <summary>Where the Discord library writes its logs. The bot's Logger implements this.</summary>
    public interface IDiscordLogger
    {
        Task WriteLog(string logentry, LogLevel traceLevel = LogLevel.Information);
    }

    /// <summary>Discards everything, for callers that don't care about library logs.</summary>
    public sealed class NullDiscordLogger : IDiscordLogger
    {
        public static readonly NullDiscordLogger Instance = new();

        public Task WriteLog(string logentry, LogLevel traceLevel = LogLevel.Information)
        {
            return Task.CompletedTask;
        }
    }
}
