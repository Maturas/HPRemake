using Unreal.Formats.Core;
using Unreal.Formats.Levels;
using Unreal.Formats.Textures;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>H3.9 T7 (owner feedback FB1119 T7, "train geometry broken: missing ceilings and floors"): manual probe of an
/// HP3 map's BSP â€” which nodes the Unity level builder's rules draw and which they drop, per surface material.</summary>
public class Hp3GeometryProbeTests
{
    readonly ITestOutputHelper _o;
    public Hp3GeometryProbeTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void ProbeBspNodes()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get(Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Adv1Express");
        var map = LevelMap.Load(pkg);
        var m = map.MainModel;
        _o.WriteLine(m.ToString());
        _o.WriteLine($"sections {m.Sections.Length}, nodes {m.Nodes.Length}, surfs {m.Surfs.Length}, leftover {m.Leftover}");
        var stats = new SortedDictionary<string, int[]>();
        int badSection = 0, badRange = 0, few = 0;
        int[] perSection = new int[m.Sections.Length];
        for (int i = 0; i < m.Nodes.Length; i++)
        {
            var n = m.Nodes[i];
            string tex = n.iSurf >= 0 && n.iSurf < m.Surfs.Length ? map.RefPath(m.Surfs[n.iSurf].Texture) ?? "-" : "?";
            uint sf = n.iSurf >= 0 && n.iSurf < m.Surfs.Length ? m.Surfs[n.iSurf].PolyFlags : 0;
            float nz = n.iSurf >= 0 && n.iSurf < m.Surfs.Length ? m.Surfs[n.iSurf].Plane.Normal.Z : 0;
            string dir = nz > 0.7f ? "up" : nz < -0.7f ? "down" : "side";
            string key = $"{tex} {dir} sf={sf:x}";
            if (!stats.TryGetValue(key, out var c)) stats[key] = c = new int[6];
            c[0]++;
            if (n.NumVertices < 3) { few++; c[1]++; continue; }
            if (n.iSection < 0 || n.iSection >= m.Sections.Length) { badSection++; c[2]++; continue; }
            var sec = m.Sections[n.iSection];
            perSection[n.iSection]++;
            if (n.iFirstVertex < 0 || n.iFirstVertex + n.NumVertices > sec.Vertices.Length) { badRange++; c[3]++; continue; }
            if ((sec.PolyFlags & 1) != 0 || (sf & (1u | 0x04000000u)) != 0) { c[4]++; continue; }
            c[5]++;
        }
        _o.WriteLine($"nodes <3 verts {few}, bad section {badSection}, bad vertex range {badRange}");
        for (int s = 0; s < m.Sections.Length; s++)
        {
            var sec = m.Sections[s];
            _o.WriteLine($"SEC {s} mat {map.RefPath(sec.Material)} flags {sec.PolyFlags:x} NumNodes {sec.NumNodes} counted {perSection[s]} verts {sec.Vertices.Length} lm {sec.iLightMapTexture}");
        }
        foreach (var kv in stats) _o.WriteLine($"SURF {kv.Key}: nodes {kv.Value[0]} few {kv.Value[1]} badsec {kv.Value[2]} badrange {kv.Value[3]} dropped {kv.Value[4]} drawn {kv.Value[5]}");
        // Backdrop / filter nodes: where they are.
        uint mask = Convert.ToUInt32(Environment.GetEnvironmentVariable("PROBE_FLAGS") ?? "80", 16);
        for (int i = 0; i < m.Nodes.Length; i++)
        {
            var n = m.Nodes[i];
            if (n.iSurf < 0 || n.iSurf >= m.Surfs.Length || (m.Surfs[n.iSurf].PolyFlags & mask) == 0) continue;
            var sec = m.Sections[n.iSection];
            Vec3 c = default, lo = new Vec3(1e9f, 1e9f, 1e9f), hi = new Vec3(-1e9f, -1e9f, -1e9f);
            for (int k = 0; k < n.NumVertices; k++)
            {
                var p = sec.Vertices[n.iFirstVertex + k].Position;
                c = c + p;
                lo = new Vec3(Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y), Math.Min(lo.Z, p.Z));
                hi = new Vec3(Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y), Math.Max(hi.Z, p.Z));
            }
            var s = m.Surfs[n.iSurf];
            _o.WriteLine($"NODE {i} surf {n.iSurf} {map.RefPath(s.Texture)} sf {s.PolyFlags:x} N ({s.Plane.Normal.X:0.00},{s.Plane.Normal.Y:0.00},{s.Plane.Normal.Z:0.00}) zones {n.iZone0}/{n.iZone1} box ({lo.X:0},{lo.Y:0},{lo.Z:0})..({hi.X:0},{hi.Y:0},{hi.Z:0}) actor {map.RefPath(s.Actor)}");
        }
        for (int z = 0; z < m.Zones.Length; z++)
        {
            string zn = map.RefPath(m.Zones[z].ZoneActor);
            _o.WriteLine($"ZONE {z} {zn}");
        }
        foreach (var a in map.Actors)
        {
            if (a.Properties == null || !(a.ClassName.Contains("Zone") )) continue;
            _o.WriteLine($"ZACT {a.ClassName} {a.Name}: " + string.Join(", ", a.Properties.Tags.Select(t => t.Name + (t.Type == PropertyType.Bool ? "=" + t.BoolValue : t.Type == PropertyType.Object ? "=" + map.RefPath(a.Properties.GetObject(t.Name, t.ArrayIndex)) : ""))));
        }
    }

    /// <summary>Vertical coverage map: for each (X, Y) of a grid, the first drawn polygon above Z0 that faces down (ceiling)
    /// and below Z0 that faces up (floor). PNG: R = no ceiling, B = no floor.</summary>
    [SkippableFact]
    public void ProbeCeilingCoverage()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get(Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Adv1Express");
        var map = LevelMap.Load(pkg);
        var m = map.MainModel;
        float x0 = -5408, x1 = 9952, y0 = -240, y1 = 240, step = 8;
        float z0 = float.Parse(Environment.GetEnvironmentVariable("PROBE_Z") ?? "60", System.Globalization.CultureInfo.InvariantCulture);
        var polys = new List<(Vec3[] P, Vec3 N, string Tex, uint Flags, int Node)>();
        for (int i = 0; i < m.Nodes.Length; i++)
        {
            var n = m.Nodes[i];
            if (n.NumVertices < 3 || n.iSection < 0 || n.iSurf < 0) continue;
            var s = m.Surfs[n.iSurf];
            if (Math.Abs(s.Plane.Normal.Z) < 0.2f) continue;
            var sec = m.Sections[n.iSection];
            var p = new Vec3[n.NumVertices];
            for (int k = 0; k < p.Length; k++) p[k] = sec.Vertices[n.iFirstVertex + k].Position;
            polys.Add((p, s.Plane.Normal, map.RefPath(s.Texture), s.PolyFlags | sec.PolyFlags, i));
        }
        int w = (int)((x1 - x0) / step), h = (int)((y1 - y0) / step);
        var rgba = new byte[w * h * 4];
        int noCeil = 0, noFloor = 0;
        var ceilTex = new SortedDictionary<string, int>();
        for (int iy = 0; iy < h; iy++)
            for (int ix = 0; ix < w; ix++)
            {
                float x = x0 + (ix + 0.5f) * step, y = y0 + (iy + 0.5f) * step;
                float bestUp = 1e9f, bestDown = -1e9f; string tUp = null;
                foreach (var (P, N, Tex, Flags, Node) in polys)
                {
                    if (!Inside(P, x, y)) continue;
                    // z on the plane through P[0] with normal N
                    float z = P[0].Z - (N.X * (x - P[0].X) + N.Y * (y - P[0].Y)) / N.Z;
                    bool invisible = (Flags & (1u | 0x04000000u)) != 0;
                    if (invisible) continue;
                    if (z > z0 && N.Z < 0 && z < bestUp) { bestUp = z; tUp = $"{Tex} sf{Flags:x} z{z:0}"; }
                    if (z < z0 && N.Z > 0 && z > bestDown) bestDown = z;
                }
                int o = ((h - 1 - iy) * w + ix) * 4;
                bool c = bestUp < 1e8f, f = bestDown > -1e8f;
                if (!c) noCeil++; else ceilTex[tUp] = ceilTex.TryGetValue(tUp, out var cc) ? cc + 1 : 1;
                if (!f) noFloor++;
                rgba[o] = (byte)(c ? 0 : 255); rgba[o + 1] = (byte)(c && f ? 160 : 0); rgba[o + 2] = (byte)(f ? 0 : 255); rgba[o + 3] = 255;
            }
        _o.WriteLine($"grid {w}x{h} at z0 {z0}: no ceiling {noCeil}, no floor {noFloor}");
        foreach (var kv in ceilTex) _o.WriteLine($"CEIL {kv.Value} {kv.Key}");
        PngWriter.WriteRgba(Path.Combine(Environment.GetEnvironmentVariable("PROBE_OUT") ?? Path.GetTempPath(), $"coverage_z{z0}.png"), w, h, rgba);
    }

    /// <summary>T7 cause: the level builder decided each BSP fan's winding from its first three vertices; with collinear
    /// first vertices (T-junction points on an edge) the test is 0 or noise. Newell's normal over the whole polygon.</summary>
    [SkippableFact]
    public void ProbeWinding()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get(Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Adv1Express");
        var map = LevelMap.Load(pkg);
        var m = map.MainModel;
        var bad = new SortedDictionary<string, int[]>();
        for (int i = 0; i < m.Nodes.Length; i++)
        {
            var n = m.Nodes[i];
            if (n.NumVertices < 3 || n.iSection < 0 || n.iSurf < 0) continue;
            var sec = m.Sections[n.iSection];
            var surfN = m.Surfs[n.iSurf].Plane.Normal;
            var p0 = sec.Vertices[n.iFirstVertex].Position;
            var p1 = sec.Vertices[n.iFirstVertex + 1].Position;
            var p2 = sec.Vertices[n.iFirstVertex + 2].Position;
            bool firstThree = Vec3.Dot(Vec3.Cross(p1 - p0, p2 - p0), surfN) < 0f;
            var nw = new Vec3(0, 0, 0);
            for (int k = 0; k < n.NumVertices; k++)
            {
                var a = sec.Vertices[n.iFirstVertex + k].Position;
                var b = sec.Vertices[n.iFirstVertex + (k + 1) % n.NumVertices].Position;
                nw = nw + Vec3.Cross(a, b);
            }
            // Newell/area normal: Σ a×b (orientation of the whole polygon, same convention as Cross(p1−p0, p2−p0)).
            bool newell = Vec3.Dot(nw, surfN) < 0f;
            string key = map.RefPath(m.Surfs[n.iSurf].Texture) ?? "-";
            if (!bad.TryGetValue(key, out var c)) bad[key] = c = new int[2];
            c[0]++;
            if (firstThree != newell) c[1]++;
        }
        foreach (var kv in bad) _o.WriteLine($"WIND {kv.Key}: nodes {kv.Value[0]} first-three test wrong {kv.Value[1]}");
    }

    static bool Inside(Vec3[] p, float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
            if ((p[i].Y > y) != (p[j].Y > y) && x < (p[j].X - p[i].X) * (y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
        return inside;
    }

    /// <summary>Every placed actor with a StaticMesh: class, mesh, whether it resolves, bHidden, location.</summary>
    [SkippableFact]
    public void ProbeStaticMeshActors()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var set = game.Packages;
        var pkg = set.Get(Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Adv1Express");
        var map = LevelMap.Load(pkg);
        var byMesh = new SortedDictionary<string, int>();
        foreach (var a in map.Actors)
        {
            if (a.Properties == null) continue;
            int mref = a.Properties.GetObject("StaticMesh");
            if (mref == 0) continue;
            string path = map.RefPath(mref);
            bool ok = set.Resolve(pkg, mref, out var mp, out var me);
            string cls = ok ? me.ClassName : "UNRESOLVED";
            bool hid = a.Properties.Has("bHidden") && a.Properties.GetBool("bHidden");
            int dt = a.Properties.GetByte("DrawType", 255);
            a.Properties.TryGetVector("Location", out var x, out var y, out var z);
            string key = $"{a.ClassName} {path} [{cls}] hidden={hid} dt={dt}";
            byMesh[key] = byMesh.TryGetValue(key, out var c) ? c + 1 : 1;
            if (Environment.GetEnvironmentVariable("PROBE_ALL") != null)
                _o.WriteLine($"ACT {a.Name} {key} at {x:0},{y:0},{z:0}");
        }
        foreach (var kv in byMesh) _o.WriteLine($"SM {kv.Value} Ă— {kv.Key}");
    }
}

