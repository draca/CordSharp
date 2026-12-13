using System;
using System.Runtime.InteropServices;

namespace CordSharp.Voice.Opus
{
    /// <summary>
    ///     Decodes one stream's Opus frames (e.g. one speaker's received voice) to 16-bit 48 kHz stereo PCM. Keeps the
    ///     stream's decoder state, so use one per stream and from one thread at a time.
    /// </summary>
    public sealed class OpusFrameDecoder : IDisposable
    {
        private IntPtr decoder;

        public OpusFrameDecoder()
        {
            decoder = Interop.OpusCreateDecoder(AudioFormat.Default);
        }

        public void Dispose()
        {
            if (decoder != IntPtr.Zero)
            {
                Interop.OpusDestroyDecoder(decoder);
                decoder = IntPtr.Zero;
            }
        }

        /// <summary>Decodes a frame into <paramref name="pcm" /> (interleaved stereo). Returns samples per channel.</summary>
        public int Decode(ReadOnlySpan<byte> opus, Span<short> pcm)
        {
            ObjectDisposedException.ThrowIf(decoder == IntPtr.Zero, this);
            return Interop.OpusDecode(decoder, opus, pcm.Length / 2, MemoryMarshal.AsBytes(pcm), false);
        }

        /// <summary>Fills <paramref name="pcm" /> with the decoder's guess for a lost frame of that length</summary>
        public int Conceal(Span<short> pcm)
        {
            ObjectDisposedException.ThrowIf(decoder == IntPtr.Zero, this);
            return Interop.OpusDecode(decoder, pcm.Length / 2, MemoryMarshal.AsBytes(pcm));
        }
    }
}
