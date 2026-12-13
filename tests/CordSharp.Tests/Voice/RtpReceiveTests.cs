using System.Buffers.Binary;
using CordSharp.Voice.Rtp;
using CordSharp.Voice.LibSodium;

namespace CordSharp.Tests.Voice;

public class RtpReceiveTests
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly byte[] Opus = { 0xFC, 0x01, 0x02, 0x03, 0x04 };

    [Theory]
    [InlineData(EncryptionMode.aead_aes256_gcm_rtpsize)]
    [InlineData(EncryptionMode.aead_xchacha20_poly1305_rtpsize)]
    public void DecryptsWhatTheSenderEncrypts(EncryptionMode mode)
    {
        if (mode == EncryptionMode.aead_aes256_gcm_rtpsize && !Sodium_aead_aes256gcm.IsAeadAes256GcmCompatible())
        {
            return; // No AES-NI on this machine
        }

        RtpDataPacket sent = new(77, 960, 1234, Opus) { VersionFlags = 0x80, PayloadType = 0x78 };
        int length = sent.ToBinary(Key, 5, out Span<byte> packet, mode);

        Assert.True(RtpReceive.TryDecrypt(packet[..length], Key, mode, out RtpHeader header, out byte[] payload));
        Assert.Equal(Opus, payload);
        Assert.Equal(1234u, header.Ssrc);
        Assert.Equal(77, header.Sequence);
        Assert.Equal(960u, header.Timestamp);
        Assert.Equal(0x78, header.PayloadType);
    }

    [Fact]
    public void ExtensionHeaderIsAuthenticatedAndItsBodyStripped()
    {
        EncryptionMode mode = EncryptionMode.aead_xchacha20_poly1305_rtpsize;
        // Header with the X bit, then a 1-word extension: its 4-byte header is clear, its body encrypted
        byte[] header = new byte[16];
        header[0] = 0x90;
        header[1] = 0x78;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(2), 9);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), 100);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), 42);
        header[12] = 0xBE;
        header[13] = 0xDE;
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(14), 1);

        byte[] plain = new byte[] { 0x10, 0xAA, 0, 0 }.Concat(Opus).ToArray();
        byte[] nonce = new byte[Sodium_aead_xchacha20poly1305.SodiumNonceSize];
        byte[] nonceTail = { 3, 0, 0, 0 };
        nonceTail.CopyTo(nonce, 0);
        byte[] cipher = new byte[plain.Length + Sodium_aead_xchacha20poly1305.SodiumMacSize];
        Sodium_aead_xchacha20poly1305.Encrypt(plain, cipher, Key, nonce, header);
        byte[] packet = header.Concat(cipher).Concat(nonceTail).ToArray();

        Assert.True(RtpReceive.TryDecrypt(packet, Key, mode, out RtpHeader parsed, out byte[] payload));
        Assert.Equal(Opus, payload);
        Assert.Equal(42u, parsed.Ssrc);

        // Changing the clear extension header breaks authentication
        packet[13] ^= 1;
        Assert.False(RtpReceive.TryDecrypt(packet, Key, mode, out _, out _));
    }

    [Fact]
    public void WrongKeyAndJunkAreRejected()
    {
        EncryptionMode mode = EncryptionMode.aead_xchacha20_poly1305_rtpsize;
        RtpDataPacket sent = new(1, 1, 1, Opus) { VersionFlags = 0x80, PayloadType = 0x78 };
        int length = sent.ToBinary(Key, 1, out Span<byte> packet, mode);
        byte[] bytes = packet[..length].ToArray();

        Assert.False(RtpReceive.TryDecrypt(bytes, new byte[32], mode, out _, out _));
        Assert.False(RtpReceive.TryDecrypt(new byte[5], Key, mode, out _, out _));
        Assert.False(RtpReceive.TryDecrypt(bytes, null!, mode, out _, out _));
    }

    [Fact]
    public void RtcpIsRecognised()
    {
        Assert.True(RtpReceive.IsRtcp(new byte[] { 0x80, 200, 0, 6 }));
        Assert.False(RtpReceive.IsRtcp(new byte[] { 0x80, 0x78, 0, 6 }));
    }
}
