using System;
using System.Text;

namespace Psx.Formats
{
    /// <summary>Little-endian helpers over byte arrays (PS1 data is little-endian).</summary>
    public static class Bin
    {
        public static uint U32(byte[] d, int p) => BitConverter.ToUInt32(d, p);
        public static int S32(byte[] d, int p) => BitConverter.ToInt32(d, p);
        public static ushort U16(byte[] d, int p) => BitConverter.ToUInt16(d, p);
        public static short S16(byte[] d, int p) => BitConverter.ToInt16(d, p);

        /// <summary>ISO-8859-1 string of at most <paramref name="max"/> bytes, cut at the first NUL.</summary>
        public static string Latin1(byte[] d, int p, int max)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < max && p + i < d.Length && d[p + i] != 0; i++) sb.Append((char)d[p + i]);
            return sb.ToString();
        }
    }
}
