using System;
using System.Buffers.Binary;

namespace CordSharp.Voice.Rtp
{
    internal class RtcpReceiverReport
    {
        public uint DLSR;
        public uint LSR;
        public uint SourceSssrc;
        public double fractionLost;
        public uint highestSequenceNumber;
        public uint jitter;
        public uint packetsLost;

        public RtcpReceiverReport(Span<byte> report)
        {
            if (report.Length < GetSize())
            {
                throw new ArgumentException("Array to short for RR");
            }

            int pos = 0;
            SourceSssrc = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;

            fractionLost = report[pos] / 256.0;
            pos++;
            // 24 bit big endian cumulative number of packets lost
            packetsLost = (uint)((report[pos] << 16) | (report[pos + 1] << 8) | report[pos + 2]);
            pos += 3;

            highestSequenceNumber = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;

            jitter = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;

            LSR = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;

            DLSR = BinaryPrimitives.ReadUInt32BigEndian(report[pos..]);
            pos += 4;
        }

        public static int GetSize()
        {
            return 6 * 4;
        }

        public void ToBinary(Span<byte> packet)
        {
            if (packet.Length < GetSize())
            {
                throw new ArgumentException("Array to short for SR");
            }

            int pos = 0;
            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], SourceSssrc);
            pos += 4;


            // 8 bit fraction lost, then the 24 bit packets lost
            uint fraction = (uint)Math.Clamp(Math.Floor(fractionLost * 256), 0, 255);
            uint data = (fraction << 24) | (packetsLost & 0xFFFFFF);
            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], data);
            pos += 4;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], highestSequenceNumber);
            pos += 4;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], jitter);
            pos += 4;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], LSR);
            pos += 4;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], DLSR);
            pos += 4;
        }
    }
}