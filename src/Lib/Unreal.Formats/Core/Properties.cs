using System;
using System.Collections.Generic;

namespace Unreal.Formats.Core
{
    public enum PropertyType : byte
    {
        Byte = 1, Int = 2, Bool = 3, Float = 4, Object = 5, Name = 6, String = 7, Class = 8,
        Array = 9, Struct = 10, Vector = 11, Rotator = 12, Str = 13, Map = 14, FixedArray = 15,
    }

    /// <summary>
    /// One tagged property as serialised in UE1/UE2 objects (same layout in v61..v129, verified for all
    /// three games). The value is left in place: <see cref="ValueOffset"/>/<see cref="Size"/> point into the
    /// package data; typed accessors decode the common cases.
    /// </summary>
    public sealed class PropertyTag
    {
        public string Name;
        public PropertyType Type;
        public int Size;
        public int ArrayIndex;
        /// <summary>Bool properties carry their value in the tag's info byte (bit 7).</summary>
        public bool BoolValue;
        /// <summary>Struct type name for Type == Struct (e.g. "Vector", "Rotator", "Color", or a script struct).</summary>
        public string StructName;
        public int ValueOffset;

        public override string ToString() => $"{Name}[{ArrayIndex}] {Type}{(StructName != null ? "<" + StructName + ">" : "")} size={Size}";
    }

    public sealed class PropertyList
    {
        public Package Package { get; }
        public List<PropertyTag> Tags { get; } = new List<PropertyTag>();
        /// <summary>Absolute offset just after the terminating "None".</summary>
        public int EndOffset { get; internal set; }

        public PropertyList(Package package) { Package = package; }

        public PropertyTag Find(string name, int arrayIndex = 0)
        {
            foreach (var t in Tags)
                if (t.ArrayIndex == arrayIndex && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                    return t;
            return null;
        }

        public bool Has(string name) => Find(name) != null;

        /// <summary>Reader over one tag's value bytes (limited to its Size).</summary>
        public UReader ValueReader(PropertyTag t) => new UReader(Package.Data, t.ValueOffset, t.ValueOffset + t.Size);

        public int GetInt(string name, int def = 0, int index = 0)
        {
            var t = Find(name, index);
            if (t == null) return def;
            return t.Type == PropertyType.Byte ? ValueReader(t).U8() : ValueReader(t).I32();
        }

        public byte GetByte(string name, byte def = 0, int index = 0)
        {
            var t = Find(name, index);
            return t == null ? def : ValueReader(t).U8();
        }

        public float GetFloat(string name, float def = 0f, int index = 0)
        {
            var t = Find(name, index);
            return t == null ? def : ValueReader(t).F32();
        }

        public bool GetBool(string name, bool def = false)
        {
            var t = Find(name);
            return t == null ? def : t.BoolValue;
        }

        public string GetName(string name, string def = null, int index = 0)
        {
            var t = Find(name, index);
            return t == null ? def : Package.NameAt(ValueReader(t).Index());
        }

        /// <summary>Object reference (compact index into this package's import/export tables); 0 if absent.</summary>
        public int GetObject(string name, int index = 0)
        {
            var t = Find(name, index);
            return t == null ? 0 : ValueReader(t).Index();
        }

        public string GetString(string name, string def = null, int index = 0)
        {
            var t = Find(name, index);
            return t == null ? def : ValueReader(t).FString();
        }

        /// <summary>Struct&lt;Vector&gt; or Vector property: three floats.</summary>
        public bool TryGetVector(string name, out float x, out float y, out float z, int index = 0)
        {
            x = y = z = 0;
            var t = Find(name, index);
            if (t == null) return false;
            var r = ValueReader(t);
            x = r.F32(); y = r.F32(); z = r.F32();
            return true;
        }

        /// <summary>Struct&lt;Rotator&gt;: Pitch, Yaw, Roll as int32 (65536 = full turn).</summary>
        public bool TryGetRotator(string name, out int pitch, out int yaw, out int roll, int index = 0)
        {
            pitch = yaw = roll = 0;
            var t = Find(name, index);
            if (t == null) return false;
            var r = ValueReader(t);
            pitch = r.I32(); yaw = r.I32(); roll = r.I32();
            return true;
        }

        public byte[] GetRaw(string name, int index = 0)
        {
            var t = Find(name, index);
            return t == null ? null : ValueReader(t).Bytes(t.Size);
        }
    }

    public static class ObjectReader
    {
        /// <summary>
        /// Reader positioned after the UObject header of an export: skips the FStateFrame when
        /// RF_HasStack is set — Node(ci) StateNode(ci) ProbeMask(u64) LatentAction(i32) [Offset(ci) if Node!=0].
        /// Verified on HP1 v76 (Lev_Tut1 harry0), HP2 v79 (Adv1Willow LevelInfo0), HP3 v129 (all map actors).
        /// </summary>
        public static UReader BodyStart(Package pkg, ExportEntry e)
        {
            var r = pkg.ReaderFor(e);
            if (e.HasStack)
            {
                int node = r.Index();
                r.Index();
                r.Skip(8);
                r.Skip(4);
                if (node != 0) r.Index();
            }
            return r;
        }

        /// <summary>Reads tagged properties until "None". The reader ends just after the terminator.</summary>
        public static PropertyList ReadProperties(Package pkg, UReader r)
        {
            var list = new PropertyList(pkg);
            while (true)
            {
                string name = pkg.NameAt(r.Index());
                if (string.Equals(name, "None", StringComparison.OrdinalIgnoreCase)) break;
                byte info = r.U8();
                var type = (PropertyType)(info & 0x0F);
                int sizeCode = (info >> 4) & 0x07;
                bool bit7 = (info & 0x80) != 0;
                var tag = new PropertyTag { Name = name, Type = type };
                if (type == PropertyType.Struct) tag.StructName = pkg.NameAt(r.Index());
                switch (sizeCode)
                {
                    case 0: tag.Size = 1; break;
                    case 1: tag.Size = 2; break;
                    case 2: tag.Size = 4; break;
                    case 3: tag.Size = 12; break;
                    case 4: tag.Size = 16; break;
                    case 5: tag.Size = r.U8(); break;
                    case 6: tag.Size = r.U16(); break;
                    default: tag.Size = r.I32(); break;
                }
                if (type == PropertyType.Bool)
                {
                    tag.BoolValue = bit7;
                    tag.Size = 0;
                }
                else if (bit7)
                {
                    byte b = r.U8();
                    if ((b & 0x80) == 0) tag.ArrayIndex = b;
                    else if ((b & 0xC0) == 0x80) tag.ArrayIndex = ((b & 0x7F) << 8) | r.U8();
                    else tag.ArrayIndex = ((b & 0x3F) << 24) | (r.U8() << 16) | (r.U8() << 8) | r.U8();
                }
                tag.ValueOffset = r.Position;
                r.Skip(tag.Size);
                list.Tags.Add(tag);
            }
            list.EndOffset = r.Position;
            return list;
        }

        /// <summary>Header + properties of a non-class object; the reader is left after the "None".</summary>
        public static PropertyList ReadObject(Package pkg, ExportEntry e, out UReader rest)
        {
            rest = BodyStart(pkg, e);
            return ReadProperties(pkg, rest);
        }
    }
}
