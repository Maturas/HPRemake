using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Unreal.Formats.Meshes.Gltf
{
    /// <summary>Ordered JSON object for the glTF writer (no external packages; netstandard2.1).</summary>
    public sealed class JObj : IEnumerable<KeyValuePair<string, object>>
    {
        readonly List<KeyValuePair<string, object>> _items = new List<KeyValuePair<string, object>>();

        /// <summary>Adds a member; null values are skipped (glTF omits absent properties).</summary>
        public JObj Add(string key, object value)
        {
            if (value != null) _items.Add(new KeyValuePair<string, object>(key, value));
            return this;
        }

        public object this[string key]
        {
            get
            {
                foreach (var kv in _items) if (kv.Key == key) return kv.Value;
                return null;
            }
        }

        public int Count => _items.Count;
        public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>JSON array for the glTF writer.</summary>
    public sealed class JArr : List<object>
    {
        public JArr() { }
        public JArr(IEnumerable<object> items) : base(items) { }
    }

    /// <summary>Minimal JSON serialiser (compact, invariant culture, round-trippable floats).</summary>
    public static class JsonText
    {
        public static string Serialize(object value)
        {
            var sb = new StringBuilder(4096);
            Write(sb, value);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object v)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: WriteString(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case float f: WriteFloat(sb, f); break;
                case double d: WriteDouble(sb, d); break;
                case int i: sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case uint u: sb.Append(u.ToString(CultureInfo.InvariantCulture)); break;
                case JObj o:
                    {
                        sb.Append('{');
                        bool first = true;
                        foreach (var kv in o)
                        {
                            if (!first) sb.Append(',');
                            first = false;
                            WriteString(sb, kv.Key);
                            sb.Append(':');
                            Write(sb, kv.Value);
                        }
                        sb.Append('}');
                        break;
                    }
                case IEnumerable e:
                    {
                        sb.Append('[');
                        bool first = true;
                        foreach (var x in e)
                        {
                            if (!first) sb.Append(',');
                            first = false;
                            Write(sb, x);
                        }
                        sb.Append(']');
                        break;
                    }
                default: throw new ArgumentException($"cannot serialise {v.GetType().Name}");
            }
        }

        static void WriteFloat(StringBuilder sb, float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) throw new ArgumentException("non-finite number in glTF JSON");
            if (f == (int)f && Math.Abs(f) < 1e7f) sb.Append(((int)f).ToString(CultureInfo.InvariantCulture));
            else sb.Append(f.ToString("R", CultureInfo.InvariantCulture));
        }

        static void WriteDouble(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) throw new ArgumentException("non-finite number in glTF JSON");
            sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
