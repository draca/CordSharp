using System;
using System.Runtime.InteropServices;

namespace CordSharp.Voice.LibSodium
{
    public static unsafe partial class Sodium_aead_aes256gcm
    {
        private const string SodiumLibraryName = "libsodium";

        /// <summary>
        ///     Gets the Sodium key size for crypto_aead_aes256gcm algorithm.
        /// </summary>
        public static int SodiumKeySize { get; } = (int)crypto_aead_aes256gcm_keybytes();

        /// <summary>
        ///     Gets the Sodium nonce size for crypto_aead_aes256gcm algorithm.
        /// </summary>
        public static int SodiumNonceSize { get; } = (int)crypto_aead_aes256gcm_npubbytes();

        public static int SodiumMacSize { get; } = (int)crypto_aead_aes256gcm_abytes();

        /// <summary>
        ///     Indicates whether the current hardware is AEAD AES-256 GCM compatible.
        /// </summary>
        /// <returns></returns>
        public static bool IsAeadAes256GcmCompatible()
        {
            return crypto_aead_aes256gcm_is_available() == 1;
        }

        public static void InitializeLibsodium()
        {
            Sodium.Initialize();
        }

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_aead_aes256gcm_is_available();

        [LibraryImport(SodiumLibraryName)]
        private static partial nuint crypto_aead_aes256gcm_npubbytes();

        [LibraryImport(SodiumLibraryName)]
        private static partial nuint crypto_aead_aes256gcm_abytes();

        [LibraryImport(SodiumLibraryName)]
        private static partial nuint crypto_aead_aes256gcm_keybytes();

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_aead_aes256gcm_encrypt
        (
            byte* encrypted, // unsigned char *c
            ulong* encryptedLength, // unsigned long long *clen_p
            byte* message, // const unsigned char *m
            ulong messageLength, // unsigned long long mlen
            // non-confidential data appended to the message
            byte* ad, // const unsigned char *ad
            ulong adLength, // unsigned long long adlen
            // unused, should be null
            byte* nonceSecret, // const unsigned char *nsec
            byte* noncePublic, // const unsigned char *npub
            byte* key // const unsigned char *k
        );

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_aead_aes256gcm_decrypt
        (
            byte* message, // unsigned char *m
            ulong* messageLength, // unsigned long long *mlen_p
            // unused, should be null
            byte* nonceSecret, // unsigned char *nsec
            byte* encrypted, // const unsigned char *c
            ulong encryptedLength, // unsigned long long clen
            // non-confidential data appended to the message
            byte* ad, // const unsigned char *ad
            ulong adLength, // unsigned long long adlen
            byte* noncePublic, // const unsigned char *npub
            byte* key // const unsigned char *p
        );

        /// <summary>
        ///     Encrypts supplied buffer using crypto_aead_aes256gcm algorithm, using supplied key and nonce to perform encryption.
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
                crypto_aead_aes256gcm_encrypt(pTarget, &targetLength, pSource, (ulong)source.Length, pad,
                    (ulong)ad.Length, null, pNonce, pKey);
            }
        }

        /// <summary>
        ///     Decrypts supplied buffer using crypto_aead_aes256gcm algorithm, using supplied key and nonce to perform decryption.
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
                return crypto_aead_aes256gcm_decrypt(pTarget, &targetLength, null, pSource, (ulong)source.Length, pad,
                    (ulong)ad.Length, pNonce, pKey);
            }
        }
    }
}