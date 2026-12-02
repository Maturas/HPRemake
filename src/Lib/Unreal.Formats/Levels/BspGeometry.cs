using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>Texture facts needed for BSP UVs, read from the Texture export's properties only (no pixels).</summary>
    public sealed class TextureInfo
    {
        /// <summary>Full path "Package.Group.Name".</summary>
        public string Path;
        public string ClassName;
        public bool Found;
        public int USize = 256, VSize = 256;
        /// <summary>Texture.DrawScale ("Scaling relative to parent", Engine Texture.uc), default 1.</summary>
        public float DrawScale = 1f;
        /// <summary>UTexture PolyFlags bools set on the texture (bMasked, bTwoSided, ...) as PF_* bits.</summary>
        public uint PolyFlags;
    }

    public interface ITextureInfoSource
    {
        /// <summary>Info for an object reference of <paramref name="pkg"/>; never null (Found=false if unresolved).</summary>
        TextureInfo Get(Package pkg, int textureRef);
    }

    /// <summary>Resolves texture references across the game's packages and caches the result per path.</summary>
    public sealed class PackageTextureInfo : ITextureInfoSource
    {
        // Engine Texture.uc declares the surface bools in PolyFlags bit order (see PolyFlags).
        static readonly string[] FlagBools =
        {
            "bInvisible", "bMasked", "bTransparent", "bNotSolid", "bEnvironment", "bSemisolid", "bModulate",
            "bFakeBackdrop", "bTwoSided", "bAutoUPan", "bAutoVPan", "bNoSmooth", "bBigWavy", "bSmallWavy",
            "bWaterWavy", "bLowShadowDetail", "bNoMerge", "bCloudWavy", "bDirtyShadows", "bHighLedge",
            "bSpecialLit", "bGouraud", "bUnlit", "bHighShadowDetail",
        };

        readonly PackageSet _set;
        readonly Dictionary<string, TextureInfo> _cache = new Dictionary<string, TextureInfo>(StringComparer.OrdinalIgnoreCase);

        public PackageTextureInfo(PackageSet set) { _set = set; }

        /// <summary>Every texture looked up so far.</summary>
        public List<TextureInfo> Known
        {
            get { lock (_cache) return new List<TextureInfo>(_cache.Values); }
        }

        public TextureInfo Get(Package pkg, int textureRef)
        {
            string path = LevelMap.RefPathOf(pkg, textureRef) ?? "None";
            lock (_cache)
                if (_cache.TryGetValue(path, out var c)) return c;
            var info = new TextureInfo { Path = path, ClassName = pkg.ClassNameOf(textureRef) };
            if (textureRef != 0 && _set.Resolve(pkg, textureRef, out var defPkg, out var e))
            {
                var props = ObjectReader.ReadObject(defPkg, e, out _);
                info.Found = true;
                info.ClassName = e.ClassName;
                info.USize = props.GetInt("USize", 0);
                info.VSize = props.GetInt("VSize", 0);
                if (info.USize <= 0) info.USize = 1 << props.GetByte("UBits", 8);
                if (info.VSize <= 0) info.VSize = 1 << props.GetByte("VBits", 8);
                info.DrawScale = props.GetFloat("DrawScale", 1f);
                for (int i = 0; i < FlagBools.Length; i++)
                    if (props.GetBool(FlagBools[i])) info.PolyFlags |= 1u << i;
            }
            lock (_cache) _cache[path] = info;
            return info;
        }
    }

    /// <summary>One renderable BSP polygon (one node of the main model).</summary>
    public sealed class BspPolygon
    {
        public int Node, Surf;
        /// <summary>Unreal-space vertices in the node's order (convex, coplanar).</summary>
        public Vec3[] Vertices;
        /// <summary>Texture coordinates normalised by the texture size (1 = one texture repeat).</summary>
        public Vec2[] UVs;
        /// <summary>Surface normal (Vectors[vNormal]).</summary>
        public Vec3 Normal;
        public int TextureRef;
        public TextureInfo Texture;
        /// <summary>Surface PolyFlags (FBspSurf); the texture's own flags are in Texture.PolyFlags.</summary>
        public uint PolyFlags;
        /// <summary>Zone on the front side of the node (the zone the polygon is seen from), and the back side.</summary>
        public byte FrontZone, BackZone;
        /// <summary>Index into Model.LightMaps (-1 = none).</summary>
        public int LightMap;
    }

    /// <summary>
    /// Builds renderable polygons from a UModel: every node with NumVertices &gt;= 3 is one convex polygon whose
    /// corners are Points[Verts[iVertPool + k].pVertex], k &lt; NumVertices (UE1 BSP; tools/hp1 model layout).
    /// </summary>
    public static class BspGeometry
    {
        /// <param name="includeHidden">Also return Invisible/Portal surfaces (collision-only and zone portals).</param>
        public static List<BspPolygon> Build(Model m, ITextureInfoSource textures, bool includeHidden = false)
        {
            var list = new List<BspPolygon>();
            for (int i = 0; i < m.Nodes.Length; i++)
            {
                var node = m.Nodes[i];
                if (node.NumVertices < 3 || node.iSurf < 0 || node.iSurf >= m.Surfs.Length) continue;
                var surf = m.Surfs[node.iSurf];
                if (!includeHidden && PolyFlags.IsHidden(surf.PolyFlags)) continue;

                var poly = new BspPolygon
                {
                    Node = i,
                    Surf = node.iSurf,
                    Vertices = new Vec3[node.NumVertices],
                    UVs = new Vec2[node.NumVertices],
                    Normal = m.Vectors[surf.vNormal],
                    TextureRef = surf.Texture,
                    Texture = textures?.Get(m.Package, surf.Texture),
                    PolyFlags = surf.PolyFlags,
                    BackZone = node.iZone0,
                    FrontZone = node.iZone1,
                    LightMap = surf.iLightMap,
                };
                Vec3 b = m.Points[surf.pBase], tu = m.Vectors[surf.vTextureU], tv = m.Vectors[surf.vTextureV];
                for (int k = 0; k < node.NumVertices; k++)
                {
                    var p = m.Points[m.NodeVertex(node, k)];
                    poly.Vertices[k] = p;
                    poly.UVs[k] = TexCoord(p, b, tu, tv, surf.PanU, surf.PanV, poly.Texture);
                }
                list.Add(poly);
            }
            return list;
        }

        /// <summary>
        /// UE1 surface mapping: U = ((P - Base)·TextureU + PanU) / (USize·DrawScale), likewise V.
        /// Render.dll!0x251b0 URender::DrawFrame sets the surface pan to (-PanU, -PanV) (plus AutoUPan/AutoVPan/
        /// SmallWavy animation, not applied here); the render device subtracts the pan from (P-Base)·Axis, hence +PanU.
        /// Division by USize·DrawScale confirmed: UTexture::Lock (Engine.dll!0x120ed0) sets FTextureInfo.UScale =
        /// VScale = Texture.DrawScale (UTexture+0x6c) · USize(mip 0)/USize(locked mip), and the D3D device
        /// (D3DDrv.dll!0x9a70 UD3DRenderDevice::SetTexture) uses UMult = 1/(USize(mip)·UScale), i.e.
        /// 1/(USize·DrawScale) for any mip; DrawComplexSurface (D3DDrv.dll!0x3ac0) computes
        /// U = ((P - Base)·TextureU - Info.Pan.X)·UMult.
        /// </summary>
        public static Vec2 TexCoord(Vec3 p, Vec3 b, Vec3 texU, Vec3 texV, short panU, short panV, TextureInfo tex)
        {
            float us = tex != null ? tex.USize * (tex.DrawScale > 0 ? tex.DrawScale : 1f) : 1f;
            float vs = tex != null ? tex.VSize * (tex.DrawScale > 0 ? tex.DrawScale : 1f) : 1f;
            var d = p - b;
            return new Vec2((Vec3.Dot(d, texU) + panU) / us, (Vec3.Dot(d, texV) + panV) / vs);
        }

        /// <summary>Newell normal of a polygon in Unreal space (same sense as FPoly::CalcNormal, Engine.dll!0x961f0).</summary>
        public static Vec3 PolygonNormal(Vec3[] v)
        {
            // FPoly::CalcNormal sums (V[i-1]-V0) x (V[i]-V0) over the fan.
            var n = new Vec3();
            for (int i = 2; i < v.Length; i++) n = n + Vec3.Cross(v[i - 1] - v[0], v[i] - v[0]);
            return n;
        }
    }
}
