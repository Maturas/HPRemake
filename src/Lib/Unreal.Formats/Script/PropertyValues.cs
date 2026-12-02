using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script
{
    /// <summary>
    /// Decoded property value. Concrete types: <see cref="ByteValue"/>, <see cref="IntValue"/>, <see cref="BoolValue"/>,
    /// <see cref="FloatValue"/>, <see cref="NameValue"/>, <see cref="StrValue"/>, <see cref="ObjectValue"/>,
    /// <see cref="StructValue"/>, <see cref="ArrayValue"/>, <see cref="RawValue"/> (undecodable bytes).
    /// </summary>
    public abstract class PropertyValue
    {
        static readonly CultureInfo CI = CultureInfo.InvariantCulture;

        /// <summary>UnrealScript-like text: 200, 0.25, True, 'Name', "str", Class'Pkg.Obj', (X=1,Y=2,Z=3), [a, b].</summary>
        public abstract string ToText();
        public abstract void WriteJson(StringBuilder sb);
        public override string ToString() => ToText();

        public string ToJson()
        {
            var sb = new StringBuilder();
            WriteJson(sb);
            return sb.ToString();
        }

        /// <summary>Numeric view (Byte/Int/Float/Bool); NaN otherwise.</summary>
        public virtual double AsNumber() => double.NaN;

        /// <summary>Struct member by name (case-insensitive), or null.</summary>
        public PropertyValue this[string member] => (this as StructValue)?.Get(member);

        /// <summary>Array element, or null.</summary>
        public PropertyValue this[int index] =>
            this is ArrayValue a && index >= 0 && index < a.Items.Count ? a.Items[index] : null;

        internal static string F(float f) => f.ToString("R", CI);

        internal static void JsonFloat(StringBuilder sb, float f)
        {
            if (float.IsNaN(f) || float.IsInfinity(f)) JsonString(sb, F(f));
            else sb.Append(F(f));
        }

        public static void JsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }

    public sealed class ByteValue : PropertyValue
    {
        public byte Value;
        /// <summary>Enum entry name when the property is enum-typed and the value is in range.</summary>
        public string EnumName;
        public override string ToText() => EnumName ?? Value.ToString(CultureInfo.InvariantCulture);
        public override void WriteJson(StringBuilder sb)
        {
            if (EnumName != null) JsonString(sb, EnumName);
            else sb.Append(Value);
        }
        public override double AsNumber() => Value;
    }

    public sealed class IntValue : PropertyValue
    {
        public int Value;
        public override string ToText() => Value.ToString(CultureInfo.InvariantCulture);
        public override void WriteJson(StringBuilder sb) => sb.Append(Value);
        public override double AsNumber() => Value;
    }

    public sealed class BoolValue : PropertyValue
    {
        public bool Value;
        public override string ToText() => Value ? "True" : "False";
        public override void WriteJson(StringBuilder sb) => sb.Append(Value ? "true" : "false");
        public override double AsNumber() => Value ? 1 : 0;
    }

    public sealed class FloatValue : PropertyValue
    {
        public float Value;
        public override string ToText() => F(Value);
        public override void WriteJson(StringBuilder sb) => JsonFloat(sb, Value);
        public override double AsNumber() => Value;
    }

    public sealed class NameValue : PropertyValue
    {
        public string Value;
        public override string ToText() => "'" + Value + "'";
        public override void WriteJson(StringBuilder sb) => JsonString(sb, Value);
    }

    public sealed class StrValue : PropertyValue
    {
        public string Value;
        public override string ToText() => Bytecode.Token.Quote(Value);
        public override void WriteJson(StringBuilder sb) => JsonString(sb, Value);
    }

    /// <summary>Object or class reference. <see cref="Path"/> is the full path "Package.Group.Name".</summary>
    public sealed class ObjectValue : PropertyValue
    {
        /// <summary>Reference in the package that holds the property (&gt;0 export, &lt;0 import, 0 = None).</summary>
        public int Ref;
        public string ClassName;
        public string Path;
        public bool IsNone => Ref == 0;
        public override string ToText() => IsNone ? "None" : $"{ClassName}'{Path}'";
        public override void WriteJson(StringBuilder sb)
        {
            if (IsNone) sb.Append("null");
            else JsonString(sb, ToText());
        }

        public static ObjectValue From(Package pkg, int objRef)
        {
            var v = new ObjectValue { Ref = objRef };
            if (objRef == 0) return v;
            if (objRef > pkg.Exports.Count || -objRef > pkg.Imports.Count)
                throw new UFormatException($"object reference {objRef} out of range");
            v.ClassName = pkg.ClassNameOf(objRef);
            v.Path = objRef > 0 ? pkg.Name + "." + pkg.ObjectPath(objRef) : pkg.ObjectPath(objRef);
            return v;
        }
    }

    /// <summary>Struct value; members in serialisation order.</summary>
    public sealed class StructValue : PropertyValue
    {
        public string StructName;
        public List<KeyValuePair<string, PropertyValue>> Fields = new List<KeyValuePair<string, PropertyValue>>();

        public PropertyValue Get(string member)
        {
            foreach (var kv in Fields)
                if (string.Equals(kv.Key, member, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return null;
        }

        public override string ToText()
        {
            var sb = new StringBuilder("(");
            for (int i = 0; i < Fields.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Fields[i].Key).Append('=').Append(Fields[i].Value.ToText());
            }
            return sb.Append(')').ToString();
        }

        public override void WriteJson(StringBuilder sb)
        {
            sb.Append('{');
            for (int i = 0; i < Fields.Count; i++)
            {
                if (i > 0) sb.Append(',');
                JsonString(sb, Fields[i].Key);
                sb.Append(':');
                Fields[i].Value.WriteJson(sb);
            }
            sb.Append('}');
        }
    }

    /// <summary>Dynamic array (ArrayProperty) or a static array inside a struct.</summary>
    public sealed class ArrayValue : PropertyValue
    {
        public List<PropertyValue> Items = new List<PropertyValue>();
        public override string ToText()
        {
            var parts = new string[Items.Count];
            for (int i = 0; i < parts.Length; i++) parts[i] = Items[i].ToText();
            return "[" + string.Join(", ", parts) + "]";
        }
        public override void WriteJson(StringBuilder sb)
        {
            sb.Append('[');
            for (int i = 0; i < Items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                Items[i].WriteJson(sb);
            }
            sb.Append(']');
        }
    }

    /// <summary>Bytes that could not be decoded (see <see cref="DecodedProperty.Error"/>).</summary>
    public sealed class RawValue : PropertyValue
    {
        public byte[] Bytes;
        /// <summary>What was decoded before the error / size mismatch, if anything.</summary>
        public PropertyValue Partial;
        public override string ToText() => "raw:" + Hex(Bytes);
        public override void WriteJson(StringBuilder sb)
        {
            sb.Append("{\"_raw\":");
            JsonString(sb, Hex(Bytes));
            if (Partial != null)
            {
                sb.Append(",\"_partial\":");
                Partial.WriteJson(sb);
            }
            sb.Append('}');
        }
        static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (var x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }
    }
}
