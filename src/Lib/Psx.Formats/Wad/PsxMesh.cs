using System.Collections.Generic;

namespace Psx.Formats.Wad
{
    /// <summary>
    /// Triangle mesh in PS1 space (y up, right-handed, integer world units).
    /// Every face gets its own vertices because PS1 UVs and colours are per face corner.
    /// </summary>
    public sealed class PsxMesh
    {
        public readonly List<(int x, int y, int z)> Positions = new List<(int, int, int)>();
        /// <summary>Gouraud colour per vertex; 128 = 1.0 (PS1 texture modulation: texel * colour / 128).</summary>
        public readonly List<(byte r, byte g, byte b)> Colours = new List<(byte, byte, byte)>();
        /// <summary>Raw texel coordinates inside the texture page (0..255), as the GPU primitive takes them.</summary>
        public readonly List<(byte u, byte v)> TexelUv = new List<(byte, byte)>();
        /// <summary>Texture record per vertex, -1 = untextured.</summary>
        public readonly List<int> Texture = new List<int>();
        public readonly List<int> Indices = new List<int>();
        /// <summary>Face flags per triangle (world/model face u16 flags: 0x800 quad, 0x2000 semi-transparent primitive, 0x4000 no vertex colour).</summary>
        public readonly List<int> TriFlags = new List<int>();
        /// <summary>Model vertex index per vertex (object models; -1 for world faces): lets a renderer skin per segment.</summary>
        public readonly List<int> Source = new List<int>();
        /// <summary>P1.3: world chunk index per triangle (world meshes; empty for models): the per-chunk visibility (portals).</summary>
        public readonly List<int> TriChunk = new List<int>();
        public int FaceCount;

        /// <summary>
        /// Adds one PS1 face: 3 or 4 corners (a, b, c, e). Quads are strips: triangles (0,1,2) and (1,3,2).
        /// </summary>
        public void AddFace((int x, int y, int z)[] p, (byte r, byte g, byte b)[] c, Xspt tex, int texId, bool quad, int flags = 0, int[] src = null)
        {
            int baseIdx = Positions.Count;
            int n = quad ? 4 : 3;
            bool textured = tex != null && texId < tex.TextureCount;
            var r = textured ? tex.Records[texId] : default;
            for (int k = 0; k < n; k++)
            {
                Positions.Add(p[k]);
                Colours.Add(c[k]);
                if (textured)
                {
                    byte u = k == 0 ? r.U0 : k == 1 ? r.U1 : k == 2 ? r.U2 : r.U3;
                    byte v = k == 0 ? r.V0 : k == 1 ? r.V1 : k == 2 ? r.V2 : r.V3;
                    TexelUv.Add((u, v));
                }
                else TexelUv.Add((0, 0));
                Texture.Add(textured ? texId : -1);
                Source.Add(src != null ? src[k] : -1);
            }
            Indices.Add(baseIdx); Indices.Add(baseIdx + 1); Indices.Add(baseIdx + 2);
            TriFlags.Add(flags);
            if (quad) { Indices.Add(baseIdx + 1); Indices.Add(baseIdx + 3); Indices.Add(baseIdx + 2); TriFlags.Add(flags); }
            FaceCount++;
        }

        /// <summary>
        /// The world: each chunk's model rotated and translated by its placement, with the first baked vertex-colour
        /// set (grey 128 where a chunk has none). Same walk as wad_export.py --world; faces with an out-of-range index are skipped.
        /// </summary>
        public static PsxMesh BuildWorld(Xspd x, Xspt tex, System.Func<int, int> chunkModel = null)
        {
            var mesh = new PsxMesh();
            var m = x.Map;
            if (m == null) return mesh;
            var d = x.D;
            var vcol = new Dictionary<int, int>();
            foreach (var (chunk, off, _, _) in m.VertexColours) vcol[chunk] = off;
            var pts = new List<(int, int, int)>();
            var cols = new List<(byte, byte, byte)>();
            var fp = new (int, int, int)[4];
            var fc = new (byte, byte, byte)[4];
            for (int ci = 0; ci < m.NChunks; ci++)
            {
                int cr = m.ChunkRec + ci * 24;
                int cx = Bin.S32(d, cr + 8), cy = Bin.S32(d, cr + 12), cz = Bin.S32(d, cr + 16);
                // The world draw selects one of four yaw matrices using bits 10–11 (EURO1.GAM!0x1AE60).
                int quarterTurns = Bin.U16(d, cr + 2) >> 10 & 3;
                int orig = Bin.S32(d, m.ChunkModel + ci * 4), cur = chunkModel != null ? chunkModel(ci) : orig;
                if (cur < 0 || cur >= x.WorldModels.Count) continue;
                var wm = x.WorldModels[cur];
                pts.Clear(); cols.Clear();
                // the baked colour set belongs to the chunk's original model (the runtime colour swap is not ported)
                bool hasCol = vcol.TryGetValue(ci, out int coff) && cur == orig;
                for (int i = 0; i < wm.NVerts; i++)
                {
                    int v = wm.Verts + i * 8;
                    int vx = Bin.S16(d, v), vy = Bin.S16(d, v + 2), vz = Bin.S16(d, v + 4);
                    var (rx, rz) = quarterTurns switch
                    {
                        1 => (vz, -vx),
                        2 => (-vx, -vz),
                        3 => (-vz, vx),
                        _ => (vx, vz),
                    };
                    pts.Add((cx + rx, cy + vy, cz + rz));
                    cols.Add(hasCol ? (d[coff + i * 4], d[coff + i * 4 + 1], d[coff + i * 4 + 2]) : ((byte)128, (byte)128, (byte)128));
                }
                for (int i = 0; i < wm.NFaces; i++)
                {
                    int f = wm.Faces + i * 12;
                    int a = Bin.U16(d, f), b = Bin.U16(d, f + 2), c = Bin.U16(d, f + 4), e = Bin.U16(d, f + 6);
                    int texId = Bin.U16(d, f + 8), flags = Bin.U16(d, f + 10);
                    if (a >= wm.NVerts || b >= wm.NVerts || c >= wm.NVerts || e >= wm.NVerts) continue;
                    bool quad = (flags & 0x800) != 0;
                    int[] idx = { a, b, c, e };
                    for (int k = 0; k < 4; k++) { fp[k] = pts[idx[k]]; fc[k] = cols[idx[k]]; }
                    mesh.AddFace(fp, fc, tex, texId, quad, flags);
                    while (mesh.TriChunk.Count < mesh.TriFlags.Count) mesh.TriChunk.Add(ci);
                }
            }
            return mesh;
        }

        /// <summary>Object model <paramref name="index"/> in model space (unlit: colour 128). Face: s16 normal xyz, u16, 4 x u16 index, u16 tex, u16 flags.</summary>
        public static PsxMesh BuildModel(Xspd x, int index, Xspt tex) => BuildModel(x, index, tex, null);

        /// <summary>Backdrop model with the UV order used by the sky draw (HP1 !0x46810, HP2 !0x4C330).</summary>
        public static PsxMesh BuildBackdrop(Xspd x, int index, Xspt tex)
        {
            var flatTextures = new HashSet<int>();
            var model = x.Models[index];
            for (int i = 0; i < model.NFaces; i++)
            {
                int f = model.Faces + i * 20;
                int id = Bin.U16(x.D, f + 16);
                if ((Bin.U16(x.D, f + 18) & 0x800) == 0 || id >= tex.TextureCount) continue;
                var r = tex.Records[id];
                if (System.Math.Abs(r.U0 - r.U1) < 2) flatTextures.Add(id);
            }
            return BuildModel(x, index, tex, flatTextures);
        }

        static PsxMesh BuildModel(Xspd x, int index, Xspt tex, HashSet<int> flatBackdropTextures)
        {
            var mesh = new PsxMesh();
            var mi = x.Models[index];
            var d = x.D;
            var fp = new (int, int, int)[4];
            var fc = new (byte, byte, byte)[4];
            for (int i = 0; i < mi.NFaces; i++)
            {
                int f = mi.Faces + i * 20;
                int a = Bin.U16(d, f + 8), b = Bin.U16(d, f + 10), c = Bin.U16(d, f + 12), e = Bin.U16(d, f + 14);
                int texId = Bin.U16(d, f + 16), flags = Bin.U16(d, f + 18);
                bool quad = (flags & 0x800) != 0;
                int[] idx = { a, b, c, e };
                bool ok = true;
                for (int k = 0; k < (quad ? 4 : 3); k++)
                {
                    if (idx[k] >= mi.NVerts) { ok = false; break; }
                    int v = mi.Verts + idx[k] * 8;
                    fp[k] = (Bin.S16(d, v), Bin.S16(d, v + 2), Bin.S16(d, v + 4));
                    fc[k] = (128, 128, 128);
                }
                if (!ok) continue;
                int vertex = mesh.Positions.Count;
                mesh.AddFace(fp, fc, tex, texId, quad, flags, idx);
                if (flatBackdropTextures == null || texId >= tex.TextureCount) continue;
                var record = tex.Records[texId];
                if (flatBackdropTextures.Contains(texId))
                {
                    // Native copies this single texel to a solid patch in VRAM before drawing.
                    for (int k = 0; k < (quad ? 4 : 3); k++) mesh.TexelUv[vertex + k] = (record.U2, record.V2);
                }
                else if (!quad)
                {
                    mesh.TexelUv[vertex] = (record.U2, record.V2);
                    mesh.TexelUv[vertex + 2] = (record.U3, record.V3);
                }
            }
            return mesh;
        }
    }
}
