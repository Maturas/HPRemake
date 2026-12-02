using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// Writes BSP polygons as a glTF 2.0 binary (.glb): one material per texture (named by the texture path
    /// "Package.Group.Texture", no images), one mesh "BSP" with a primitive per material, and a separate mesh
    /// "FakeBackdrop" for sky-portal surfaces (PF_FakeBackdrop), and optionally a mesh "Movers" (mover brushes at
    /// their saved positions). Two-sided surfaces get explicit back faces.
    ///
    /// Coordinates: glTF is right-handed Y-up; Unreal is left-handed Z-up. A vertex (X, Y, Z) is written as
    /// (X, Z, Y) * Scale (one axis swap = handedness change, no mirroring of the level). The swap reverses the
    /// numeric winding, and FPoly::CalcNormal (Engine.dll!0x961f0) defines the front as the side of
    /// Σ (V[i-1]-V0) x (V[i]-V0), so triangles are emitted as (0, i, i-1) to be counter-clockwise from the
    /// front in glTF. Units: Unreal units unless Scale is changed.
    /// </summary>
    public sealed class BspGlb
    {
        public float Scale = 1f;

        sealed class Prim
        {
            public readonly List<float> Pos = new List<float>(), Nrm = new List<float>(), Uv = new List<float>();
            public readonly List<uint> Idx = new List<uint>();
            public int Material;
        }

        sealed class Mat
        {
            public string Name;
            public uint Flags;
            public TextureInfo Tex;
        }

        public int TriangleCount { get; private set; }
        public int PolygonCount { get; private set; }

        /// <param name="movers">Optional mover polygons (already in world space, see BrushGeometry): mesh "Movers".</param>
        public byte[] Build(IEnumerable<BspPolygon> polys, string sceneName, IEnumerable<BspPolygon> movers = null)
        {
            var mats = new List<Mat>();
            var matIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var main = new Dictionary<int, Prim>();
            var sky = new Dictionary<int, Prim>();
            var mov = new Dictionary<int, Prim>();
            TriangleCount = 0;
            PolygonCount = 0;

            var all = new List<(BspPolygon, bool)>();
            foreach (var p in polys) all.Add((p, false));
            if (movers != null) foreach (var p in movers) all.Add((p, true));
            foreach (var (p, isMover) in all)
            {
                string mname = p.Texture?.Path ?? (p.TextureRef == 0 ? "None" : "Unresolved");
                if (!matIndex.TryGetValue(mname, out int mi))
                {
                    mi = mats.Count;
                    matIndex[mname] = mi;
                    mats.Add(new Mat { Name = mname, Tex = p.Texture });
                }
                mats[mi].Flags |= p.PolyFlags;
                var target = isMover ? mov : (p.PolyFlags & PolyFlags.FakeBackdrop) != 0 ? sky : main;
                if (!target.TryGetValue(mi, out var prim)) target[mi] = prim = new Prim { Material = mi };

                bool twoSided = (p.PolyFlags & PolyFlags.TwoSided) != 0;
                AddPolygon(prim, p, false);
                if (twoSided) AddPolygon(prim, p, true);
                PolygonCount++;
            }

            // ---- binary buffer ----
            var bin = new MemoryStream();
            var bw = new BinaryWriter(bin);
            var json = new StringBuilder();
            var accessors = new List<string>();
            var views = new List<string>();
            var meshes = new List<string>();

            string MeshJson(string name, Dictionary<int, Prim> prims)
            {
                var ps = new List<string>();
                foreach (var kv in prims)
                {
                    var pr = kv.Value;
                    int vcount = pr.Pos.Count / 3;
                    float[] mn = { float.MaxValue, float.MaxValue, float.MaxValue }, mx = { float.MinValue, float.MinValue, float.MinValue };
                    for (int i = 0; i < pr.Pos.Count; i++)
                    {
                        mn[i % 3] = Math.Min(mn[i % 3], pr.Pos[i]);
                        mx[i % 3] = Math.Max(mx[i % 3], pr.Pos[i]);
                    }
                    int aPos = AddAccessor(bw, views, accessors, pr.Pos, vcount, "VEC3", 34962,
                        $",\"min\":[{F(mn[0])},{F(mn[1])},{F(mn[2])}],\"max\":[{F(mx[0])},{F(mx[1])},{F(mx[2])}]");
                    int aNrm = AddAccessor(bw, views, accessors, pr.Nrm, vcount, "VEC3", 34962, "");
                    int aUv = AddAccessor(bw, views, accessors, pr.Uv, vcount, "VEC2", 34962, "");
                    int aIdx = AddIndices(bw, views, accessors, pr.Idx);
                    ps.Add($"{{\"attributes\":{{\"POSITION\":{aPos},\"NORMAL\":{aNrm},\"TEXCOORD_0\":{aUv}}},\"indices\":{aIdx},\"material\":{pr.Material},\"mode\":4}}");
                }
                return $"{{\"name\":{Q(name)},\"primitives\":[{string.Join(",", ps)}]}}";
            }

            var nodes = new List<string>();
            if (main.Count > 0) { meshes.Add(MeshJson("BSP", main)); nodes.Add($"{{\"name\":\"BSP\",\"mesh\":{meshes.Count - 1}}}"); }
            if (sky.Count > 0) { meshes.Add(MeshJson("FakeBackdrop", sky)); nodes.Add($"{{\"name\":\"FakeBackdrop\",\"mesh\":{meshes.Count - 1}}}"); }
            if (mov.Count > 0) { meshes.Add(MeshJson("Movers", mov)); nodes.Add($"{{\"name\":\"Movers\",\"mesh\":{meshes.Count - 1}}}"); }

            var matJson = new List<string>();
            foreach (var m in mats)
            {
                uint f = m.Flags | (m.Tex?.PolyFlags ?? 0);
                string alpha = (f & (PolyFlags.Translucent | PolyFlags.Modulated)) != 0 ? "\"alphaMode\":\"BLEND\","
                             : (f & PolyFlags.Masked) != 0 ? "\"alphaMode\":\"MASK\"," : "";
                string extras = $"\"extras\":{{\"polyFlags\":{f},\"polyFlagNames\":{Q(PolyFlags.Describe(f))}," +
                                $"\"uSize\":{m.Tex?.USize ?? 0},\"vSize\":{m.Tex?.VSize ?? 0},\"textureClass\":{Q(m.Tex?.ClassName ?? "")},\"resolved\":{((m.Tex?.Found ?? false) ? "true" : "false")}}}";
                matJson.Add($"{{\"name\":{Q(m.Name)},{alpha}\"pbrMetallicRoughness\":{{\"baseColorFactor\":[0.8,0.8,0.8,1],\"metallicFactor\":0,\"roughnessFactor\":1}},{extras}}}");
            }

            var nodeIdx = new List<string>();
            for (int i = 0; i < nodes.Count; i++) nodeIdx.Add(i.ToString(CultureInfo.InvariantCulture));
            bw.Flush();
            // glTF arrays must not be empty when present (e.g. map Entry has no BSP surfaces): omit empty ones.
            json.Append("{\"asset\":{\"version\":\"2.0\",\"generator\":\"HPRemake Unreal.Formats.Levels\"},");
            json.Append($"\"scene\":0,\"scenes\":[{{\"name\":{Q(sceneName)}{(nodes.Count > 0 ? ",\"nodes\":[" + string.Join(",", nodeIdx) + "]" : "")}}}]");
            void Arr(string name, List<string> items)
            {
                if (items.Count > 0) json.Append($",\"{name}\":[{string.Join(",", items)}]");
            }
            Arr("nodes", nodes);
            Arr("meshes", meshes);
            Arr("materials", matJson);
            Arr("accessors", accessors);
            Arr("bufferViews", views);
            if (bin.Length > 0) json.Append($",\"buffers\":[{{\"byteLength\":{bin.Length}}}]");
            json.Append('}');
            return Pack(json.ToString(), bin.ToArray());
        }

        void AddPolygon(Prim prim, BspPolygon p, bool back)
        {
            uint baseIndex = (uint)(prim.Pos.Count / 3);
            var n = p.Normal;
            float nl = n.Length;
            if (nl > 0) n = n * (1f / nl);
            if (back) n = n * -1f;
            for (int k = 0; k < p.Vertices.Length; k++)
            {
                var v = p.Vertices[k];
                prim.Pos.Add(v.X * Scale); prim.Pos.Add(v.Z * Scale); prim.Pos.Add(v.Y * Scale);
                prim.Nrm.Add(n.X); prim.Nrm.Add(n.Z); prim.Nrm.Add(n.Y);
                prim.Uv.Add(p.UVs[k].X); prim.Uv.Add(p.UVs[k].Y);
            }
            for (int i = 2; i < p.Vertices.Length; i++)
            {
                prim.Idx.Add(baseIndex);
                if (!back) { prim.Idx.Add(baseIndex + (uint)i); prim.Idx.Add(baseIndex + (uint)i - 1); }
                else { prim.Idx.Add(baseIndex + (uint)i - 1); prim.Idx.Add(baseIndex + (uint)i); }
                TriangleCount++;
            }
        }

        static int AddAccessor(BinaryWriter bw, List<string> views, List<string> accessors, List<float> data, int count, string type, int target, string extra)
        {
            Align(bw);
            long off = bw.BaseStream.Position;
            foreach (var f in data) bw.Write(f);
            views.Add($"{{\"buffer\":0,\"byteOffset\":{off},\"byteLength\":{data.Count * 4},\"target\":{target}}}");
            accessors.Add($"{{\"bufferView\":{views.Count - 1},\"componentType\":5126,\"count\":{count},\"type\":\"{type}\"{extra}}}");
            return accessors.Count - 1;
        }

        static int AddIndices(BinaryWriter bw, List<string> views, List<string> accessors, List<uint> idx)
        {
            Align(bw);
            long off = bw.BaseStream.Position;
            foreach (var i in idx) bw.Write(i);
            views.Add($"{{\"buffer\":0,\"byteOffset\":{off},\"byteLength\":{idx.Count * 4},\"target\":34963}}");
            accessors.Add($"{{\"bufferView\":{views.Count - 1},\"componentType\":5125,\"count\":{idx.Count},\"type\":\"SCALAR\"}}");
            return accessors.Count - 1;
        }

        static void Align(BinaryWriter bw)
        {
            while (bw.BaseStream.Position % 4 != 0) bw.Write((byte)0);
        }

        /// <summary>GLB container: 12-byte header, JSON chunk (space padded), BIN chunk (zero padded).</summary>
        public static byte[] Pack(string json, byte[] bin)
        {
            var jb = Encoding.UTF8.GetBytes(json);
            int jlen = (jb.Length + 3) & ~3;
            int blen = (bin.Length + 3) & ~3;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(0x46546C67u); // "glTF"
            w.Write(2u);
            w.Write((uint)(12 + 8 + jlen + (bin.Length > 0 ? 8 + blen : 0)));
            w.Write((uint)jlen);
            w.Write(0x4E4F534Au); // "JSON"
            w.Write(jb);
            for (int i = jb.Length; i < jlen; i++) w.Write((byte)0x20);
            if (bin.Length > 0)
            {
                w.Write((uint)blen);
                w.Write(0x004E4942u); // "BIN\0"
                w.Write(bin);
                for (int i = bin.Length; i < blen; i++) w.Write((byte)0);
            }
            w.Flush();
            return ms.ToArray();
        }

        static string F(float f) => f.ToString("R", CultureInfo.InvariantCulture);

        static string Q(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
