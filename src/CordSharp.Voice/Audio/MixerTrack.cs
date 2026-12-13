using System;
using System.Threading;

namespace CordSharp.Voice.Audio
{
    public enum TrackEndReason
    {
        /// <summary>The source ran out of audio</summary>
        Finished,

        /// <summary>Stop() was called or the mixer was cleared</summary>
        Stopped
    }

    public sealed class TrackEndedEventArgs : EventArgs
    {
        public TrackEndedEventArgs(TrackEndReason reason)
        {
            Reason = reason;
        }

        public TrackEndReason Reason { get; }
    }

    /// <summary>What a track produced for one mixer tick</summary>
    public enum TrackRead
    {
        /// <summary>The frame was filled</summary>
        Frame,

        /// <summary>No audio yet (buffering), the track keeps its place</summary>
        Waiting,

        /// <summary>No more audio, the track is removed</summary>
        End
    }

    /// <summary>
    ///     One source of audio in an <see cref="AudioMixer" />. Tracks are read by the voice send loop, one 20 ms frame
    ///     per tick, and must never block while doing so.
    /// </summary>
    public abstract class MixerTrack
    {
        private long framesPlayed;
        private float gain = 1f;
        private int finished;
        private volatile bool paused;

        // Gain applied in the previous frame, ramped towards the target to avoid clicks. Only used by the mixer thread.
        internal float AppliedGain = -1f;

        internal AudioMixer Mixer;

        /// <summary>Linear volume, 1 is unchanged. Changes are ramped over one frame.</summary>
        public float Gain
        {
            get => Volatile.Read(ref gain);
            set => Volatile.Write(ref gain, Math.Clamp(value, 0f, 4f));
        }

        /// <summary>A paused track is skipped by the mixer and keeps its position</summary>
        public bool Paused
        {
            get => paused;
            set
            {
                paused = value;
                if (!value)
                {
                    Mixer?.Wake();
                }
            }
        }

        /// <summary>
        ///     Lowered to <see cref="AudioMixer.DuckGain" /> while a track with <see cref="DucksOthers" /> plays, and to
        ///     <see cref="AudioMixer.SpeechDuckGain" /> while someone speaks (<see cref="AudioMixer.SpeechDucking" />)
        /// </summary>
        public bool Duckable { get; init; }

        /// <summary>Lowers <see cref="Duckable" /> tracks while this one plays (sound effects over music)</summary>
        public bool DucksOthers { get; init; }

        /// <summary>Frames this track has contributed to the mix</summary>
        public long FramesPlayed => Interlocked.Read(ref framesPlayed);

        /// <summary>How much of this track was sent; stands still while paused, buffering or reconnecting</summary>
        public TimeSpan Position => PcmFormat.FramesToTime(FramesPlayed);

        public bool IsFinished => Volatile.Read(ref finished) != 0;

        /// <summary>Raised once on the thread pool when the track ends or is stopped</summary>
        public event EventHandler<TrackEndedEventArgs> Ended;

        /// <summary>Removes the track from its mixer; Ended is raised with <see cref="TrackEndReason.Stopped" /></summary>
        public void Stop()
        {
            AudioMixer mixer = Mixer;
            if (mixer != null)
            {
                mixer.Remove(this);
            }
            else
            {
                Finish(TrackEndReason.Stopped);
            }
        }

        /// <summary>
        ///     Fills <paramref name="frame" /> (<see cref="PcmFormat.FrameShorts" /> interleaved samples). Called from the
        ///     send thread; must return quickly.
        /// </summary>
        protected internal abstract TrackRead ReadFrame(Span<short> frame);

        /// <summary>Releases the track's resources. Called once, after the last ReadFrame.</summary>
        protected virtual void OnFinished(TrackEndReason reason)
        {
        }

        internal void CountFrame()
        {
            Interlocked.Increment(ref framesPlayed);
        }

        internal bool Finish(TrackEndReason reason)
        {
            if (Interlocked.Exchange(ref finished, 1) != 0)
            {
                return false;
            }

            try
            {
                OnFinished(reason);
            }
            catch
            {
                // Releasing resources must not stop the send loop
            }

            EventHandler<TrackEndedEventArgs> handler = Ended;
            if (handler != null)
            {
                TrackEndedEventArgs args = new(reason);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        handler(this, args);
                    }
                    catch
                    {
                        // Handlers are bot code; one throwing must not take the process down
                    }
                });
            }

            return true;
        }
    }
}
