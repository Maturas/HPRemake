using System;
using System.Text;

namespace Unreal.Formats.Core
{
    /// <summary>
    /// Little-endian cursor over a byte array with the Unreal serialisation primitives
    /// (compact index, FString). Positions are absolute offsets into <see cref="Data"/>.
    /// </summary>
    public sealed class UReader
    {
        static readonly Encoding Latin1 = Encoding.GetEncoding(28591);

        public byte[] Data { get; }
        public int Position { get; set; }
        /// <summary>Exclusive end; reads past it throw. Defaults to the end of the data.</summary>
        public int Limit { get; set; }

        public UReader(byte[] data, int position = 0, int limit = -1)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            Position = position;
            Limit = limit < 0 ? data.Length : limit;
        }

        public int Remaining => Limit - Position;
        public bool AtEnd => Position >= Limit;

        void Need(int n)
        {
            if (n < 0 || Position + n > Limit)
                throw new UFormatException($"read of {n} bytes at 0x{Position:X} passes limit 0x{Limit:X}");
        }

        public byte U8() { Need(1); return Data[Position++]; }
        public sbyte I8() => unchecked((sbyte)U8());

        public ushort U16()
        {
            Need(2);
            ushort v = (ushort)(Data[Position] | (Data[Position + 1] << 8));
            Position += 2;
            return v;
        }

        public short I16() => unchecked((short)U16());

        public int I32()
        {
            Need(4);
            int v = Data[Position] | (Data[Position + 1] << 8) | (Data[Position + 2] << 16) | (Data[Position + 3] << 24);
            Position += 4;
            return v;
        }

        public uint U32() => unchecked((uint)I32());

        public long I64()
        {
            uint lo = U32();
            uint hi = U32();
            return (long)(((ulong)hi << 32) | lo);
        }

        public ulong U64() => unchecked((ulong)I64());

        public float F32() => BitConverter.Int32BitsToSingle(I32());

        public byte[] Bytes(int n)
        {
            Need(n);
            var b = new byte[n];
            Buffer.BlockCopy(Data, Position, b, 0, n);
            Position += n;
            return b;
        }

        public void Skip(int n) { Need(n); Position += n; }

        /// <summary>FCompactIndex: sign bit 0x80 and continue bit 0x40 in the first byte, then 7-bit groups.</summary>
        public int Index()
        {
            byte b0 = U8();
            int v = b0 & 0x3F;
            if ((b0 & 0x40) != 0)
            {
                int shift = 6;
                while (true)
                {
                    byte b = U8();
                    v |= (b & 0x7F) << shift;
                    shift += 7;
                    if ((b & 0x80) == 0 || shift > 27) break;
                }
            }
            return (b0 & 0x80) != 0 ? -v : v;
        }

        /// <summary>FString: compact length including the terminator; negative length = UTF-16.</summary>
        public string FString()
        {
            int n = Index();
            if (n == 0) return string.Empty;
            string s;
            if (n < 0)
            {
                int bytes = checked(-n * 2);
                Need(bytes);
                s = Encoding.Unicode.GetString(Data, Position, bytes);
                Position += bytes;
            }
            else
            {
                Need(n);
                s = Latin1.GetString(Data, Position, n);
                Position += n;
            }
            return s.TrimEnd('\0');
        }

        /// <summary>Null-terminated Latin-1 string (pre-v64 name tables).</summary>
        public string CString()
        {
            int start = Position;
            while (Position < Limit && Data[Position] != 0) Position++;
            string s = Latin1.GetString(Data, start, Position - start);
            if (Position < Limit) Position++;
            return s;
        }

        public UReader Fork(int position, int limit = -1) => new UReader(Data, position, limit < 0 ? Limit : limit);
    }

    public sealed class UFormatException : Exception
    {
        public UFormatException(string message) : base(message) { }
        public UFormatException(string message, Exception inner) : base(message, inner) { }
    }
}
