using System;
using System.Buffers.Binary;

namespace CordSharp.Voice.Rtp
{
    internal class KeepAlive
    {
        private readonly uint ssrc;

        public KeepAlive(byte[] packet)
        {
            int pos = 0;
            ssrc = BinaryPrimitives.ReadUInt32BigEndian(packet[pos..]);
            pos += 4;
        }

        public KeepAlive(uint ssrc)
        {
            this.ssrc = ssrc;
        }

        public byte[] ToBinary()
        {
            Span<byte> packet = new byte[4];
            int pos = 0;
            BinaryPrimitives.WriteUInt32BigEndian(packet[pos..], ssrc);
            pos += 4;
            return packet.ToArray();
        }
    }
}