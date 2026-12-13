using System.Net.WebSockets;
using System.Threading;
using CordSharp.Voice.Gateway;

namespace CordSharp.Voice
{
    /// <summary>
    ///     Voice gateway packets over the shared websocket class: they carry the voice connection's sequence number.
    ///     Named apart from <see cref="DiscordGateway.SendPacket{oType}(oType, CancellationToken)" />, which would take
    ///     a voice packet too and send it without the sequence.
    /// </summary>
    internal static class VoiceGatewaySend
    {
        public static bool SendVoicePacket<T>(this DiscordGateway gateway, VoicePacketD<T> packet,
            CancellationToken cancellationToken)
        {
            packet.seq = gateway.Client.GetSequenceNumber();
            return gateway.SendPacket<VoicePacketD<T>>(packet, cancellationToken);
        }

        /// <summary>A binary DAVE opcode</summary>
        public static bool SendVoiceBinary(this DiscordGateway gateway, VoiceOpCode opCode, byte[] data,
            CancellationToken cancellationToken)
        {
            byte[] bytes = VoicePacket.EncodeBinary(new VoicePacket
                { op = opCode, seq = gateway.Client.GetSequenceNumber(), bytes = data });
            return gateway.SendPacket(bytes, cancellationToken, WebSocketMessageType.Binary);
        }
    }
}
