using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace CordSharp.Voice.Opus
{
    internal static unsafe partial class Interop
    {
        private const string OpusLibraryName = "opus";

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_encoder_create")]
        private static partial IntPtr OpusCreateEncoder(int sampleRate, int channels, int application,
            out OpusError error);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_encoder_destroy")]
        public static partial void OpusDestroyEncoder(IntPtr encoder);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_encode")]
        private static unsafe partial int OpusEncode(IntPtr encoder, byte* pcmData, int frameSize, byte* data,
            int maxDataBytes);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_encoder_ctl")]
        private static partial OpusError OpusEncoderControl(IntPtr encoder, OpusControl request, int value);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_decoder_create")]
        private static partial IntPtr OpusCreateDecoder(int sampleRate, int channels, out OpusError error);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_decoder_destroy")]
        public static partial void OpusDestroyDecoder(IntPtr decoder);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_decode")]
        private static unsafe partial int OpusDecode(IntPtr decoder, byte* opusData, int opusDataLength, byte* data,
            int frameSize, int decodeFec);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_packet_get_nb_channels")]
        private static unsafe partial int OpusGetPacketChanelCount(byte* opusData);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_packet_get_nb_frames")]
        private static unsafe partial int OpusGetPacketFrameCount(byte* opusData, int length);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_packet_get_samples_per_frame")]
        private static unsafe partial int OpusGetPacketSamplePerFrameCount(byte* opusData, int samplingRate);

        [LibraryImport(OpusLibraryName, EntryPoint = "opus_decoder_ctl")]
        private static partial int OpusDecoderControl(IntPtr decoder, OpusControl request, out int value);

        public static IntPtr OpusCreateEncoder(AudioFormat audioFormat)
        {
            nint encoder = OpusCreateEncoder(audioFormat.SampleRate, audioFormat.ChannelCount,
                (int)audioFormat.VoiceApplication, out OpusError error);
            return error != OpusError.Ok
                ? throw new Exception($"Could not instantiate Opus encoder: {error} ({(int)error}).")
                : encoder;
        }

        public static void OpusSetEncoderOption(IntPtr encoder, OpusControl option, int value)
        {
            OpusError error;
            if ((error = OpusEncoderControl(encoder, option, value)) != OpusError.Ok)
            {
                throw new Exception($"Could not set Opus encoder option: {error} ({(int)error}).");
            }
        }

        public static void OpusEncode(IntPtr encoder, ReadOnlySpan<byte> pcm, int frameSize, ref Span<byte> opus)
        {
            int len = 0;

            fixed (byte* pcmPtr = &pcm.GetPinnableReference())
            fixed (byte* opusPtr = &opus.GetPinnableReference())
            {
                len = OpusEncode(encoder, pcmPtr, frameSize, opusPtr, opus.Length);
            }

            if (len < 0)
            {
                OpusError error = (OpusError)len;
                throw new Exception($"Could not encode PCM data to Opus: {error} ({(int)error}).");
            }

            opus = opus[..len];
        }

        public static IntPtr OpusCreateDecoder(AudioFormat audioFormat)
        {
            nint decoder = OpusCreateDecoder(audioFormat.SampleRate, audioFormat.ChannelCount, out OpusError error);
            return error != OpusError.Ok
                ? throw new Exception($"Could not instantiate Opus decoder: {error} ({(int)error}).")
                : decoder;
        }

        public static int OpusDecode(IntPtr decoder, ReadOnlySpan<byte> opus, int frameSize, Span<byte> pcm,
            bool useFec)
        {
            int len = 0;

            fixed (byte* opusPtr = &opus.GetPinnableReference())
            fixed (byte* pcmPtr = &pcm.GetPinnableReference())
            {
                len = OpusDecode(decoder, opusPtr, opus.Length, pcmPtr, frameSize, useFec ? 1 : 0);
            }

            if (len < 0)
            {
                OpusError error = (OpusError)len;
                throw new Exception($"Could not decode PCM data from Opus: {error} ({(int)error}).");
            }

            return len;
        }

        public static int OpusDecode(IntPtr decoder, int frameSize, Span<byte> pcm)
        {
            int len = 0;

            fixed (byte* pcmPtr = &pcm.GetPinnableReference())
            {
                len = OpusDecode(decoder, null, 0, pcmPtr, frameSize, 1);
            }

            if (len < 0)
            {
                OpusError error = (OpusError)len;
                throw new Exception($"Could not decode PCM data from Opus: {error} ({(int)error}).");
            }

            return len;
        }

        public static void OpusGetPacketMetrics(ReadOnlySpan<byte> opus, int samplingRate, out int channels,
            out int frames, out int samplesPerFrame, out int frameSize)
        {
            fixed (byte* opusPtr = &opus.GetPinnableReference())
            {
                frames = OpusGetPacketFrameCount(opusPtr, opus.Length);
                samplesPerFrame = OpusGetPacketSamplePerFrameCount(opusPtr, samplingRate);
                channels = OpusGetPacketChanelCount(opusPtr);
            }

            frameSize = frames * samplesPerFrame;
        }

        [SuppressMessage("Quality Assurance",
            "CA1806:OpusGetLastPacketDuration calls OpusDecoderControl but does not use the HRESULT or error code that the method returns. This could lead to unexpected behavior in error conditions or low-resource situations. Use the result in a conditional statement, assign the result to a variable, or pass it as an argument to another method.",
            Justification = "It's VoiceNext and I don't care - Lunar")]
        public static void OpusGetLastPacketDuration(IntPtr decoder, out int sampleCount)
        {
            OpusDecoderControl(decoder, OpusControl.GetLastPacketDuration, out sampleCount);
        }
    }
}