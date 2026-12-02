using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unreal.Formats.Core;

namespace Unreal.Formats.Textures
{
    /// <summary>One tagged property decoded to a plain value for inspection (procedural parameters, manifests).</summary>
    public sealed class PropertyValue
    {
        public string Name;
        public int ArrayIndex;
        public PropertyType Type;
        public string StructName;
        /// <summary>int (Byte/Int), bool, float, string (Name/Str), int object reference (Object/Class), byte[] (Struct/other).</summary>
        public object Value;
        /// <summary>For Object/Class values: dotted path of the referenced object ("" for None).</summary>
        public string ObjectPath;

        public string Key => ArrayIndex == 0 ? Name : $"{Name}[{ArrayIndex}]";

        public override string ToString()
        {
            switch (Value)
            {
                case null: return Key + "=?";
                case bool b: return $"{Key}={(b ? "True" : "False")}";
                case float f: return $"{Key}={f.ToString("R", CultureInfo.InvariantCulture)}";
                case byte[] raw: return $"{Key}={StructName ?? Type.ToString()}:{Hex(raw)}";
                default:
                    if (Type == PropertyType.Object || Type == PropertyType.Class) return $"{Key}={ObjectPath}";
                    return $"{Key}={Convert.ToString(Value, CultureInfo.InvariantCulture)}";
            }
        }

        static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }

    public static class PropertyValues
    {
        /// <summary>Decodes every tag of a property list to <see cref="PropertyValue"/>s, in file order.</summary>
        public static List<PropertyValue> Decode(PropertyList props)
        {
            var pkg = props.Package;
            var list = new List<PropertyValue>(props.Tags.Count);
            foreach (var t in props.Tags)
            {
                var v = new PropertyValue { Name = t.Name, ArrayIndex = t.ArrayIndex, Type = t.Type, StructName = t.StructName };
                var r = new UReader(pkg.Data, t.ValueOffset, t.ValueOffset + t.Size);
                switch (t.Type)
                {
                    case PropertyType.Bool: v.Value = t.BoolValue; break;
                    case PropertyType.Byte: v.Value = (int)r.U8(); break;
                    case PropertyType.Int: v.Value = r.I32(); break;
                    case PropertyType.Float: v.Value = r.F32(); break;
                    case PropertyType.Object:
                    case PropertyType.Class:
                        int o = r.Index();
                        v.Value = o;
                        v.ObjectPath = o == 0 ? "None" : pkg.ObjectPath(o);
                        break;
                    case PropertyType.Name: v.Value = pkg.NameAt(r.Index()); break;
                    case PropertyType.String:
                    case PropertyType.Str: v.Value = r.FString(); break;
                    default: v.Value = r.Bytes(t.Size); break;
                }
                list.Add(v);
            }
            return list;
        }
    }
}
