using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace HP.Sim
{
    public static partial class Snapshot
    {
        /// <summary>"HPVL": a named value set (travel properties, save metadata).</summary>
        public const uint ValuesMagic = 0x4C565048;

        /// <summary>
        /// A set of named values (UE1 travel properties as <see cref="Levels.Travel.Capture"/> returns them: ints, bools,
        /// strings, names, class references, enums, structs and arrays of them) in the snapshot encoding: each value with its
        /// runtime type, floats as raw bits, actor references not carried (written as none). Used by the HP2 save (H2 "UI and
        /// saves") for the values a level was entered with; not part of the world snapshot format.
        /// </summary>
        public static byte[] SaveValues(IEnumerable<KeyValuePair<string, object>> values)
        {
            var wr = new SnapWriter(4096);
            var list = new List<KeyValuePair<string, object>>();
            if (values != null) list.AddRange(values);
            wr.I32(list.Count);
            foreach (var kv in list)
            {
                wr.Str(kv.Key);
                var v = kv.Value;
                if (v == null) { wr.Str(null); continue; }
                var t = v.GetType();
                wr.Str(TypeName(t));
                WriteValue(wr, t, v);
            }
            var ms = new MemoryStream(wr.Length + wr.StringBytesEstimate + 32);
            var bw = new BinaryWriter(ms, Encoding.UTF8);
            bw.Write(ValuesMagic);
            bw.Write(wr.Strings.Count);
            foreach (var s in wr.Strings)
            {
                var b = Encoding.UTF8.GetBytes(s);
                bw.Write(b.Length);
                bw.Write(b);
            }
            bw.Write(wr.Buffer, 0, wr.Length);
            bw.Flush();
            return ms.ToArray();
        }

        /// <summary>Reads a value set written by <see cref="SaveValues"/> (keys compared ignoring case, as travel properties).</summary>
        public static Dictionary<string, object> RestoreValues(byte[] data)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            if (data == null || data.Length == 0) return d;
            var rd = new SnapReader(data);
            if (rd.U32() != ValuesMagic) throw new InvalidDataException("not an HP.Sim value set");
            int ns = rd.I32();
            var strings = new string[ns];
            for (int i = 0; i < ns; i++)
            {
                int n = rd.I32();
                strings[i] = Encoding.UTF8.GetString(data, rd.Pos, n);
                rd.Pos += n;
            }
            rd.Strings = strings;
            int count = rd.I32();
            for (int i = 0; i < count; i++)
            {
                string key = rd.Str();
                string tn = rd.Str();
                d[key] = tn == null ? null : ReadValue(rd, ResolveType(tn));
            }
            return d;
        }
    }
}
