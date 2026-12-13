using CordSharp.Voice.Dave.Mls;

namespace CordSharp.Tests.Dave;

/// <summary>MLS variable-length integers (RFC 9420 §2.1.2) and the TLS presentation-language codec.</summary>
public class TlsCodecTests
{
    [Theory]
    [InlineData(0UL, "00")]
    [InlineData(37UL, "25")]
    [InlineData(63UL, "3F")]
    [InlineData(64UL, "4040")]
    [InlineData(15293UL, "7BBD")]
    [InlineData(16383UL, "7FFF")]
    [InlineData(16384UL, "80004000")]
    [InlineData(494878333UL, "9D7F3E7D")]
    [InlineData(0x3FFFFFFFUL, "BFFFFFFF")]
    public void VarintKnownEncodings(ulong value, string hex)
    {
        byte[] encoded = TlsWriter.Marshal(w => w.Varint(value));
        Assert.Equal(hex, Convert.ToHexString(encoded));

        TlsReader reader = new(encoded);
        Assert.Equal(value, reader.Varint());
        Assert.True(reader.IsEmpty);
    }

    [Fact]
    public void VarintTooLargeThrows()
    {
        Assert.Throws<MlsException>(() => TlsWriter.Marshal(w => w.Varint(0x40000000)));
    }

    [Theory]
    [InlineData("4001")] // 1 encoded in two bytes
    [InlineData("80000001")] // 1 encoded in four bytes
    [InlineData("80003FFF")] // 16383 encoded in four bytes
    public void NonMinimalVarintRejected(string hex)
    {
        Assert.Throws<MlsException>(() => new TlsReader(Convert.FromHexString(hex)).Varint());
    }

    [Theory]
    [InlineData("C000000000000000")]
    [InlineData("")]
    [InlineData("40")] // truncated two-byte varint
    public void MalformedVarintRejected(string hex)
    {
        Assert.Throws<MlsException>(() => new TlsReader(Convert.FromHexString(hex)).Varint());
    }

    [Fact]
    public void FixedWidthIntegersAreBigEndian()
    {
        byte[] encoded = TlsWriter.Marshal(w =>
        {
            w.U8(0x01);
            w.U16(0x0203);
            w.U32(0x04050607);
            w.U64(0x08090A0B0C0D0E0F);
            w.Bool(true);
        });
        Assert.Equal("0102030405060708090A0B0C0D0E0F01", Convert.ToHexString(encoded));

        TlsReader r = new(encoded);
        Assert.Equal(0x01, r.U8());
        Assert.Equal(0x0203, r.U16());
        Assert.Equal(0x04050607u, r.U32());
        Assert.Equal(0x08090A0B0C0D0E0FUL, r.U64());
        Assert.True(r.Bool());
        Assert.True(r.IsEmpty);
        Assert.Throws<MlsException>(() => r.U8());
    }

    [Fact]
    public void MalformedBoolRejected()
    {
        Assert.Throws<MlsException>(() => new TlsReader([2]).Bool());
    }

    [Fact]
    public void OpaqueAndVectorRoundTrip()
    {
        byte[] blob = Enumerable.Range(0, 100).Select(i => (byte)i).ToArray();
        uint[] items = [1, 2, 0xDEADBEEF];

        byte[] encoded = TlsWriter.Marshal(w =>
        {
            w.Opaque(blob);
            w.Vector(items, (tw, x) => tw.U32(x));
            w.Optional<byte[]>(null, (tw, x) => tw.Opaque(x));
            w.Optional<byte[]>([9], (tw, x) => tw.Opaque(x));
        });

        TlsReader r = new(encoded);
        Assert.Equal(blob, r.Opaque());
        Assert.Equal(items, r.Vector(tr => tr.U32()));
        Assert.Null(r.Optional(tr => tr.Opaque()));
        Assert.Equal(new byte[] { 9 }, r.Optional(tr => tr.Opaque()));
        Assert.True(r.IsEmpty);
    }

    [Fact]
    public void OpaqueLongerThanBufferRejected()
    {
        // claims 5 bytes, provides 2
        Assert.Throws<MlsException>(() => new TlsReader([0x05, 0xAA, 0xBB]).Opaque());
    }
}
