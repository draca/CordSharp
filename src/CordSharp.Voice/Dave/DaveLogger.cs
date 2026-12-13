using System.IO;
using System.Runtime.CompilerServices;
using CordSharp.Logging;

namespace CordSharp.Voice.Dave
{
    /// <summary>
    ///     Routes DAVE log messages to the owning voice connection's <see cref="CordSharp.Logging.IDiscordLogger" />, mapping the DAVE severity
    ///     onto the bot's log levels. Diagnostic chatter (Info/Verbose) stays at Debug so it does not flood the log.
    /// </summary>
    internal sealed class DaveLogger(IDiscordLogger? logger)
    {
        public void Log(LoggingSeverity severity, string message, [CallerFilePath] string file = "",
            [CallerLineNumber] int line = 0)
        {
            if (logger is null || severity is LoggingSeverity.None)
            {
                return;
            }

            LogLevel level = severity switch
            {
                LoggingSeverity.Error => LogLevel.Error,
                LoggingSeverity.Warning => LogLevel.Warning,
                LoggingSeverity.Info => LogLevel.Debug,
                LoggingSeverity.Verbose => LogLevel.DebugSpam
            };

            _ = logger.WriteLog($"Dave {Path.GetFileName(file)}:{line} {message}", level);
        }
    }
}
