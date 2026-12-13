using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace CordSharp.Voice.Dave.Mls
{
    /// <summary>Thrown when an MLS structure cannot be decoded or fails validation.</summary>
    internal class MlsException(string message) : Exception(message);

    /// <summary>
    ///     Writer for the TLS presentation language as used by MLS (RFC 9420): big-endian integers and
    ///     variable-length vectors prefixed with a QUIC-style varint.
    /// </summary>
    internal sealed class TlsWriter
    {
        private readonly MemoryStream _stream = new();

        public void U8(byte value)
        {
            _stream.WriteByte(value);
        }

        public void U16(ushort value)
        {
            Span<byte> b = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(b, value);
            _stream.Write(b);
        }

        public void U32(uint value)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, value);
            _stream.Write(b);
        }

        public void U64(ulong value)
        {
            Span<byte> b = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(b, value);
            _stream.Write(b);
        }

        public void Bool(bool value)
        {
            U8(value ? (byte)1 : (byte)0);
        }

        public void Raw(ReadOnlySpan<byte> data)
        {
            _stream.Write(data);
        }

        public void Varint(ulong value)
        {
            if (value <= 0x3f)
            {
                U8((byte)value);
            }
            else if (value <= 0x3fff)
            {
                U16((ushort)(0x4000 | value));
            }
            else if (value <= 0x3fffffff)
            {
                U32((uint)(0x80000000 | value));
            }
            else
            {
                throw new MlsException("Varint value exceeds maximum size");
            }
        }

        /// <summary>Writes an opaque&lt;V&gt; byte vector.</summary>
        public void Opaque(ReadOnlySpan<byte> data)
        {
            Varint((ulong)data.Length);
            Raw(data);
        }

        /// <summary>Writes a vector whose elements are produced by <paramref name="body" />.</summary>
        public void Vector(Action<TlsWriter> body)
        {
            TlsWriter inner = new();
            body(inner);
            Opaque(inner.ToArray());
        }

        public void Vector<T>(IEnumerable<T> items, Action<TlsWriter, T> write)
        {
            Vector(w =>
            {
                foreach (T item in items)
                {
                    write(w, item);
                }
            });
        }

        public void Optional<T>(T? value, Action<TlsWriter, T> write) where T : class
        {
            if (value is null)
            {
                U8(0);
                return;
            }

            U8(1);
            write(this, value);
        }

        public byte[] ToArray()
        {
            return _stream.ToArray();
        }

        public static byte[] Marshal(Action<TlsWriter> body)
        {
            TlsWriter w = new();
            body(w);
            return w.ToArray();
        }
    }

    /// <summary>Reader for the TLS presentation language as used by MLS.</summary>
    internal sealed class TlsReader
    {
        private readonly byte[] _buffer;
        private readonly int _end;
        private int _pos;

        public TlsReader(byte[] buffer) : this(buffer, 0, buffer.Length)
        {
        }

        private TlsReader(byte[] buffer, int start, int end)
        {
            _buffer = buffer;
            _pos = start;
            _end = end;
        }

        public bool IsEmpty => _pos >= _end;

        private ReadOnlySpan<byte> Take(int count)
        {
            if (count < 0 || _end - _pos < count)
            {
                throw new MlsException("Attempt to read past end of buffer");
            }

            ReadOnlySpan<byte> span = _buffer.AsSpan(_pos, count);
            _pos += count;
            return span;
        }

        public byte U8()
        {
            return Take(1)[0];
        }

        public ushort U16()
        {
            return BinaryPrimitives.ReadUInt16BigEndian(Take(2));
        }

        public uint U32()
        {
            return BinaryPrimitives.ReadUInt32BigEndian(Take(4));
        }

        public ulong U64()
        {
            return BinaryPrimitives.ReadUInt64BigEndian(Take(8));
        }

        public bool Bool()
        {
            byte v = U8();
            if ((v & 0xFE) != 0)
            {
                throw new MlsException("Malformed boolean");
            }

            return v == 1;
        }

        public ulong Varint()
        {
            if (IsEmpty)
            {
                throw new MlsException("Attempt to read varint from empty buffer");
            }

            int logSize = _buffer[_pos] >> 6;
            switch (logSize)
            {
                case 0:
                    return U8();
                case 1:
                {
                    ulong v = U16() ^ 0x4000u;
                    if (v <= 0x3f)
                    {
                        throw new MlsException("Non-minimal varint");
                    }

                    return v;
                }
                case 2:
                {
                    ulong v = U32() ^ 0x80000000u;
                    if (v <= 0x3fff)
                    {
                        throw new MlsException("Non-minimal varint");
                    }

                    return v;
                }
                default:
                    throw new MlsException("Malformed varint header");
            }
        }

        public byte[] Opaque()
        {
            ulong length = Varint();
            if (length > (ulong)(_end - _pos))
            {
                throw new MlsException("Vector is longer than remaining data");
            }

            return Take((int)length).ToArray();
        }

        public byte[] Raw(int count)
        {
            return Take(count).ToArray();
        }

        public List<T> Vector<T>(Func<TlsReader, T> read)
        {
            ulong length = Varint();
            if (length > (ulong)(_end - _pos))
            {
                throw new MlsException("Vector is longer than remaining data");
            }

            TlsReader inner = new(_buffer, _pos, _pos + (int)length);
            _pos += (int)length;

            List<T> result = [];
            while (!inner.IsEmpty)
            {
                result.Add(read(inner));
            }

            return result;
        }

        public T? Optional<T>(Func<TlsReader, T> read) where T : class
        {
            byte present = U8();
            return present switch
            {
                0 => null,
                1 => read(this),
                _ => throw new MlsException("Malformed optional")
            };
        }
    }

    internal static class Bytes
    {
        public static bool Eq(byte[]? a, byte[]? b)
        {
            if (a is null || b is null)
            {
                return a is null && b is null;
            }

            return a.AsSpan().SequenceEqual(b);
        }

        public static byte[] Concat(params byte[][] parts)
        {
            int length = 0;
            foreach (byte[] p in parts)
            {
                length += p.Length;
            }

            byte[] result = new byte[length];
            int offset = 0;
            foreach (byte[] p in parts)
            {
                p.CopyTo(result, offset);
                offset += p.Length;
            }

            return result;
        }

        public static int Compare(byte[] a, byte[] b)
        {
            return a.AsSpan().SequenceCompareTo(b);
        }
    }

    /// <summary>Equality comparer so byte arrays can be used as dictionary/set keys.</summary>
    internal sealed class ByteArrayComparer : IEqualityComparer<byte[]>
    {
        public static readonly ByteArrayComparer Instance = new();

        public bool Equals(byte[]? x, byte[]? y)
        {
            return Bytes.Eq(x, y);
        }

        public int GetHashCode(byte[] obj)
        {
            HashCode h = new();
            h.AddBytes(obj);
            return h.ToHashCode();
        }
    }
}
