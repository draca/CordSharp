using System;
using System.Linq;
using CordSharp.Voice.Opus;
using Xunit;

namespace CordSharp.Tests.Voice;

public class OpusFrameDecoderTests
{
    private const int FrameSamples = 960; // 20 ms at 48 kHz

    /// <summary>One 20 ms frame of a 440 Hz stereo sine, frame n continues where n-1 stopped</summary>
    private static byte[] SineFrame(int n)
    {
        byte[] pcm = new byte[FrameSamples * 2 * 2];
        for (int i = 0; i < FrameSamples; i++)
        {
            short value = (short)(Math.Sin(2 * Math.PI * 440 * (n * FrameSamples + i) / 48000.0) * 8000);
            for (int c = 0; c < 2; c++)
            {
                BitConverter.TryWriteBytes(pcm.AsSpan((i * 2 + c) * 2), value);
            }
        }

        return pcm;
    }

    [Fact]
    public void Decodes_what_the_encoder_sent_and_conceals_a_loss()
    {
        using CordSharp.Voice.Opus.Opus encoder = new(AudioFormat.Default);
        using OpusFrameDecoder decoder = new();
        short[] pcm = new short[FrameSamples * 2];
        double lastRms = 0;

        for (int n = 0; n < 10; n++)
        {
            byte[] input = SineFrame(n);
            Span<byte> opus = new byte[input.Length];
            encoder.Encode(input, ref opus);

            Assert.Equal(FrameSamples, decoder.Decode(opus, pcm));
            lastRms = Math.Sqrt(pcm.Average(x => (double)x * x));
        }

        // The sine's RMS is 8000 / sqrt(2), lossy coding stays close
        Assert.InRange(lastRms, 4500, 7000);

        Assert.Equal(FrameSamples, decoder.Conceal(pcm));
        Assert.Contains(pcm, x => x != 0);
    }
}
