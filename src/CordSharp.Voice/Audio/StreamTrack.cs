using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace CordSharp.Voice.Audio
{
    /// <summary>
    ///     Plays raw PCM (<see cref="PcmFormat" />) from a stream, normally a decoder's stdout. A reader thread keeps a
    ///     few seconds decoded ahead, so a slow decoder never stalls the send loop; the track waits for a short pre-roll
    ///     before its first frame so a freshly started decoder doesn't underrun at the start.
    /// </summary>
    public sealed class StreamTrack : MixerTrack
    {
        public const int DefaultBufferFrames = 150; // 3 s
        public const int DefaultPrerollFrames = 50; // 1 s
        private static readonly TimeSpan DefaultPrerollTimeout = TimeSpan.FromSeconds(1);

        private readonly BlockingCollection<byte[]> filled;
        private readonly BlockingCollection<byte[]> free;
        private readonly Action onFinished;
        private readonly int prerollFrames;
        private readonly long prerollDeadline;
        private readonly CancellationTokenSource readerCancel = new();
        private readonly Stream stream;
        private bool prerolled;
        private int underruns;

        /// <param name="stream">s16le 48 kHz stereo. Disposed when the track ends.</param>
        /// <param name="onFinished">Runs when the track ends or is stopped, e.g. to kill the decoder process</param>
        public StreamTrack(Stream stream, Action? onFinished = null, int bufferFrames = DefaultBufferFrames,
            int prerollFrames = DefaultPrerollFrames, TimeSpan? prerollTimeout = null)
        {
            ArgumentNullException.ThrowIfNull(stream);
            this.stream = stream;
            this.onFinished = onFinished;
            this.prerollFrames = Math.Clamp(prerollFrames, 0, bufferFrames);
            prerollDeadline = Stopwatch.GetTimestamp() +
                              (long)((prerollTimeout ?? DefaultPrerollTimeout).TotalSeconds * Stopwatch.Frequency);

            filled = new BlockingCollection<byte[]>(bufferFrames);
            free = new BlockingCollection<byte[]>(bufferFrames + 1);
            for (int i = 0; i < bufferFrames + 1; i++)
            {
                free.Add(new byte[PcmFormat.FrameBytes]);
            }

            new Thread(ReadLoop) { IsBackground = true, Name = "Voice track read-ahead", Priority = ThreadPriority.AboveNormal }
                .Start();
        }

        /// <summary>Frames decoded and waiting</summary>
        public int Buffered => filled.Count;

        /// <summary>Ticks where the track had started but no frame was ready</summary>
        public int Underruns => Volatile.Read(ref underruns);

        protected internal override TrackRead ReadFrame(Span<short> frame)
        {
            if (!prerolled)
            {
                if (filled.Count < prerollFrames && !filled.IsAddingCompleted &&
                    Stopwatch.GetTimestamp() < prerollDeadline)
                {
                    return TrackRead.Waiting;
                }

                prerolled = true;
            }

            if (filled.TryTake(out byte[] data))
            {
                MemoryMarshal.Cast<byte, short>(data.AsSpan()).CopyTo(frame);
                free.TryAdd(data);
                return TrackRead.Frame;
            }

            if (filled.IsCompleted)
            {
                return TrackRead.End;
            }

            Interlocked.Increment(ref underruns);
            return TrackRead.Waiting;
        }

        protected override void OnFinished(TrackEndReason reason)
        {
            readerCancel.Cancel();
            try
            {
                onFinished?.Invoke();
            }
            finally
            {
                try
                {
                    stream.Dispose();
                }
                catch
                {
                }
            }
        }

        private void ReadLoop()
        {
            CancellationToken token = readerCancel.Token;
            try
            {
                while (!token.IsCancellationRequested)
                {
                    byte[] frame = free.Take(token);
                    int total = 0;
                    while (total < frame.Length)
                    {
                        // Blocks until the decoder writes; killing the decoder ends this read
                        int read = stream.Read(frame, total, frame.Length - total);
                        if (read == 0)
                        {
                            break;
                        }

                        total += read;
                    }

                    if (total == 0)
                    {
                        break;
                    }

                    if (total < frame.Length)
                    {
                        Array.Clear(frame, total, frame.Length - total);
                    }

                    filled.Add(frame, token);
                    if (total < frame.Length)
                    {
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (IOException)
            {
                // A dead decoder pipe is just the end of the stream
            }
            finally
            {
                filled.CompleteAdding();
            }
        }
    }
}
