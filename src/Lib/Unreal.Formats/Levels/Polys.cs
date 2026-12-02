using System;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// FPoly (editor polygon of a brush). Disk order (Engine.dll!0x3cab operator&lt;&lt;(FArchive&amp;,FPoly&amp;)):
    /// NumVertices(compact), Base, Normal, TextureU, TextureV (FVector each), Vertex[NumVertices] (FVector),
    /// PolyFlags(u32), Actor(obj), Texture(obj), ItemName(name), iLink(compact), iBrushPoly(compact), PanU(i16), PanV(i16).
    /// </summary>
    public sealed class Poly
    {
        public Vec3 Base, Normal, TextureU, TextureV;
        public Vec3[] Vertices;
        /// <summary>PF_* flags. The engine clears 0x10000000 (PF_Memorized) on load (Engine.dll!0x3cab); done here too.</summary>
        public uint PolyFlags;
        /// <summary>Brush actor (object reference).</summary>
        public int Actor;
        /// <summary>Texture (object reference).</summary>
        public int Texture;
        public string ItemName;
        public int iLink, iBrushPoly;
        public short PanU, PanV;
        /// <summary>UE2 (v&gt;105): lightmap texel size; as stored. 0 on UE1.</summary>
        public float LightMapScale;
    }

    /// <summary>
    /// UPolys: UObject properties, then Num(i32), Max(i32), Num x FPoly (UPolys::Serialize Engine.dll!0x384b).
    /// FPoly holds at most 16 vertices in memory (FPoly is 0x118 bytes: 16 x FVector at +0x30).
    /// UE2 (HP3 v129, UPolys::Serialize HP3 Engine.dll!0x79f40): same container, FPoly as noted on <see cref="Poly"/>;
    /// all 11,743 Polys exports of the HP3 maps parse to the export end (H3.1).
    /// </summary>
    public sealed class Polys
    {
        public const int MaxVertices = 16;

        public Package Package { get; private set; }
        public ExportEntry Export { get; private set; }
        public int Max;
        public Poly[] Items;
        public int Leftover;

        public static Polys Read(Package pkg, ExportEntry e)
        {
            var p = new Polys { Package = pkg, Export = e };
            bool ue2 = pkg.Version >= Script.ScriptObjectReader.UE2Version;
            ObjectReader.ReadObject(pkg, e, out var r);
            int num = r.I32();
            p.Max = r.I32();
            if (num < 0 || (long)num * 53 > r.Remaining) throw new UFormatException($"{pkg.Name}.{e.Path}: bad FPoly count {num}");
            p.Items = new Poly[num];
            for (int i = 0; i < num; i++)
            {
                var poly = new Poly();
                int nv = r.Index();
                if (nv < 0 || nv > MaxVertices) throw new UFormatException($"{pkg.Name}.{e.Path}: FPoly {i} has {nv} vertices");
                poly.Base = Vec3.Read(r);
                poly.Normal = Vec3.Read(r);
                poly.TextureU = Vec3.Read(r);
                poly.TextureV = Vec3.Read(r);
                poly.Vertices = new Vec3[nv];
                for (int k = 0; k < nv; k++) poly.Vertices[k] = Vec3.Read(r);
                poly.PolyFlags = r.U32() & 0xEFFFFFFFu;
                poly.Actor = r.Index();
                poly.Texture = r.Index();
                poly.ItemName = pkg.NameAt(r.Index());
                poly.iLink = r.Index();
                poly.iBrushPoly = r.Index();
                if (ue2)
                    // UE2 FPoly (HP3 Engine.dll operator<<(FArchive&,FPoly&), export thunk 0x9340): PanU/PanV only
                    // before v78; LightMapScale (f32) after v105. ItemName is an FName (vtable slot 0x1c).
                    poly.LightMapScale = r.F32();
                else
                {
                    poly.PanU = r.I16();
                    poly.PanV = r.I16();
                }
                p.Items[i] = poly;
            }
            p.Leftover = r.Remaining;
            return p;
        }
    }
}
