using System;
using System.Collections.Generic;

namespace CordSharp.Voice.Opus
{
    internal sealed class Opus : IDisposable
    {
        public Opus(AudioFormat audioFormat)
        {
            if (!audioFormat.IsValid())
            {
                throw new ArgumentException("Invalid audio format specified.", nameof(audioFormat));
            }

            AudioFormat = audioFormat;
            Encoder = Interop.OpusCreateEncoder(AudioFormat);

            // Set appropriate encoder options
            OpusSignal sig = OpusSignal.Auto;
            switch (AudioFormat.VoiceApplication)
            {
                case VoiceApplication.Music:
                    sig = OpusSignal.Music;
                    break;

                case VoiceApplication.Voice:
                    sig = OpusSignal.Voice;
                    break;
            }

            Interop.OpusSetEncoderOption(Encoder, OpusControl.SetSignal, (int)sig);
            Interop.OpusSetEncoderOption(Encoder, OpusControl.SetPacketLossPercent, 15);
            Interop.OpusSetEncoderOption(Encoder, OpusControl.SetInBandFec, 1);
            Interop.OpusSetEncoderOption(Encoder, OpusControl.SetBitrate, audioFormat.Bitrate);
            Interop.OpusSetEncoderOption(Encoder, OpusControl.SetForcedChannels, 2);
            //Interop.OpusSetEncoderOption(this.Encoder, OpusControl.SetBandwidth, 1105);


            ManagedDecoders = [];
        }

        public AudioFormat AudioFormat { get; }

        private IntPtr Encoder { get; }

        private List<OpusDecoder> ManagedDecoders { get; }

        public void Dispose()
        {
            Interop.OpusDestroyEncoder(Encoder);

            lock (ManagedDecoders)
            {
                foreach (OpusDecoder decoder in ManagedDecoders)
                {
                    decoder.Dispose();
                }
            }
        }

        public byte[] GetSilentFrame()
        {
            //int SILENCE_FRAME_COUNT = 5;
            byte[] SILENCE_FRAME = new[]
            {
                (byte)0xF8, (byte)0xFF, (byte)0xFE,
                (byte)0xF8, (byte)0xFF, (byte)0xFE,
                (byte)0xF8, (byte)0xFF, (byte)0xFE,
                (byte)0xF8, (byte)0xFF, (byte)0xFE,
                (byte)0xF8, (byte)0xFF, (byte)0xFE
            };
            return SILENCE_FRAME;
        }

        public void Encode(ReadOnlySpan<byte> pcm, ref Span<byte> target)
        {
            if (pcm.Length != target.Length)
            {
                throw new ArgumentException("PCM and Opus buffer lengths need to be equal.", nameof(target));
            }

            int duration = AudioFormat.CalculateSampleDuration(pcm.Length);
            int frameSize = AudioFormat.CalculateFrameSize(duration);
            int sampleSize = AudioFormat.CalculateSampleSize(duration);

            if (pcm.Length != sampleSize)
            {
                throw new ArgumentException("Invalid PCM sample size.", nameof(target));
            }

            Interop.OpusEncode(Encoder, pcm, frameSize, ref target);
        }

        public void Decode(OpusDecoder decoder, ReadOnlySpan<byte> opus, ref Span<byte> target, bool useFec,
            out AudioFormat outputFormat)
        {
            //if (target.Length != this.AudioFormat.CalculateMaximumFrameSize())
            //    throw new ArgumentException("PCM target buffer size needs to be equal to maximum buffer size for specified audio format.", nameof(target));

            Interop.OpusGetPacketMetrics(opus, AudioFormat.SampleRate, out int channels, out _, out _,
                out int frameSize);
            outputFormat = AudioFormat.ChannelCount != channels
                ? new AudioFormat(AudioFormat.SampleRate, channels, AudioFormat.VoiceApplication)
                : AudioFormat;

            if (decoder.AudioFormat.ChannelCount != channels)
            {
                decoder.Initialize(outputFormat);
            }

            int sampleCount = Interop.OpusDecode(decoder.Decoder, opus, frameSize, target, useFec);

            int sampleSize = outputFormat.SampleCountToSampleSize(sampleCount);
            target = target[..sampleSize];
        }

        public static void ProcessPacketLoss(OpusDecoder decoder, int frameSize, ref Span<byte> target)
        {
            Interop.OpusDecode(decoder.Decoder, frameSize, target);
        }

        public static int GetLastPacketSampleCount(OpusDecoder decoder)
        {
            Interop.OpusGetLastPacketDuration(decoder.Decoder, out int sampleCount);
            return sampleCount;
        }

        public OpusDecoder CreateDecoder()
        {
            lock (ManagedDecoders)
            {
                OpusDecoder managedDecoder = new(this);
                ManagedDecoders.Add(managedDecoder);
                return managedDecoder;
            }
        }

        public void DestroyDecoder(OpusDecoder decoder)
        {
            lock (ManagedDecoders)
            {
                if (!ManagedDecoders.Contains(decoder))
                {
                    return;
                }

                ManagedDecoders.Remove(decoder);
                decoder.Dispose();
            }
        }
    }

    /// <summary>
    ///     Represents an Opus decoder.
    /// </summary>
    internal class OpusDecoder : IDisposable
    {
        private bool disposedValue;

        internal OpusDecoder(Opus managedOpus)
        {
            Opus = managedOpus;
        }

        /// <summary>
        ///     Gets the audio format produced by this decoder.
        /// </summary>
        public AudioFormat AudioFormat { get; private set; }

        internal Opus Opus { get; }
        internal IntPtr Decoder { get; private set; }

        /// <summary>
        ///     Disposes of this Opus decoder.
        /// </summary>
        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        ///     Used to lazily initialize the decoder to make sure we're
        ///     using the correct output format, this way we don't end up
        ///     creating more decoders than we need.
        /// </summary>
        /// <param name="outputFormat"></param>
        internal void Initialize(AudioFormat outputFormat)
        {
            if (Decoder != IntPtr.Zero)
            {
                Interop.OpusDestroyDecoder(Decoder);
            }

            AudioFormat = outputFormat;

            Decoder = Interop.OpusCreateDecoder(outputFormat);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (Decoder != IntPtr.Zero)
                {
                    Interop.OpusDestroyDecoder(Decoder);
                }

                disposedValue = true;
            }
        }
    }

    [Flags]
    internal enum OpusError
    {
        Ok = 0,
        BadArgument = -1,
        BufferTooSmall = -2,
        InternalError = -3,
        InvalidPacket = -4,
        Unimplemented = -5,
        InvalidState = -6,
        AllocationFailure = -7
    }

    internal enum OpusControl
    {
        SetBitrate = 4002,
        SetVbr = 4006,
        SetBandwidth = 4008,
        SetInBandFec = 4012,
        SetPacketLossPercent = 4014,
        SetForcedChannels = 4022,
        SetSignal = 4024,
        ResetState = 4028,
        GetLastPacketDuration = 4039
    }

    internal enum OpusSignal
    {
        Auto = -1000,
        Voice = 3001,
        Music = 3002
    }
}