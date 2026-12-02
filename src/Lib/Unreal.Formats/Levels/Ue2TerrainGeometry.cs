using System;
using System.Collections.Generic;
using Unreal.Formats.Core;
using Unreal.Formats.Textures;

namespace Unreal.Formats.Levels
{
    /// <summary>One drawn layer of a UE2 terrain (ATerrainInfo.Layers[i] with a Texture and an AlphaMap).</summary>
    public sealed class Ue2TerrainLayer
    {
        public int Index;
        /// <summary>Material path of the layer's Texture (resolved by the caller with Ue2Materials).</summary>
        public string Material;
        public string AlphaMap;
        public float UScale = 1f, VScale = 1f;
        /// <summary>Per heightmap vertex: the layer alpha (ATerrainInfo::GetLayerAlpha at the vertex).</summary>
        public byte[] VertexAlpha;
        /// <summary>Per heightmap vertex: texture coordinates (TerrainMatrix applied to the vertex, UE FMatrix row-vector rule).</summary>
        public float[] U, V;
        /// <summary>Triangles (heightmap vertex indices, Unity front-face order) this layer's pass draws.</summary>
        public int[] Triangles;
    }

    /// <summary>
    /// H3.3: the drawable geometry of a UE2 terrain (HP3 Engine.dll; docs/milestones/H3.3.md "terrain"), engine-free:
    /// • Positions: ATerrainInfo.Vertices (serialised world positions, heightmap order x + y·HeightmapX).
    /// • Quads: drawn where QuadVisibilityBitmap has the bit (ATerrainInfo::GetQuadVisibilityBitmap !0x1034ba50:
    ///   index x + y·HeightmapX); split along (x,y)-(x+1,y+1) unless EdgeTurnBitmap has the bit
    ///   (UTerrainSector::GenerateTriangles !0x1052dbf0: triangles (00,01,11),(00,11,10), turned (00,01,10),(10,01,11)).
    /// • Lighting: ATerrainInfo.VertexColors — UTerrainSector::StaticLight (!0x105278e0) writes the zone ambient plus each
    ///   visible light's SampleIntensity per vertex into it, so the serialised colours are the baked vertex lighting.
    /// • Layers: those with a Texture and an AlphaMap (ATerrainInfo::CalcLayerTexCoords !0x10524eb0 skips the others);
    ///   texture coordinates from the layer's serialised TerrainMatrix (the matrix CalcLayerTexCoords builds from
    ///   UScale/VScale/UPan/VPan/TextureRotation/TextureMapAxis/LayerRotation), alpha per vertex from the AlphaMap
    ///   (ATerrainInfo::GetLayerAlpha !0x10524910: pixel (AW·x/HX, AH·y/HY); RGBA8 → alpha byte, L8 → the byte, P8 →
    ///   the palette colour's red byte). Pass 0 draws every visible quad opaque; later passes only triangles with a
    ///   non-zero alpha at a corner (PassShouldRenderTriangle !0x105275f0, simplified to per-layer).
    /// **Not the original (approximation):** one pass per layer (UE2 combines layers into passes by the device's
    /// texture stages: GetRenderCombinationNum), alpha interpolated per vertex (the original samples the alpha map
    /// texture per pixel with heightmap texture coordinates — same map resolution here, so close), decorations
    /// (DecoLayers: grass/stone static meshes) not drawn.
    /// </summary>
    public sealed class Ue2TerrainGeometry
    {
        public string Name;
        public int HX, HY;
        public Vec3[] Positions;
        /// <summary>BGRA as serialised (B low byte).</summary>
        public uint[] Colors;
        public int[] BaseTriangles;
        public List<Ue2TerrainLayer> Layers = new List<Ue2TerrainLayer>();
        public List<string> Problems = new List<string>();
        public int SkippedDecoPaintLayers;

        public static Ue2TerrainGeometry Build(PackageSet set, Package pkg, ExportEntry e)
        {
            var t = TerrainInfoData.Read(pkg, e);
            var g = new Ue2TerrainGeometry { Name = e.Name, HX = t.HeightmapX, HY = t.HeightmapY, Positions = t.Vertices, Colors = t.VertexColors };
            if (g.HX < 2 || g.HY < 2 || t.Vertices.Length != g.HX * g.HY) throw new UFormatException($"{e.Name}: heightmap {g.HX}x{g.HY} with {t.Vertices.Length} vertices");
            if (g.Colors == null || g.Colors.Length != t.Vertices.Length)
            {
                g.Colors = new uint[t.Vertices.Length];
                for (int i = 0; i < g.Colors.Length; i++) g.Colors[i] = 0xFF808080;
            }
            var vis = Bits(t.Properties, "QuadVisibilityBitmap");
            var turn = Bits(t.Properties, "EdgeTurnBitmap");
            bool Bit(uint[] b, int i, bool def) => b == null || (i >> 5) >= b.Length ? def : (b[i >> 5] & (1u << (i & 31))) != 0;

            var baseTris = new List<int>();
            for (int y = 0; y < g.HY - 1; y++)
                for (int x = 0; x < g.HX - 1; x++)
                {
                    int q = x + y * g.HX;
                    if (!Bit(vis, q, true)) continue;
                    AddQuad(g, baseTris, x, y, Bit(turn, q, false), null);
                }
            g.BaseTriangles = baseTris.ToArray();

            var decoMaps = new HashSet<int>();
            try
            {
                var dt = t.Properties.Find("DecoLayers");
                if (dt != null && dt.Type == PropertyType.Array)
                {
                    var r = t.Properties.ValueReader(dt);
                    int n = r.Index();
                    for (int i = 0; i < n && r.Remaining > 0; i++)
                    {
                        var dl = ObjectReader.ReadProperties(pkg, r);
                        int dm = dl.GetObject("DensityMap");
                        if (dm != 0) decoMaps.Add(dm);
                    }
                }
            }
            catch (Exception ex) { g.Problems.Add($"{e.Name} DecoLayers: {ex.Message}"); }
            foreach (var tag in t.Properties.Tags)
            {
                if (tag.Name != "Layers"|| tag.Type != PropertyType.Struct) continue;
                var el = ObjectReader.ReadProperties(pkg, t.Properties.ValueReader(tag));
                int tex = el.GetObject("Texture"), alpha = el.GetObject("AlphaMap");
                if (tex == 0 || alpha == 0) continue;
                // **Not the original (heuristic, uncertain):** a layer whose alpha map is a DecoLayer density map is the
                // level designer's decoration paint layer (HP3_Adv1Express: a red/white checker texture); it is skipped.
                if (decoMaps.Contains(alpha)) { g.SkippedDecoPaintLayers++; continue; }
                var layer = new Ue2TerrainLayer
                {
                    Index = tag.ArrayIndex,
                    Material = LevelMap.RefPathOf(pkg, tex),
                    AlphaMap = LevelMap.RefPathOf(pkg, alpha),
                    UScale = el.GetFloat("UScale", 1f),
                    VScale = el.GetFloat("VScale", 1f),
                };
                try { layer.VertexAlpha = VertexAlphas(set, pkg, alpha, g.HX, g.HY); }
                catch (Exception ex) { g.Problems.Add($"{e.Name} layer {layer.Index} alpha {layer.AlphaMap}: {ex.Message}"); continue; }
                var m = Matrix(pkg, el);
                int n = g.Positions.Length;
                layer.U = new float[n];
                layer.V = new float[n];
                for (int i = 0; i < n; i++)
                {
                    var p = g.Positions[i];
                    if (m != null)
                    {
                        // FMatrix::TransformFVector: V.X·XPlane + V.Y·YPlane + V.Z·ZPlane + WPlane.
                        layer.U[i] = p.X * m[0] + p.Y * m[4] + p.Z * m[8] + m[12];
                        layer.V[i] = p.X * m[1] + p.Y * m[5] + p.Z * m[9] + m[13];
                    }
                    else
                    {
                        layer.U[i] = (i % g.HX) / layer.UScale;
                        layer.V[i] = (i / g.HX) / layer.VScale;
                    }
                }
                if (m == null) g.Problems.Add($"{e.Name} layer {layer.Index}: no TerrainMatrix (heightmap coordinates used)");
                var tris = new List<int>();
                bool first = g.Layers.Count == 0;
                for (int y = 0; y < g.HY - 1; y++)
                    for (int x = 0; x < g.HX - 1; x++)
                    {
                        int q = x + y * g.HX;
                        if (!Bit(vis, q, true)) continue;
                        AddQuad(g, tris, x, y, Bit(turn, q, false), first ? null : layer.VertexAlpha);
                    }
                layer.Triangles = tris.ToArray();
                g.Layers.Add(layer);
            }
            return g;
        }

        /// <summary>Two triangles of quad (x,y), wound so that their front faces up (+Z, Unity's front-face rule after the
        /// axis map); with <paramref name="alpha"/> only triangles with a non-zero corner alpha.</summary>
        static void AddQuad(Ue2TerrainGeometry g, List<int> tris, int x, int y, bool turned, byte[] alpha)
        {
            int v00 = x + y * g.HX, v10 = v00 + 1, v01 = v00 + g.HX, v11 = v01 + 1;
            if (!turned) { Tri(g, tris, v00, v01, v11, alpha); Tri(g, tris, v00, v11, v10, alpha); }
            else { Tri(g, tris, v00, v01, v10, alpha); Tri(g, tris, v10, v01, v11, alpha); }
        }

        static void Tri(Ue2TerrainGeometry g, List<int> tris, int a, int b, int c, byte[] alpha)
        {
            if (alpha != null && alpha[a] == 0 && alpha[b] == 0 && alpha[c] == 0) return;
            var n = Vec3.Cross(g.Positions[b] - g.Positions[a], g.Positions[c] - g.Positions[a]);
            if (n.Z >= 0f) { tris.Add(a); tris.Add(b); tris.Add(c); }
            else { tris.Add(a); tris.Add(c); tris.Add(b); }
        }

        static uint[] Bits(PropertyList props, string name)
        {
            var tag = props.Find(name);
            if (tag == null || tag.Type != PropertyType.Array) return null;
            var r = props.ValueReader(tag);
            int n = r.Index();
            var b = new uint[n];
            for (int i = 0; i < n; i++) b[i] = r.U32();
            return b;
        }

        /// <summary>The layer's TerrainMatrix (struct Matrix {XPlane, YPlane, ZPlane, WPlane}, each Plane {X, Y, Z, W}),
        /// row-major 16 floats, or null when absent.</summary>
        static float[] Matrix(Package pkg, PropertyList layer)
        {
            var tag = layer.Find("TerrainMatrix");
            if (tag == null || tag.Type != PropertyType.Struct) return null;
            var mp = ObjectReader.ReadProperties(pkg, layer.ValueReader(tag));
            var m = new float[16];
            m[15] = 1f;
            bool any = false;
            string[] planes = { "XPlane", "YPlane", "ZPlane", "WPlane" };
            string[] comps = { "X", "Y", "Z", "W" };
            for (int p = 0; p < 4; p++)
            {
                var pt = mp.Find(planes[p]);
                if (pt == null) continue;
                var pl = ObjectReader.ReadProperties(pkg, mp.ValueReader(pt));
                for (int c = 0; c < 4; c++)
                {
                    if (pl.Find(comps[c]) == null) continue;
                    m[p * 4 + c] = pl.GetFloat(comps[c]);
                    any = true;
                }
            }
            return any ? m : null;
        }

        static byte[] VertexAlphas(PackageSet set, Package pkg, int alphaRef, int hx, int hy)
        {
            if (!set.Resolve(pkg, alphaRef, out var ap, out var ae)) throw new UFormatException("unresolved");
            var tex = Texture.Read(ap, ae);
            var mip = tex.Mips[0];
            int aw = mip.USize, ah = mip.VSize;
            byte[] rgba;
            int channel;
            switch (tex.Format)
            {
                case TextureFormat.RGBA8: rgba = TextureDecoder.Decode(tex.Format, mip.Source, mip.DataOffset, mip.DataLength, aw, ah); channel = 3; break;
                case TextureFormat.L8: rgba = TextureDecoder.Decode(tex.Format, mip.Source, mip.DataOffset, mip.DataLength, aw, ah); channel = 0; break;
                case TextureFormat.P8:
                    var pal = tex.LoadPalette(set);
                    rgba = TextureDecoder.Decode(tex.Format, mip.Source, mip.DataOffset, mip.DataLength, aw, ah, pal?.Rgba);
                    channel = 0;
                    break;
                default: throw new UFormatException($"alpha map format {tex.Format}");
            }
            var a = new byte[hx * hy];
            for (int y = 0; y < hy; y++)
                for (int x = 0; x < hx; x++)
                {
                    int px = aw * x / hx, py = ah * y / hy;
                    a[x + y * hx] = rgba[(px + py * aw) * 4 + channel];
                }
            return a;
        }
    }
}
