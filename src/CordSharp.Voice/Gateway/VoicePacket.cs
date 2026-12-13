using System;
using System.Buffers.Binary;
using System.Text;
using Newtonsoft.Json;

namespace CordSharp.Voice.Gateway
{
    public class VoicePacketD<dType> : VoicePacket
    {
        public dType d;
    }

    public class VoicePacket
    {
        [JsonIgnore] public byte[] bytes;

        public VoiceOpCode op;

        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? seq;

        public VoicePacketD<Otype> GetAs<Otype>()
        {
            string json = Encoding.Default.GetString(bytes);
            VoicePacketD<Otype> packet = JsonConvert.DeserializeObject<VoicePacketD<Otype>>(json);
            return packet;
        }

        public static VoicePacket Decode(byte[] packet)
        {
            if (packet == null || packet.Length == 0)
            {
                return null;
            }

            // Bad JSON throws: the voice client logs it with its logger
            if (packet[0] == '{')
            {
                string json = Encoding.UTF8.GetString(packet);
                VoicePacket packetObj = JsonConvert.DeserializeObject<VoicePacket>(json);
                if (packetObj != null)
                {
                    packetObj.bytes = packet;
                }

                return packetObj;
            }

            if (packet.Length >= 3)
            {
                VoicePacket packetObj = new();
                Span<byte> span = packet.AsSpan();

                packetObj.seq = BinaryPrimitives.ReadInt16BigEndian(span[..2]);
                packetObj.op = (VoiceOpCode)packet[2];
                packetObj.bytes = packet[3..];
                return packetObj;
            }

            return null;
        }

        public static byte[] EncodeBinary(VoicePacket packet)
        {
            byte[] encodedPacket = new byte[1 + packet.bytes.Length];
            //BinaryPrimitives.WriteInt16BigEndian(encodedPacket.AsSpan(0, 2), (short)packet.seq.GetValueOrDefault(0));
            encodedPacket[0] = (byte)packet.op;
            Buffer.BlockCopy(packet.bytes, 0, encodedPacket, 1, packet.bytes.Length);
            return encodedPacket;
        }
    }
}