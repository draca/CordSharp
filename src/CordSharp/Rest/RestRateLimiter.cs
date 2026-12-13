using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CordSharp.Rest
{
    /// <summary>
    ///     Keeps requests inside Discord's rate limits before they are sent, instead of only reacting to a 429.
    ///     <para>
    ///         Per-route: Discord groups routes into buckets (<c>X-RateLimit-Bucket</c>), and a bucket is counted
    ///         separately for each major parameter (channel, guild, webhook). The remaining count and reset time come
    ///         from the response headers. Global: at most <see cref="GlobalPerSecond" /> requests per second, and a
    ///         global 429 blocks everything until it expires. Interaction responses are exempt from the global limit.
    ///     </para>
    /// </summary>
    public sealed class RestRateLimiter
    {
        private static readonly Regex MajorRoute =
            new(@"^/(channels|guilds|webhooks)/(\d+)(?:/([^/?]+))?", RegexOptions.Compiled);

        private static readonly Regex Snowflake = new(@"/\d{5,}", RegexOptions.Compiled);

        private readonly Dictionary<string, BucketState> buckets = new();
        private readonly Func<DateTime> clock;
        private readonly object gate = new();
        private readonly Queue<DateTime> globalWindow = new();

        // Route template -> Discord's bucket hash, learned from the responses
        private readonly Dictionary<string, string> routeBuckets = new();
        private readonly Func<TimeSpan, CancellationToken, Task> delay;
        private DateTime globalBlockedUntil = DateTime.MinValue;

        public RestRateLimiter(Func<DateTime>? clock = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
        {
            this.clock = clock ?? (() => DateTime.UtcNow);
            this.delay = delay ?? Task.Delay;
        }

        /// <summary>Discord's global limit for bots is 50 requests per second.</summary>
        public int GlobalPerSecond { get; set; } = 50;

        /// <summary>
        ///     The rate limit identity of a request: the route with the minor ids replaced, plus the major parameter
        ///     (channel/guild/webhook id and, for webhooks, the token) that Discord counts separately.
        /// </summary>
        internal static (string Route, string Major) GetRouteKey(HttpMethod method, string path)
        {
            int query = path.IndexOf('?');
            if (query >= 0)
            {
                path = path.Substring(0, query);
            }

            string major = "";
            Match match = MajorRoute.Match(path);
            if (match.Success)
            {
                major = match.Groups[2].Value;
                if (match.Groups[1].Value == "webhooks" && match.Groups[3].Success)
                {
                    major += "/" + match.Groups[3].Value;
                }
            }

            // Ids, reaction emojis and interaction tokens are minor parameters, they share the bucket
            string route = Snowflake.Replace(path, "/:id");
            route = Regex.Replace(route, "/reactions/[^/]+", "/reactions/:emoji");
            route = Regex.Replace(route, "^/webhooks/:id/[^/]+", "/webhooks/:id/:token");
            route = Regex.Replace(route, "^/interactions/:id/[^/]+", "/interactions/:id/:token");

            // Deleting messages has its own, stricter limit
            if (method == HttpMethod.Delete && route == "/channels/:id/messages/:id")
            {
                route = "DELETE-MESSAGE";
            }

            return ($"{method.Method} {route}", major);
        }

        /// <summary>Interaction callbacks and follow-ups do not count against the global limit.</summary>
        internal static bool IsGlobalExempt(string path)
        {
            return path.StartsWith("/interactions/", StringComparison.Ordinal) ||
                   Regex.IsMatch(path, @"^/webhooks/\d+/[^/]+");
        }

        private string BucketKey(string route, string major)
        {
            return (routeBuckets.TryGetValue(route, out string hash) ? hash : route) + ":" + major;
        }

        /// <summary>Waits until the request may be sent, then counts it.</summary>
        public async Task WaitTurnAsync(HttpMethod method, string path, CancellationToken ct = default)
        {
            TimeSpan wait;
            while ((wait = TryTake(method, path)) > TimeSpan.Zero)
            {
                await delay(wait, ct);
            }
        }

        /// <summary>Takes a slot and returns zero, or returns how long to wait before trying again.</summary>
        private TimeSpan TryTake(HttpMethod method, string path)
        {
            (string route, string major) = GetRouteKey(method, path);
            bool exempt = IsGlobalExempt(path);

            {
                TimeSpan wait;
                lock (gate)
                {
                    DateTime now = clock();
                    wait = TimeSpan.Zero;

                    if (globalBlockedUntil > now)
                    {
                        wait = globalBlockedUntil - now;
                    }

                    if (!exempt)
                    {
                        while (globalWindow.Count > 0 && now - globalWindow.Peek() >= TimeSpan.FromSeconds(1))
                        {
                            globalWindow.Dequeue();
                        }

                        if (globalWindow.Count >= GlobalPerSecond)
                        {
                            TimeSpan globalWait = globalWindow.Peek().AddSeconds(1) - now;
                            wait = globalWait > wait ? globalWait : wait;
                        }
                    }

                    BucketState bucket = null;
                    if (buckets.TryGetValue(BucketKey(route, major), out bucket))
                    {
                        if (bucket.ResetAt <= now)
                        {
                            // The window passed, Discord refilled the bucket
                            bucket.Remaining = bucket.Limit;
                        }
                        else if (bucket.Remaining <= 0)
                        {
                            TimeSpan bucketWait = bucket.ResetAt - now;
                            wait = bucketWait > wait ? bucketWait : wait;
                        }
                    }

                    if (wait <= TimeSpan.Zero)
                    {
                        // Reserve the slot now, so concurrent callers don't all see the same remaining count
                        if (bucket != null)
                        {
                            bucket.Remaining--;
                        }

                        if (!exempt)
                        {
                            globalWindow.Enqueue(now);
                        }

                        return TimeSpan.Zero;
                    }
                }

                return wait;
            }
        }

        /// <summary>Learns the bucket from the response headers. Call for every response, including 429s.</summary>
        public void Update(HttpMethod method, string path, HttpResponseMessage response, TimeSpan? retryAfter = null)
        {
            if (response == null)
            {
                return;
            }

            (string route, string major) = GetRouteKey(method, path);
            DateTime now = clock();

            string hash = Header(response, "X-RateLimit-Bucket");
            int? limit = IntHeader(response, "X-RateLimit-Limit");
            int? remaining = IntHeader(response, "X-RateLimit-Remaining");
            double? resetAfter = DoubleHeader(response, "X-RateLimit-Reset-After");

            lock (gate)
            {
                string oldKey = BucketKey(route, major);
                if (hash != null)
                {
                    routeBuckets[route] = hash;
                }

                string key = BucketKey(route, major);
                if (!buckets.TryGetValue(key, out BucketState bucket))
                {
                    // Keep what was learned under the route name before the hash was known
                    buckets.TryGetValue(oldKey, out bucket);
                    bucket ??= new BucketState();
                    buckets[key] = bucket;
                }

                if (limit.HasValue)
                {
                    bucket.Limit = limit.Value;
                }

                if (remaining.HasValue)
                {
                    bucket.Remaining = remaining.Value;
                }

                if (resetAfter.HasValue)
                {
                    bucket.ResetAt = now.AddSeconds(resetAfter.Value);
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    TimeSpan wait = retryAfter ?? TimeSpan.FromSeconds(resetAfter ?? 1);
                    bool global = string.Equals(Header(response, "X-RateLimit-Global"), "true",
                                      StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(Header(response, "X-RateLimit-Scope"), "global",
                                      StringComparison.OrdinalIgnoreCase);
                    if (global)
                    {
                        globalBlockedUntil = now + wait;
                    }
                    else
                    {
                        bucket.Remaining = 0;
                        if (bucket.ResetAt < now + wait)
                        {
                            bucket.ResetAt = now + wait;
                        }
                    }
                }
            }
        }

        private static string Header(HttpResponseMessage response, string name)
        {
            return response.Headers.TryGetValues(name, out IEnumerable<string> values) ? values.FirstOrDefault() : null;
        }

        private static int? IntHeader(HttpResponseMessage response, string name)
        {
            return int.TryParse(Header(response, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)
                ? v
                : null;
        }

        private static double? DoubleHeader(HttpResponseMessage response, string name)
        {
            return double.TryParse(Header(response, name), NumberStyles.Float, CultureInfo.InvariantCulture,
                out double v)
                ? v
                : null;
        }

        private sealed class BucketState
        {
            public int Limit = 1;
            public int Remaining = 1;
            public DateTime ResetAt = DateTime.MinValue;
        }
    }
}
