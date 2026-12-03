using System;
using System.Text;

namespace HPRemake.Simulation
{
    /// <summary>
    /// Little-endian byte writer for snapshots and network payloads (engine-free, no allocation per value).
    /// Floats are written as their IEEE bits, so a round trip is bit-exact.
    /// </summary>
    public sealed class ByteWriter
    {
        byte[] _buf;
        int _len;

        public ByteWriter(int capacity = 256) { _buf = new byte[Math.Max(16, capacity)]; }

        public int Length => _len;
        public byte[] Buffer => _buf;
        public void Clear() => _len = 0;

        void Ensure(int n)
        {
            if (_len + n <= _buf.Length) return;
            int cap = _buf.Length * 2;
            while (cap < _len + n) cap *= 2;
            Array.Resize(ref _buf, cap);
        }

        /// <summary>
        /// PERF round 2: makes room for <paramref name="n"/> more bytes at once; the Raw* writers below then skip the
        /// per-value capacity check (the caller must not write more than it reserved).
        /// </summary>
        public void Reserve(int n) => Ensure(n);
        public void RawU8(byte v) { _buf[_len++] = v; }
        public void RawU16(ushort v) { var b = _buf; int i = _len; b[i] = (byte)v; b[i + 1] = (byte)(v >> 8); _len = i + 2; }
        public void RawI32(int v) { var b = _buf; int i = _len; b[i] = (byte)v; b[i + 1] = (byte)(v >> 8); b[i + 2] = (byte)(v >> 16); b[i + 3] = (byte)(v >> 24); _len = i + 4; }
        public void RawF32(float v) => RawI32(BitConverter.SingleToInt32Bits(v));

        public void U8(byte v) { Ensure(1); _buf[_len++] = v; }
        public void Bool(bool v) => U8(v ? (byte)1 : (byte)0);
        public void U16(ushort v) { Ensure(2); _buf[_len++] = (byte)v; _buf[_len++] = (byte)(v >> 8); }
        public void I16(short v) => U16((ushort)v);
        public void I32(int v)
        {
            Ensure(4);
            _buf[_len++] = (byte)v; _buf[_len++] = (byte)(v >> 8); _buf[_len++] = (byte)(v >> 16); _buf[_len++] = (byte)(v >> 24);
        }
        public void F32(float v) => I32(BitConverter.SingleToInt32Bits(v));

        /// <summary>Unsigned LEB128.</summary>
        public void VarU(uint v)
        {
            while (v >= 0x80) { U8((byte)(v | 0x80)); v >>= 7; }
            U8((byte)v);
        }

        public void Bytes(byte[] src, int offset, int count)
        {
            Ensure(count);
            System.Buffer.BlockCopy(src, offset, _buf, _len, count);
            _len += count;
        }

        public void Str(string s)
        {
            if (s == null) { VarU(0); return; }
            var b = Encoding.UTF8.GetBytes(s);
            VarU((uint)b.Length + 1);
            Bytes(b, 0, b.Length);
        }

        public byte[] ToArray()
        {
            var a = new byte[_len];
            System.Buffer.BlockCopy(_buf, 0, a, 0, _len);
            return a;
        }
    }

    /// <summary>Reader matching <see cref="ByteWriter"/>; throws <see cref="FormatException"/> on truncated data.</summary>
    public sealed class ByteReader
    {
        readonly byte[] _buf;
        readonly int _end;
        int _pos;

        public ByteReader(byte[] buf) : this(buf, 0, buf.Length) { }
        public ByteReader(byte[] buf, int offset, int count) { _buf = buf; _pos = offset; _end = offset + count; }

        public int Position => _pos;
        public int Remaining => _end - _pos;

        void Need(int n) { if (_pos + n > _end) throw new FormatException("payload truncated"); }

        public byte U8() { Need(1); return _buf[_pos++]; }
        public bool Bool() => U8() != 0;
        public ushort U16() { Need(2); ushort v = (ushort)(_buf[_pos] | _buf[_pos + 1] << 8); _pos += 2; return v; }
        public short I16() => (short)U16();
        public int I32()
        {
            Need(4);
            int v = _buf[_pos] | _buf[_pos + 1] << 8 | _buf[_pos + 2] << 16 | _buf[_pos + 3] << 24;
            _pos += 4;
            return v;
        }
        public float F32() => BitConverter.Int32BitsToSingle(I32());

        public uint VarU()
        {
            uint v = 0;
            int shift = 0;
            while (true)
            {
                byte b = U8();
                v |= (uint)(b & 0x7f) << shift;
                if ((b & 0x80) == 0) return v;
                shift += 7;
                if (shift > 28) throw new FormatException("varint too long");
            }
        }

        public void Bytes(byte[] dst, int offset, int count)
        {
            Need(count);
            System.Buffer.BlockCopy(_buf, _pos, dst, offset, count);
            _pos += count;
        }

        public byte[] Bytes(int count)
        {
            var a = new byte[count];
            Bytes(a, 0, count);
            return a;
        }

        public string Str()
        {
            uint n = VarU();
            if (n == 0) return null;
            int len = (int)n - 1;
            Need(len);
            var s = Encoding.UTF8.GetString(_buf, _pos, len);
            _pos += len;
            return s;
        }
    }
}
