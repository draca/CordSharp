using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace CordSharp.Gateway
{
    /// <summary>
    ///     Decodes the gateway's zlib-stream transport compression. The whole connection is one zlib stream; every
    ///     payload ends with a sync flush (00 00 FF FF), and one payload may be split over several websocket
    ///     messages. Make a new decoder for every connection.
    /// </summary>
    internal sealed class ZlibStreamDecoder : IDisposable
    {
        private static readonly byte[] SyncFlush = { 0x00, 0x00, 0xFF, 0xFF };

        private readonly FeedStream feed = new();
        private readonly MemoryStream pending = new();
        private readonly ZLibStream zlib;

        public ZlibStreamDecoder()
        {
            zlib = new ZLibStream(feed, CompressionMode.Decompress, true);
        }

        public void Dispose()
        {
            zlib.Dispose();
        }

        /// <summary>Adds received bytes. Returns the payload once it is complete, null while more is needed.</summary>
        public string Decode(byte[] data)
        {
            pending.Write(data, 0, data.Length);
            if (pending.Length < 4 || !EndsWithSyncFlush(pending))
            {
                return null;
            }

            feed.Push(pending.ToArray());
            pending.SetLength(0);

            using MemoryStream output = new();
            byte[] buffer = new byte[16 * 1024];
            int read;
            while ((read = zlib.Read(buffer, 0, buffer.Length)) > 0)
            {
                output.Write(buffer, 0, read);
            }

            return Encoding.UTF8.GetString(output.GetBuffer(), 0, (int)output.Length);
        }

        private static bool EndsWithSyncFlush(MemoryStream stream)
        {
            byte[] buffer = stream.GetBuffer();
            long length = stream.Length;
            for (int i = 0; i < 4; i++)
            {
                if (buffer[length - 4 + i] != SyncFlush[i])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A stream that hands out the bytes pushed into it and reports "no more data" when empty</summary>
        private sealed class FeedStream : Stream
        {
            private byte[] current = Array.Empty<byte>();
            private int position;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();

            public override long Position
            {
                get => throw new NotSupportedException();
                set => throw new NotSupportedException();
            }

            public void Push(byte[] data)
            {
                current = data;
                position = 0;
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                int n = Math.Min(count, current.Length - position);
                Array.Copy(current, position, buffer, offset, n);
                position += n;
                return n;
            }

            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                throw new NotSupportedException();
            }

            public override void SetLength(long value)
            {
                throw new NotSupportedException();
            }

            public override void Write(byte[] buffer, int offset, int count)
            {
                throw new NotSupportedException();
            }
        }
    }
}
