using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace CordSharp.Voice.Rtp
{
    internal class RtcpPacket
    {
        private readonly byte rc;
        private readonly byte version = 2;
        public RtcpSenderReport RtcpSenderReport;
        private ushort length;
        public byte padding;

        public List<RtcpReceiverReport> rtcpReceiverReports;
        public uint senderSsrc;
        public RtcpType type;

        public RtcpPacket(byte version, RtcpType type, uint senderSsrc, List<RtcpReceiverReport> rtcpReceiverReports,
            RtcpSenderReport? rtcpSenderReport)
        {
            this.version = version;
            this.type = type;
            this.senderSsrc = senderSsrc;
            this.rtcpReceiverReports = rtcpReceiverReports;
            RtcpSenderReport = rtcpSenderReport;
        }

        public RtcpPacket(byte[] packet)
        {
            Span<byte> bytes = new(packet);
            rtcpReceiverReports = new List<RtcpReceiverReport>();
            int pos = 0;
            version = (byte)(bytes[0] >> 6);
            padding = (byte)((bytes[0] >> 5) & 0b1);
            rc = (byte)(bytes[0] & 0b11111);
            type = (RtcpType)bytes[1];
            pos += 2;
            length = BinaryPrimitives.ReadUInt16BigEndian(bytes[pos..]);
            pos += 2;

            senderSsrc = BinaryPrimitives.ReadUInt32BigEndian(bytes[pos..]);
            pos += 4;

            if (type == RtcpType.SenderReport)
            {
                RtcpSenderReport = new RtcpSenderReport(bytes[pos..]);
                pos += RtcpSenderReport.GetSize();
            }

            for (int i = 0; i < rc; i++)
            {
                int rrSize = RtcpReceiverReport.GetSize();
                Span<byte> rr = bytes[pos..];

                if (rr.Length < rrSize)
                {
                    break;
                }

                rtcpReceiverReports.Add(new RtcpReceiverReport(rr));
                pos += rrSize;
            }
        }

        public byte[] ToBinary()
        {
            int pos = 0;
            Span<byte> bytes = new byte[GetLength()];

            bytes[0] = (byte)(version << 6);
            bytes[0] |= (byte)(padding << 5);
            bytes[0] |= (byte)rtcpReceiverReports.Count();
            bytes[1] = (byte)type;
            pos += 2;

            length = GetLength32();
            BinaryPrimitives.WriteUInt16BigEndian(bytes[pos..], length);
            pos += 2;

            BinaryPrimitives.WriteUInt32BigEndian(bytes[pos..], senderSsrc);
            pos += 4;

            if (type == RtcpType.SenderReport)
            {
                RtcpSenderReport!.ToBinary(bytes[pos..]);
                pos += RtcpSenderReport.GetSize();
            }

            foreach (RtcpReceiverReport? report in rtcpReceiverReports)
            {
                int rrSize = RtcpReceiverReport.GetSize();
                report.ToBinary(bytes[pos..]);
                pos += rrSize;
            }

            return bytes.ToArray();
        }

        public ushort GetLength32()
        {
            return (ushort)((GetLength() - 4) / 4);
        }

        public ushort GetLength()
        {
            return (ushort)((RtcpSenderReport != null ? RtcpSenderReport.GetSize() : 0) +
                            RtcpReceiverReport.GetSize() * rtcpReceiverReports.Count() + 8);
        }
    }
}