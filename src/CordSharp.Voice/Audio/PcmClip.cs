using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;

namespace CordSharp.Voice.Audio
{
    /// <summary>
    ///     A short sound held decoded in memory (<see cref="PcmFormat" />). Playing one needs no decoder process, so it
    ///     starts on the next mixer tick: the base for a soundboard. Immutable, can be played many times at once.
    /// </summary>
    public sealed class PcmClip
    {
        public PcmClip(short[] samples, string? name = null)
        {
            ArgumentNullException.ThrowIfNull(samples);
            Samples = samples;
            Name = name;
        }

        /// <summary>Interleaved stereo samples</summary>
        public short[] Samples { get; }

        public string Name { get; }

        public TimeSpan Duration =>
            TimeSpan.FromSeconds((double)Samples.Length / PcmFormat.Channels / PcmFormat.SampleRate);

        public long SizeBytes => Samples.LongLength * sizeof(short);

        /// <summary>From raw s16le 48 kHz stereo bytes</summary>
        public static PcmClip FromBytes(ReadOnlySpan<byte> pcm, string? name = null)
        {
            int usable = pcm.Length - pcm.Length % (sizeof(short) * PcmFormat.Channels);
            return new PcmClip(MemoryMarshal.Cast<byte, short>(pcm[..usable]).ToArray(), name);
        }
    }

    /// <summary>Plays a <see cref="PcmClip" /> once. Ducks music by default.</summary>
    public sealed class PcmClipTrack : MixerTrack
    {
        private readonly PcmClip clip;
        private int offset;

        public PcmClipTrack(PcmClip clip)
        {
            ArgumentNullException.ThrowIfNull(clip);
            this.clip = clip;
            DucksOthers = true;
        }

        public PcmClip Clip => clip;

        protected internal override TrackRead ReadFrame(Span<short> frame)
        {
            int remaining = clip.Samples.Length - offset;
            if (remaining <= 0)
            {
                return TrackRead.End;
            }

            int count = Math.Min(remaining, frame.Length);
            clip.Samples.AsSpan(offset, count).CopyTo(frame);
            if (count < frame.Length)
            {
                frame[count..].Clear();
            }

            offset += count;
            return TrackRead.Frame;
        }
    }

    /// <summary>
    ///     A track that code writes PCM into while it plays (generated audio, text to speech, relaying). Writes are
    ///     buffered up to <see cref="MaxBufferedFrames" />; older audio is dropped beyond that so latency stays bounded.
    ///     The track waits (silently) when it runs dry and ends once <see cref="Complete" /> was called and it is empty.
    /// </summary>
    public sealed class PcmPushTrack : MixerTrack
    {
        private readonly ConcurrentQueue<short[]> frames = new();
        private readonly object writeLock = new();
        private short[] partial;
        private int partialCount;
        private volatile bool completed;
        private int buffered;
        private long dropped;

        public int MaxBufferedFrames { get; init; } = 250; // 5 s

        public int BufferedFrames => Volatile.Read(ref buffered);

        public long DroppedFrames => Interlocked.Read(ref dropped);

        /// <summary>Appends interleaved stereo samples. Thread safe.</summary>
        public void Write(ReadOnlySpan<short> samples)
        {
            if (completed)
            {
                throw new InvalidOperationException("The track was completed");
            }

            lock (writeLock)
            {
                while (!samples.IsEmpty)
                {
                    partial ??= new short[PcmFormat.FrameShorts];
                    int count = Math.Min(samples.Length, partial.Length - partialCount);
                    samples[..count].CopyTo(partial.AsSpan(partialCount));
                    partialCount += count;
                    samples = samples[count..];

                    if (partialCount == partial.Length)
                    {
                        Enqueue(partial);
                        partial = null;
                        partialCount = 0;
                    }
                }
            }
        }

        /// <summary>No more writes: the track ends after the buffered audio</summary>
        public void Complete()
        {
            lock (writeLock)
            {
                if (partial != null && partialCount > 0)
                {
                    partial.AsSpan(partialCount).Clear();
                    Enqueue(partial);
                    partial = null;
                    partialCount = 0;
                }

                completed = true;
            }

            Mixer?.Wake();
        }

        private void Enqueue(short[] frame)
        {
            frames.Enqueue(frame);
            if (Interlocked.Increment(ref buffered) > MaxBufferedFrames && frames.TryDequeue(out _))
            {
                Interlocked.Decrement(ref buffered);
                Interlocked.Increment(ref dropped);
            }

            Mixer?.Wake();
        }

        protected internal override TrackRead ReadFrame(Span<short> frame)
        {
            // Read completed before dequeuing: a last frame enqueued by Complete() is then still seen
            bool wasCompleted = completed;
            if (frames.TryDequeue(out short[] data))
            {
                Interlocked.Decrement(ref buffered);
                data.CopyTo(frame);
                return TrackRead.Frame;
            }

            return wasCompleted ? TrackRead.End : TrackRead.Waiting;
        }
    }
}
