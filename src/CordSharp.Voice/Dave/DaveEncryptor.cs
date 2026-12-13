using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;

namespace CordSharp.Voice.Dave
{
    /// <summary>
    ///     Encrypts outgoing media frames with the DAVE frame format (port of libdave's Encryptor).
    ///     Only Opus (and unknown-codec) frames are supported: they are encrypted whole, with no unencrypted
    ///     ranges. Video codecs need codec-aware unencrypted ranges and are rejected.
    /// </summary>
    internal sealed class DaveEncryptor : IDisposable
    {
        private const ushort MaxProtocolVersion = DaveProtocol.MaxSupportedProtocolVersionValue;
        private static readonly TimeSpan StatsInterval = TimeSpan.FromSeconds(10);

        private readonly object _lock = new();
        private readonly DaveLogger _log;
        private readonly Dictionary<uint, Codec> _ssrcCodecs = [];
        private readonly EncryptorStats[] _stats = new EncryptorStats[2];

        private FrameCryptor? _cryptor;
        private uint _currentKeyGeneration;
        private byte[] _keyDomainIdentity = [];
        private long _lastStatsTimestamp;
        private bool _passthroughMode;
        private uint _truncatedNonce;

        internal DaveEncryptor(DaveLogger log)
        {
            _log = log;
        }

        /// <summary>The protocol version currently in effect: 0 while passing through, otherwise the max supported.</summary>
        public ushort ProtocolVersion { get; private set; } = MaxProtocolVersion;

        public DaveKeyRatchet? Ratchet
        {
            get
            {
                lock (_lock)
                {
                    return field;
                }
            }
            set
            {
                lock (_lock)
                {
                    // only a new key domain may restart the nonce sequence, a repeat would reuse nonces
                    if (value is not null)
                    {
                        if (!value.DomainIdentity.AsSpan().SequenceEqual(_keyDomainIdentity))
                        {
                            _keyDomainIdentity = value.DomainIdentity;
                            _currentKeyGeneration = 0;
                            _truncatedNonce = 0;
                        }
                        else
                        {
                            _log.Log(LoggingSeverity.Info,
                                "Key ratchet re-installed for current key domain, keeping nonce sequence");
                        }
                    }

                    field = value;
                    _cryptor?.Dispose();
                    _cryptor = null;
                }
            }
        }

        public bool IsInPassthroughMode
        {
            get
            {
                lock (_lock)
                {
                    return _passthroughMode;
                }
            }
            set
            {
                lock (_lock)
                {
                    _passthroughMode = value;
                    ProtocolVersion = value ? (ushort)0 : MaxProtocolVersion;
                }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _cryptor?.Dispose();
                _cryptor = null;
            }
        }

        public void AssignSsrcToCodec(uint ssrc, Codec codec)
        {
            lock (_lock)
            {
                _ssrcCodecs[ssrc] = codec;
            }
        }

        public int GetMaxCiphertextByteSize(MediaType mediaType, int frameSize)
        {
            return frameSize + FrameConstants.SupplementalBytes + FrameConstants.TransformPaddingBytes;
        }

        public EncryptorStats GetStats(MediaType mediaType)
        {
            lock (_lock)
            {
                return _stats[(int)mediaType];
            }
        }

        public EncryptorResultCode Encrypt(
            ReadOnlyMemory<byte> frame,
            MediaType mediaType,
            uint ssrc,
            out IMemoryOwner<byte> encrypted,
            out int encryptedLength
        )
        {
            encrypted = MemoryPool<byte>.Shared.Rent(GetMaxCiphertextByteSize(mediaType, frame.Length));
            encryptedLength = 0;

            if (mediaType is not (MediaType.Audio or MediaType.Video))
            {
                return EncryptorResultCode.EncryptionFailure;
            }

            lock (_lock)
            {
                ref EncryptorStats stats = ref _stats[(int)mediaType];
                Span<byte> output = encrypted.Memory.Span;

                if (_passthroughMode)
                {
                    frame.Span.CopyTo(output);
                    encryptedLength = frame.Length;
                    stats.PassThroughCount++;
                    return EncryptorResultCode.Success;
                }

                if (Ratchet is null)
                {
                    stats.EncryptFailureCount++;
                    stats.EncryptMissingKeyCount++;
                    return EncryptorResultCode.MissingKeyRatchet;
                }

                Codec codec = _ssrcCodecs.GetValueOrDefault(ssrc, Codec.Unknown);
                if (codec is not (Codec.Opus or Codec.Unknown))
                {
                    _log.Log(LoggingSeverity.Warning, $"Encrypt failed, codec {codec} is not supported");
                    stats.EncryptFailureCount++;
                    return EncryptorResultCode.EncryptionFailure;
                }

                long start = Stopwatch.GetTimestamp();
                EncryptorResultCode result = EncryptFrame(frame.Span, output, ref stats, out encryptedLength);

                stats.EncryptDuration += (ulong)Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                if (result == EncryptorResultCode.Success)
                {
                    stats.EncryptSuccessCount++;
                }
                else
                {
                    stats.EncryptFailureCount++;
                }

                if (Stopwatch.GetElapsedTime(_lastStatsTimestamp) > StatsInterval)
                {
                    _lastStatsTimestamp = Stopwatch.GetTimestamp();
                    _log.Log(LoggingSeverity.Verbose,
                        $"Encrypted audio: {_stats[0].EncryptSuccessCount}, video: {_stats[1].EncryptSuccessCount}. " +
                        $"Failed audio: {_stats[0].EncryptFailureCount}, video: {_stats[1].EncryptFailureCount}");
                }

                return result;
            }
        }

        private EncryptorResultCode EncryptFrame(ReadOnlySpan<byte> frame, Span<byte> output, ref EncryptorStats stats,
            out int written)
        {
            written = 0;
            FrameCryptor? cryptor = GetNextCryptorAndNonce(out uint truncatedNonce);
            if (cryptor is null)
            {
                stats.EncryptMissingKeyCount++;
                return EncryptorResultCode.MissingCryptor;
            }

            Span<byte> nonce = stackalloc byte[FrameConstants.NonceBytes];
            FrameConstants.ExpandTruncatedNonce(truncatedNonce, nonce);

            // Opus frames are encrypted whole: ciphertext, then tag, nonce, (no ranges), size and marker
            Span<byte> ciphertext = output[..frame.Length];
            Span<byte> tag = output.Slice(frame.Length, FrameConstants.TruncatedTagBytes);
            cryptor.Encrypt(frame, nonce, [], ciphertext, tag);
            stats.EncryptAttempts++;
            stats.EncryptMaxAttempts = Math.Max(stats.EncryptMaxAttempts, 1);

            int pos = frame.Length + FrameConstants.TruncatedTagBytes;
            int nonceSize = Leb128.Write(truncatedNonce, output[pos..]);
            pos += nonceSize;

            output[pos++] = (byte)(FrameConstants.SupplementalBytes + nonceSize);
            output[pos++] = FrameConstants.MarkerByte;
            output[pos++] = FrameConstants.MarkerByte;

            written = pos;
            return EncryptorResultCode.Success;
        }

        private FrameCryptor? GetNextCryptorAndNonce(out uint truncatedNonce)
        {
            truncatedNonce = 0;
            DaveKeyRatchet? ratchet = Ratchet;
            if (ratchet is null)
            {
                return null;
            }

            truncatedNonce = ++_truncatedNonce;
            uint generation = FrameConstants.ComputeWrappedGeneration(_currentKeyGeneration,
                truncatedNonce >> FrameConstants.RatchetGenerationShiftBits);

            if (generation != _currentKeyGeneration || _cryptor is null)
            {
                _currentKeyGeneration = generation;
                byte[]? key = ratchet.GetKey(generation);
                _cryptor?.Dispose();
                _cryptor = key is null ? null : new FrameCryptor(key);
            }

            return _cryptor;
        }
    }
}
