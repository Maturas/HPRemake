using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using NUnit.Framework;
using UnityEngine;
using Unreal.Formats.Levels.Lighting;

namespace HPRemake.Tests
{
    /// <summary>
    /// Diagnostics for presentation checks (M4.10 round): the UE1 mesh lighting Fluffy gets on Lev5_fluffy (the lights
    /// MeshLighting.Setup selects at fluffy0's location, their colours and the ambient), written to
    /// work\tour\m4_10\checks\fluffy_light.txt. Asserts only that the level's lighting exists.
    /// </summary>
    public sealed class M410ProbeTests
    {
        [Test]
        public void Fluffy_MeshLighting_Probe()
        {
            var src = GameContentSource.Shared;
            if (src == null) Assert.Ignore("HP1 data not present");
            var level = LevelBuilder.Build(src, "Lev5_fluffy", new LevelBuildOptions { Animate = false, Gizmos = false });
            try
            {
                LightingController.Attach(level);
                var d = level.GetComponent<FaithfulLighting.Data>();
                Assert.That(d?.Meshes, Is.Not.Null);
                var sb = new StringBuilder();
                var ci = CultureInfo.InvariantCulture;
                void Probe(string what, float x, float y, float z, float glow, byte amb, float spec)
                {
                    var al = d.Meshes.Setup(new Unreal.Formats.Levels.Vec3(x, y, z), glow, amb, false, false, spec, 170, 0);
                    sb.AppendLine($"{what} at {x.ToString(ci)},{y.ToString(ci)},{z.ToString(ci)}: leaf {al.Leaf} zone {al.Zone} ambient {al.AmbientR:0.000}/{al.AmbientG:0.000}/{al.AmbientB:0.000} glowscale {al.GlowScale:0.00} spec {al.SpecularPower:0.00}");
                    foreach (var l in al.Lights)
                        sb.AppendLine($"   {l.Light.Name} key {l.Key} r {l.Radius:0} col {l.R:0.000}/{l.G:0.000}/{l.B:0.000} at {l.Light.Location.X:0},{l.Light.Location.Y:0},{l.Light.Location.Z:0} hue {l.Light.Hue} sat {l.Light.Saturation} br {l.Light.Brightness}");
                }
                Probe("fluffy0 placed glow", 769.6f, 2107.3f, 86.1f, 1.2f, 40, 1.5f);
                Probe("fluffy0 class glow", 769.6f, 2107.3f, 86.1f, 1f, 75, 1f);
                Probe("fluffy0 +100z", 769.6f, 2107.3f, 186.1f, 1.2f, 40, 1.5f);
                Probe("harry near fluffy", 1100f, 2110f, 40f, 1f, 0, 1f);
                // Skinned-mesh baking: do BakeMesh(…, true) + TransformPoint give world vertices of the drawn size?
                var asset = src.Meshes.Get("HarryPotter.skfluffyMesh");
                if (asset != null)
                {
                    var holder = new GameObject("probe");
                    try
                    {
                        var mats = LevelBuilder.BuildMeshMaterials(src, asset, null, null, 0);
                        var anim = MeshFactory.Instantiate(asset, mats, holder.transform, 2f);
                        var smr = holder.GetComponentInChildren<SkinnedMeshRenderer>();
                        foreach (bool useScale in new[] { true, false })
                        {
                            var baked = new Mesh();
                            smr.BakeMesh(baked, useScale);
                            var b = new Bounds(smr.transform.TransformPoint(baked.vertices[0]), Vector3.zero);
                            foreach (var v in baked.vertices) b.Encapsulate(smr.transform.TransformPoint(v));
                            sb.AppendLine($"BakeMesh useScale={useScale}: world size {b.size.x:0.000}/{b.size.y:0.000}/{b.size.z:0.000} centre {b.center.x:0.000}/{b.center.y:0.000}/{b.center.z:0.000}; renderer bounds size {smr.bounds.size.x:0.000}/{smr.bounds.size.y:0.000}/{smr.bounds.size.z:0.000}; lossy {smr.transform.lossyScale.x:0.0000}");
                            Object.DestroyImmediate(baked);
                        }
                    }
                    finally { Object.DestroyImmediate(holder); }
                }
                FaithfulLighting.Relight(level, 0);
                foreach (var view in level.Actors.Where(a => a != null && a.Animator != null && (string.Equals(a.ActorName, "fluffy0", System.StringComparison.OrdinalIgnoreCase) || a.ActorName.StartsWith("harry", System.StringComparison.OrdinalIgnoreCase))))
                {
                    var r = view.Animator.GetComponent<Renderer>() ?? view.GetComponentInChildren<SkinnedMeshRenderer>();
                    var mesh = r is SkinnedMeshRenderer sm ? sm.sharedMesh : r?.GetComponent<MeshFilter>()?.sharedMesh;
                    var cols = mesh != null ? mesh.colors : null;
                    if (cols == null || cols.Length == 0) { sb.AppendLine($"{view.ActorName}: no vertex colours"); continue; }
                    float cr = 0, cg = 0, cb = 0, mr = 0, mg = 0, mb = 0;
                    foreach (var c in cols) { cr += c.r; cg += c.g; cb += c.b; mr = Mathf.Max(mr, c.r); mg = Mathf.Max(mg, c.g); mb = Mathf.Max(mb, c.b); }
                    int n = cols.Length;
                    var mats = string.Join(", ", r.sharedMaterials.Select(m => m == null ? "null" : $"{m.shader.name}:{(m.mainTexture != null ? m.mainTexture.name : "-")}"));
                    sb.AppendLine($"{view.ActorName} vertex colour mean {cr / n:0.000}/{cg / n:0.000}/{cb / n:0.000} max {mr:0.00}/{mg:0.00}/{mb:0.00} (n {n}) at {view.transform.position}; materials {mats}");
                }
                // Experiment: Fluffy's vertex colour with the 3-light cap (Setup) vs every light within radius (cap 8).
                var fv = level.Actors.FirstOrDefault(a => a != null && a.Animator != null && string.Equals(a.ActorName, "fluffy0", System.StringComparison.OrdinalIgnoreCase));
                var fsmr = fv != null ? fv.GetComponentInChildren<SkinnedMeshRenderer>() : null;
                if (fsmr != null)
                {
                    var loc = UnrealSpace.ToUnreal(fv.transform.position);
                    var baseAl = d.Meshes.Setup(loc, 1.2f, 40, false, false, 1.5f, 170, 0);
                    var allAl = d.Meshes.Setup(loc, 1.2f, 40, false, false, 1.5f, 170, 0);
                    foreach (var l in d.Lighting.Lights)
                    {
                        if (l.Type == Unreal.Formats.Levels.Lighting.LightType.None || l.Brightness == 0 || l.bSpecialLit || allAl.Lights.Any(x => x.Light == l)) continue;
                        var dd = l.Location - loc; float dist = Mathf.Sqrt(Unreal.Formats.Levels.Vec3.Dot(dd, dd));
                        if (dist >= l.WorldRadius || allAl.Lights.Count >= 8) continue;
                        LightTypes.Color(l, LightTypes.Brightness(l, 0), d.Lighting.LevelBrightness, out float lr, out float lg, out float lb);
                        allAl.Lights.Add(new MeshLight { Light = l, Radius = l.WorldRadius, R = lr, G = lg, B = lb, InvFalloffRange = 1f / Mathf.Max(1f, l.WorldRadius - l.RadiusInner * l.WorldRadius / 256f) });
                        sb.AppendLine($"   extra {l.Name} at {dist:0} hue {l.Hue} sat {l.Saturation} br {l.Brightness}");
                    }
                    var baked = new Mesh(); fsmr.BakeMesh(baked, true);
                    var vs = baked.vertices; var ns = baked.normals;
                    foreach (var (label, al) in new[] { ("cap3", baseAl), ("cap8", allAl) })
                    {
                        float sr = 0, sg = 0, sbl = 0;
                        for (int i = 0; i < vs.Length; i++)
                        {
                            var wp = fsmr.transform.TransformPoint(vs[i]); var wn = fsmr.transform.TransformDirection(ns[i]).normalized;
                            var un = new Unreal.Formats.Levels.Vec3(wn.z, wn.x, wn.y);
                            MeshLighting.Shade(al, UnrealSpace.ToUnreal(wp), un, new Unreal.Formats.Levels.Vec3(-un.X, -un.Y, -un.Z), out float cr, out float cg, out float cb);
                            sr += cr; sg += cg; sbl += cb;
                        }
                        sb.AppendLine($"fluffy0 {label}: {al.Lights.Count} lights, vertex mean {sr / vs.Length:0.000}/{sg / vs.Length:0.000}/{sbl / vs.Length:0.000}");
                    }
                    Object.DestroyImmediate(baked);
                }
                var fl = level.Actors.FirstOrDefault(a => string.Equals(a.ActorName, "fluffy0", System.StringComparison.OrdinalIgnoreCase));
                sb.AppendLine("fluffy0 level view: " + (fl == null ? "none" : $"animator {(fl.Animator != null)} drawtype {fl.DrawType} note {fl.Note} class {fl.Props?.ClassName}"));
                string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "..", "work", "tour", "m4_10", "checks"));
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "fluffy_light.txt"), sb.ToString());
                Debug.Log(sb.ToString());
            }
            finally { Object.DestroyImmediate(level.gameObject); }
        }
    }
}
