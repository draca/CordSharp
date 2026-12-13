using System;
using System.Runtime.InteropServices;

namespace CordSharp.Voice.LibSodium
{
    internal static unsafe partial class Sodium_aead_xchacha20poly1305
    {
        private const string SodiumLibraryName = "libsodium";

        /// <summary>
        ///     Gets the Sodium key size for Sodium_aead_xchacha20poly1305 algorithm.
        /// </summary>
        public static int SodiumKeySize { get; } = (int)crypto_aead_xchacha20poly1305_ietf_keybytes();

        /// <summary>
        ///     Gets the Sodium nonce size for Sodium_aead_xchacha20poly1305 algorithm.
        /// </summary>
        public static int SodiumNonceSize { get; } = (int)crypto_aead_xchacha20poly1305_ietf_npubbytes();

        public static int SodiumMacSize { get; } = (int)crypto_aead_xchacha20poly1305_ietf_abytes();

        /// <summary>
        ///     Indicates whether the current hardware is Sodium_aead_xchacha20poly1305 compatible.
        /// </summary>
        /// <returns></returns>
        public static void InitializeLibsodium()
        {
            Sodium.Initialize();
        }

        [LibraryImport(SodiumLibraryName)]
        private static partial nuint crypto_aead_xchacha20poly1305_ietf_npubbytes();

        [LibraryImport(SodiumLibraryName)]
        private static partial nuint crypto_aead_xchacha20poly1305_ietf_abytes();

        [LibraryImport(SodiumLibraryName)]
        private static partial nuint crypto_aead_xchacha20poly1305_ietf_keybytes();

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_aead_xchacha20poly1305_ietf_encrypt(byte* c,
            ulong* clen_p,
            byte* m,
            ulong mlen,
            byte* ad,
            ulong adlen,
            byte* nsec,
            byte* npub,
            byte* k);

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_aead_xchacha20poly1305_ietf_decrypt(byte* m,
            ulong* mlen_p,
            byte* nsec,
            byte* c,
            ulong clen,
            byte* ad,
            ulong adlen,
            byte* npub,
            byte* k);

        /// <summary>
        ///     Encrypts supplied buffer using Sodium_aead_xchacha20poly1305 algorithm, using supplied key and nonce to perform
        ///     encryption.
        /// </summary>
        /// <param name="source">Contents to encrypt.</param>
        /// <param name="target">Buffer to encrypt to.</param>
        /// <param name="key">Key to use for encryption.</param>
        /// <param name="nonce">Nonce to use for encryption.</param>
        /// <returns>Encryption status.</returns>
        public static void Encrypt(ReadOnlySpan<byte> source, Span<byte> target, ReadOnlySpan<byte> key,
            ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ad)
        {
            ulong targetLength = (ulong)target.Length;

            fixed (byte* pSource = source)
            fixed (byte* pTarget = target)
            fixed (byte* pKey = key)
            fixed (byte* pNonce = nonce)
            fixed (byte* pad = ad)
            {
                crypto_aead_xchacha20poly1305_ietf_encrypt(pTarget, &targetLength, pSource, (ulong)source.Length, pad,
                    (ulong)ad.Length, null, pNonce, pKey);
            }
        }

        /// <summary>
        ///     Decrypts supplied buffer using Sodium_aead_xchacha20poly1305 algorithm, using supplied key and nonce to perform
        ///     decryption.
        /// </summary>
        /// <param name="source">Buffer to decrypt from.</param>
        /// <param name="target">Decrypted message buffer.</param>
        /// <param name="key">Key to use for decryption.</param>
        /// <param name="nonce">Nonce to use for decryption.</param>
        /// <returns>Decryption status.</returns>
        public static int Decrypt(ReadOnlySpan<byte> source, Span<byte> target, ReadOnlySpan<byte> key,
            ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ad)
        {
            ulong targetLength = (ulong)target.Length;

            fixed (byte* pSource = source)
            fixed (byte* pTarget = target)
            fixed (byte* pKey = key)
            fixed (byte* pNonce = nonce)
            fixed (byte* pad = ad)
            {
                return crypto_aead_xchacha20poly1305_ietf_decrypt(pTarget, &targetLength, null, pSource,
                    (ulong)source.Length, pad, (ulong)ad.Length, pNonce, pKey);
            }
        }
    }
}