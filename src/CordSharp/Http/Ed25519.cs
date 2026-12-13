using System;
using System.Numerics;
using System.Security.Cryptography;

namespace CordSharp
{
    /// <summary>
    ///     Ed25519 signature check (RFC 8032) in managed code, for the signatures on Discord's HTTP requests. .NET has
    ///     no Ed25519 of its own, and this keeps the core library free of native libraries.
    ///     <para>
    ///         Verify only, so nothing secret is handled and timing does not matter. Like libsodium's reference code
    ///         it recomputes R as [S]B - [h]A and compares its encoding with the signature's, which rejects
    ///         non-canonical R; S must be below the group order. Arithmetic is <see cref="BigInteger" /> on extended
    ///         coordinates: a check takes a few milliseconds, plenty for one per request.
    ///     </para>
    /// </summary>
    internal static class Ed25519
    {
        public const int PublicKeyBytes = 32;
        public const int SignatureBytes = 64;

        private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;

        /// <summary>Order of the base point</summary>
        private static readonly BigInteger L =
            BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");

        private static readonly BigInteger D = Mod(-121665 * Inverse(121666));
        private static readonly BigInteger D2 = Mod(2 * D);

        /// <summary>A square root of -1</summary>
        private static readonly BigInteger SqrtM1 = BigInteger.ModPow(2, (P - 1) / 4, P);

        private static readonly Point Base = BasePoint();

        /// <summary>True when <paramref name="signature" /> is <paramref name="publicKey" />'s signature of <paramref name="message" /></summary>
        public static bool Verify(ReadOnlySpan<byte> signature, ReadOnlySpan<byte> message,
            ReadOnlySpan<byte> publicKey)
        {
            if (signature.Length != SignatureBytes || publicKey.Length != PublicKeyBytes)
            {
                return false;
            }

            BigInteger s = new(signature[32..], true);
            if (s >= L || !TryDecode(publicKey, out Point a))
            {
                return false;
            }

            // h = SHA-512(R || A || M) as a little-endian number, mod L
            byte[] hashInput = new byte[64 + message.Length];
            signature[..32].CopyTo(hashInput);
            publicKey.CopyTo(hashInput.AsSpan(32));
            message.CopyTo(hashInput.AsSpan(64));
            BigInteger h = new BigInteger(SHA512.HashData(hashInput), true) % L;

            Point r = Add(Multiply(Base, s), Negate(Multiply(a, h)));
            return Encode(r).AsSpan().SequenceEqual(signature[..32]);
        }

        private readonly record struct Point(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

        private static BigInteger Mod(BigInteger value)
        {
            BigInteger r = value % P;
            return r.Sign < 0 ? r + P : r;
        }

        private static BigInteger Inverse(BigInteger value)
        {
            return BigInteger.ModPow(Mod(value), P - 2, P);
        }

        private static Point Add(Point p, Point q)
        {
            BigInteger a = Mod((p.Y - p.X) * (q.Y - q.X));
            BigInteger b = Mod((p.Y + p.X) * (q.Y + q.X));
            BigInteger c = Mod(p.T * D2 * q.T);
            BigInteger d = Mod(p.Z * 2 * q.Z);
            BigInteger e = b - a, f = d - c, g = d + c, hh = b + a;
            return new Point(Mod(e * f), Mod(g * hh), Mod(f * g), Mod(e * hh));
        }

        private static Point Negate(Point p)
        {
            return new Point(Mod(-p.X), p.Y, p.Z, Mod(-p.T));
        }

        private static Point Multiply(Point p, BigInteger scalar)
        {
            Point result = new(0, 1, 1, 0);
            for (int bit = (int)scalar.GetBitLength() - 1; bit >= 0; bit--)
            {
                result = Add(result, result);
                if (!(scalar >> bit).IsEven)
                {
                    result = Add(result, p);
                }
            }

            return result;
        }

        private static byte[] Encode(Point p)
        {
            BigInteger zInverse = Inverse(p.Z);
            BigInteger x = Mod(p.X * zInverse);
            BigInteger y = Mod(p.Y * zInverse);
            byte[] bytes = new byte[32];
            y.TryWriteBytes(bytes, out _, true);
            if (!x.IsEven)
            {
                bytes[31] |= 0x80;
            }

            return bytes;
        }

        /// <summary>The point a 32-byte encoding stands for; false when it is not on the curve or y is not below p</summary>
        private static bool TryDecode(ReadOnlySpan<byte> encoded, out Point point)
        {
            point = default;
            byte[] bytes = encoded.ToArray();
            bool xOdd = (bytes[31] & 0x80) != 0;
            bytes[31] &= 0x7F;
            BigInteger y = new(bytes, true);
            if (y >= P || !TryRecoverX(y, xOdd, out BigInteger x))
            {
                return false;
            }

            point = new Point(x, y, 1, Mod(x * y));
            return true;
        }

        private static bool TryRecoverX(BigInteger y, bool xOdd, out BigInteger x)
        {
            // x^2 = (y^2 - 1) / (d y^2 + 1)
            BigInteger y2 = Mod(y * y);
            BigInteger x2 = Mod((y2 - 1) * Inverse(D * y2 + 1));
            x = BigInteger.ModPow(x2, (P + 3) / 8, P);
            if (Mod(x * x - x2) != 0)
            {
                x = Mod(x * SqrtM1);
            }

            if (Mod(x * x - x2) != 0 || (x.IsZero && xOdd))
            {
                return false;
            }

            if (!x.IsEven != xOdd)
            {
                x = P - x;
            }

            return true;
        }

        private static Point BasePoint()
        {
            BigInteger y = Mod(4 * Inverse(5));
            TryRecoverX(y, false, out BigInteger x);
            return new Point(x, y, 1, Mod(x * y));
        }
    }
}
