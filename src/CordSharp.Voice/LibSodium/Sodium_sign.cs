using System;
using System.Runtime.InteropServices;

namespace CordSharp.Voice.LibSodium
{
    /// <summary>Ed25519 signatures (crypto_sign), used to check the requests Discord sends to the bot's web server.</summary>
    internal static unsafe partial class Sodium_sign
    {
        private const string SodiumLibraryName = "libsodium";

        public const int PublicKeyBytes = 32;
        public const int SecretKeyBytes = 64;
        public const int SignatureBytes = 64;

        /// <summary>True when <paramref name="signature" /> is the signature of <paramref name="message" /> by the key.</summary>
        public static bool Verify(ReadOnlySpan<byte> signature, ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey)
        {
            if (signature.Length != SignatureBytes || publicKey.Length != PublicKeyBytes)
            {
                return false;
            }

            Sodium.Initialize();
            fixed (byte* sig = signature)
            fixed (byte* msg = message)
            fixed (byte* key = publicKey)
            {
                return crypto_sign_verify_detached(sig, msg, (ulong)message.Length, key) == 0;
            }
        }

        /// <summary>A new key pair, for tests</summary>
        internal static (byte[] publicKey, byte[] secretKey) CreateKeyPair()
        {
            Sodium.Initialize();
            byte[] publicKey = new byte[PublicKeyBytes];
            byte[] secretKey = new byte[SecretKeyBytes];
            fixed (byte* pk = publicKey)
            fixed (byte* sk = secretKey)
            {
                crypto_sign_keypair(pk, sk);
            }

            return (publicKey, secretKey);
        }

        /// <summary>The detached signature of <paramref name="message" />, for tests</summary>
        internal static byte[] Sign(ReadOnlySpan<byte> message, byte[] secretKey)
        {
            Sodium.Initialize();
            byte[] signature = new byte[SignatureBytes];
            fixed (byte* sig = signature)
            fixed (byte* msg = message)
            fixed (byte* sk = secretKey)
            {
                crypto_sign_detached(sig, null, msg, (ulong)message.Length, sk);
            }

            return signature;
        }

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_sign_verify_detached(byte* sig, byte* m, ulong mlen, byte* pk);

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_sign_keypair(byte* pk, byte* sk);

        [LibraryImport(SodiumLibraryName)]
        private static partial int crypto_sign_detached(byte* sig, ulong* siglen, byte* m, ulong mlen, byte* sk);
    }
}
