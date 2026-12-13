using System.Buffers.Binary;
using CordSharp.Voice.Rtp;
using CordSharp.Voice.LibSodium;

namespace CordSharp.Tests.Voice;

public class RtpPacketTests
{
    private static readonly byte[] Audio = [1, 2, 3, 4, 5];

    [Fact]
    public void PlainPacketHeaderLayout()
    {
        RtpDataPacket packet = new(0x1234, 0xAABBCCDD, 0x01020304, Audio);
        int length = packet.ToBinary(null!, 0, out Span<byte> bytes, (EncryptionMode)(-1));

        Assert.Equal(12 + Audio.Length, length);
        Assert.Equal(0x80, bytes[0]); // RTP version 2
        Assert.Equal(0x78, bytes[1]); // payload type 120 (opus)
        Assert.Equal(0x1234, BinaryPrimitives.ReadUInt16BigEndian(bytes[2..]));
        Assert.Equal(0xAABBCCDDu, BinaryPrimitives.ReadUInt32BigEndian(bytes[4..]));
        Assert.Equal(0x01020304u, BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]));
        Assert.Equal(Audio, bytes[12..].ToArray());
    }

    [Fact]
    public void AesPacketEndsWithLittleEndianNonce()
    {
        byte[] key = new byte[32];
        RtpDataPacket packet = new(1, 2, 3, Audio);
        int length = packet.ToBinary(key, 0x01020304, out Span<byte> bytes, EncryptionMode.aead_aes256_gcm_rtpsize);

        Assert.Equal(12 + Sodium_aead_aes256gcm.SodiumMacSize + Audio.Length + 4, length);
        Assert.Equal(length - 12, packet.GetPayloadLength(EncryptionMode.aead_aes256_gcm_rtpsize));
        Assert.Equal(new byte[] { 4, 3, 2, 1 }, bytes[^4..].ToArray());
        // the audio is encrypted
        Assert.NotEqual(Audio, bytes[12..(12 + Audio.Length)].ToArray());
    }
}

public class RtcpPacketTests
{
    [Fact]
    public void SenderReportRoundTrip()
    {
        RtcpPacket packet = new(2, RtcpType.SenderReport, 0xDEADBEEF, [],
            new RtcpSenderReport(0x0102030405060708, 48000, 50, 6000));

        byte[] bytes = packet.ToBinary();

        Assert.Equal(28, bytes.Length);
        Assert.Equal(0x80, bytes[0]); // version 2, no padding, 0 receiver reports
        Assert.Equal(200, bytes[1]);
        Assert.Equal(6, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2))); // 32 bit words minus one

        RtcpPacket parsed = new(bytes);
        Assert.Equal(RtcpType.SenderReport, parsed.type);
        Assert.Equal(0xDEADBEEFu, parsed.senderSsrc);
        Assert.Equal(0x0102030405060708UL, parsed.RtcpSenderReport!.NtpTimeStamp);
        Assert.Equal(48000u, parsed.RtcpSenderReport.RtpTimeStamp);
        Assert.Equal(50u, parsed.RtcpSenderReport.PacketCount);
        Assert.Equal(6000u, parsed.RtcpSenderReport.OctetCount);
        Assert.Empty(parsed.rtcpReceiverReports);
    }

    [Fact]
    public void ReceiverReportBlocksAreParsed()
    {
        byte[] block = new byte[24];
        BinaryPrimitives.WriteUInt32BigEndian(block, 0x11223344); // source ssrc
        block[4] = 64; // fraction lost 64/256
        block[5] = 0x01; // packets lost 0x010203
        block[6] = 0x02;
        block[7] = 0x03;
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(8), 1000);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(12), 7);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(16), 8);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(20), 9);

        RtcpReceiverReport report = new(block);
        RtcpPacket packet = new(2, RtcpType.ReceiverReport, 5, [report], null);
        byte[] bytes = packet.ToBinary();
        Assert.Equal(0x81, bytes[0]); // report count 1

        RtcpPacket parsed = new(bytes);
        RtcpReceiverReport back = Assert.Single(parsed.rtcpReceiverReports);
        Assert.Equal(0x11223344u, back.SourceSssrc);
        Assert.Equal(0.25, back.fractionLost);
        Assert.Equal(0x010203u, back.packetsLost);
        Assert.Equal((1000u, 7u, 8u, 9u), (back.highestSequenceNumber, back.jitter, back.LSR, back.DLSR));
        Assert.Equal(block, bytes[8..]);
    }

    [Fact]
    public void ShortSenderReportThrows()
    {
        Assert.Throws<ArgumentException>(() => new RtcpSenderReport(new byte[10]));
    }
}

public class IpDiscoveryTests
{
    [Fact]
    public void RoundTrip()
    {
        byte[] bytes = new IpDiscovery(2, 0x01020304, "203.0.113.7", 50000).ToBinary();

        Assert.Equal(74, bytes.Length);
        Assert.Equal(70, BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2)));

        IpDiscovery parsed = new(bytes);
        Assert.Equal(2, parsed.type);
        Assert.Equal(0x01020304u, parsed.ssrc);
        Assert.Equal("203.0.113.7", parsed.adress);
        Assert.Equal(50000, parsed.port);
    }

    [Fact]
    public void WrongLengthIsIgnored()
    {
        IpDiscovery parsed = new(new byte[10]);
        Assert.Equal("", parsed.adress);
        Assert.Equal(0, parsed.port);
    }
}

public class NtpTimeTests
{
    [Fact]
    public void UnixEpoch()
    {
        // 70 years between the NTP and Unix epochs
        Assert.Equal(2208988800UL << 32, RtcpSenderReport.ToNtpTime(new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void FractionIsInTheLowWord()
    {
        DateTime time = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(500);
        ulong ntp = RtcpSenderReport.ToNtpTime(time);

        Assert.Equal(3913056000UL, ntp >> 32);
        Assert.Equal(0x80000000UL, ntp & 0xFFFFFFFF);
    }

    [Fact]
    public void IsMonotonic()
    {
        DateTime t = new(2025, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(RtcpSenderReport.ToNtpTime(t.AddTicks(1000)) > RtcpSenderReport.ToNtpTime(t));
        Assert.True(RtcpSenderReport.ToNtpTime(t.AddSeconds(1)) > RtcpSenderReport.ToNtpTime(t.AddTicks(9_999_999)));
    }
}
