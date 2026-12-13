using System;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using MsLogLevel = Microsoft.Extensions.Logging.LogLevel;

namespace CordSharp.Logging
{
    /// <summary>
    ///     The library's logs written to a Microsoft.Extensions.Logging <see cref="ILogger" />, for apps that use the
    ///     standard .NET logging: <c>DiscordClient.CreateAsync(token, loggerFactory.CreateLogger("CordSharp").ToDiscordLogger())</c>.
    ///     <see cref="LogLevel.DebugSpam" /> (heartbeats and other per-packet lines) becomes <c>Trace</c>.
    /// </summary>
    public sealed class MicrosoftDiscordLogger : IDiscordLogger
    {
        private readonly ILogger logger;

        public MicrosoftDiscordLogger(ILogger logger)
        {
            this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        }

        public Task WriteLog(string logentry, LogLevel traceLevel = LogLevel.Information)
        {
            MsLogLevel level = ToMicrosoft(traceLevel);
            if (logger.IsEnabled(level))
            {
                logger.Log(level, "{Message}", logentry);
            }

            return Task.CompletedTask;
        }

        public static MsLogLevel ToMicrosoft(LogLevel level)
        {
            return level switch
            {
                LogLevel.Error => MsLogLevel.Error,
                LogLevel.Warning => MsLogLevel.Warning,
                LogLevel.Information => MsLogLevel.Information,
                LogLevel.Debug => MsLogLevel.Debug,
                _ => MsLogLevel.Trace
            };
        }
    }

    public static class MicrosoftDiscordLoggerExtensions
    {
        /// <summary>This logger as the library's <see cref="IDiscordLogger" /></summary>
        public static IDiscordLogger ToDiscordLogger(this ILogger logger)
        {
            return new MicrosoftDiscordLogger(logger);
        }
    }
}
