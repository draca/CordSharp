using System.Diagnostics;
using System.Numerics;
using CordSharp;
using CordSharp.Voice.LibSodium;

namespace CordSharp.Tests.Http;

/// <summary>The managed Ed25519 check against RFC 8032's vectors and against libsodium's signatures</summary>
public class Ed25519Tests
{
    /// <summary>RFC 8032 section 7.1, tests 1 to 3: public key, message, signature</summary>
    public static TheoryData<string, string, string> RfcVectors => new()
    {
        {
            "d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a", "",
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b"
        },
        {
            "3d4017c3e843895a92b70aa74d1b7ebc9c982ccf2ec4968cc0cd55f12af4660c", "72",
            "92a009a9f0d4cab8720e820b5f642540a2b27b5416503f8fb3762223ebdb69da085ac1e43e15996e458f3613d0f11d8c387b2eaeb4302aeeb00d291612bb0c00"
        },
        {
            "fc51cd8e6218a1a38da47ed00230f0580816ed13ba3303ac5deb911548908025", "af82",
            "6291d657deec24024827e69c3abe01a30ce548a284743a445e3680d7db5ac3ac18ff9b538d16f290ae67f760984dc6594a7c15e9716ed28dc027beceea1ec40a"
        },
    };

    [Theory]
    [MemberData(nameof(RfcVectors))]
    public void RfcVectorsVerify(string publicKey, string message, string signature)
    {
        byte[] key = Convert.FromHexString(publicKey);
        byte[] msg = Convert.FromHexString(message);
        byte[] sig = Convert.FromHexString(signature);

        // libsodium agrees, so the vectors are copied right
        Assert.True(Sodium_sign.Verify(sig, msg, key));
        Assert.True(Ed25519.Verify(sig, msg, key));
    }

    [Theory]
    [MemberData(nameof(RfcVectors))]
    public void AnyChangedBitIsRefused(string publicKey, string message, string signature)
    {
        byte[] key = Convert.FromHexString(publicKey);
        byte[] msg = Convert.FromHexString(message);
        byte[] sig = Convert.FromHexString(signature);

        foreach (int bit in new[] { 0, 7, 100, 255, 256, 300, 500 })
        {
            byte[] changed = (byte[])sig.Clone();
            changed[bit / 8] ^= (byte)(1 << (bit % 8));
            Assert.False(Ed25519.Verify(changed, msg, key), $"signature bit {bit}");
        }

        byte[] otherKey = (byte[])key.Clone();
        otherKey[0] ^= 1;
        Assert.False(Ed25519.Verify(sig, msg, otherKey));
        Assert.False(Ed25519.Verify(sig, [.. msg, 0], key));
    }

    [Fact]
    public void LibsodiumSignaturesVerify()
    {
        Random random = new(1);
        for (int i = 0; i < 20; i++)
        {
            (byte[] publicKey, byte[] secretKey) = Sodium_sign.CreateKeyPair();
            byte[] message = new byte[random.Next(0, 2000)];
            random.NextBytes(message);

            byte[] signature = Sodium_sign.Sign(message, secretKey);

            Assert.True(Ed25519.Verify(signature, message, publicKey));
        }
    }

    [Fact]
    public void SAtOrAboveTheGroupOrderIsRefused()
    {
        // Adding L to S gives the same point, a malleable second signature: refused like libsodium does
        byte[] key = Convert.FromHexString("d75a980182b10ab7d54bfed3c964073a0ee172f3daa62325af021a68f707511a");
        byte[] sig = Convert.FromHexString(
            "e5564300c360ac729086e2cc806e828a84877f1eb8e5d974d873e065224901555fb8821590a33bacc61e39701cf9b46bd25bf5f0595bbe24655141438e7a100b");
        BigInteger l = BigInteger.Pow(2, 252) + BigInteger.Parse("27742317777372353535851937790883648493");
        BigInteger s = new BigInteger(sig.AsSpan(32), true) + l;
        s.TryWriteBytes(sig.AsSpan(32), out _, true);

        Assert.False(Ed25519.Verify(sig, [], key));
    }

    [Theory]
    [InlineData(63, 32)]
    [InlineData(64, 31)]
    [InlineData(0, 0)]
    public void WrongLengthsAreRefused(int signatureLength, int keyLength)
    {
        Assert.False(Ed25519.Verify(new byte[signatureLength], [], new byte[keyLength]));
    }

    [Fact]
    public void KeyNotOnTheCurveIsRefused()
    {
        // y = 2 has no x on the curve
        byte[] key = new byte[32];
        key[0] = 2;

        Assert.False(Ed25519.Verify(new byte[64], [], key));
    }

    [Fact]
    public void ACheckTakesMilliseconds()
    {
        (byte[] publicKey, byte[] secretKey) = Sodium_sign.CreateKeyPair();
        byte[] message = new byte[1000];
        byte[] signature = Sodium_sign.Sign(message, secretKey);
        Ed25519.Verify(signature, message, publicKey);

        Stopwatch watch = Stopwatch.StartNew();
        for (int i = 0; i < 10; i++)
        {
            Assert.True(Ed25519.Verify(signature, message, publicKey));
        }

        // Discord wants an answer within 3 s; generous so a slow CI machine passes
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(1), $"10 checks took {watch.ElapsedMilliseconds} ms");
    }
}
