using CordSharp.Voice.Dave;
using CordSharp.Voice.Dave.Mls;

namespace CordSharp.Tests.Dave;

public class KeyRatchetTests
{
    private static readonly byte[] BaseSecret = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

    private static DaveKeyRatchet NewRatchet()
    {
        return new DaveKeyRatchet(BaseSecret, new DaveLogger(null));
    }

    [Fact]
    public void KeysAreDeterministicAndDistinct()
    {
        using DaveKeyRatchet a = NewRatchet();
        using DaveKeyRatchet b = NewRatchet();

        HashSet<string> seen = [];
        for (uint gen = 0; gen < 10; gen++)
        {
            byte[]? key = a.GetKey(gen);
            Assert.NotNull(key);
            Assert.Equal(FrameConstants.KeyBytes, key.Length);
            Assert.Equal(key, b.GetKey(gen));
            Assert.True(seen.Add(Convert.ToHexString(key)), $"generation {gen} repeated a key");
        }
    }

    [Fact]
    public void OutOfOrderAccessMatchesSequential()
    {
        using DaveKeyRatchet sequential = NewRatchet();
        byte[]?[] expected = Enumerable.Range(0, 6).Select(g => sequential.GetKey((uint)g)).ToArray();

        using DaveKeyRatchet jumpy = NewRatchet();
        Assert.Equal(expected[5], jumpy.GetKey(5));
        Assert.Equal(expected[2], jumpy.GetKey(2)); // still cached after jumping ahead
        Assert.Equal(expected[0], jumpy.GetKey(0));
    }

    [Fact]
    public void DeletedKeyIsGone()
    {
        using DaveKeyRatchet ratchet = NewRatchet();
        Assert.NotNull(ratchet.GetKey(3));
        ratchet.DeleteKey(3);
        Assert.Null(ratchet.GetKey(3));
        Assert.NotNull(ratchet.GetKey(4));
    }

    [Fact]
    public void DifferentSecretsGiveDifferentKeys()
    {
        byte[] other = (byte[])BaseSecret.Clone();
        other[0] ^= 1;
        using DaveKeyRatchet a = NewRatchet();
        using DaveKeyRatchet b = new(other, new DaveLogger(null));
        Assert.NotEqual(a.GetKey(0), b.GetKey(0));
    }

    [Fact]
    public void HashRatchetThrowsForExpiredGeneration()
    {
        HashRatchet ratchet = new(BaseSecret, 16, 12);
        ratchet.GetKey(1);
        ratchet.Erase(0);
        Assert.Throws<MlsException>(() => ratchet.GetKey(0));
    }
}

/// <summary>Test vectors from RFC 7914 §12.</summary>
public class ScryptTests
{
    [Fact]
    public void Rfc7914Vector1()
    {
        byte[] result = Scrypt.DeriveKey([], [], 16, 1, 1, 64);
        Assert.Equal(
            "77D6576238657B203B19CA42C18A0497F16B4844E3074AE8DFDFFA3FEDE21442" +
            "FCD0069DED0948F8326A753A0FC81F17E8D3E0FB2E0D3628CF35E20C38D18906",
            Convert.ToHexString(result));
    }

    [Fact]
    public void Rfc7914Vector2()
    {
        byte[] result = Scrypt.DeriveKey("password"u8.ToArray(), "NaCl"u8.ToArray(), 1024, 8, 16, 64);
        Assert.Equal(
            "FDBABE1C9D3472007856E7190D01E9FE7C6AD7CBC8237830E77376634B373162" +
            "2EAF30D92E22A3886FF109279D9830DAC727AFB94A83EE6D8360CBDFA2CC0640",
            Convert.ToHexString(result));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(15)]
    public void RejectsInvalidN(int n)
    {
        Assert.Throws<ArgumentException>(() => Scrypt.DeriveKey([1], [2], n, 1, 1, 32));
    }
}
