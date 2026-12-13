using System.Runtime.InteropServices;
using CordSharp.Voice.Audio;

namespace CordSharp.Tests.Voice;

public class AudioMixerTests
{
    private static readonly object Reader = new();

    private static PcmClip Constant(short value, int frames)
    {
        short[] samples = new short[PcmFormat.FrameShorts * frames];
        Array.Fill(samples, value);
        return new PcmClip(samples);
    }

    private static (MixResult result, short[] samples) Read(AudioMixer mixer, object? reader = null)
    {
        byte[] frame = new byte[PcmFormat.FrameBytes];
        MixResult result = mixer.ReadFrame(frame, reader ?? Reader);
        return (result, MemoryMarshal.Cast<byte, short>(frame).ToArray());
    }

    private static AudioMixer Attached()
    {
        AudioMixer mixer = new();
        mixer.Attach(Reader);
        return mixer;
    }

    [Fact]
    public void EmptyMixerIsIdleAndSilent()
    {
        (MixResult result, short[] samples) = Read(Attached());
        Assert.Equal(MixResult.Idle, result);
        Assert.All(samples, s => Assert.Equal(0, s));
    }

    [Fact]
    public void OnlyTheAttachedReaderGetsAudio()
    {
        AudioMixer mixer = Attached();
        PcmClipTrack track = mixer.Add(new PcmClipTrack(Constant(1000, 2)));

        Assert.Equal(MixResult.Idle, Read(mixer, new object()).result);
        Assert.Equal(0, track.FramesPlayed); // a stale reader must not consume frames

        Assert.Equal(MixResult.Audio, Read(mixer).result);
        Assert.Equal(1, track.FramesPlayed);
    }

    [Fact]
    public async Task ClipPlaysThenEndsWithFinished()
    {
        AudioMixer mixer = Attached();
        PcmClipTrack track = new(Constant(1000, 2)) { DucksOthers = false };
        TaskCompletionSource<TrackEndReason> ended = new();
        track.Ended += (_, e) => ended.TrySetResult(e.Reason);
        mixer.Add(track);

        Assert.Equal(1000, Read(mixer).samples[0]);
        Assert.Equal(1000, Read(mixer).samples[^1]);
        Assert.Equal(MixResult.Silence, Read(mixer).result); // the tick that finds the end
        Assert.Equal(TrackEndReason.Finished, await ended.Task.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.Empty(mixer.Tracks);
        Assert.Equal(MixResult.Idle, Read(mixer).result);
    }

    [Fact]
    public void TracksAreSummedAndClipped()
    {
        AudioMixer mixer = Attached();
        mixer.Add(new PcmClipTrack(Constant(20000, 1)) { DucksOthers = false });
        mixer.Add(new PcmClipTrack(Constant(20000, 1)) { DucksOthers = false });

        Assert.All(Read(mixer).samples, s => Assert.Equal(short.MaxValue, s));
    }

    [Fact]
    public void PausedTrackKeepsItsPosition()
    {
        AudioMixer mixer = Attached();
        PcmClipTrack track = mixer.Add(new PcmClipTrack(Constant(1000, 3)));
        Read(mixer);
        track.Paused = true;

        Assert.Equal(MixResult.Idle, Read(mixer).result);
        Assert.Equal(1, track.FramesPlayed);

        track.Paused = false;
        Assert.Equal(MixResult.Audio, Read(mixer).result);
        Assert.Equal(2, track.FramesPlayed);
    }

    [Fact]
    public void GainChangeIsRampedAcrossTheFrame()
    {
        AudioMixer mixer = Attached();
        PcmClipTrack track = mixer.Add(new PcmClipTrack(Constant(10000, 3)) { DucksOthers = false });
        Assert.Equal(10000, Read(mixer).samples[0]);

        track.Gain = 0.5f;
        short[] ramp = Read(mixer).samples;
        Assert.Equal(10000, ramp[0]);
        Assert.InRange(ramp[^1], 5000, 5100);
        Assert.Equal(ramp[0], ramp[1]); // left and right get the same gain

        Assert.All(Read(mixer).samples, s => Assert.Equal(5000, s));
    }

    [Fact]
    public void EffectDucksMusic()
    {
        AudioMixer mixer = Attached();
        mixer.DuckGain = 0.5f;
        mixer.Add(new PcmClipTrack(Constant(10000, 50)) { DucksOthers = false, Duckable = true });
        mixer.Add(new PcmClipTrack(Constant(0, 10))); // silent effect, ducks by default

        for (int i = 0; i < 3; i++)
        {
            Read(mixer);
        }

        Assert.All(Read(mixer).samples, s => Assert.Equal(5000, s));
    }

    [Fact]
    public void SpeechDucksMusicAndReleasesWhenItEnds()
    {
        AudioMixer mixer = Attached();
        mixer.SpeechDuckGain = 0.25f;
        mixer.Add(new PcmClipTrack(Constant(10000, 100)) { DucksOthers = false, Duckable = true });

        mixer.SpeechDucking = true;
        for (int i = 0; i < 3; i++)
        {
            Read(mixer);
        }

        Assert.All(Read(mixer).samples, s => Assert.Equal(2500, s));

        mixer.SpeechDucking = false;
        for (int i = 0; i < 20; i++)
        {
            Read(mixer);
        }

        Assert.All(Read(mixer).samples, s => Assert.Equal(10000, s));
    }

    [Fact]
    public void SpeechDuckingUsesTheLowerOfBothGains()
    {
        AudioMixer mixer = Attached();
        mixer.DuckGain = 0.5f;
        mixer.SpeechDuckGain = 0.8f;
        mixer.SpeechDucking = true;
        mixer.Add(new PcmClipTrack(Constant(10000, 50)) { DucksOthers = false, Duckable = true });
        mixer.Add(new PcmClipTrack(Constant(0, 10))); // silent effect, ducks by default

        for (int i = 0; i < 3; i++)
        {
            Read(mixer);
        }

        Assert.All(Read(mixer).samples, s => Assert.Equal(5000, s));
    }

    [Fact]
    public async Task StopRaisesStoppedAndRemoves()
    {
        AudioMixer mixer = Attached();
        PcmClipTrack track = mixer.Add(new PcmClipTrack(Constant(1, 10)));
        TaskCompletionSource<TrackEndReason> ended = new();
        track.Ended += (_, e) => ended.TrySetResult(e.Reason);

        track.Stop();

        Assert.Equal(TrackEndReason.Stopped, await ended.Task.WaitAsync(TimeSpan.FromSeconds(1)));
        Assert.True(track.IsFinished);
        Assert.Empty(mixer.Tracks);
    }

    [Fact]
    public void StreamTrackWaitsForPrerollThenPlaysToTheEnd()
    {
        byte[] pcm = new byte[PcmFormat.FrameBytes * 3];
        MemoryMarshal.Cast<byte, short>(pcm.AsSpan()).Fill(7);
        bool released = false;
        AudioMixer mixer = Attached();
        StreamTrack track = mixer.Add(new StreamTrack(new MemoryStream(pcm), () => released = true,
            prerollFrames: 3, prerollTimeout: TimeSpan.FromSeconds(5)));

        SpinWait.SpinUntil(() => track.Buffered == 3, 2000);
        for (int i = 0; i < 3; i++)
        {
            (MixResult result, short[] samples) = Read(mixer);
            Assert.Equal(MixResult.Audio, result);
            Assert.Equal(7, samples[0]);
        }

        Read(mixer);
        Assert.True(track.IsFinished);
        Assert.True(released);
        Assert.Equal(TimeSpan.FromMilliseconds(60), track.Position);
    }

    [Fact]
    public void PushTrackPlaysWritesAndEndsAfterComplete()
    {
        AudioMixer mixer = Attached();
        PcmPushTrack track = mixer.Add(new PcmPushTrack());

        Assert.Equal(MixResult.Silence, Read(mixer).result); // nothing written yet

        short[] half = new short[PcmFormat.FrameShorts / 2];
        Array.Fill(half, (short)3);
        track.Write(half);
        Assert.Equal(MixResult.Silence, Read(mixer).result); // a partial frame isn't played
        track.Write(half);
        Assert.Equal(3, Read(mixer).samples[^1]);

        track.Write(half);
        track.Complete(); // the partial frame is padded and played
        short[] last = Read(mixer).samples;
        Assert.Equal(3, last[0]);
        Assert.Equal(0, last[^1]);

        Read(mixer);
        Assert.True(track.IsFinished);
    }
}
