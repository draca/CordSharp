using System;
using System.Buffers.Binary;
using System.Text;

namespace CordSharp.Voice.Rtp
{
    internal class IpDiscovery
    {
        public string adress = "";
        public ushort port;
        public uint ssrc;
        public ushort type;

        public IpDiscovery(byte[] packet)
        {
            int pos = 0;
            if (packet.Length == 74)
            {
                type = BinaryPrimitives.ReadUInt16BigEndian(packet[pos..]);
                pos += 2;

                //skip length
                pos += 2;

                ssrc = BinaryPrimitives.ReadUInt32BigEndian(packet[pos..]);
                pos += 4;

                int index = Array.FindIndex(packet, pos, x => { return x == 0; });
                adress = Encoding.Default.GetString(packet, pos, index - pos);
                pos += 64;

                port = BinaryPrimitives.ReadUInt16BigEndian(packet[pos..]);
                pos += 2;
            }
        }

        public IpDiscovery(ushort type, uint ssrc, string adress, ushort port)
        {
            this.type = type;
            this.ssrc = ssrc;
            this.adress = adress;
            this.port = port;
        }

        public byte[] ToBinary()
        {
            Span<byte> packet = new byte[74];
            ushort len = 70;
            int pos = 0;

            BinaryPrimitives.WriteUInt16BigEndian(packet[pos..], type);
            pos += 2;

            BinaryPrimitives.WriteUInt16BigEndian(packet[pos..], len);
            pos += 2;

            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], ssrc);
            pos += 4;

            Span<byte> temp = Encoding.Default.GetBytes(adress);
            temp.CopyTo(packet[pos..]);
            pos += 64;

            BinaryPrimitives.WriteUInt16BigEndian(packet[pos..], port);
            pos += 2;

            return packet.ToArray();
        }
    }
}