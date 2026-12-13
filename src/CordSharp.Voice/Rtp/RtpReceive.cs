using System;
using System.Buffers.Binary;
using CordSharp.Voice.LibSodium;

namespace CordSharp.Voice.Rtp
{
    /// <summary>The header of a received RTP packet</summary>
    internal readonly record struct RtpHeader(byte PayloadType, ushort Sequence, uint Timestamp, uint Ssrc);

    /// <summary>
    ///     Decrypts incoming voice packets in the *_rtpsize modes. The RTP header and the 4-byte header of an
    ///     extension are sent in the clear and authenticated (AAD); the extension body and the payload are
    ///     encrypted; the last 4 bytes are the nonce, zero-padded to the cipher's nonce size.
    /// </summary>
    internal static class RtpReceive
    {
        /// <summary>RTCP packets share the socket, their payload type byte is 200-204</summary>
        public static bool IsRtcp(ReadOnlySpan<byte> packet)
        {
            return packet.Length >= 2 && packet[1] >= 200 && packet[1] <= 204;
        }

        /// <returns>false for packets that are too short, not RTP or fail authentication</returns>
        public static bool TryDecrypt(ReadOnlySpan<byte> packet, byte[] key, EncryptionMode mode, out RtpHeader header,
            out byte[] payload)
        {
            header = default;
            payload = null;

            if (key == null || packet.Length < 12 + 4 || (packet[0] >> 6) != 2 || IsRtcp(packet))
            {
                return false;
            }

            byte flags = packet[0];
            bool hasPadding = (flags & 0x20) != 0;
            bool hasExtension = (flags & 0x10) != 0;
            int csrcCount = flags & 0x0F;

            header = new RtpHeader((byte)(packet[1] & 0x7F), BinaryPrimitives.ReadUInt16BigEndian(packet[2..]),
                BinaryPrimitives.ReadUInt32BigEndian(packet[4..]), BinaryPrimitives.ReadUInt32BigEndian(packet[8..]));

            int aadLength = 12 + csrcCount * 4;
            int extensionWords = 0;
            if (hasExtension)
            {
                if (packet.Length < aadLength + 4)
                {
                    return false;
                }

                extensionWords = BinaryPrimitives.ReadUInt16BigEndian(packet[(aadLength + 2)..]);
                aadLength += 4;
            }

            int macSize = mode == EncryptionMode.aead_aes256_gcm_rtpsize
                ? Sodium_aead_aes256gcm.SodiumMacSize
                : Sodium_aead_xchacha20poly1305.SodiumMacSize;
            int nonceSize = mode == EncryptionMode.aead_aes256_gcm_rtpsize
                ? Sodium_aead_aes256gcm.SodiumNonceSize
                : Sodium_aead_xchacha20poly1305.SodiumNonceSize;

            ReadOnlySpan<byte> aad = packet[..aadLength];
            ReadOnlySpan<byte> ciphertext = packet[aadLength..^4];
            if (ciphertext.Length < macSize)
            {
                return false;
            }

            Span<byte> nonce = stackalloc byte[nonceSize];
            nonce.Clear();
            packet[^4..].CopyTo(nonce);

            byte[] plain = new byte[ciphertext.Length - macSize];
            int result = mode == EncryptionMode.aead_aes256_gcm_rtpsize
                ? Sodium_aead_aes256gcm.Decrypt(ciphertext, plain, key, nonce, aad)
                : Sodium_aead_xchacha20poly1305.Decrypt(ciphertext, plain, key, nonce, aad);
            if (result != 0)
            {
                return false;
            }

            // The extension body was encrypted along with the payload
            int skip = extensionWords * 4;
            if (skip > plain.Length)
            {
                return false;
            }

            // With the padding bit set the last byte counts the padding bytes (itself included), RFC 3550 5.1. Left
            // in, it hides the DAVE trailer at the end of the frame and the frame looks unencrypted.
            int end = plain.Length;
            if (hasPadding)
            {
                int padding = plain.Length > 0 ? plain[^1] : 0;
                if (padding == 0 || padding > plain.Length - skip)
                {
                    return false;
                }

                end -= padding;
            }

            payload = plain.AsSpan(skip, end - skip).ToArray();
            return true;
        }
    }
}
