using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace CordSharp.Voice.Dave
{
    /// <summary>Layout constants for DAVE media frames (libdave common.h).</summary>
    internal static class FrameConstants
    {
        public const int KeyBytes = 16;
        public const int NonceBytes = 12;
        public const int TruncatedSyncNonceBytes = 4;
        public const int TruncatedSyncNonceOffset = NonceBytes - TruncatedSyncNonceBytes;
        public const int TruncatedTagBytes = 8;
        public const int RatchetGenerationBytes = 1;
        public const int RatchetGenerationShiftBits = 8 * (TruncatedSyncNonceBytes - RatchetGenerationBytes);
        public const int SupplementalBytes = TruncatedTagBytes + 1 + 2;
        public const int TransformPaddingBytes = 64;
        public const int MaxGenerationGap = 250;
        public const int MaxMissingNonces = 1000;
        public const int GenerationWrap = 1 << (8 * RatchetGenerationBytes);
        public const int MaxFramesPerSecond = 50 + 2 * 60;
        public const byte MarkerByte = 0xFA;

        public static readonly TimeSpan CryptorExpiry = TimeSpan.FromSeconds(10);
        public static readonly TimeSpan DefaultTransitionExpiry = TimeSpan.FromSeconds(10);

        public static ReadOnlySpan<byte> OpusSilencePacket => [0xF8, 0xFF, 0xFE];

        /// <summary>The truncated nonce occupies the trailing bytes of the full nonce in little-endian order.</summary>
        public static void ExpandTruncatedNonce(uint truncatedNonce, Span<byte> nonce)
        {
            nonce.Clear();
            BinaryPrimitives.WriteUInt32LittleEndian(nonce[TruncatedSyncNonceOffset..], truncatedNonce);
        }

        public static uint ComputeWrappedGeneration(uint oldest, uint generation)
        {
            // Assume generation is greater than or equal to oldest; the max generation gap check catches the rest
            uint remainder = oldest % GenerationWrap;
            uint factor = oldest / GenerationWrap + (generation < remainder ? 1u : 0u);
            return factor * GenerationWrap + generation;
        }

        public static ulong ComputeWrappedBigNonce(uint generation, uint nonce)
        {
            ulong masked = nonce & ((1u << RatchetGenerationShiftBits) - 1);
            return ((ulong)generation << RatchetGenerationShiftBits) | masked;
        }
    }

    internal static class Leb128
    {
        public static int Size(ulong value)
        {
            int size = 1;
            while (value >= 0x80)
            {
                size++;
                value >>= 7;
            }

            return size;
        }

        public static int Write(ulong value, Span<byte> buffer)
        {
            int size = 0;
            while (value >= 0x80)
            {
                buffer[size++] = (byte)(0x80 | (value & 0x7F));
                value >>= 7;
            }

            buffer[size++] = (byte)value;
            return size;
        }

        /// <summary>Reads a LEB128 value; returns false if no terminator byte is found (webrtc semantics).</summary>
        public static bool TryRead(ReadOnlySpan<byte> data, ref int pos, out ulong value)
        {
            value = 0;
            int fillBits = 0;
            while (pos < data.Length && fillBits < 64 - 7)
            {
                byte b = data[pos++];
                value |= (ulong)(b & 0x7F) << fillBits;
                fillBits += 7;
                if ((b & 0x80) == 0)
                {
                    return true;
                }
            }

            if (pos < data.Length && data[pos] <= 1)
            {
                value |= (ulong)data[pos] << fillBits;
                pos++;
                return true;
            }

            value = 0;
            return false;
        }
    }

    /// <summary>
    ///     AES-128-GCM with the 8-byte truncated tag DAVE uses. A truncated GCM tag is a prefix of the full tag,
    ///     so sealing computes the full tag and truncates it. .NET's AesGcm only verifies tags of 12+ bytes, so
    ///     opening decrypts in CTR mode (the GCM keystream starts at counter 2) and recomputes the tag to compare.
    /// </summary>
    internal sealed class FrameCryptor : IDisposable
    {
        private readonly Aes _ecb;
        private readonly AesGcm _gcm;

        public FrameCryptor(byte[] key)
        {
            if (key.Length != FrameConstants.KeyBytes)
            {
                throw new ArgumentException("DAVE frame keys must be 16 bytes", nameof(key));
            }

            _gcm = new AesGcm(key, 16);
            _ecb = Aes.Create();
            _ecb.Key = key;
        }

        public void Dispose()
        {
            _gcm.Dispose();
            _ecb.Dispose();
        }

        public void Encrypt(ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> aad,
            Span<byte> ciphertext, Span<byte> truncatedTag)
        {
            Span<byte> fullTag = stackalloc byte[16];
            _gcm.Encrypt(nonce, plaintext, ciphertext[..plaintext.Length], fullTag, aad);
            fullTag[..FrameConstants.TruncatedTagBytes].CopyTo(truncatedTag);
        }

        public bool Decrypt(ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> truncatedTag, ReadOnlySpan<byte> nonce,
            ReadOnlySpan<byte> aad, Span<byte> plaintext)
        {
            int blocks = (ciphertext.Length + 15) / 16;
            byte[] counters = new byte[blocks * 16];
            for (int i = 0; i < blocks; i++)
            {
                Span<byte> block = counters.AsSpan(i * 16, 16);
                nonce.CopyTo(block);
                BinaryPrimitives.WriteUInt32BigEndian(block[12..], (uint)(i + 2));
            }

            byte[] keystream = _ecb.EncryptEcb(counters, PaddingMode.None);
            byte[] candidate = new byte[ciphertext.Length];
            for (int i = 0; i < ciphertext.Length; i++)
            {
                candidate[i] = (byte)(ciphertext[i] ^ keystream[i]);
            }

            // Recompute the tag over the candidate plaintext; GCM is deterministic for a given key and nonce
            byte[] reencrypted = new byte[ciphertext.Length];
            Span<byte> fullTag = stackalloc byte[16];
            _gcm.Encrypt(nonce, candidate, reencrypted, fullTag, aad);

            if (!CryptographicOperations.FixedTimeEquals(fullTag[..FrameConstants.TruncatedTagBytes], truncatedTag))
            {
                CryptographicOperations.ZeroMemory(candidate);
                return false;
            }

            candidate.CopyTo(plaintext);
            return true;
        }
    }
}
