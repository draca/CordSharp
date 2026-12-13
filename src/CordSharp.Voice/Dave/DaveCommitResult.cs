using System;
using System.Collections.Generic;

namespace CordSharp.Voice.Dave
{
    /// <summary>
    ///     The result of processing a commit. On success, <see cref="RosterChanges" /> maps each added or changed
    ///     member to their signature key; removed members map to an empty key.
    /// </summary>
    internal sealed class DaveCommitResult : IDisposable
    {
        private DaveCommitResult(bool isFailed, bool isIgnored, IReadOnlyDictionary<ulong, byte[]> changes)
        {
            IsFailed = isFailed;
            IsIgnored = isIgnored;
            RosterChanges = changes;
        }

        public bool IsFailed { get; }

        public bool IsIgnored { get; }

        public IReadOnlyDictionary<ulong, byte[]> RosterChanges { get; }

        public void Dispose()
        {
        }

        internal static DaveCommitResult Failed()
        {
            return new DaveCommitResult(true, false, new Dictionary<ulong, byte[]>());
        }

        internal static DaveCommitResult Ignored()
        {
            return new DaveCommitResult(false, true, new Dictionary<ulong, byte[]>());
        }

        internal static DaveCommitResult Succeeded(Dictionary<ulong, byte[]> changes)
        {
            return new DaveCommitResult(false, false, changes);
        }
    }

    /// <summary>The result of processing a welcome. <see cref="IsNull" /> is true when the welcome was rejected.</summary>
    internal sealed class DaveWelcomeResult : IDisposable
    {
        private DaveWelcomeResult(bool isNull, IReadOnlyDictionary<ulong, byte[]> changes)
        {
            IsNull = isNull;
            RosterChanges = changes;
        }

        public bool IsNull { get; }

        public IReadOnlyDictionary<ulong, byte[]> RosterChanges { get; }

        public void Dispose()
        {
        }

        internal static DaveWelcomeResult Failed()
        {
            return new DaveWelcomeResult(true, new Dictionary<ulong, byte[]>());
        }

        internal static DaveWelcomeResult Succeeded(Dictionary<ulong, byte[]> changes)
        {
            return new DaveWelcomeResult(false, changes);
        }
    }
}
