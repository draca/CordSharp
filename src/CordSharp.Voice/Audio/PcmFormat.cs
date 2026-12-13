using System;

namespace CordSharp.Voice.Audio
{
    /// <summary>
    ///     The one PCM format the voice client mixes and sends: 48 kHz, stereo, signed 16-bit little endian,
    ///     interleaved, in 20 ms frames.
    /// </summary>
    public static class PcmFormat
    {
        public const int SampleRate = 48000;
        public const int Channels = 2;
        public const int FrameMilliseconds = 20;

        /// <summary>Samples per channel in one frame</summary>
        public const int FrameSamplesPerChannel = SampleRate / 1000 * FrameMilliseconds;

        /// <summary>Interleaved 16-bit values in one frame (both channels)</summary>
        public const int FrameShorts = FrameSamplesPerChannel * Channels;

        public const int FrameBytes = FrameShorts * sizeof(short);

        public static TimeSpan FramesToTime(long frames)
        {
            return TimeSpan.FromMilliseconds(frames * FrameMilliseconds);
        }

        public static long TimeToFrames(TimeSpan time)
        {
            return (long)(time.TotalMilliseconds / FrameMilliseconds);
        }
    }
}
