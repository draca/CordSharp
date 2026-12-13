using System;
using System.Buffers.Binary;
using CordSharp.Voice.LibSodium;

namespace CordSharp.Voice.Rtp
{
    internal class RtpDataPacket
    {
        public byte PayloadType;
        public uint SSRC;
        public ushort Sequence;
        public uint Timestamp;
        public byte VersionFlags;
        public byte[] audio;
        public byte[] extensionHeader;

        public RtpDataPacket(ushort sequence, uint timestamp, uint SSRC, byte[] audio, byte[]? extensionHeader = null)
        {
            VersionFlags = 0x80;
            PayloadType = 0x78;
            Sequence = sequence;
            Timestamp = timestamp;
            this.SSRC = SSRC;
            this.audio = audio;
            this.extensionHeader = extensionHeader;
        }

        public RtpDataPacket(Span<byte> packet, byte[] secret_key, EncryptionMode encryptionMode)
        {
            FromBinary(packet, secret_key, encryptionMode);
        }

        public void FromBinary(Span<byte> packet, byte[] secret_key, EncryptionMode encryptionMode)
        {
            if (encryptionMode == EncryptionMode.aead_aes256_gcm_rtpsize)
            {
                FromBinaryAes(packet, secret_key);
            }
            else if (encryptionMode == EncryptionMode.aead_xchacha20_poly1305_rtpsize)
            {
                FromBinaryPoly(packet, secret_key);
            }
            //return ToBinaryPlain(out packet);
        }

        private void FromBinaryAes(Span<byte> packet, byte[] secret_key)
        {
            Span<byte> ad = new byte[12];

            int pos = 0;
            pos += ReadHeader(packet);

            audio = packet[pos..(packet.Length - 4)].ToArray();

            Span<byte> bnonce = new byte[Sodium_aead_aes256gcm.SodiumNonceSize];
            int nonce = BinaryPrimitives.ReadInt32LittleEndian(packet[(packet.Length - 4)..]);

            Span<byte> saudio = new byte[packet[pos..(packet.Length - 4)].Length];

            Sodium_aead_aes256gcm.Decrypt(packet[pos..(packet.Length - 4)], saudio, secret_key, bnonce, ad);
            Span<byte> innonce = BitConverter.GetBytes(nonce);

            audio = saudio.ToArray();
        }

        private void FromBinaryPoly(Span<byte> packet, byte[] secret_key)
        {
            Span<byte> ad = new byte[12];

            int pos = 0;
            pos += ReadHeader(packet);

            audio = packet[pos..(packet.Length - 4)].ToArray();

            Span<byte> bnonce = new byte[Sodium_aead_xchacha20poly1305.SodiumNonceSize];
            int nonce = BinaryPrimitives.ReadInt32LittleEndian(packet[(packet.Length - 4)..]);

            Span<byte> saudio = new byte[packet[pos..(packet.Length - 4)].Length];

            Sodium_aead_xchacha20poly1305.Decrypt(packet[pos..(packet.Length - 4)], saudio, secret_key, bnonce, ad);
            Span<byte> innonce = BitConverter.GetBytes(nonce);

            audio = saudio.ToArray();
        }


        public int ToBinaryAes(byte[] secret_key, int nonce, out Span<byte> packet)
        {
            int packetSize = 12 + Sodium_aead_aes256gcm.SodiumMacSize + audio.Length + 4;
            packet = new byte[packetSize];

            Span<byte> ad = new byte[12];

            int bytesWritten = 0;

            bytesWritten = WriteHeader(packet);

            Span<byte> bnonce = new byte[Sodium_aead_aes256gcm.SodiumNonceSize];

            BinaryPrimitives.WriteInt32LittleEndian(bnonce, nonce);

            packet[..12].CopyTo(ad);

            if (bnonce.Length != Sodium_aead_aes256gcm.SodiumNonceSize)
            {
                throw new ArgumentException(
                    $"Invalid nonce size. Nonce needs to have a length of {Sodium_aead_aes256gcm.SodiumNonceSize} bytes.",
                    nameof(nonce));
            }

            Span<byte> saudio = audio;
            Sodium_aead_aes256gcm.Encrypt(saudio, packet[bytesWritten..], secret_key, bnonce, ad);
            bytesWritten += Sodium_aead_aes256gcm.SodiumMacSize + audio.Length;

            BinaryPrimitives.WriteInt32LittleEndian(packet[bytesWritten..], nonce);
            bytesWritten += 4;

            return packetSize;
        }

        private int ToBinaryPoly(byte[] secret_key, int nonce, out Span<byte> packet)
        {
            int packetSize = 12 + Sodium_aead_xchacha20poly1305.SodiumMacSize + audio.Length + 4;
            packet = new byte[packetSize];

            Span<byte> ad = new byte[12];

            int bytesWritten = 0;

            bytesWritten = WriteHeader(packet);

            Span<byte> bnonce = new byte[Sodium_aead_xchacha20poly1305.SodiumNonceSize];

            BinaryPrimitives.WriteInt32LittleEndian(bnonce, nonce);

            packet[..12].CopyTo(ad);

            if (bnonce.Length != Sodium_aead_xchacha20poly1305.SodiumNonceSize)
            {
                throw new ArgumentException(
                    $"Invalid nonce size. Nonce needs to have a length of {Sodium_aead_xchacha20poly1305.SodiumNonceSize} bytes.",
                    nameof(nonce));
            }

            Span<byte> saudio = audio;
            Sodium_aead_xchacha20poly1305.Encrypt(saudio, packet[bytesWritten..], secret_key, bnonce, ad);
            bytesWritten += Sodium_aead_xchacha20poly1305.SodiumMacSize + audio.Length;

            BinaryPrimitives.WriteInt32LittleEndian(packet[bytesWritten..], nonce);
            bytesWritten += 4;

            return packetSize;
        }

        private int ToBinaryPlain(out Span<byte> packet)
        {
            int packetSize = 12 + audio.Length;
            packet = new byte[packetSize];
            int bytesWritten = 0;

            bytesWritten = WriteHeader(packet);

            audio.AsSpan().CopyTo(packet[bytesWritten..]);

            return packet.Length;
        }

        public int ToBinary(byte[] secret_key, int nonce, out Span<byte> packet, EncryptionMode encryptionMode)
        {
            if (encryptionMode == EncryptionMode.aead_aes256_gcm_rtpsize)
            {
                return ToBinaryAes(secret_key, nonce, out packet);
            }

            if (encryptionMode == EncryptionMode.aead_xchacha20_poly1305_rtpsize)
            {
                return ToBinaryPoly(secret_key, nonce, out packet);
            }

            return ToBinaryPlain(out packet);
        }

        private int WriteHeader(Span<byte> packet)
        {
            int bytesWritten = 0;
            packet[bytesWritten] = VersionFlags;
            bytesWritten++;

            packet[bytesWritten] = PayloadType;
            bytesWritten++;

            BinaryPrimitives.WriteUInt16BigEndian(packet[bytesWritten..], Sequence);
            bytesWritten += 2;

            BinaryPrimitives.WriteUInt32BigEndian(packet[bytesWritten..], Timestamp);
            bytesWritten += 4;

            BinaryPrimitives.WriteUInt32BigEndian(packet[bytesWritten..], SSRC);
            bytesWritten += 4;

            return bytesWritten;
        }

        private int ReadHeader(Span<byte> packet)
        {
            int bytesRead = 0;
            VersionFlags = packet[bytesRead++];
            PayloadType = packet[bytesRead++];
            Sequence = BinaryPrimitives.ReadUInt16BigEndian(packet[bytesRead..]);
            bytesRead += 2;
            Timestamp = BinaryPrimitives.ReadUInt32BigEndian(packet[bytesRead..]);
            bytesRead += 4;
            SSRC = BinaryPrimitives.ReadUInt32BigEndian(packet[bytesRead..]);
            bytesRead += 4;

            if (VersionFlags == 0x90)
            {
                ushort headerId = BinaryPrimitives.ReadUInt16BigEndian(packet[bytesRead..]);
                bytesRead += 2;

                ushort extHeaderlen = BinaryPrimitives.ReadUInt16BigEndian(packet[bytesRead..]);
                bytesRead += 2;

                uint extensionHeader = BinaryPrimitives.ReadUInt32BigEndian(packet[bytesRead..]);
                bytesRead += 4;

                bytesRead += extHeaderlen * 4;
            }

            return bytesRead;
        }

        public int GetPayloadLength(EncryptionMode encryptionMode)
        {
            if (encryptionMode == EncryptionMode.aead_aes256_gcm_rtpsize)
            {
                return Sodium_aead_aes256gcm.SodiumMacSize + audio.Length + 4;
            }

            if (encryptionMode == EncryptionMode.aead_xchacha20_poly1305_rtpsize)
            {
                return Sodium_aead_xchacha20poly1305.SodiumMacSize + audio.Length + 4;
            }

            return audio.Length + 4;
        }
    }
}