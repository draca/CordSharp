using System;
using System.Linq;
using CordSharp.Voice.LibSodium;
using CordSharp.Voice.Rtp;
using Xunit;

namespace CordSharp.Tests.Voice;

public class RtpPaddingTests
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    /// <summary>An rtpsize packet as a Discord client sends it: clear header, encrypted body, 4 byte nonce</summary>
    private static byte[] Packet(byte[] body, bool padding, byte[]? extension = null)
    {
        byte flags = (byte)(0x80 | (padding ? 0x20 : 0) | (extension != null ? 0x10 : 0));
        byte[] header = [flags, 0x78, 0, 1, 0, 0, 0, 2, 0, 0, 0, 3];
        if (extension != null)
        {
            header = [..header, 0xBE, 0xDE, 0, (byte)(extension.Length / 4)];
            body = [..extension, ..body];
        }

        byte[] nonce = [0, 0, 0, 7];
        byte[] fullNonce = new byte[Sodium_aead_xchacha20poly1305.SodiumNonceSize];
        nonce.CopyTo(fullNonce, 0);
        byte[] cipher = new byte[body.Length + Sodium_aead_xchacha20poly1305.SodiumMacSize];
        Sodium_aead_xchacha20poly1305.Encrypt(body, cipher, Key, fullNonce, header);
        return [..header, ..cipher, ..nonce];
    }

    private static byte[] Receive(byte[] packet)
    {
        Assert.True(RtpReceive.TryDecrypt(packet, Key, EncryptionMode.aead_xchacha20_poly1305_rtpsize, out _,
            out byte[] payload));
        return payload;
    }

    [Fact]
    public void PayloadWithoutPaddingIsKept()
    {
        byte[] frame = [1, 2, 3, 0xFA, 0xFA];
        Assert.Equal(frame, Receive(Packet(frame, false)));
    }

    [Fact]
    public void PaddingIsRemovedSoTheDaveTrailerIsLast()
    {
        byte[] frame = [1, 2, 3, 0xFA, 0xFA];
        Assert.Equal(frame, Receive(Packet([..frame, 0, 0, 3], true)));
    }

    [Fact]
    public void ExtensionAndPaddingAreBothRemoved()
    {
        byte[] frame = [9, 8, 0xFA, 0xFA];
        Assert.Equal(frame, Receive(Packet([..frame, 2, 2], true, [0x10, 0x11, 0, 0])));
    }

    [Fact]
    public void PaddingLongerThanThePayloadIsRejected()
    {
        Assert.False(RtpReceive.TryDecrypt(Packet([1, 2, 40], true), Key,
            EncryptionMode.aead_xchacha20_poly1305_rtpsize, out _, out _));
    }
}
