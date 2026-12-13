using System;
using System.Security.Cryptography;
using System.Text;

namespace CordSharp.Voice.Dave.Mls
{
    /// <summary>
    ///     MLS ciphersuite 2: MLS_128_DHKEMP256_AES128GCM_SHA256_P256, the only suite DAVE uses.
    ///     All primitives come from System.Security.Cryptography (OpenSSL on Linux, CNG on Windows).
    /// </summary>
    internal static class Suite
    {
        public const ushort Id = 2;
        public const int SecretSize = 32;
        public const int KeySize = 16;
        public const int NonceSize = 12;

        private static readonly byte[] MlsPrefix = "MLS 1.0 "u8.ToArray();

        public static byte[] Zero => new byte[SecretSize];

        public static byte[] RandomBytes(int size)
        {
            return RandomNumberGenerator.GetBytes(size);
        }

        public static byte[] Hash(ReadOnlySpan<byte> data)
        {
            return SHA256.HashData(data);
        }

        public static byte[] Hmac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
        {
            return HMACSHA256.HashData(key, data);
        }

        /// <summary>HKDF-Extract(salt, ikm).</summary>
        public static byte[] Extract(ReadOnlySpan<byte> salt, ReadOnlySpan<byte> ikm)
        {
            return Hmac(salt, ikm);
        }

        /// <summary>
        ///     HKDF-Expand. Implemented directly because the BCL version rejects PRKs shorter than the hash
        ///     length, and DAVE's media key ratchet starts from a 16-byte exported secret.
        /// </summary>
        public static byte[] Expand(ReadOnlySpan<byte> prk, ReadOnlySpan<byte> info, int length)
        {
            if (length > 255 * SecretSize)
            {
                throw new MlsException("HKDF output too long");
            }

            byte[] output = new byte[length];
            byte[] previous = [];
            int offset = 0;
            byte counter = 1;

            using IncrementalHash hmac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, prk);
            while (offset < length)
            {
                hmac.AppendData(previous);
                hmac.AppendData(info);
                hmac.AppendData([counter]);
                previous = hmac.GetHashAndReset();

                int take = Math.Min(previous.Length, length - offset);
                previous.AsSpan(0, take).CopyTo(output.AsSpan(offset));
                offset += take;
                counter++;
            }

            return output;
        }

        public static byte[] MlsLabel(string label)
        {
            return Bytes.Concat(MlsPrefix, Encoding.ASCII.GetBytes(label));
        }

        public static byte[] ExpandWithLabel(byte[] secret, string label, byte[] context, int length)
        {
            byte[] info = TlsWriter.Marshal(w =>
            {
                w.U16((ushort)length);
                w.Opaque(MlsLabel(label));
                w.Opaque(context);
            });
            return Expand(secret, info, length);
        }

        public static byte[] DeriveSecret(byte[] secret, string label)
        {
            return ExpandWithLabel(secret, label, [], SecretSize);
        }

        public static byte[] DeriveTreeSecret(byte[] secret, string label, uint generation, int length)
        {
            return ExpandWithLabel(secret, label, TlsWriter.Marshal(w => w.U32(generation)), length);
        }

        public static byte[] RefHash(string label, byte[] value)
        {
            return Hash(TlsWriter.Marshal(w =>
            {
                w.Opaque(Encoding.ASCII.GetBytes(label));
                w.Opaque(value);
            }));
        }

        public static byte[] KeyPackageRef(byte[] marshalledKeyPackage)
        {
            return RefHash("MLS 1.0 KeyPackage Reference", marshalledKeyPackage);
        }

        public static byte[] ProposalRef(byte[] marshalledAuthenticatedContent)
        {
            return RefHash("MLS 1.0 Proposal Reference", marshalledAuthenticatedContent);
        }

        private static byte[] SignContent(string label, byte[] content)
        {
            return TlsWriter.Marshal(w =>
            {
                w.Opaque(MlsLabel(label));
                w.Opaque(content);
            });
        }

        public static byte[] SignWithLabel(SignaturePrivateKey priv, string label, byte[] content)
        {
            return priv.Sign(SignContent(label, content));
        }

        public static bool VerifyWithLabel(byte[] publicKey, string label, byte[] content, byte[] signature)
        {
            return SignaturePrivateKey.Verify(publicKey, SignContent(label, content), signature);
        }

        public static byte[] AeadSeal(byte[] key, byte[] nonce, byte[] aad, byte[] plaintext)
        {
            using AesGcm aes = new(key, 16);
            byte[] output = new byte[plaintext.Length + 16];
            aes.Encrypt(nonce, plaintext, output.AsSpan(0, plaintext.Length), output.AsSpan(plaintext.Length),
                aad);
            return output;
        }

        public static byte[]? AeadOpen(byte[] key, byte[] nonce, byte[] aad, byte[] ciphertext)
        {
            if (ciphertext.Length < 16)
            {
                return null;
            }

            using AesGcm aes = new(key, 16);
            int ptLength = ciphertext.Length - 16;
            byte[] plaintext = new byte[ptLength];
            try
            {
                aes.Decrypt(nonce, ciphertext.AsSpan(0, ptLength), ciphertext.AsSpan(ptLength), plaintext, aad);
                return plaintext;
            }
            catch (AuthenticationTagMismatchException)
            {
                return null;
            }
        }

        private static byte[] EncryptContext(string label, byte[] context)
        {
            return TlsWriter.Marshal(w =>
            {
                w.Opaque(MlsLabel(label));
                w.Opaque(context);
            });
        }

        /// <summary>EncryptWithLabel from RFC 9420 §5.1.3.</summary>
        public static HpkeCiphertext EncryptWithLabel(byte[] publicKey, string label, byte[] context,
            byte[] plaintext)
        {
            return Hpke.Seal(publicKey, EncryptContext(label, context), plaintext);
        }

        /// <summary>DecryptWithLabel from RFC 9420 §5.1.3.</summary>
        public static byte[] DecryptWithLabel(HpkePrivateKey priv, string label, byte[] context,
            HpkeCiphertext ciphertext)
        {
            return Hpke.Open(priv, EncryptContext(label, context), ciphertext) ??
                   throw new MlsException("HPKE decryption failure");
        }
    }

    internal static class P256
    {
        // Group order n of NIST P-256
        private static readonly byte[] Order = Convert.FromHexString(
            "FFFFFFFF00000000FFFFFFFFFFFFFFFFBCE6FAADA7179E84F3B9CAC2FC632551");

        public static ECParameters PublicParameters(byte[] publicKey)
        {
            if (publicKey.Length != 65 || publicKey[0] != 0x04)
            {
                throw new MlsException("Invalid P-256 public key encoding");
            }

            return new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = publicKey[1..33], Y = publicKey[33..65] }
            };
        }

        public static byte[] SerializePublic(ECParameters parameters)
        {
            return Bytes.Concat([0x04], parameters.Q.X!, parameters.Q.Y!);
        }

        /// <summary>Returns true if the big-endian scalar is in [1, n-1].</summary>
        public static bool IsValidScalar(byte[] scalar)
        {
            if (scalar.Length != 32)
            {
                return false;
            }

            bool allZero = true;
            foreach (byte b in scalar)
            {
                if (b != 0)
                {
                    allZero = false;
                    break;
                }
            }

            return !allZero && scalar.AsSpan().SequenceCompareTo(Order) < 0;
        }
    }

    internal sealed class HpkeCiphertext(byte[] kemOutput, byte[] ciphertext)
    {
        public byte[] KemOutput { get; } = kemOutput;
        public byte[] Ciphertext { get; } = ciphertext;

        public void Write(TlsWriter w)
        {
            w.Opaque(KemOutput);
            w.Opaque(Ciphertext);
        }

        public static HpkeCiphertext Read(TlsReader r)
        {
            return new HpkeCiphertext(r.Opaque(), r.Opaque());
        }
    }

    /// <summary>An HPKE (DHKEM P-256) private key: raw 32-byte scalar plus uncompressed public key.</summary>
    internal sealed class HpkePrivateKey
    {
        private HpkePrivateKey(byte[] data, byte[] publicKey)
        {
            Data = data;
            PublicKey = publicKey;
        }

        public byte[] Data { get; }
        public byte[] PublicKey { get; }

        public static HpkePrivateKey Generate()
        {
            using ECDiffieHellman ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            ECParameters p = ecdh.ExportParameters(true);
            return new HpkePrivateKey(p.D!, P256.SerializePublic(p));
        }

        public static HpkePrivateKey FromScalar(byte[] scalar)
        {
            using ECDiffieHellman ecdh = ECDiffieHellman.Create();
            ecdh.ImportParameters(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = scalar });
            return new HpkePrivateKey(scalar, P256.SerializePublic(ecdh.ExportParameters(false)));
        }

        /// <summary>DeriveKeyPair for DHKEM(P-256, HKDF-SHA256), RFC 9180 §7.1.3.</summary>
        public static HpkePrivateKey Derive(byte[] ikm)
        {
            byte[] dkpPrk = Hpke.LabeledExtract(Hpke.KemSuiteId, [], "dkp_prk", ikm);
            for (int counter = 0; counter < 256; counter++)
            {
                byte[] candidate = Hpke.LabeledExpand(Hpke.KemSuiteId, dkpPrk, "candidate", [(byte)counter], 32);
                if (P256.IsValidScalar(candidate))
                {
                    return FromScalar(candidate);
                }
            }

            throw new MlsException("DeriveKeyPair failed");
        }

        public byte[] Dh(byte[] peerPublicKey)
        {
            using ECDiffieHellman own = ECDiffieHellman.Create();
            own.ImportParameters(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, D = Data });
            using ECDiffieHellman peer = ECDiffieHellman.Create(P256.PublicParameters(peerPublicKey));
            return own.DeriveRawSecretAgreement(peer.PublicKey);
        }
    }

    /// <summary>An ECDSA P-256 signing key. Signatures are DER encoded as required by MLS.</summary>
    internal sealed class SignaturePrivateKey : IDisposable
    {
        private readonly ECDsa _key;

        private SignaturePrivateKey(ECDsa key)
        {
            _key = key;
            PublicKey = P256.SerializePublic(key.ExportParameters(false));
        }

        public byte[] PublicKey { get; }

        /// <summary>The private scalar, only for recording test vectors (CordSharp.LiveTests)</summary>
        internal byte[] ExportPrivateScalar()
        {
            return _key.ExportParameters(true).D;
        }

        public void Dispose()
        {
            _key.Dispose();
        }

        public static SignaturePrivateKey Generate()
        {
            return new SignaturePrivateKey(ECDsa.Create(ECCurve.NamedCurves.nistP256));
        }

        public byte[] Sign(byte[] content)
        {
            return _key.SignData(content, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }

        public static bool Verify(byte[] publicKey, byte[] content, byte[] signature)
        {
            try
            {
                using ECDsa key = ECDsa.Create(P256.PublicParameters(publicKey));
                return key.VerifyData(content, signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence);
            }
            catch (CryptographicException)
            {
                return false;
            }
            catch (MlsException)
            {
                return false;
            }
        }
    }

    /// <summary>HPKE base mode (RFC 9180) with DHKEM(P-256, HKDF-SHA256), HKDF-SHA256 and AES-128-GCM.</summary>
    internal static class Hpke
    {
        private const ushort KemId = 0x0010;
        private const ushort KdfId = 0x0001;
        private const ushort AeadId = 0x0001;

        public static readonly byte[] KemSuiteId = Bytes.Concat("KEM"u8.ToArray(), [0x00, 0x10]);

        private static readonly byte[] HpkeSuiteId =
            Bytes.Concat("HPKE"u8.ToArray(), [KemId >> 8, KemId & 0xff, KdfId >> 8, KdfId & 0xff,
                AeadId >> 8, AeadId & 0xff]);

        private static readonly byte[] Version = "HPKE-v1"u8.ToArray();

        public static byte[] LabeledExtract(byte[] suiteId, byte[] salt, string label, byte[] ikm)
        {
            return Suite.Extract(salt, Bytes.Concat(Version, suiteId, Encoding.ASCII.GetBytes(label), ikm));
        }

        public static byte[] LabeledExpand(byte[] suiteId, byte[] prk, string label, byte[] info, int length)
        {
            byte[] labeledInfo = Bytes.Concat([(byte)(length >> 8), (byte)length], Version, suiteId,
                Encoding.ASCII.GetBytes(label), info);
            return Suite.Expand(prk, labeledInfo, length);
        }

        private static byte[] ExtractAndExpand(byte[] dh, byte[] kemContext)
        {
            byte[] eaePrk = LabeledExtract(KemSuiteId, [], "eae_prk", dh);
            return LabeledExpand(KemSuiteId, eaePrk, "shared_secret", kemContext, 32);
        }

        private static (byte[] key, byte[] nonce) KeySchedule(byte[] sharedSecret, byte[] info)
        {
            byte[] pskIdHash = LabeledExtract(HpkeSuiteId, [], "psk_id_hash", []);
            byte[] infoHash = LabeledExtract(HpkeSuiteId, [], "info_hash", info);
            byte[] context = Bytes.Concat([0x00], pskIdHash, infoHash);
            byte[] secret = LabeledExtract(HpkeSuiteId, sharedSecret, "secret", []);
            byte[] key = LabeledExpand(HpkeSuiteId, secret, "key", context, Suite.KeySize);
            byte[] nonce = LabeledExpand(HpkeSuiteId, secret, "base_nonce", context, Suite.NonceSize);
            return (key, nonce);
        }

        public static HpkeCiphertext Seal(byte[] recipientPublicKey, byte[] info, byte[] plaintext)
        {
            HpkePrivateKey ephemeral = HpkePrivateKey.Generate();
            byte[] dh = ephemeral.Dh(recipientPublicKey);
            byte[] enc = ephemeral.PublicKey;
            byte[] sharedSecret = ExtractAndExpand(dh, Bytes.Concat(enc, recipientPublicKey));
            (byte[] key, byte[] nonce) = KeySchedule(sharedSecret, info);
            return new HpkeCiphertext(enc, Suite.AeadSeal(key, nonce, [], plaintext));
        }

        public static byte[]? Open(HpkePrivateKey recipient, byte[] info, HpkeCiphertext ciphertext)
        {
            byte[] dh;
            try
            {
                dh = recipient.Dh(ciphertext.KemOutput);
            }
            catch (Exception e) when (e is CryptographicException or MlsException)
            {
                return null;
            }

            byte[] sharedSecret = ExtractAndExpand(dh, Bytes.Concat(ciphertext.KemOutput, recipient.PublicKey));
            (byte[] key, byte[] nonce) = KeySchedule(sharedSecret, info);
            return Suite.AeadOpen(key, nonce, [], ciphertext.Ciphertext);
        }
    }
}
