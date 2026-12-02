using System.Collections.Generic;
using System.Text;

namespace Psx.Formats.Text
{
    /// <summary>
    /// Text tables. Port of tools/ps1/text.py. Characters are u16 font glyph codes: ASCII, except 0x60..0x79 =
    /// 'a'..'z' shifted down by one; codes &gt;= 0x7B are accented/special glyphs (mapping uncertain, written as &lt;XX&gt;).
    /// </summary>
    public static class PsxText
    {
        public static string Glyphs(IEnumerable<ushort> codes)
        {
            var sb = new StringBuilder();
            foreach (var c in codes)
            {
                if (c >= 0x60 && c <= 0x79) sb.Append((char)(c + 1));
                else if (c >= 0x20 && c < 0x60) sb.Append((char)c);
                else sb.Append('<').Append(c.ToString("X")).Append('>');
            }
            return sb.ToString();
        }

        static List<ushort> U16z(byte[] d, int p)
        {
            var o = new List<ushort>();
            while (p + 2 <= d.Length) { ushort c = Bin.U16(d, p); if (c == 0) break; o.Add(c); p += 2; }
            return o;
        }

        /// <summary>&lt;LANGUAGE&gt;.BIN: { u32 byte_len; u16 chars[] (NUL terminated) }*; HP2 prefixes one u32 (= file size - 4).</summary>
        public static List<string> LanguageBin(byte[] d, bool hp2, out bool parsedToEnd)
        {
            int o = hp2 ? 4 : 0;
            var strs = new List<string>();
            while (o + 4 <= d.Length)
            {
                int n = Bin.S32(d, o); o += 4;
                var codes = new List<ushort>();
                for (int i = 0; i < n / 2 - 1; i++) codes.Add(Bin.U16(d, o + i * 2));
                strs.Add(Glyphs(codes));
                o += n;
            }
            parsedToEnd = o == d.Length;
            return strs;
        }

        /// <summary>
        /// 'XSPL' chunk (loader EURO1.GAM!0x195C8): u32 nlang-1; u32 nstrings; u32 ?; u32 offsets[nstrings][nlang]
        /// (low bit masked off) relative to the end of the offset table; strings are NUL-terminated u16. Returns [id][language].
        /// </summary>
        public static List<string[]> Xspl(byte[] d, int off)
        {
            int nlang = Bin.S32(d, off) + 1, nstr = Bin.S32(d, off + 4);
            int tbl = off + 12, bas = tbl + nlang * nstr * 4;
            var rows = new List<string[]>();
            for (int s = 0; s < nstr; s++)
            {
                var row = new string[nlang];
                for (int l = 0; l < nlang; l++)
                    row[l] = Glyphs(U16z(d, bas + (int)(Bin.U32(d, tbl + (s * nlang + l) * 4) & ~1u)));
                rows.Add(row);
            }
            return rows;
        }
    }
}
