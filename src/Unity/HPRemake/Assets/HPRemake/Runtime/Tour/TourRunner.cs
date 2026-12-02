using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using HPRemake.Content;
using Unreal.Formats.Levels;
using UnityEngine;

namespace HPRemake.Tour
{
    public sealed class TourOptions
    {
        public string Name = "m1";
        public string OutDir;
        /// <summary>Maps to visit (null = every map of the catalog).</summary>
        public List<string> Maps;
        public bool Turntables = true;
        /// <summary>Lighting modes to capture (default: every registered/available mode).</summary>
        public List<LightingMode> Modes;

        /// <summary>Parses -tour &lt;name&gt; [-tourOut dir] [-tourMaps a,b] [-tourNoTurntables].</summary>
        public static TourOptions FromCommandLine()
        {
            var a = Environment.GetCommandLineArgs();
            TourOptions o = null;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] == "-tour" && i + 1 < a.Length) (o ??= new TourOptions()).Name = a[i + 1];
            }
            if (o == null) return null;
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] == "-tourOut") o.OutDir = a[i + 1];
                if (a[i] == "-tourMaps") o.Maps = a[i + 1].Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            }
            if (Array.IndexOf(a, "-tourNoTurntables") >= 0) o.Turntables = false;
            return o;
        }
    }

    /// <summary>
    /// The scripted tour (handover §8): loads every map, captures the player start in 4 directions plus preset views,
    /// in every lighting mode available, at 16:9 and 4:3, and writes a CSV of load times, memory and counts.
    /// Runs synchronously so it works in batch mode outside the player loop (edit mode) and in a player.
    /// Output: work\tour\&lt;name&gt;\ (images per map, tour.csv, problems.txt).
    /// </summary>
    public static class TourRunner
    {
        public static readonly (string name, int w, int h)[] Aspects = { ("16x9", 1280, 720), ("4x3", 960, 720) };

        /// <summary>
        /// HP1 view: FovAngle 90 (PlayerPawn default; traced on PotCam0 in work\ref\hp1\traces\unity_potcam_tut1.csv),
        /// horizontal, for the 4:3 screen. Not the original: wider screens keep the 4:3 vertical angle and see more to
        /// the sides (Hor+); UE1 keeps the horizontal angle (Vert−). The widescreen rule is the owner's call (handover §6.1).
        /// </summary>
        public static float VerticalFov => Mathf.Atan(Mathf.Tan(45f * Mathf.Deg2Rad) * 3f / 4f) * 2f * Mathf.Rad2Deg;

        public static string DefaultOutDir(string name)
        {
            var root = GameContentSource.FindHp1Root();
            string repo = root != null ? Path.GetDirectoryName(Path.GetFullPath(root)) : Directory.GetCurrentDirectory();
            return Path.Combine(repo, "work", "tour", name);
        }

        public static int Run(TourOptions opt, Action<string> log = null)
        {
            log ??= s => Debug.Log("[Tour] " + s);
            var src = GameContentSource.Shared ?? throw new InvalidOperationException("HP1 data not found");
            string outDir = opt.OutDir ?? DefaultOutDir(opt.Name);
            Directory.CreateDirectory(outDir);
            var maps = opt.Maps ?? src.CatalogOf(AssetKind.Map).Select(e => e.Package).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var csv = new StringBuilder();
            csv.AppendLine("map,load_ms,parse_ms,decode_ms,build_ms,bsp_polygons,bsp_batches,bsp_triangles,zones,actors,actor_slots,duplicate_slots," +
                           "mesh_actors,sprite_actors,movers,lights,gizmos,hidden_actors,sky_zone,textures,meshes,materials,managed_mb,native_mb,problems,images");
            var problems = new StringBuilder();
            int failures = 0;
            var camGo = new GameObject("Tour camera");
            var cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.04f;
            cam.farClipPlane = 3000f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.enabled = false;
            try
            {
                foreach (var map in maps)
                {
                    LevelInstance level = null;
                    int images = 0;
                    try
                    {
                        log($"{map}: loading");
                        level = LevelBuilder.Build(src, map, new LevelBuildOptions { Animate = true, GizmosVisible = false });
                        var lc = LightingController.Attach(level, LightingMode.Unlit);
                        var modes = opt.Modes ?? lc.AvailableModes().ToList();
                        string mapDir = Path.Combine(outDir, map);
                        Directory.CreateDirectory(mapDir);
                        foreach (var view in Views(level))
                            foreach (var mode in modes)
                            {
                                lc.SetMode(mode, true);
                                lc.Apply(1.0f);
                                foreach (var (an, w, h) in view.LightingOnly ? new[] { ("4x3", 640, 480) } : Aspects)
                                {
                                    string file = Path.Combine(mapDir, $"{map}_{view.Name}_{mode}_{an}.png");
                                    Capture(level, cam, view, w, h, file);
                                    images++;
                                }
                            }
                        var s = level.Stats;
                        csv.AppendLine(string.Join(",", map, F(s.LoadMs), F(s.ParseMs), F(s.DecodeMs), F(s.BuildMs), s.BspPolygons, s.BspBatches, s.BspTriangles,
                            s.Zones, s.Actors, s.ActorSlots, s.DuplicateSlots, s.MeshActors, s.SpriteActors, s.Movers, s.Lights, s.Gizmos, s.HiddenActors,
                            s.SkyZone ?? "", s.Textures, s.Meshes, s.Materials, F(s.ManagedBytes / 1048576.0), F(s.NativeBytes / 1048576.0), s.Problems.Count, images));
                        foreach (var p in s.Problems) problems.AppendLine($"{map}: {p}");
                        log($"{map}: {s.LoadMs:0} ms, {s.BspPolygons} polys, {s.Actors} actors ({s.MeshActors} meshes), sky {s.SkyZone ?? "-"}, {images} images, {s.Problems.Count} problems");
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        problems.AppendLine($"{map}: FAILED {ex}");
                        csv.AppendLine($"{map},FAILED");
                        Debug.LogError($"[Tour] {map}: {ex}");
                    }
                    finally
                    {
                        if (level != null) { level.ReleaseResources(); UnityEngine.Object.DestroyImmediate(level.gameObject); }
                        var sky = cam.GetComponent<SkyZoneRig>();
                        if (sky != null) sky.Detach();
                        src.ClearUnityObjects();
                        src.UnloadPackage(map);
                        GC.Collect();
                    }
                }
                if (opt.Turntables) failures += Turntables(src, cam, Path.Combine(outDir, "_meshes"), problems, log);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(camGo);
            }
            File.WriteAllText(Path.Combine(outDir, "tour.csv"), csv.ToString());
            File.WriteAllText(Path.Combine(outDir, "problems.txt"), problems.ToString());
            log($"done: {maps.Count} maps, {failures} failures → {outDir}");
            return failures;
        }

        static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

        public sealed class View
        {
            public string Name;
            public Vector3 Position;
            public Quaternion Rotation;
            /// <summary>Actors to hide for this view (the player pawn when the camera sits at its eyes).</summary>
            public ActorView Hide;
            /// <summary>Optional set-up/tear-down (e.g. move Harry where the original has him).</summary>
            public Action Before, After;
            /// <summary>Lighting-only comparison (reflauncher -whitetex -noactors): white textures, no actors, 4:3 only.</summary>
            public bool LightingOnly;
            /// <summary>LevelInfo.TimeSeconds of the reference capture (null = the tour's default).</summary>
            public float? Time;
        }

        /// <summary>Player start in 4 directions + presets (behind the player, overview, the Lev_Tut1 reference shot).</summary>
        public static IEnumerable<View> Views(LevelInstance level)
        {
            var start = level.Actors.FirstOrDefault(a => a.ActorName == level.StartActor);
            int baseYaw = level.StartRotation.Yaw;
            string[] dirs = { "start_fwd", "start_right", "start_back", "start_left" };
            for (int i = 0; i < 4; i++)
                yield return new View
                {
                    Name = dirs[i], Position = level.StartPosition, Hide = start,
                    Rotation = UnrealSpace.ToUnity(0, baseYaw + i * 16384, 0),
                };
            if (start != null)
            {
                // Third-person preset: 160 UU behind and 60 UU above the eyes, looking 12° down at the player.
                var rot = UnrealSpace.ToUnity(-2185, baseYaw, 0);
                yield return new View { Name = "behind", Position = level.StartPosition - rot * Vector3.forward * (160 * UnrealSpace.UnitScale) + Vector3.up * (40 * UnrealSpace.UnitScale), Rotation = rot };
            }
            var b = level.Bounds;
            var ov = Quaternion.Euler(45, 45, 0);
            yield return new View { Name = "overview", Position = b.center - ov * Vector3.forward * (b.extents.magnitude * 1.1f), Rotation = ov };
            foreach (var r in References(level)) yield return r;
        }

        /// <summary>
        /// Views matched to reference captures of the original (work\ref\hp1\shots). Lev_Tut1 at tick 3480 after the
        /// intro (reflauncher -fixeddt=1/60): camera PotCam0 Location (-743.420166, -1142.45325, -232.720673), Rotation
        /// (62132, 57930, 0) = (−3404, −7606, 0) from work\ref\hp1\traces\unity_potcam_tut1.csv; harry0 at
        /// (-658.231934, -1185.72034, -291.5) yaw −21830 from unity_harry_tut1.csv (the cutscene moved him there; his
        /// animation frame at that tick was not traced: "breath", the sequence traced at the level start, is used).
        /// </summary>
        public static IEnumerable<View> References(LevelInstance level)
        {
            // Lighting-only captures of the original (tools/reflauncher/scripts/views_*.txt, -whitetex -noactors,
            // work/ref/hp1/shots/lighting/<name>.png + .txt with the capture's TimeSeconds).
            foreach (var (map, name, x, y, z, p, yw, r, t) in LightingViews)
                if (string.Equals(level.MapName, map, StringComparison.OrdinalIgnoreCase))
                    yield return new View { Name = "lighting_" + name, Position = UnrealSpace.ToUnity(x, y, z), Rotation = UnrealSpace.ToUnity(p, yw, r), LightingOnly = true, Time = t };
            if (!string.Equals(level.MapName, "Lev_Tut1", StringComparison.OrdinalIgnoreCase)) yield break;
            var harry = level.Actors.FirstOrDefault(a => a.ActorName == "harry0");
            Vector3 oldPos = default;
            Quaternion oldRot = default;
            yield return new View
            {
                Name = "reference_start",
                Time = 58.000004f,
                Position = UnrealSpace.ToUnity(-743.420166f, -1142.45325f, -232.720673f),
                Rotation = UnrealSpace.ToUnity(-3404, -7606, 0),
                Before = () =>
                {
                    if (harry == null) return;
                    oldPos = harry.transform.position;
                    oldRot = harry.transform.rotation;
                    harry.transform.SetPositionAndRotation(UnrealSpace.ToUnity(-658.231934f, -1185.72034f, -291.5f), UnrealSpace.ToUnity(0, -21830, 0));
                    if (harry.Animator != null) { harry.Animator.Play("breath"); harry.Animator.Time = 0.5f; harry.Animator.Apply(); }
                },
                After = () => { if (harry != null) harry.transform.SetPositionAndRotation(oldPos, oldRot); },
            };
        }

        static readonly (string map, string name, float x, float y, float z, int p, int yw, int r, float t)[] LightingViews =
        {
            ("Lev_Tut1", "v1", -619.7f, -832.1f, -250f, -1000, -16032, 0, 58.000004f),
            ("Lev_Tut1", "v2", -619.7f, -832.1f, -250f, -1500, 16736, 0, 58.033337f),
            ("Lev_Tut1", "v3", -619.7f, -1500f, -200f, -2500, -16032, 0, 58.066669f),
            ("Lev2_HogFront", "v1", -636f, -230f, 170f, -1500, 16192, 0, 10.000001f),
        };

        /// <summary>Renders one view (sky zone first, skinned meshes baked) and writes a PNG.</summary>
        public static void Capture(LevelInstance level, Camera cam, View view, int w, int h, string file)
        {
            view.Before?.Invoke();
            var hidden = new List<Renderer>();
            if (view.Hide != null)
                foreach (var r in view.Hide.GetComponentsInChildren<Renderer>())
                    if (r.enabled) { r.enabled = false; hidden.Add(r); }
            if (view.LightingOnly)
            {
                // -noactors in the reference launcher still draws brushes (movers), so keep DT_Brush actors.
                foreach (var a in level.Actors)
                    if (a.DrawType != 3)
                        foreach (var r in a.GetComponentsInChildren<Renderer>())
                            if (r.enabled) { r.enabled = false; hidden.Add(r); }
                Shader.SetGlobalFloat("_HPWhiteTex", 1);
            }
            var lc = level.GetComponent<LightingController>();
            if (view.Time.HasValue && lc != null) lc.Apply(view.Time.Value);
            // Actors moved by Before (Harry in the reference view) need their UE1 mesh lighting recomputed.
            if (view.Before != null && lc != null && lc.Mode == LightingMode.Faithful) FaithfulLighting.Relight(level, view.Time ?? 1.0f);
            cam.transform.SetPositionAndRotation(view.Position, view.Rotation);
            cam.fieldOfView = VerticalFov;
            cam.aspect = (float)w / h;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = "tour" };
            rt.Create();
            var undo = Application.isPlaying ? null : CaptureUtil.BakeSkinned(level.transform);
            try
            {
                var rig = SkyZoneRig.Attach(cam, level);
                if (rig != null) rig.RenderNow(w, h);
                CaptureUtil.Render(cam, rt);
                File.WriteAllBytes(file, CaptureUtil.ReadPng(rt));
            }
            finally
            {
                undo?.Invoke();
                foreach (var r in hidden) if (r != null) r.enabled = true;
                Shader.SetGlobalFloat("_HPWhiteTex", 0);
                if (view.Time.HasValue && lc != null) lc.Apply(1.0f);
                rt.Release();
                UnityObjects.Destroy(rt);
                view.After?.Invoke();
            }
        }

        /// <summary>Mesh sample turntables (4 angles each, unlit) in an empty scene.</summary>
        static int Turntables(GameContentSource src, Camera cam, string dir, StringBuilder problems, Action<string> log)
        {
            Directory.CreateDirectory(dir);
            string[] sample = { "HarryPotter.skharryMesh", "HPModels.skdumbledoreMesh", "HarryPotter.skdracoMesh", "HPModels.skgnomeMesh", "HarryPotter.skbatMesh" };
            var lods = src.CatalogOf(AssetKind.Mesh).Where(e => e.ClassName == "LodMesh").Select(e => e.Package + "." + e.Path).Take(2);
            int fails = 0;
            Shader.DisableKeyword("HP_LIGHTING_MODERN");
            Shader.DisableKeyword("HP_LIGHTING_LIGHTMAP");
            foreach (var path in sample.Concat(lods))
            {
                GameObject root = null;
                try
                {
                    var asset = src.Meshes.Get(path);
                    if (asset == null) { problems.AppendLine($"turntable {path}: not found"); fails++; continue; }
                    root = new GameObject("Turntable " + path);
                    var mats = LevelBuilder.BuildMeshMaterials(src, asset, null, null, 0);
                    var anim = MeshFactory.Instantiate(asset, mats, root.transform, 1f);
                    if (asset.SequenceCount > 0) { anim.Sequence = 0; anim.Time = 0; anim.Playing = false; anim.Apply(); }
                    var undo = CaptureUtil.BakeSkinned(root.transform);
                    var bounds = new Bounds(root.transform.position, Vector3.zero);
                    foreach (var r in root.GetComponentsInChildren<Renderer>()) if (r.enabled) bounds.Encapsulate(r.bounds);
                    float dist = Mathf.Max(0.5f, bounds.extents.magnitude * 2.6f);
                    for (int i = 0; i < 4; i++)
                    {
                        var rot = Quaternion.Euler(10, 180 + i * 90, 0);
                        var view = new View { Name = "turn" + i, Rotation = rot, Position = bounds.center - rot * Vector3.forward * dist };
                        cam.transform.SetPositionAndRotation(view.Position, view.Rotation);
                        cam.fieldOfView = 40;
                        cam.aspect = 1;
                        var rt = new RenderTexture(512, 512, 24, RenderTextureFormat.DefaultHDR);
                        rt.Create();
                        cam.backgroundColor = new Color(0.25f, 0.27f, 0.3f);
                        CaptureUtil.Render(cam, rt);
                        File.WriteAllBytes(Path.Combine(dir, $"{path}_{i}.png"), CaptureUtil.ReadPng(rt));
                        rt.Release();
                        UnityObjects.Destroy(rt);
                    }
                    cam.backgroundColor = Color.black;
                    undo();
                    log($"turntable {path}: {asset.SequenceCount} sequences");
                }
                catch (Exception ex)
                {
                    fails++;
                    problems.AppendLine($"turntable {path}: {ex.Message}");
                }
                finally
                {
                    if (root != null) UnityEngine.Object.DestroyImmediate(root);
                }
            }
            return fails;
        }
    }
}
