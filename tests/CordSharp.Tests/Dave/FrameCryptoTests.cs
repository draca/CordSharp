using System.Security.Cryptography;
using CordSharp.Voice.Dave;

namespace CordSharp.Tests.Dave;

public class FrameConstantsTests
{
    [Fact]
    public void ExpandTruncatedNonceWritesTrailingLittleEndian()
    {
        byte[] nonce = Enumerable.Repeat((byte)0xEE, FrameConstants.NonceBytes).ToArray();
        FrameConstants.ExpandTruncatedNonce(0x04030201, nonce);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4 }, nonce);
    }

    [Theory]
    [InlineData(0u, 5u, 5u)]
    [InlineData(0u, 255u, 255u)]
    [InlineData(250u, 251u, 251u)]
    [InlineData(250u, 3u, 259u)] // wrapped past 255
    [InlineData(300u, 50u, 306u)] // oldest is in the second cycle (44), 50 >= 44
    [InlineData(300u, 10u, 522u)] // 10 < 44 so it belongs to the third cycle
    public void ComputeWrappedGeneration(uint oldest, uint generation, uint expected)
    {
        Assert.Equal(expected, FrameConstants.ComputeWrappedGeneration(oldest, generation));
    }

    [Fact]
    public void ComputeWrappedBigNonceReplacesTopByteWithGeneration()
    {
        Assert.Equal(0x02123456UL, FrameConstants.ComputeWrappedBigNonce(2, 0xAB123456));
        Assert.Equal(0x1_00FFFFFFUL, FrameConstants.ComputeWrappedBigNonce(256, 0xFFFFFFFF));
    }
}

public class Leb128Tests
{
    [Theory]
    [InlineData(0UL, new byte[] { 0x00 })]
    [InlineData(1UL, new byte[] { 0x01 })]
    [InlineData(127UL, new byte[] { 0x7F })]
    [InlineData(128UL, new byte[] { 0x80, 0x01 })]
    [InlineData(300UL, new byte[] { 0xAC, 0x02 })]
    [InlineData(624485UL, new byte[] { 0xE5, 0x8E, 0x26 })]
    public void KnownEncodings(ulong value, byte[] encoded)
    {
        Span<byte> buffer = stackalloc byte[10];
        int written = Leb128.Write(value, buffer);
        Assert.Equal(encoded, buffer[..written].ToArray());
        Assert.Equal(encoded.Length, Leb128.Size(value));

        int pos = 0;
        Assert.True(Leb128.TryRead(encoded, ref pos, out ulong read));
        Assert.Equal(value, read);
        Assert.Equal(encoded.Length, pos);
    }

    [Theory]
    [InlineData(0x3FFFUL)]
    [InlineData(0x4000UL)]
    [InlineData(uint.MaxValue)]
    [InlineData(1UL << 56)]
    [InlineData(ulong.MaxValue)]
    public void RoundTrip(ulong value)
    {
        byte[] buffer = new byte[Leb128.Size(value)];
        Assert.Equal(buffer.Length, Leb128.Write(value, buffer));

        int pos = 0;
        Assert.True(Leb128.TryRead(buffer, ref pos, out ulong read));
        Assert.Equal(value, read);
        Assert.Equal(buffer.Length, pos);
    }

    [Fact]
    public void ReadsConsecutiveValues()
    {
        byte[] data = [0xAC, 0x02, 0x05, 0x80, 0x01];
        int pos = 0;
        Assert.True(Leb128.TryRead(data, ref pos, out ulong a));
        Assert.True(Leb128.TryRead(data, ref pos, out ulong b));
        Assert.True(Leb128.TryRead(data, ref pos, out ulong c));
        Assert.Equal((300UL, 5UL, 128UL), (a, b, c));
        Assert.Equal(data.Length, pos);
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 0x80 })]
    [InlineData(new byte[] { 0xFF, 0xFF })]
    public void UnterminatedFails(byte[] data)
    {
        int pos = 0;
        Assert.False(Leb128.TryRead(data, ref pos, out ulong value));
        Assert.Equal(0UL, value);
    }
}

public class FrameCryptorTests
{
    private static readonly byte[] Key = Convert.FromHexString("000102030405060708090A0B0C0D0E0F");
    private static readonly byte[] Nonce = Convert.FromHexString("000000000000000001020304");
    private static readonly byte[] Aad = "header"u8.ToArray();

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(1000)]
    public void EncryptDecryptRoundTrip(int length)
    {
        byte[] plaintext = RandomNumberGenerator.GetBytes(length);
        using FrameCryptor cryptor = new(Key);

        byte[] ciphertext = new byte[length];
        byte[] tag = new byte[FrameConstants.TruncatedTagBytes];
        cryptor.Encrypt(plaintext, Nonce, Aad, ciphertext, tag);

        byte[] decrypted = new byte[length];
        Assert.True(cryptor.Decrypt(ciphertext, tag, Nonce, Aad, decrypted));
        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public void TagIsPrefixOfStandardGcmTag()
    {
        byte[] plaintext = "opus frame payload"u8.ToArray();
        using FrameCryptor cryptor = new(Key);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[FrameConstants.TruncatedTagBytes];
        cryptor.Encrypt(plaintext, Nonce, Aad, ciphertext, tag);

        using AesGcm gcm = new(Key, 16);
        byte[] expectedCipher = new byte[plaintext.Length];
        byte[] fullTag = new byte[16];
        gcm.Encrypt(Nonce, plaintext, expectedCipher, fullTag, Aad);

        Assert.Equal(expectedCipher, ciphertext);
        Assert.Equal(fullTag[..FrameConstants.TruncatedTagBytes], tag);
    }

    [Fact]
    public void DecryptsStandardGcmOutput()
    {
        // Exercises the manual CTR path in Decrypt against the BCL's GCM implementation
        byte[] plaintext = RandomNumberGenerator.GetBytes(100);
        using AesGcm gcm = new(Key, 16);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] fullTag = new byte[16];
        gcm.Encrypt(Nonce, plaintext, ciphertext, fullTag, Aad);

        using FrameCryptor cryptor = new(Key);
        byte[] decrypted = new byte[plaintext.Length];
        Assert.True(cryptor.Decrypt(ciphertext, fullTag[..FrameConstants.TruncatedTagBytes], Nonce, Aad,
            decrypted));
        Assert.Equal(plaintext, decrypted);
    }

    [Theory]
    [InlineData("ciphertext")]
    [InlineData("tag")]
    [InlineData("aad")]
    [InlineData("nonce")]
    public void TamperingFailsAndLeavesOutputUntouched(string what)
    {
        byte[] plaintext = "secret voice"u8.ToArray();
        using FrameCryptor cryptor = new(Key);
        byte[] ciphertext = new byte[plaintext.Length];
        byte[] tag = new byte[FrameConstants.TruncatedTagBytes];
        cryptor.Encrypt(plaintext, Nonce, Aad, ciphertext, tag);

        byte[] aad = (byte[])Aad.Clone();
        byte[] nonce = (byte[])Nonce.Clone();
        switch (what)
        {
            case "ciphertext": ciphertext[0] ^= 1; break;
            case "tag": tag[^1] ^= 1; break;
            case "aad": aad[0] ^= 1; break;
            case "nonce": nonce[^1] ^= 1; break;
        }

        byte[] output = new byte[plaintext.Length];
        Assert.False(cryptor.Decrypt(ciphertext, tag, nonce, aad, output));
        Assert.All(output, b => Assert.Equal(0, b));
    }

    [Fact]
    public void RejectsWrongKeySize()
    {
        Assert.Throws<ArgumentException>(() => new FrameCryptor(new byte[32]));
    }
}
