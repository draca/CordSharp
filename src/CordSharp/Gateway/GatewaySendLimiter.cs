using System;
using System.Collections.Generic;
using System.Threading;

namespace CordSharp.Gateway
{
    /// <summary>
    ///     Discord closes the gateway (4008) after more than 120 sent events in 60 seconds. Ordinary sends wait for
    ///     a slot and leave <see cref="Reserved" /> slots free, so heartbeats, identify and resume (priority sends)
    ///     always go out immediately.
    /// </summary>
    internal sealed class GatewaySendLimiter
    {
        public const int Limit = 120;
        public const int Reserved = 10;
        public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

        private readonly Func<DateTime> clock;
        private readonly object gate = new();
        private readonly Queue<DateTime> sent = new();
        private readonly Func<TimeSpan, CancellationToken, bool> wait;

        /// <param name="wait">Waits for the time span, returns false when cancelled</param>
        public GatewaySendLimiter(Func<DateTime>? clock = null, Func<TimeSpan, CancellationToken, bool>? wait = null)
        {
            this.clock = clock ?? (() => DateTime.UtcNow);
            this.wait = wait ?? ((t, ct) => !ct.WaitHandle.WaitOne(t));
        }

        public int SentInWindow
        {
            get
            {
                lock (gate)
                {
                    Trim(clock());
                    return sent.Count;
                }
            }
        }

        private void Trim(DateTime now)
        {
            while (sent.Count > 0 && now - sent.Peek() >= Window)
            {
                sent.Dequeue();
            }
        }

        /// <summary>Waits for a slot and takes it. False when cancelled while waiting.</summary>
        public bool Acquire(bool priority, CancellationToken ct)
        {
            while (true)
            {
                TimeSpan delay;
                lock (gate)
                {
                    DateTime now = clock();
                    Trim(now);
                    int max = priority ? Limit : Limit - Reserved;
                    if (sent.Count < max)
                    {
                        sent.Enqueue(now);
                        return true;
                    }

                    // The slot frees when the oldest send that still counts leaves the window
                    delay = sent.ToArray()[sent.Count - max] + Window - now;
                }

                if (!wait(delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(1), ct))
                {
                    return false;
                }
            }
        }

        public void Reset()
        {
            lock (gate)
            {
                sent.Clear();
            }
        }
    }
}
