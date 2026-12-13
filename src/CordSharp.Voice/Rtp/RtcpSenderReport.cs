using System;
using System.Buffers.Binary;

namespace CordSharp.Voice.Rtp
{
    internal class RtcpSenderReport
    {
        public ulong NtpTimeStamp;
        public uint OctetCount;
        public uint PacketCount;
        public uint RtpTimeStamp;

        /// <summary>64 bit NTP timestamp: seconds since 1900 in the upper 32 bits, the fraction of a second in the lower</summary>
        public static ulong ToNtpTime(DateTime utcTime)
        {
            long ticks = utcTime.Subtract(new DateTime(1900, 1, 1)).Ticks;
            ulong seconds = (ulong)(ticks / TimeSpan.TicksPerSecond);
            ulong fraction = (ulong)(ticks % TimeSpan.TicksPerSecond) * (1UL << 32) / TimeSpan.TicksPerSecond;

            return (seconds << 32) | fraction;
        }

        public RtcpSenderReport(ulong ntpTimeStamp, uint rtpTimeStamp, uint packetCount, uint octetCount)
        {
            NtpTimeStamp = ntpTimeStamp;
            RtpTimeStamp = rtpTimeStamp;
            PacketCount = packetCount;
            OctetCount = octetCount;
        }

        public RtcpSenderReport(Span<byte> report)
        {
            if (report.Length < GetSize())
            {
                throw new ArgumentException("Array to short for SR");
            }

            int pos = 0;
            NtpTimeStamp = BinaryPrimitives.ReadUInt64BigEndian(report[pos..]);
            pos += 8;

            RtpTimeStamp = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;

            PacketCount = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;

            OctetCount = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;
        }

        public static int GetSize()
        {
            return 5 * 4;
        }

        public void ToBinary(Span<byte> packet)
        {
            if (packet.Length < GetSize())
            {
                throw new ArgumentException("Array to short for SR");
            }

            int pos = 0;
            BinaryPrimitives.WriteUInt64BigEndian(packet[pos..], NtpTimeStamp);
            pos += 8;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], RtpTimeStamp);
            pos += 4;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], PacketCount);
            pos += 4;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], OctetCount);
            pos += 4;
        }
    }
}