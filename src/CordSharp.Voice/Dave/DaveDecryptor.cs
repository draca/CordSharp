using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace CordSharp.Voice.Dave
{
    /// <summary>
    ///     Tracks the cryptors of one key ratchet and enforces nonce/generation rules (port of libdave's
    ///     CryptorManager).
    /// </summary>
    internal sealed class CryptorManager
    {
        private readonly Dictionary<uint, (FrameCryptor cryptor, DateTime expiry)> _cryptors = [];
        private readonly LinkedList<ulong> _missingNonces = new();
        private readonly DateTime _ratchetCreation = DateTime.UtcNow;
        private ulong? _newestProcessedNonce;
        private uint _newestGeneration;
        private uint _oldestGeneration;
        private DateTime _ratchetExpiry = DateTime.MaxValue;

        private readonly DaveLogger _log;

        public CryptorManager(DaveKeyRatchet ratchet, DaveLogger log)
        {
            Ratchet = ratchet;
            _log = log;
        }

        public DaveKeyRatchet Ratchet { get; }

        public bool IsExpired => DateTime.UtcNow > _ratchetExpiry;

        public void UpdateExpiry(DateTime expiry)
        {
            if (expiry < _ratchetExpiry)
            {
                _ratchetExpiry = expiry;
            }
        }

        public uint ComputeWrappedGeneration(uint generation)
        {
            return FrameConstants.ComputeWrappedGeneration(_oldestGeneration, generation);
        }

        public bool CanProcessNonce(uint generation, uint nonce)
        {
            ulong expected = _newestProcessedNonce is { } n ? n + 1 : 0;
            ulong bigNonce = FrameConstants.ComputeWrappedBigNonce(generation, nonce);
            return bigNonce >= expected || _missingNonces.Contains(bigNonce);
        }

        public FrameCryptor? GetCryptor(uint generation)
        {
            CleanupExpiredCryptors();

            if (generation < _oldestGeneration)
            {
                _log.Log(LoggingSeverity.Info,
                    $"Received frame with old generation: {generation}, oldest generation: {_oldestGeneration}");
                return null;
            }

            if (generation > _newestGeneration + FrameConstants.MaxGenerationGap)
            {
                _log.Log(LoggingSeverity.Info,
                    $"Received frame with future generation: {generation}, newest generation: {_newestGeneration}");
                return null;
            }

            long lifetimeSec = (long)(DateTime.UtcNow - _ratchetCreation).TotalSeconds;
            long maxLifetimeGenerations = (FrameConstants.MaxFramesPerSecond * lifetimeSec) >>
                                          FrameConstants.RatchetGenerationShiftBits;
            if (generation > maxLifetimeGenerations)
            {
                _log.Log(LoggingSeverity.Info,
                    $"Received frame with generation {generation} beyond ratchet max lifetime generations: {maxLifetimeGenerations}");
                return null;
            }

            if (!_cryptors.TryGetValue(generation, out (FrameCryptor cryptor, DateTime expiry) entry))
            {
                byte[]? key = Ratchet.GetKey(generation);
                if (key is null)
                {
                    return null;
                }

                // an out-of-order frame for an old generation gets a short-lived cryptor
                DateTime expiry = generation < _newestGeneration
                    ? DateTime.UtcNow + FrameConstants.CryptorExpiry
                    : DateTime.MaxValue;
                entry = (new FrameCryptor(key), expiry);
                _cryptors[generation] = entry;
            }

            return entry.cryptor;
        }

        public void ReportCryptorSuccess(uint generation, uint nonce)
        {
            ulong expected = _newestProcessedNonce is { } n ? n + 1 : 0;
            ulong bigNonce = FrameConstants.ComputeWrappedBigNonce(generation, nonce);

            if (bigNonce >= expected)
            {
                ulong missing = Math.Min(bigNonce - expected, FrameConstants.MaxMissingNonces);
                while (_missingNonces.Count > 0 && (ulong)_missingNonces.Count + missing > FrameConstants.MaxMissingNonces)
                {
                    _missingNonces.RemoveFirst();
                }

                for (ulong i = bigNonce - missing; i < bigNonce; i++)
                {
                    _missingNonces.AddLast(i);
                }

                _newestProcessedNonce = bigNonce;
            }
            else
            {
                _missingNonces.Remove(bigNonce);
            }

            if (generation <= _newestGeneration || !_cryptors.ContainsKey(generation))
            {
                return;
            }

            _newestGeneration = generation;
            DateTime expiryTime = DateTime.UtcNow + FrameConstants.CryptorExpiry;
            foreach (uint gen in _cryptors.Keys.Where(g => g < _newestGeneration).ToList())
            {
                (FrameCryptor cryptor, DateTime expiry) = _cryptors[gen];
                _cryptors[gen] = (cryptor, expiry < expiryTime ? expiry : expiryTime);
            }
        }

        private void CleanupExpiredCryptors()
        {
            DateTime now = DateTime.UtcNow;
            foreach (uint gen in _cryptors.Where(c => c.Value.expiry < now).Select(c => c.Key).ToList())
            {
                _cryptors[gen].cryptor.Dispose();
                _cryptors.Remove(gen);
            }

            while (_oldestGeneration < _newestGeneration && !_cryptors.ContainsKey(_oldestGeneration))
            {
                Ratchet.DeleteKey(_oldestGeneration);
                _oldestGeneration++;
            }
        }

        public void Dispose()
        {
            foreach ((FrameCryptor cryptor, DateTime _) in _cryptors.Values)
            {
                cryptor.Dispose();
            }

            _cryptors.Clear();
        }
    }

    /// <summary>Decrypts incoming DAVE media frames from one sender (port of libdave's Decryptor).</summary>
    internal sealed class DaveDecryptor : IDisposable
    {
        private static readonly TimeSpan StatsInterval = TimeSpan.FromSeconds(10);

        // Missing keys come in bursts (one per frame, e.g. right after undeafening or a join): log the first, then
        // at most one summary per interval
        private static readonly TimeSpan FailureLogInterval = TimeSpan.FromSeconds(5);

        private readonly LinkedList<CryptorManager> _cryptorManagers = new();
        private readonly object _lock = new();
        private readonly DecryptorStats[] _stats = new DecryptorStats[2];
        private DateTime _allowPassThroughUntil = DateTime.MinValue;
        private readonly DaveLogger _log;
        private long _lastStatsTimestamp;
        private long _lastFailureLogTimestamp;
        private int _suppressedFailures;

        internal DaveDecryptor(DaveLogger log)
        {
            _log = log;
        }

        public void Dispose()
        {
            lock (_lock)
            {
                foreach (CryptorManager manager in _cryptorManagers)
                {
                    manager.Dispose();
                }

                _cryptorManagers.Clear();
            }
        }

        /// <summary>Configures passthrough and the key ratchet of <paramref name="userId" /> for a protocol version.</summary>
        public void PrepareTransition(DaveSession session, ulong userId, int? protocolVersion = null)
        {
            protocolVersion ??= session.ProtocolVersion;
            bool isDisabled = protocolVersion is DaveProtocol.DisabledProtocolVersion;

            TransitionToPassthroughMode(isDisabled);

            if (!isDisabled)
            {
                TransitionToKeyRatchet(session.GetKeyRatchet(userId));
            }
        }

        public void TransitionToKeyRatchet(DaveKeyRatchet? ratchet)
        {
            TransitionToKeyRatchet(ratchet, FrameConstants.DefaultTransitionExpiry);
        }

        public void TransitionToKeyRatchet(DaveKeyRatchet? ratchet, TimeSpan transitionExpiry)
        {
            lock (_lock)
            {
                // drop expired managers first so a re-install of an expired key domain is treated as fresh
                CleanupExpiredCryptorManagers();

                // a ratchet for an already-installed key domain is not a real transition; a sibling manager
                // would give already-processed frames a fresh replay window
                if (ratchet is not null &&
                    _cryptorManagers.Any(m => m.Ratchet.DomainIdentity.AsSpan().SequenceEqual(ratchet.DomainIdentity)))
                {
                    _log.Log(LoggingSeverity.Info, "Ignoring key ratchet for already installed key domain");
                    return;
                }

                DateTime maxExpiry = DateTime.UtcNow + transitionExpiry;
                foreach (CryptorManager manager in _cryptorManagers)
                {
                    manager.UpdateExpiry(maxExpiry);
                }

                if (ratchet is not null)
                {
                    _cryptorManagers.AddLast(new CryptorManager(ratchet, _log));
                }
            }
        }

        public void TransitionToPassthroughMode(bool passthroughMode)
        {
            TransitionToPassthroughMode(passthroughMode, FrameConstants.DefaultTransitionExpiry);
        }

        public void TransitionToPassthroughMode(bool passthroughMode, TimeSpan transitionExpiry)
        {
            lock (_lock)
            {
                if (passthroughMode)
                {
                    _allowPassThroughUntil = DateTime.MaxValue;
                }
                else
                {
                    DateTime maxExpiry = DateTime.UtcNow + transitionExpiry;
                    if (maxExpiry < _allowPassThroughUntil)
                    {
                        _allowPassThroughUntil = maxExpiry;
                    }
                }
            }
        }

        public int GetMaxPlaintextByteSize(MediaType mediaType, int encryptedFrameSize)
        {
            return encryptedFrameSize;
        }

        public DecryptorStats GetStats(MediaType mediaType)
        {
            lock (_lock)
            {
                return _stats[(int)mediaType];
            }
        }

        public DecryptorResultCode Decrypt(
            ReadOnlyMemory<byte> encryptedFrame,
            MediaType mediaType,
            out IMemoryOwner<byte> frame,
            out int frameSize
        )
        {
            frame = MemoryPool<byte>.Shared.Rent(Math.Max(1, encryptedFrame.Length));
            frameSize = 0;

            if (mediaType is not (MediaType.Audio or MediaType.Video))
            {
                return DecryptorResultCode.DecryptionFailure;
            }

            lock (_lock)
            {
                long start = Stopwatch.GetTimestamp();
                ref DecryptorStats stats = ref _stats[(int)mediaType];
                ReadOnlySpan<byte> input = encryptedFrame.Span;
                Span<byte> output = frame.Memory.Span;

                // silence frames are never encrypted
                if (mediaType == MediaType.Audio && input.SequenceEqual(FrameConstants.OpusSilencePacket))
                {
                    input.CopyTo(output);
                    frameSize = input.Length;
                    return DecryptorResultCode.Success;
                }

                CleanupExpiredCryptorManagers();

                ParsedFrame? parsed = ParsedFrame.Parse(input);
                bool canUsePassThrough = _allowPassThroughUntil > DateTime.UtcNow;

                if (parsed is null)
                {
                    if (canUsePassThrough)
                    {
                        input.CopyTo(output);
                        frameSize = input.Length;
                        stats.PassThroughCount++;
                        return DecryptorResultCode.Success;
                    }

                    _log.Log(LoggingSeverity.Info,
                        $"Decrypt failed, frame is not encrypted and pass through is disabled, size: {input.Length}, " +
                        $"ends with: {Convert.ToHexString(input[^Math.Min(4, input.Length)..])}");
                    stats.DecryptFailureCount++;
                    return DecryptorResultCode.DecryptionFailure;
                }

                DecryptorResultCode result = DecryptorResultCode.MissingKeyRatchet;
                byte[] plaintext = new byte[parsed.Ciphertext.Length];

                // newest cryptors first
                for (LinkedListNode<CryptorManager>? node = _cryptorManagers.Last; node is not null; node = node.Previous)
                {
                    result = DecryptImpl(node.Value, parsed, plaintext, ref stats);
                    if (result == DecryptorResultCode.Success)
                    {
                        break;
                    }
                }

                if (result == DecryptorResultCode.Success)
                {
                    stats.DecryptSuccessCount++;
                    frameSize = parsed.Reconstruct(plaintext, output);
                }
                else
                {
                    stats.DecryptFailureCount++;
                    if (result == DecryptorResultCode.InvalidNonce)
                    {
                        stats.DecryptInvalidNonceCount++;
                    }
                    else if (result == DecryptorResultCode.MissingKeyRatchet)
                    {
                        stats.DecryptMissingKeyCount++;
                    }

                    if (_lastFailureLogTimestamp == 0 ||
                        Stopwatch.GetElapsedTime(_lastFailureLogTimestamp) > FailureLogInterval)
                    {
                        string suppressed = _suppressedFailures > 0
                            ? $", {_suppressedFailures} more since the last report"
                            : "";
                        _lastFailureLogTimestamp = Stopwatch.GetTimestamp();
                        _suppressedFailures = 0;
                        _log.Log(LoggingSeverity.Warning,
                            $"Decrypt failed, no valid cryptor found, type: {mediaType}, encrypted frame size: {input.Length}, " +
                            $"number of cryptor managers: {_cryptorManagers.Count}, pass through enabled: {canUsePassThrough}" +
                            suppressed);
                    }
                    else
                    {
                        _suppressedFailures++;
                    }
                }

                stats.DecryptDuration += (ulong)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                if (Stopwatch.GetElapsedTime(_lastStatsTimestamp) > StatsInterval)
                {
                    _lastStatsTimestamp = Stopwatch.GetTimestamp();
                    _log.Log(LoggingSeverity.Info,
                        $"Decrypted audio: {_stats[0].DecryptSuccessCount}, video: {_stats[1].DecryptSuccessCount}. " +
                        $"Failed audio: {_stats[0].DecryptFailureCount}, video: {_stats[1].DecryptFailureCount}");
                }

                return result;
            }
        }

        private DecryptorResultCode DecryptImpl(CryptorManager manager, ParsedFrame frame, byte[] plaintext,
            ref DecryptorStats stats)
        {
            Span<byte> nonce = stackalloc byte[FrameConstants.NonceBytes];
            FrameConstants.ExpandTruncatedNonce(frame.TruncatedNonce, nonce);

            uint generation = manager.ComputeWrappedGeneration(
                frame.TruncatedNonce >> FrameConstants.RatchetGenerationShiftBits);

            if (!manager.CanProcessNonce(generation, frame.TruncatedNonce))
            {
                _log.Log(LoggingSeverity.Info, $"Decrypt failed, cannot process nonce: {frame.TruncatedNonce}");
                return DecryptorResultCode.InvalidNonce;
            }

            FrameCryptor? cryptor = manager.GetCryptor(generation);
            if (cryptor is null)
            {
                _log.Log(LoggingSeverity.Info, $"Decrypt failed, no cryptor found for generation: {generation}");
                return DecryptorResultCode.MissingCryptor;
            }

            bool success = cryptor.Decrypt(frame.Ciphertext, frame.Tag, nonce, frame.Authenticated, plaintext);
            stats.DecryptAttempts++;
            if (success)
            {
                manager.ReportCryptorSuccess(generation, frame.TruncatedNonce);
            }

            return success ? DecryptorResultCode.Success : DecryptorResultCode.DecryptionFailure;
        }

        private void CleanupExpiredCryptorManagers()
        {
            while (_cryptorManagers.First is { } first && first.Value.IsExpired)
            {
                _log.Log(LoggingSeverity.Info, "Removing expired cryptor manager.");
                first.Value.Dispose();
                _cryptorManagers.RemoveFirst();
            }
        }

        /// <summary>A DAVE frame split into authenticated (unencrypted) bytes, ciphertext and trailer fields.</summary>
        private sealed class ParsedFrame
        {
            private readonly List<(int offset, int size)> _ranges = [];

            public byte[] Tag { get; private init; } = [];
            public uint TruncatedNonce { get; private init; }
            public byte[] Authenticated { get; private set; } = [];
            public byte[] Ciphertext { get; private set; } = [];

            public static ParsedFrame? Parse(ReadOnlySpan<byte> frame)
            {
                const int minSupplemental = FrameConstants.SupplementalBytes;
                if (frame.Length < minSupplemental)
                {
                    return null;
                }

                if (frame[^1] != FrameConstants.MarkerByte || frame[^2] != FrameConstants.MarkerByte)
                {
                    return null;
                }

                int supplementalSize = frame[^3];
                if (frame.Length < supplementalSize || supplementalSize < minSupplemental)
                {
                    return null;
                }

                int supplementalStart = frame.Length - supplementalSize;
                ReadOnlySpan<byte> tag = frame.Slice(supplementalStart, FrameConstants.TruncatedTagBytes);

                // nonce and unencrypted ranges sit between the tag and the size byte
                ReadOnlySpan<byte> meta = frame[(supplementalStart + FrameConstants.TruncatedTagBytes)..^3];
                int pos = 0;
                if (!Leb128.TryRead(meta, ref pos, out ulong nonce))
                {
                    return null;
                }

                ParsedFrame parsed = new() { Tag = tag.ToArray(), TruncatedNonce = (uint)nonce };
                while (pos < meta.Length)
                {
                    if (!Leb128.TryRead(meta, ref pos, out ulong offset) ||
                        !Leb128.TryRead(meta, ref pos, out ulong size) ||
                        offset > int.MaxValue || size > int.MaxValue)
                    {
                        return null;
                    }

                    parsed._ranges.Add(((int)offset, (int)size));
                }

                // ranges must be ordered and non-overlapping
                for (int i = 0; i < parsed._ranges.Count; i++)
                {
                    long maxEnd = i + 1 < parsed._ranges.Count ? parsed._ranges[i + 1].offset : frame.Length;
                    if ((long)parsed._ranges[i].offset + parsed._ranges[i].size > maxEnd)
                    {
                        return null;
                    }
                }

                List<byte> authenticated = [];
                List<byte> ciphertext = [];
                int frameIndex = 0;
                foreach ((int offset, int size) in parsed._ranges)
                {
                    if (offset > frameIndex)
                    {
                        ciphertext.AddRange(frame[frameIndex..offset]);
                    }

                    authenticated.AddRange(frame.Slice(offset, size));
                    frameIndex = offset + size;
                }

                int actualFrameSize = frame.Length - supplementalSize;
                if (frameIndex < actualFrameSize)
                {
                    ciphertext.AddRange(frame[frameIndex..actualFrameSize]);
                }

                parsed.Authenticated = [..authenticated];
                parsed.Ciphertext = [..ciphertext];
                return parsed;
            }

            /// <summary>Interleaves authenticated bytes and plaintext back into the original frame layout.</summary>
            public int Reconstruct(byte[] plaintext, Span<byte> output)
            {
                if (Authenticated.Length + plaintext.Length > output.Length)
                {
                    return 0;
                }

                int frameIndex = 0, authIndex = 0, plainIndex = 0;
                foreach ((int offset, int size) in _ranges)
                {
                    if (offset > frameIndex)
                    {
                        int count = offset - frameIndex;
                        plaintext.AsSpan(plainIndex, count).CopyTo(output[frameIndex..]);
                        plainIndex += count;
                        frameIndex += count;
                    }

                    Authenticated.AsSpan(authIndex, size).CopyTo(output[frameIndex..]);
                    authIndex += size;
                    frameIndex += size;
                }

                if (plainIndex < plaintext.Length)
                {
                    plaintext.AsSpan(plainIndex).CopyTo(output[frameIndex..]);
                    frameIndex += plaintext.Length - plainIndex;
                }

                return frameIndex;
            }
        }
    }
}
