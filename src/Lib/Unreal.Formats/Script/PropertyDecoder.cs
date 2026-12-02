using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script
{
    /// <summary>One decoded tagged property.</summary>
    public sealed class DecodedProperty
    {
        public string Name;
        public int ArrayIndex;
        public PropertyTag Tag;
        /// <summary>Declaration found through the class chain (null when the class or property is unknown).</summary>
        public PropertyDecl Declaration;
        public PropertyValue Value;
        /// <summary>Null when decoded exactly (all <see cref="PropertyTag.Size"/> bytes consumed).</summary>
        public string Error;
        /// <summary>"Name" or "Name[i]" for static-array elements.</summary>
        public string Key => ArrayIndex == 0 ? Name : Name + "[" + ArrayIndex + "]";
        public override string ToString() => $"{Key} = {Value?.ToText()}" + (Error != null ? "  // ERR " + Error : "");
    }

    /// <summary>A property list decoded against its class's declarations.</summary>
    public sealed class TypedProperties
    {
        public ScriptClass Class { get; internal set; }
        public List<DecodedProperty> Items { get; } = new List<DecodedProperty>();

        public int ErrorCount
        {
            get { int n = 0; foreach (var p in Items) if (p.Error != null) n++; return n; }
        }

        public DecodedProperty Find(string name, int arrayIndex = 0)
        {
            foreach (var p in Items)
                if (p.ArrayIndex == arrayIndex && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        public PropertyValue this[string name] => Find(name)?.Value;
        public PropertyValue Get(string name, int arrayIndex = 0) => Find(name, arrayIndex)?.Value;
    }

    /// <summary>An effective (inherited or own) default value and the class whose defaults set it.</summary>
    public sealed class EffectiveProperty
    {
        public string Key;
        public DecodedProperty Property;
        public ScriptClass SetBy;
        public PropertyValue Value => Property.Value;
        public override string ToString() => $"{Key} = {Value?.ToText()}   <- {SetBy?.Name}";
    }

    /// <summary>Class default object: own delta (as stored in the class export) and the merged effective values.</summary>
    public sealed class ClassDefaults
    {
        public ScriptClass Class { get; internal set; }
        /// <summary>Tags stored in this class's export (delta against the superclass defaults).</summary>
        public TypedProperties Own { get; internal set; }
        /// <summary>Own values merged down the class chain, sorted case-insensitively by key.</summary>
        public List<EffectiveProperty> Effective { get; } = new List<EffectiveProperty>();

        public EffectiveProperty FindEffective(string key)
        {
            foreach (var e in Effective)
                if (string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }

        /// <summary>Effective value ("Name" or "Name[i]"), or null when no class in the chain sets it.</summary>
        public PropertyValue this[string key] => FindEffective(key)?.Value;
    }

    public sealed partial class ClassRegistry
    {
        // Core.dll!0x29550 UStruct::SerializeBin skips CPF_Native (0x1000) always and CPF_Transient (0x2000) for
        // persistent archives (package loading).
        const uint SkipInBin = PropertyFlagBits.Native | PropertyFlagBits.Transient;

        readonly Dictionary<ScriptClass, TypedProperties> _ownDefaults = new Dictionary<ScriptClass, TypedProperties>();

        /// <summary>Decodes a property list of an object of class <paramref name="className"/> (by name).</summary>
        public TypedProperties Decode(Package pkg, PropertyList props, string className) =>
            Decode(pkg, props, FindClass(className));

        /// <summary>
        /// Decodes a property list (class defaults, a placed actor, any object) against the declarations of
        /// <paramref name="cls"/> and its superclasses. <paramref name="pkg"/> is the package holding the bytes
        /// (object references are relative to it). Unknown properties fall back to the tag type.
        /// Struct values are binary SerializeBin in declaration order (v76; docs/analysis/HP1.md §3).
        /// </summary>
        public TypedProperties Decode(Package pkg, PropertyList props, ScriptClass cls)
        {
            var result = new TypedProperties { Class = cls };
            foreach (var tag in props.Tags)
                result.Items.Add(DecodeTag(pkg, tag, cls));
            return result;
        }

        /// <summary>Reads and decodes the properties of a non-class object export (actor, Gesture, ...).</summary>
        public TypedProperties DecodeObject(Package pkg, ExportEntry e)
        {
            var props = ObjectReader.ReadObject(pkg, e, out _);
            return Decode(pkg, props, ClassOf(pkg, e));
        }

        public DecodedProperty DecodeTag(Package pkg, PropertyTag tag, ScriptClass cls) =>
            DecodeTag(pkg, tag, cls, FindProperty(cls, tag.Name));

        DecodedProperty DecodeTag(Package pkg, PropertyTag tag, ScriptClass cls, PropertyDecl decl)
        {
            var d = new DecodedProperty { Name = tag.Name, ArrayIndex = tag.ArrayIndex, Tag = tag, Declaration = decl };
            if (tag.Type == PropertyType.Bool)
            {
                d.Value = new BoolValue { Value = tag.BoolValue };
                return d;
            }
            int end = tag.ValueOffset + tag.Size;
            var r = new UReader(pkg.Data, tag.ValueOffset, end);
            PropertyValue v = null;
            try
            {
                switch (tag.Type)
                {
                    case PropertyType.Struct:
                    {
                        var st = decl != null && decl.Kind == PropertyKind.Struct && decl.Struct != null &&
                                 string.Equals(decl.Struct.Name, tag.StructName, StringComparison.OrdinalIgnoreCase)
                            ? decl.Struct
                            : FindStruct(tag.StructName, decl?.OwnerClass ?? cls);
                        if (st == null) throw new UFormatException($"unknown struct {tag.StructName}");
                        v = ReadStruct(pkg, r, st);
                        break;
                    }
                    case PropertyType.Array:
                        if (decl == null || decl.Inner == null) throw new UFormatException("no array property declaration");
                        v = ReadArray(pkg, r, decl.Inner);
                        break;
                    case PropertyType.Vector:
                        v = Vec(r, "Vector", "X", "Y", "Z");
                        break;
                    case PropertyType.Rotator:
                        v = Rot(r);
                        break;
                    default:
                        v = ReadItem(pkg, r, decl != null && (KindMatches(decl.Kind, tag.Type) || decl.Kind == PropertyKind.Delegate) ? decl : FromTag(tag));
                        break;
                }
                if (r.Position != end)
                {
                    d.Error = $"size mismatch: read {r.Position - tag.ValueOffset} of {tag.Size}";
                    v = new RawValue { Bytes = Slice(pkg.Data, tag.ValueOffset, tag.Size), Partial = v };
                }
            }
            catch (UFormatException ex)
            {
                d.Error = ex.Message;
                v = new RawValue { Bytes = Slice(pkg.Data, tag.ValueOffset, tag.Size), Partial = v };
            }
            d.Value = v;
            return d;
        }

        static bool KindMatches(PropertyKind k, PropertyType t)
        {
            switch (t)
            {
                case PropertyType.Byte: return k == PropertyKind.Byte;
                case PropertyType.Int: return k == PropertyKind.Int;
                case PropertyType.Float: return k == PropertyKind.Float;
                case PropertyType.Object: return k == PropertyKind.Object;
                case PropertyType.Name: return k == PropertyKind.Name;
                case PropertyType.Str: return k == PropertyKind.Str;
                case PropertyType.String: return k == PropertyKind.String;
                case PropertyType.Class: return k == PropertyKind.Class;
                case PropertyType.Map: return k == PropertyKind.Map;
                case PropertyType.FixedArray: return k == PropertyKind.FixedArray;
                default: return false;
            }
        }

        static PropertyDecl FromTag(PropertyTag t)
        {
            PropertyKind k;
            switch (t.Type)
            {
                case PropertyType.Byte: k = PropertyKind.Byte; break;
                case PropertyType.Int: k = PropertyKind.Int; break;
                case PropertyType.Float: k = PropertyKind.Float; break;
                case PropertyType.Object: k = PropertyKind.Object; break;
                case PropertyType.Class: k = PropertyKind.Class; break;
                case PropertyType.Name: k = PropertyKind.Name; break;
                case PropertyType.Str: k = PropertyKind.Str; break;
                default: throw new UFormatException($"cannot decode tag type {t.Type} without a declaration");
            }
            return new PropertyDecl { Name = t.Name, Kind = k };
        }

        /// <summary>
        /// Reads one element of a property (SerializeItem). Bools are one byte inside struct binaries and arrays
        /// (docs/analysis/HP1.md §3); object/name references are compact indices; Str is an FString.
        /// </summary>
        public PropertyValue ReadItem(Package pkg, UReader r, PropertyDecl p)
        {
            switch (p.Kind)
            {
                case PropertyKind.Byte:
                {
                    byte b = r.U8();
                    var v = new ByteValue { Value = b };
                    if (p.EnumValues != null && b < p.EnumValues.Count) v.EnumName = p.EnumValues[b];
                    return v;
                }
                case PropertyKind.Int: return new IntValue { Value = r.I32() };
                case PropertyKind.Float: return new FloatValue { Value = r.F32() };
                case PropertyKind.Bool: return new BoolValue { Value = r.U8() != 0 };
                case PropertyKind.Object:
                case PropertyKind.Class:
                    return ObjectValue.From(pkg, r.Index());
                case PropertyKind.Name: return new NameValue { Value = pkg.NameAt(r.Index()) };
                case PropertyKind.Str: return new StrValue { Value = r.FString() };
                case PropertyKind.Delegate:
                {
                    // UE2 FScriptDelegate: Object(compact) FunctionName(name); HP3 GUI defaults (`OnKeyEvent=Fn`).
                    r.Index();
                    return new NameValue { Value = pkg.NameAt(r.Index()) };
                }
                case PropertyKind.Struct:
                    if (p.Struct == null) throw new UFormatException($"struct {p.StructName} of {p.Name} not resolved");
                    return ReadStruct(pkg, r, p.Struct);
                case PropertyKind.Array:
                    if (p.Inner == null) throw new UFormatException($"array {p.Name} has no inner declaration");
                    return ReadArray(pkg, r, p.Inner);
                case PropertyKind.FixedArray:
                {
                    // **uncertain**: FixedArrayProperty never occurs in HP data; assumed Count consecutive items.
                    if (p.Inner == null) throw new UFormatException($"fixed array {p.Name} has no inner declaration");
                    var a = new ArrayValue();
                    for (int i = 0; i < p.Count; i++) a.Items.Add(ReadItem(pkg, r, p.Inner));
                    return a;
                }
                default:
                    throw new UFormatException($"unsupported property kind {p.Kind} ({p.Name})");
            }
        }

        /// <summary>Dynamic array: compact count, then the elements (Core.dll!0x6fe30 UArrayProperty::SerializeItem).</summary>
        ArrayValue ReadArray(Package pkg, UReader r, PropertyDecl inner)
        {
            int n = r.Index();
            if (n < 0 || n > r.Remaining) throw new UFormatException($"bad array count {n}");
            var a = new ArrayValue();
            for (int i = 0; i < n; i++) a.Items.Add(ReadItem(pkg, r, inner));
            return a;
        }

        /// <summary>
        /// UE2 (HP3 v129) structs serialised as raw binary; every other script struct is a nested tagged property list
        /// ended by None (tools/hp3/hp3lib.py NATIVE_STRUCTS, verified on HP3 class defaults and map actors,
        /// docs/analysis/HP3.md §3).
        /// </summary>
        static readonly HashSet<string> UE2BinaryStructs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        { "Vector", "Rotator", "Color" };

        /// <summary>
        /// Struct value: SerializeBin (UE1; UE2 Vector/Rotator/Color) or nested tags (other UE2 structs; Range and
        /// Scale verified tagged on HP3 class defaults, docs/analysis/HP3.md listed them as binary — corrected).
        /// Other UE2 structs that fail as tags (**uncertain**: Plane, Box, PointRegion, Guid) are retried as binary.
        /// </summary>
        public StructValue ReadStruct(Package pkg, UReader r, ScriptStruct s)
        {
            if (pkg.Version < ScriptObjectReader.UE2Version || UE2BinaryStructs.Contains(s.Name)) return ReadStructBin(pkg, r, s);
            int start = r.Position;
            try { return ReadStructTagged(pkg, r, s); }
            catch (UFormatException)
            {
                r.Position = start;
                return ReadStructBin(pkg, r, s);
            }
        }

        /// <summary>UE2 struct value as a tagged property list (only the fields that differ from the struct defaults).</summary>
        public StructValue ReadStructTagged(Package pkg, UReader r, ScriptStruct s)
        {
            var v = new StructValue { StructName = s.Name };
            var props = ObjectReader.ReadProperties(pkg, r);
            foreach (var tag in props.Tags)
            {
                PropertyDecl decl = null;
                foreach (var f in s.AllFields())
                    if (string.Equals(f.Name, tag.Name, StringComparison.OrdinalIgnoreCase)) { decl = f; break; }
                var d = DecodeTag(pkg, tag, s.Owner, decl);
                if (d.Error != null) throw new UFormatException($"{s.Name}.{tag.Name}: {d.Error}");
                v.Fields.Add(new KeyValuePair<string, PropertyValue>(d.Key, d.Value));
            }
            return v;
        }

        /// <summary>
        /// Struct value in SerializeBin layout (Core.dll!0x29550): fields in TFieldIterator order (own, then
        /// super-struct), ArrayDim elements each, CPF_Native/CPF_Transient fields skipped.
        /// </summary>
        public StructValue ReadStructBin(Package pkg, UReader r, ScriptStruct s)
        {
            var v = new StructValue { StructName = s.Name };
            foreach (var f in s.AllFields())
            {
                if ((f.Flags & SkipInBin) != 0) continue;
                if (f.ArrayDim > 1)
                {
                    var a = new ArrayValue();
                    for (int i = 0; i < f.ArrayDim; i++) a.Items.Add(ReadItem(pkg, r, f));
                    v.Fields.Add(new KeyValuePair<string, PropertyValue>(f.Name, a));
                }
                else v.Fields.Add(new KeyValuePair<string, PropertyValue>(f.Name, ReadItem(pkg, r, f)));
            }
            return v;
        }

        static StructValue Vec(UReader r, string name, params string[] fields)
        {
            var v = new StructValue { StructName = name };
            foreach (var f in fields) v.Fields.Add(new KeyValuePair<string, PropertyValue>(f, new FloatValue { Value = r.F32() }));
            return v;
        }

        static StructValue Rot(UReader r)
        {
            var v = new StructValue { StructName = "Rotator" };
            foreach (var f in new[] { "Pitch", "Yaw", "Roll" })
                v.Fields.Add(new KeyValuePair<string, PropertyValue>(f, new IntValue { Value = r.I32() }));
            return v;
        }

        static byte[] Slice(byte[] data, int off, int len)
        {
            var b = new byte[Math.Max(0, Math.Min(len, data.Length - off))];
            Buffer.BlockCopy(data, off, b, 0, b.Length);
            return b;
        }

        // ------------------------------------------------------------------------------------------------
        // Class defaults

        /// <summary>Own (delta) defaults of a class, decoded and cached.</summary>
        public TypedProperties OwnDefaults(ScriptClass cls)
        {
            if (_ownDefaults.TryGetValue(cls, out var t)) return t;
            t = Decode(cls.Package, cls.Object.Defaults, cls);
            _ownDefaults[cls] = t;
            return t;
        }

        /// <summary>
        /// Class defaults: own delta plus effective values merged down the chain, each tagged with the class that
        /// set it (tools/hp1/defaults.py main). Struct values are replaced whole, as in the Python reference.
        /// Config/globalconfig values may be overridden at runtime by the .ini files (docs/analysis/HP1.md §4.2).
        /// </summary>
        public ClassDefaults GetDefaults(ScriptClass cls)
        {
            var res = new ClassDefaults { Class = cls, Own = OwnDefaults(cls) };
            var chain = new List<ScriptClass>(cls.Chain());
            chain.Reverse();
            var map = new Dictionary<string, EffectiveProperty>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in chain)
                foreach (var p in OwnDefaults(c).Items)
                    map[p.Key] = new EffectiveProperty { Key = p.Key, Property = p, SetBy = c };
            res.Effective.AddRange(map.Values);
            res.Effective.Sort((a, b) => string.Compare(a.Key, b.Key, StringComparison.OrdinalIgnoreCase));
            return res;
        }

        public ClassDefaults GetDefaults(string className)
        {
            var c = FindClass(className);
            return c == null ? null : GetDefaults(c);
        }
    }
}
