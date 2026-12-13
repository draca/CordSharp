using System;
using System.Collections.Generic;
using System.Threading;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.Logging;

namespace CordSharp.Gateway
{
    /// <summary>
    ///     Decides when a shard may identify. Discord limits identifies in two ways:
    ///     <list type="bullet">
    ///         <item>the daily quota (<see cref="SessionStartLimit.remaining" />), shared by every shard of the bot;</item>
    ///         <item>
    ///             <see cref="SessionStartLimit.max_concurrency" /> buckets: shards with the same
    ///             <c>shard_id % max_concurrency</c> must identify at least 5 s apart.
    ///         </item>
    ///     </list>
    ///     One gate is shared by all shards of a <see cref="DiscordShardManager" />; a lone client has its own.
    /// </summary>
    internal sealed class IdentifyGate
    {
        /// <summary>Discord asks for 5 s, the extra covers the time between taking a turn and the identify going out.</summary>
        internal static readonly TimeSpan BucketSpacing = TimeSpan.FromMilliseconds(5500);

        private readonly Dictionary<int, object> bucketLocks = new();
        private readonly Dictionary<int, DateTime> bucketNext = new();
        private readonly object quotaLock = new();
        private readonly Func<SessionStartLimit> refresh;
        private readonly IDiscordLogger logger;
        private readonly Func<DateTime> now;
        private readonly Action<TimeSpan, CancellationToken> sleep;
        private DateTime quotaResetAt = DateTime.MinValue;

        /// <param name="refresh">Fetches the current quota from /gateway/bot, null when that fails</param>
        /// <param name="now">UTC clock, tests replace it</param>
        /// <param name="sleep">Waits (wakes up on cancel), tests replace it</param>
        internal IdentifyGate(Func<SessionStartLimit> refresh, IDiscordLogger? logger, Func<DateTime>? now = null,
            Action<TimeSpan, CancellationToken>? sleep = null)
        {
            this.refresh = refresh;
            this.logger = logger ?? NullDiscordLogger.Instance;
            this.now = now ?? (() => DateTime.UtcNow);
            this.sleep = sleep ?? ((t, ct) => ct.WaitHandle.WaitOne(t));
        }

        /// <summary>Identify quota from /gateway/bot, counted down locally. Null when unknown.</summary>
        internal SessionStartLimit Limit { get; private set; }

        private int MaxConcurrency => Math.Max(Limit?.max_concurrency ?? 1, 1);

        internal void SetLimit(SessionStartLimit limit)
        {
            lock (quotaLock)
            {
                Limit = limit;
                if (limit == null)
                {
                    return;
                }

                quotaResetAt = now().AddMilliseconds(limit.reset_after);
                _ = logger.WriteLog(
                    $"Gateway: {limit.remaining}/{limit.total} identifies left, resets in {TimeSpan.FromMilliseconds(limit.reset_after)}, max concurrency {limit.max_concurrency}",
                    limit.remaining < 10 ? LogLevel.Warning : LogLevel.Debug);
            }
        }

        /// <summary>
        ///     Blocks until <paramref name="shardId" /> may identify, then counts the identify against the quota. Shards
        ///     in the same bucket queue up behind each other.
        /// </summary>
        /// <returns>false when cancelled before the turn came</returns>
        internal bool WaitTurn(int shardId, CancellationToken ct)
        {
            int bucket = shardId % MaxConcurrency;
            object bucketLock;
            lock (bucketLocks)
            {
                if (!bucketLocks.TryGetValue(bucket, out bucketLock))
                {
                    bucketLock = new object();
                    bucketLocks[bucket] = bucketLock;
                }
            }

            // Held while waiting, so the shards of one bucket go one at a time
            lock (bucketLock)
            {
                if (!WaitForQuota(ct))
                {
                    return false;
                }

                if (bucketNext.TryGetValue(bucket, out DateTime next))
                {
                    TimeSpan wait = next - now();
                    if (wait > TimeSpan.Zero)
                    {
                        _ = logger.WriteLog($"Shard {shardId} waits {wait.TotalSeconds:0.0} s for its identify turn",
                            LogLevel.Debug);
                        sleep(wait, ct);
                    }
                }

                if (ct.IsCancellationRequested)
                {
                    return false;
                }

                bucketNext[bucket] = now() + BucketSpacing;
                lock (quotaLock)
                {
                    if (Limit != null)
                    {
                        Limit.remaining--;
                    }
                }

                return true;
            }
        }

        /// <summary>
        ///     Waits when the quota is used up, so a reconnect loop can't get the token reset by Discord. Refreshes the
        ///     quota from /gateway/bot first, the local count is only an estimate.
        /// </summary>
        private bool WaitForQuota(CancellationToken ct)
        {
            lock (quotaLock)
            {
                if (Limit == null || Limit.remaining > 0)
                {
                    return true;
                }
            }

            SessionStartLimit fresh = refresh?.Invoke();
            if (fresh != null)
            {
                SetLimit(fresh);
                if (fresh.remaining > 0)
                {
                    return true;
                }
            }

            TimeSpan wait;
            lock (quotaLock)
            {
                wait = quotaResetAt - now();
            }

            if (wait > TimeSpan.Zero)
            {
                _ = logger.WriteLog($"Identify quota used up, waiting {wait} before connecting", LogLevel.Error);
                sleep(wait, ct);
            }

            if (ct.IsCancellationRequested)
            {
                return false;
            }

            lock (quotaLock)
            {
                if (Limit != null)
                {
                    Limit.remaining = Limit.total;
                }
            }

            return true;
        }
    }
}
