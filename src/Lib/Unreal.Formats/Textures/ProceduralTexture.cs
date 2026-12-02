using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Textures
{
    /// <summary>Runtime-generated texture kinds. Scripted = Engine ScriptedTexture (drawn by UnrealScript each frame;
    /// none in HP1, 8 in HP2 HP_Scripted.utx, no native data beyond the empty mip).</summary>
    public enum ProceduralKind { None, Fire, Wet, Wave, Ice, Water, Fractal, Scripted }

    /// <summary>
    /// FSpark, 8 bytes: Type (ESpark), Heat, X, Y, ByteA (X-speed), ByteB (Y-speed), ByteC (age / emitter freq),
    /// ByteD (expiry). Layout: work/hp1/src/Fire/FireTexture.uc "struct Spark"; byte offsets confirmed in
    /// Fire.dll!0x1130 UFireTexture::AddSpark (+0 type, +1 heat, +2 X, +3 Y, +4..+7) and the 8 single-byte
    /// serialiser Fire.dll!0xa8c0.
    /// </summary>
    public struct FireSpark
    {
        public byte Type, Heat, X, Y, ByteA, ByteB, ByteC, ByteD;

        public FireSpark(byte[] b, int o)
        {
            Type = b[o]; Heat = b[o + 1]; X = b[o + 2]; Y = b[o + 3];
            ByteA = b[o + 4]; ByteB = b[o + 5]; ByteC = b[o + 6]; ByteD = b[o + 7];
        }

        public override string ToString() => $"{Type}:{Heat}@{X},{Y}[{ByteA},{ByteB},{ByteC},{ByteD}]";
    }

    /// <summary>
    /// ADrop (WaterTexture.Drops[256], tagged struct property): Type (WDrop), Depth, X, Y, ByteA..ByteD.
    /// Layout: work/hp1/src/Fire/WaterTexture.uc "struct ADrop". Stored as 8 raw bytes per array element in
    /// the tag (UE1 binary struct serialisation).
    /// </summary>
    public struct WaterDrop
    {
        public byte Type, Depth, X, Y, ByteA, ByteB, ByteC, ByteD;

        public WaterDrop(byte[] b, int o)
        {
            Type = b[o]; Depth = b[o + 1]; X = b[o + 2]; Y = b[o + 3];
            ByteA = b[o + 4]; ByteB = b[o + 5]; ByteC = b[o + 6]; ByteD = b[o + 7];
        }

        public override string ToString() => $"{Type}:{Depth}@{X},{Y}[{ByteA},{ByteB},{ByteC},{ByteD}]";
    }

    /// <summary>
    /// Fire.dll procedural textures (FireTexture, WetTexture, WaveTexture, IceTexture). They store no pixels
    /// (empty mip 0, bParametric/bRealtime); the engine regenerates them every frame from these parameters.
    /// Everything persistent is exposed here so a later milestone can re-implement Fire.dll
    /// (decompiled in work/hp1/decomp/Fire/). Parameter names: work/hp1/src/Fire/*.uc.
    /// </summary>
    public sealed class ProceduralTexture
    {
        public ProceduralKind Kind { get; internal set; }

        /// <summary>All tagged properties of the texture, decoded (includes the Texture/Bitmap ones).</summary>
        public List<PropertyValue> Parameters { get; internal set; }

        /// <summary>WetTexture/IceTexture SourceTexture (object reference in the owning package, 0 = None).</summary>
        public int SourceTextureRef { get; internal set; }
        public string SourceTexturePath { get; internal set; }
        /// <summary>IceTexture GlassTexture.</summary>
        public int GlassTextureRef { get; internal set; }
        public string GlassTexturePath { get; internal set; }

        /// <summary>FireTexture native TArray&lt;FSpark&gt; (after the mips). Null for other kinds.</summary>
        public FireSpark[] Sparks { get; internal set; }

        /// <summary>WaterTexture Drops[i] tags present in the file (index, drop). Null for non-water kinds.</summary>
        public List<KeyValuePair<int, WaterDrop>> Drops { get; internal set; }

        public PropertyValue Find(string name, int index = 0)
        {
            foreach (var p in Parameters)
                if (p.ArrayIndex == index && string.Equals(p.Name, name, System.StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        /// <summary>Integer value of a Byte/Int/Bool parameter (default if absent).</summary>
        public int GetInt(string name, int def = 0)
        {
            var p = Find(name);
            if (p == null) return def;
            if (p.Value is int i) return i;
            if (p.Value is bool b) return b ? 1 : 0;
            return def;
        }

        public float GetFloat(string name, float def = 0f) => Find(name)?.Value is float f ? f : def;

        public static ProceduralKind KindOf(string className)
        {
            switch (className)
            {
                case "FireTexture": return ProceduralKind.Fire;
                case "WetTexture": return ProceduralKind.Wet;
                case "WaveTexture": return ProceduralKind.Wave;
                case "IceTexture": return ProceduralKind.Ice;
                case "WaterTexture":
                case "FluidTexture": return ProceduralKind.Water;
                case "FractalTexture": return ProceduralKind.Fractal;
                case "ScriptedTexture": return ProceduralKind.Scripted;
                default: return ProceduralKind.None;
            }
        }

        internal static ProceduralTexture Build(Package pkg, ProceduralKind kind, PropertyList props)
        {
            var pt = new ProceduralTexture { Kind = kind, Parameters = PropertyValues.Decode(props) };
            pt.SourceTextureRef = props.GetObject("SourceTexture");
            pt.SourceTexturePath = pt.SourceTextureRef == 0 ? null : pkg.ObjectPath(pt.SourceTextureRef);
            pt.GlassTextureRef = props.GetObject("GlassTexture");
            pt.GlassTexturePath = pt.GlassTextureRef == 0 ? null : pkg.ObjectPath(pt.GlassTextureRef);
            if (kind == ProceduralKind.Wet || kind == ProceduralKind.Wave || kind == ProceduralKind.Water)
            {
                pt.Drops = new List<KeyValuePair<int, WaterDrop>>();
                foreach (var t in props.Tags)
                    if (t.Type == PropertyType.Struct && t.Size == 8 &&
                        string.Equals(t.Name, "Drops", System.StringComparison.OrdinalIgnoreCase))
                        pt.Drops.Add(new KeyValuePair<int, WaterDrop>(t.ArrayIndex, new WaterDrop(pkg.Data, t.ValueOffset)));
            }
            return pt;
        }
    }
}
