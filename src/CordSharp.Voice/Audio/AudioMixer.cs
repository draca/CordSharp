using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace CordSharp.Voice.Audio
{
    /// <summary>What the mixer produced for one tick</summary>
    public enum MixResult
    {
        /// <summary>The frame holds audio</summary>
        Audio,

        /// <summary>Tracks are playing but none had audio this tick (buffering); the frame is silence</summary>
        Silence,

        /// <summary>Nothing to play</summary>
        Idle
    }

    /// <summary>
    ///     Mixes any number of tracks into the 20 ms frames the voice client sends. Adding a track is picked up on the
    ///     next tick (at most one frame later, immediately when the sender was idle), so sound effects start with low
    ///     latency while music keeps playing underneath.
    ///     A mixer can outlive voice connections: while nothing reads it (reconnecting) tracks keep their position.
    /// </summary>
    public sealed class AudioMixer
    {
        // Ducking ramps: down fast so the effect is heard right away, up slowly so the music comes back smoothly
        private const float DuckAttackPerFrame = 0.5f;
        private const float DuckReleasePerFrame = 0.05f;

        private readonly object sync = new();
        private readonly AutoResetEvent wake = new(false);
        private readonly float[] mix = new float[PcmFormat.FrameShorts];
        private readonly short[] scratch = new short[PcmFormat.FrameShorts];

        private float duckLevel = 1f;
        private float duckGain = 0.3f;
        private float speechDuckGain = 0.3f;
        private bool speechDucking;
        private object reader;
        private MixerTrack[] tracks = [];

        /// <summary>Gain of duckable tracks while a ducking track plays</summary>
        public float DuckGain
        {
            get => Volatile.Read(ref duckGain);
            set => Volatile.Write(ref duckGain, Math.Clamp(value, 0f, 1f));
        }

        /// <summary>Gain of duckable tracks while <see cref="SpeechDucking" /> is on</summary>
        public float SpeechDuckGain
        {
            get => Volatile.Read(ref speechDuckGain);
            set => Volatile.Write(ref speechDuckGain, Math.Clamp(value, 0f, 1f));
        }

        /// <summary>Someone in the channel is speaking: duckable tracks are lowered to <see cref="SpeechDuckGain" /></summary>
        public bool SpeechDucking
        {
            get => Volatile.Read(ref speechDucking);
            set => Volatile.Write(ref speechDucking, value);
        }

        /// <summary>Master volume for everything in the mixer</summary>
        public float MasterGain { get; set; } = 1f;

        public IReadOnlyList<MixerTrack> Tracks => Volatile.Read(ref tracks);

        /// <summary>True while any track is not paused, i.e. there is something to send</summary>
        public bool IsActive
        {
            get
            {
                foreach (MixerTrack track in Volatile.Read(ref tracks))
                {
                    if (!track.Paused)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>Set when a track is added or unpaused, so an idle sender starts right away</summary>
        public WaitHandle WakeHandle => wake;

        public T Add<T>(T track) where T : MixerTrack
        {
            ArgumentNullException.ThrowIfNull(track);
            lock (sync)
            {
                if (track.Mixer != null || track.IsFinished)
                {
                    throw new InvalidOperationException("The track was already added to a mixer");
                }

                track.Mixer = this;
                MixerTrack[] next = new MixerTrack[tracks.Length + 1];
                tracks.CopyTo(next, 0);
                next[^1] = track;
                Volatile.Write(ref tracks, next);
            }

            Wake();
            return track;
        }

        /// <summary>Stops and removes a track. False when it was not in this mixer (anymore).</summary>
        public bool Remove(MixerTrack track)
        {
            return Remove(track, TrackEndReason.Stopped);
        }

        /// <summary>Stops every track</summary>
        public void Clear()
        {
            MixerTrack[] old;
            lock (sync)
            {
                old = tracks;
                Volatile.Write(ref tracks, []);
            }

            foreach (MixerTrack track in old)
            {
                track.Finish(TrackEndReason.Stopped);
            }
        }

        internal void Wake()
        {
            wake.Set();
        }

        /// <summary>
        ///     Claims the mixer for a send loop. Only the current reader gets audio from <see cref="ReadFrame" />, so a
        ///     voice client that is being replaced can't eat frames meant for the new one.
        /// </summary>
        public void Attach(object newReader)
        {
            Volatile.Write(ref reader, newReader);
            Wake();
        }

        public void Detach(object oldReader)
        {
            Interlocked.CompareExchange(ref reader, null, oldReader);
        }

        /// <summary>
        ///     Mixes the next frame into <paramref name="output" /> (<see cref="PcmFormat.FrameBytes" /> of s16le).
        ///     Only the attached reader may call this, from one thread.
        /// </summary>
        public MixResult ReadFrame(Span<byte> output, object caller)
        {
            Span<short> outSamples = MemoryMarshal.Cast<byte, short>(output[..PcmFormat.FrameBytes]);
            if (!ReferenceEquals(Volatile.Read(ref reader), caller))
            {
                outSamples.Clear();
                return MixResult.Idle;
            }

            MixerTrack[] current = Volatile.Read(ref tracks);
            bool anyPlaying = false;
            bool ducking = false;
            foreach (MixerTrack track in current)
            {
                if (!track.Paused)
                {
                    anyPlaying = true;
                    ducking |= track.DucksOthers;
                }
            }

            if (!anyPlaying)
            {
                outSamples.Clear();
                duckLevel = 1f;
                return MixResult.Idle;
            }

            float duckTarget = ducking ? DuckGain : 1f;
            if (SpeechDucking)
            {
                duckTarget = Math.Min(duckTarget, SpeechDuckGain);
            }

            float duckStart = duckLevel;
            duckLevel = duckTarget < duckLevel
                ? Math.Max(duckTarget, duckLevel - DuckAttackPerFrame)
                : Math.Min(duckTarget, duckLevel + DuckReleasePerFrame);

            Array.Clear(mix);
            bool produced = false;
            List<MixerTrack> ended = null;
            float master = MasterGain;

            foreach (MixerTrack track in current)
            {
                if (track.Paused || track.IsFinished)
                {
                    continue;
                }

                TrackRead read;
                try
                {
                    read = track.ReadFrame(scratch);
                }
                catch
                {
                    read = TrackRead.End;
                }

                if (read == TrackRead.End)
                {
                    (ended ??= new List<MixerTrack>()).Add(track);
                    continue;
                }

                if (read == TrackRead.Waiting)
                {
                    continue;
                }

                produced = true;
                track.CountFrame();

                float target = track.Gain * master;
                float start = track.AppliedGain < 0 ? target : track.AppliedGain;
                float duckFrom = track.Duckable ? duckStart : 1f;
                float duckTo = track.Duckable ? duckLevel : 1f;
                track.AppliedGain = target;

                float from = start * duckFrom;
                float to = target * duckTo;
                Accumulate(scratch, from, to);
            }

            if (ended != null)
            {
                foreach (MixerTrack track in ended)
                {
                    Remove(track, TrackEndReason.Finished);
                }
            }

            if (!produced)
            {
                outSamples.Clear();
                return MixResult.Silence;
            }

            for (int i = 0; i < outSamples.Length; i++)
            {
                float value = mix[i];
                outSamples[i] = value >= short.MaxValue ? short.MaxValue
                    : value <= short.MinValue ? short.MinValue
                    : (short)value;
            }

            return MixResult.Audio;
        }

        private void Accumulate(ReadOnlySpan<short> source, float fromGain, float toGain)
        {
            if (fromGain == toGain)
            {
                if (fromGain == 0f)
                {
                    return;
                }

                for (int i = 0; i < mix.Length; i++)
                {
                    mix[i] += source[i] * fromGain;
                }

                return;
            }

            // Linear ramp per sample pair so left and right get the same gain
            float step = (toGain - fromGain) / PcmFormat.FrameSamplesPerChannel;
            float g = fromGain;
            for (int i = 0; i < mix.Length; i += PcmFormat.Channels)
            {
                mix[i] += source[i] * g;
                mix[i + 1] += source[i + 1] * g;
                g += step;
            }
        }

        private bool Remove(MixerTrack track, TrackEndReason reason)
        {
            bool removed = false;
            lock (sync)
            {
                int index = Array.IndexOf(tracks, track);
                if (index >= 0)
                {
                    MixerTrack[] next = new MixerTrack[tracks.Length - 1];
                    Array.Copy(tracks, 0, next, 0, index);
                    Array.Copy(tracks, index + 1, next, index, tracks.Length - index - 1);
                    Volatile.Write(ref tracks, next);
                    removed = true;
                }
            }

            // Finish outside the lock: it releases resources (kills a decoder process)
            track.Finish(reason);
            return removed;
        }
    }
}
