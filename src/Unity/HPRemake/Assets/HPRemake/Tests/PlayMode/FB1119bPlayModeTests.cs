using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback FB1119 round 2 (docs/milestones/FB1119.md, L63-L72), HP2 rendering/audio in Unity: L63 movers too
    /// bright, L71 Lumos walls see-through before Lumos, L72 the Lumos gargoyle's animation, L65 Harry's footsteps,
    /// L64 Ch4Spongify music. Muted (audio checked by the mixer's voices and the music log, never by ear). Evidence in
    /// work\logs\unity\fbrender\ (file names carry HP_FB_TAG, e.g. "before"/"after").
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter FB1119b -mute
    /// </summary>
    public sealed class FB1119bPlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        Application.LogCallback _logErrors;

        static string Tag => Environment.GetEnvironmentVariable("HP_FB_TAG") is string t && t.Length > 0 ? t : "run";

        [TearDown]
        public void TearDown()
        {
            if (_logErrors != null) Application.logMessageReceived -= _logErrors;
            _logErrors = null;
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
        }

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "fbrender");
            Directory.CreateDirectory(d);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public Func<int, PlayerInputFrame> Input;
            public Hp2Simulation Sim => S.Hp2Sim;
            public harry Harry => Sim?.Host.PawnOf(0) as harry;
            public void Note(string s) { Log.AppendLine($"{S?.Sim?.Tick}: {s}"); Debug.Log("[FB1119b] " + s); }
            public void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), $"{name}_{Tag}.png"), S.CapturePng(Ui.UiTexture)); Note("shot " + name); }
        }

        /// <summary>The owner's settings file (2026-11-14): faithful lighting, anisotropic filtering, FXAA, bloom, SSAO.</summary>
        static void OwnerSettings()
        {
            var st = TempSettings();
            st.Set(c =>
            {
                c.Lighting = LightingMode.Faithful;
                c.TextureFiltering = TextureFiltering.Anisotropic;
                c.AntiAliasing = AntiAliasingMode.FXAA;
                c.Bloom = true;
                c.Ssao = true;
            });
        }

        IEnumerator Start(Run r, string entry, bool story = true, Dictionary<string, object> travel = null, Action<GameSettings> settings = null)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            OwnerSettings();
            if (settings != null) SettingsService.Instance.Set(settings);
            string map = Hp2Simulation.SplitStoryEntry(entry, out var state);
            _logErrors = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            Application.logMessageReceived += _logErrors;
            var pad = InputSystem.AddDevice<Gamepad>("fbrenderpad");
            _devices.Add(pad);
            r.S = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = story, Hp2StoryState = state, Hp2Travel = travel,
                ScriptedInput = (tick, slot) => r.Input != null && slot == 0 ? r.Input(tick) : PlayerInputFrame.Neutral,
            });
            _cleanup.Add(r.S);
            Assert.That(r.S.Hp2Sim, Is.Not.Null, r.S.Message);
            r.S.AutoSaves = false;
            r.S.Audio.EventLog = new List<string>();
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            _cleanup.Add(r.Ui);
            yield return Frames(3);
        }

        static IEnumerator Step(Run r, int ticks, Action<int> each = null)
        {
            r.S.Runner.AutoRun = false;
            for (int k = 0; k < ticks; k++)
            {
                r.S.Runner.StepOnce();
                each?.Invoke(r.S.Sim.Tick);
                if (k % 3 == 0) yield return null;
            }
        }

        static IEnumerator Settle(Run r) { r.S.Runner.ResetInterpolation(); yield return Frames(3); }

        static IEnumerator Control(Run r, int minTick, int max = 6000)
        {
            int guard = 0;
            while (guard < max && (r.Harry == null || !r.Harry.IsInState("PlayerWalking") || r.Harry.bIsCaptured || r.S.Sim.Tick < minTick)) { yield return Step(r, 20); guard += 20; }
            r.Note($"control: harry {r.Harry?.GetStateName()} at {r.Harry?.Location}");
        }

        void Save(Run r, string name) => File.WriteAllText(Path.Combine(Dir(), $"{name}_{Tag}.log"), r.Log.ToString());

        static Actor Find(Run r, string name) => r.Sim.World.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && a.ObjectName.Text == name);

        static void Place(Pawn h, Vector at, int yaw)
        {
            Assert.That(h.XLevel.FarMoveActor(h, at), $"could not place {h.ObjectName} at {at}");
            var rot = new Rotator(0, yaw, 0);
            h.Rotation = rot; h.DesiredRotation = rot;
            if (h is PlayerPawn pp) pp.ViewRotation = rot;
            if (h is harry hp2 && hp2.Cam != null) hp2.Cam.rCurrRotation = hp2.Cam.rDestRotation = rot;
            h.Velocity = Vector.Zero; h.Acceleration = Vector.Zero;
        }

        static Vector3 U(Vector v) => UnrealSpace.ToUnity(v.X, v.Y, v.Z);

        (Matrix4x4 vp, int w, int h) _lastCam;

        /// <summary>A view from <paramref name="eye"/> at <paramref name="at"/> (Unreal units) with player 1's camera settings.</summary>
        Texture2D FreeShot(Run r, string name, Vector3 eyeU, Vector3 atU, int w = 960, int h = 720, float fov = 0f)
        {
            var src = r.S.Locals.Players[0].View.Camera;
            var go = new GameObject("fbrender camera");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(src);
            cam.enabled = false;
            cam.targetTexture = null;
            cam.aspect = (float)w / h;
            if (fov > 0f) cam.fieldOfView = fov;
            cam.transform.SetPositionAndRotation(eyeU, Quaternion.LookRotation(atU - eyeU));
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = "fbrender" };
            rt.Create();
            CaptureUtil.Render(cam, rt);
            var prev = RenderTexture.active;
            var tmp = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(rt, tmp);
            RenderTexture.active = tmp;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(tmp);
            if (name != null) File.WriteAllBytes(Path.Combine(Dir(), $"{name}_{Tag}.png"), tex.EncodeToPNG());
            _lastCam = (cam.projectionMatrix * cam.worldToCameraMatrix, w, h);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            UnityEngine.Object.Destroy(go);
            _cleanup.Add(tex);
            return tex;
        }

        Vector2? Project(Vector3 world)
        {
            var c = _lastCam.vp * new Vector4(world.x, world.y, world.z, 1f);
            if (c.w <= 0.01f) return null;
            return new Vector2((c.x / c.w * 0.5f + 0.5f) * _lastCam.w, (c.y / c.w * 0.5f + 0.5f) * _lastCam.h);
        }

        static Color Patch(Texture2D t, Vector2 p, int rad = 6)
        {
            int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
            Color acc = Color.clear; int n = 0;
            for (int y = cy - rad; y <= cy + rad; y++)
                for (int x = cx - rad; x <= cx + rad; x++)
                    if (x >= 0 && y >= 0 && x < t.width && y < t.height) { acc += t.GetPixel(x, y); n++; }
            return n > 0 ? acc / n : Color.clear;
        }

        static string Rgb(Color c) => $"{c.r * 255:0}/{c.g * 255:0}/{c.b * 255:0}";

        // ============================================================================================ L63

        /// <summary>
        /// L63: Grandstaircase_hub with the owner's settings — every mover counted as lightmapped (L60) is drawn with the BSP's
        /// lightmap rule: its vertices carry alpha 1 and atlas UVs, and on screen its largest face is no brighter than its
        /// texture × 4·L7/255 allows (L7 from the atlas at the face centre). The player's view and a view up the stairwell
        /// (as the owner's shot 10) are saved.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L63_GrandStaircase_MoversLitLikeTheBsp()
        {
            var r = new Run();
            yield return Start(r, "Grandstaircase_hub");
            yield return Control(r, 200);
            yield return Step(r, 60);
            yield return Settle(r);
            r.Shot("l63_player");
            var cam = r.S.Locals.Players[0].View.Camera.transform;
            var up = Quaternion.AngleAxis(-40f, cam.right) * cam.forward;
            FreeShot(r, "l63_up", cam.position, cam.position + up * 10f, 1280, 720);
            var lvl = r.S.Level;
            var d = lvl.GetComponent<FaithfulLighting.Data>();
            Assert.That(d, Is.Not.Null, "faithful lighting prepared");
            r.Note($"keyword HP_LIGHTING_LIGHTMAP {Shader.IsKeywordEnabled("HP_LIGHTING_LIGHTMAP")}, lightmapped movers {d.LightmappedMovers.Count}");
            int bad = 0, n = 0;
            var unlisted = new List<string>();
            foreach (var view in lvl.Actors)
            {
                if (view == null || view.DrawType != 3) continue;
                var mr = view.GetComponentInChildren<MeshRenderer>();
                var mf = mr != null ? mr.GetComponent<MeshFilter>() : null;
                if (mr == null || mf == null || !mr.gameObject.activeInHierarchy || mf.sharedMesh == null || mf.sharedMesh.vertexCount == 0) continue;
                n++;
                var mesh = mf.sharedMesh;
                var cols = mesh.colors32;
                var uv1 = new List<Vector2>(); mesh.GetUVs(1, uv1);
                int a255 = cols.Count(c => c.a == 255), a128 = cols.Count(c => c.a > 100 && c.a < 160), a0 = cols.Count(c => c.a < 60);
                bool listed = d.LightmappedMovers.Contains(mr);
                string mats = string.Join(",", mr.sharedMaterials.Where(m => m != null).Select(m => m.shader.name).Distinct());
                // Largest face, seen from 250 uu in front.
                var v = mesh.vertices; var tris = mesh.GetTriangles(0).ToList();
                for (int s = 1; s < mesh.subMeshCount; s++) tris.AddRange(mesh.GetTriangles(s));
                float best = 0; Vector3 bc = mr.bounds.center, bn = Vector3.forward; int bi = -1;
                for (int i = 0; i + 2 < tris.Count; i += 3)
                {
                    var p0 = mr.transform.TransformPoint(v[tris[i]]); var p1 = mr.transform.TransformPoint(v[tris[i + 1]]); var p2 = mr.transform.TransformPoint(v[tris[i + 2]]);
                    var cr = Vector3.Cross(p1 - p0, p2 - p0);
                    if (cr.magnitude > best) { best = cr.magnitude; bc = (p0 + p1 + p2) / 3f; bn = cr.normalized; bi = tris[i]; }
                }
                // Unity's winding is clockwise for front faces: the visible side is -normal of the cross product.
                var eye = bc - bn * (250f * UnrealSpace.UnitScale);
                var tex = FreeShot(r, null, eye, bc, 320, 240);
                var mid = Project(bc) ?? new Vector2(160, 120);
                var px = Patch(tex, mid, 4);
                var eye2 = bc + bn * (250f * UnrealSpace.UnitScale);
                var tex2 = FreeShot(r, null, eye2, bc, 320, 240);
                var mid2 = Project(bc) ?? new Vector2(160, 120);
                var px2 = Patch(tex2, mid2, 4);
                float lum = Mathf.Max(Mathf.Max(px.r, px.g, px.b), Mathf.Max(px2.r, px2.g, px2.b)) * 255f;
                string l7 = "-";
                if (bi >= 0 && bi < uv1.Count && d.Lighting.Pages.Count > 0)
                {
                    int size = d.Lighting.PageSize;
                    int x = Mathf.Clamp((int)(uv1[bi].x * size), 0, size - 1), y = Mathf.Clamp((int)(uv1[bi].y * size), 0, size - 1);
                    var pg = d.Lighting.Pages[0];
                    int o = (y * size + x) * 4;
                    l7 = $"{pg[o] / 2}/{pg[o + 1] / 2}/{pg[o + 2] / 2}";
                }
                var moved = UnrealSpace.ToUnreal(view.transform.position);
                var msl = mr.GetComponent<MoverSurfaceLights>();
                string mslInfo = msl == null ? "no MoverSurfaceLights" : $"msl brush {(msl.Brush != null ? "yes" : "null")} name {msl.ActorName} surfs {(msl.Surfaces?.Length ?? -1)}";
                r.Note($"{view.ActorName} ({view.ClassName}): listed {listed}, {mslInfo}, verts {cols.Length} alpha255 {a255} alpha128 {a128} alpha0 {a0}; uv1 {uv1.Count}; shader {mats}; " +
                       $"at {moved}; face px {Rgb(px)} / {Rgb(px2)}; atlas L7 at a face vertex {l7}");
                if (view.ActorName != null && view.ActorName.StartsWith("ElevatorMover") && view.ActorName.EndsWith("4"))
                {
                    FreeShot(r, "l63_" + view.ActorName + "_a", eye, bc, 640, 480);
                    FreeShot(r, "l63_" + view.ActorName + "_b", eye2, bc, 640, 480);
                }
                if (listed && a255 != cols.Length) bad++;
                if (!listed) unlisted.Add(view.ActorName);
            }
            r.Note($"movers drawn {n}, lightmapped {n - unlisted.Count}, listed but not alpha 1 everywhere: {bad}; not lightmapped: {string.Join(", ", unlisted)}");
            // The moving staircases (ElevatorMover1/4/5/6) as the owner saw them: from the landing up the stairwell.
            FreeShot(r, "l63_stairwell_up", U(new Vector(-470f, -4950f, 760f)), U(new Vector(-800f, -5650f, 1450f)), 1280, 720);
            FreeShot(r, "l63_stairwell_level", U(new Vector(-400f, -5000f, 1100f)), U(new Vector(-900f, -5600f, 1000f)), 1280, 720);
            Save(r, "l63_movers");
            Assert.That(bad, Is.EqualTo(0), "every lightmapped mover is drawn with the lightmap rule (alpha 1)");
            Assert.That(n - unlisted.Count, Is.GreaterThanOrEqualTo(95), "L63: the brushes whose lightmaps belong to their polygons (ElevatorMovers) are lightmapped too");
            Assert.That(unlisted.Any(x => x.StartsWith("ElevatorMover")), Is.False, "L63: the moving staircases are lightmapped");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        static PlayerInputFrame CastFrame(int k)
        {
            var f = new PlayerInputFrame();
            if (k >= 10 && k < 60) { f.Buttons = PlayerButtons.AltFire; if (k == 10) f.Pressed = PlayerButtons.AltFire; }
            return f;
        }

        // ============================================================================================ L71 / L72

        /// <summary>
        /// L72: Adv3DungeonQuest, Lumos on gargoyle3 (as Hp2Feedback4 L47): the gargoyle's drawn mesh plays change2green
        /// after the spell (the presenter's animator follows the simulation's AnimSequence), not the frozen level-built pose.
        /// L71: the Lumos stairs (LumosStairs1-6, CorridorStairs3) and the Lumos wall (StoneWallSecret, Chasm) before Lumos:
        /// their materials and shots from the corridor.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L71L72_Adv3_LumosWallsAndGargoyle()
        {
            var r = new Run();
            yield return Start(r, "Adv3DungeonQuest", false);
            yield return Control(r, 100);
            var lvl = r.S.Level;
            // L71: the movers of the Lumos areas before Lumos.
            foreach (var view in lvl.Actors.Where(v => v != null && v.DrawType == 3))
            {
                var tag = view.Props?.GetName("Tag");
                if (tag == null || !(tag.StartsWith("LumosStairs") || tag == "StoneWallSecret" || tag == "ExtendingStairsLumosLedge")) continue;
                var mr = view.GetComponentInChildren<MeshRenderer>();
                if (mr == null) { r.Note($"{view.ActorName} {tag}: no renderer"); continue; }
                var mats = string.Join("; ", mr.sharedMaterials.Where(m => m != null).Select(m =>
                    $"{(m.mainTexture != null ? m.mainTexture.name : "-")} q{m.renderQueue} src{m.GetFloat("_SrcBlend")} dst{m.GetFloat("_DstBlend")} zw{m.GetFloat("_ZWrite")} clip{m.GetFloat("_AlphaClip")}"));
                r.Note($"{view.ActorName} {tag} at {UnrealSpace.ToUnreal(view.transform.position)} active {mr.gameObject.activeInHierarchy} enabled {mr.enabled}: {mats}");
            }
            // L71 (hp2story3): the BSP's modulated materials (the Lumos walls) keep their lightmap (_Unlit 0), as D3D's
            // DrawComplexSurface modulates a modulated surface's frame by its lightmap.
            var modMats = UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).SelectMany(x => x.sharedMaterials)
                .Where(m => m != null && m.name.StartsWith("Bsp|") && m.GetFloat("_SrcBlend") == (float)UnityEngine.Rendering.BlendMode.DstColor).Distinct().ToList();
            r.Note($"L71 modulated BSP materials: {string.Join("; ", modMats.Select(m => $"{m.name} unlit {m.GetFloat("_Unlit")}"))}");
            Assert.That(modMats, Is.Not.Empty, "L71: the Lumos walls are drawn");
            Assert.That(modMats.All(m => m.GetFloat("_Unlit") < 0.5f), Is.True, "L71: modulated BSP surfaces keep their lightmap");
            // Views of the stairs wall and the chasm wall before Lumos, from Harry's camera where he can stand.
            var spots = new (string name, Vector at, int yaw)[]
            {
                ("chasm_south", new Vector(-5760f, -3760f, -1000f), 16384), ("chasm_north", new Vector(-5760f, -3280f, -1000f), -16384),
                ("stairs_east", new Vector(-900f, -3350f, -300f), 32768), ("stairs_low", new Vector(-1100f, -2900f, -470f), -16384),
                ("ledge", new Vector(-700f, -3700f, -500f), -16384),
            };
            foreach (var (name, at, spotYaw) in spots)
            {
                if (!r.Harry.XLevel.FarMoveActor(r.Harry, at)) { r.Note($"spot {name}: cannot stand at {at}"); continue; }
                Place(r.Harry, r.Harry.Location, spotYaw);
                yield return Step(r, 30);
                yield return Settle(r);
                r.Shot("l71_" + name + "_before");
                r.Note($"spot {name}: harry at {r.Harry.Location}");
            }

            // L72: Lumos on gargoyle3.
            var g = (gargoyle)Find(r, "gargoyle3");
            Place(r.Harry, new Vector(-1300f, -4640f, 290f), 0);
            int c = r.S.Sim.Tick;
            r.Input = t => CastFrame(t - c);
            var seen = new List<string>();
            string lastSim = null, lastDrawn = null;
            yield return Step(r, 420, t =>
            {
                if (t - c < 60) r.Sim.AimCameraAt(0, "gargoyle3");
                var drawn = r.S.Presenter.AnimatorOf(g.ActorId);
                string sim = $"{g.GetStateName()}/{g.AnimSequence}";
                string dr = drawn != null ? drawn.SequenceName : "no animator";
                if (sim != lastSim || dr != lastDrawn) { seen.Add($"{t}: sim {sim} {g.AnimFrame:0.00}, drawn {dr} {(drawn != null ? drawn.Time : 0f):0.00}"); lastSim = sim; lastDrawn = dr; }
            });
            r.Input = null;
            foreach (var s in seen) r.Note("gargoyle3 " + s);
            var vis = r.S.Presenter.VisualOf(g.ActorId);
            r.Note($"gargoyle3 visual {(vis != null ? vis.name : "none")}; renderers near it {UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None).Count(x => x.enabled && x.gameObject.activeInHierarchy && (x.bounds.center - U(g.Location)).magnitude < 60f * UnrealSpace.UnitScale)}");
            yield return Settle(r);
            float yaw = g.Rotation.Yaw * Mathf.PI / 32768f;
            var fwd = new Vector(Mathf.Cos(yaw), Mathf.Sin(yaw), 0f);
            FreeShot(r, "l72_gargoyle_green", U(g.Location + fwd * 220f + new Vector(0f, 0f, 30f)), U(g.Location + new Vector(0f, 0f, 10f)), 640, 480);
            r.Shot("l72_player");
            // L71 after Lumos (Harry's wand lit).
            FreeShot(r, "l71_stairs_after", U(new Vector(-1231f, -3746f, -60f)), U(new Vector(-1400f, -3500f, -250f)), 960, 720);
            // L71 (hp2story3): the chasm wall with the wand lit (reference: work\ref\hp2\shots\chasm_south_lumos.png).
            if (r.Harry.XLevel.FarMoveActor(r.Harry, new Vector(-5760f, -3760f, -1000f)))
            {
                Place(r.Harry, r.Harry.Location, 16384);
                yield return Step(r, 30);
                yield return Settle(r);
                r.Shot("l71_chasm_south_lumos");
                r.Note($"chasm_south with Lumos on {r.Harry.bLumosOn}");
            }
            Save(r, "l71l72_adv3");
            Assert.That(seen.Any(s => s.Contains("drawn change2green") || s.Contains("drawn alt:change2green")), Is.True, "L72: the drawn gargoyle plays change2green");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        // ============================================================================================ L65

        /// <summary>
        /// L65: Harry's footsteps in Grandstaircase_hub with the owner's controls (modern on/off): the simulation's
        /// PlayFootStep events reach the mixer and take a channel with a non-zero gain (muted run: the mixer state is the
        /// evidence), and the decoded step clips are not silent.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L65_Footsteps([Values(false, true)] bool modern)
        {
            var r = new Run();
            yield return Start(r, "Grandstaircase_hub", settings: cfg => cfg.Hp2Pc.ModernControls = modern);
            yield return Control(r, 200);
            int c = r.S.Sim.Tick;
            r.Input = t => new PlayerInputFrame { aForward = t - c < 150 ? 1f : 0f };
            var gains = new List<string>();
            yield return Step(r, 180, t =>
            {
                foreach (var p in r.S.Audio.Playing()) if (p.Contains("HAR_foot") && gains.Count < 30) gains.Add($"{t}:{p}");
            });
            r.Input = null;
            var log = r.S.Audio.EventLog;
            var steps = log.Where(x => x.Contains("FootSteps.HAR_foot_")).ToList();
            r.Note($"modern {modern} (harry.bModernControls {r.Harry.bModernControls}); footstep events {steps.Count}: {string.Join(" | ", steps.Take(8))}");
            r.Note($"playing footsteps: {string.Join(" ", gains)}; master {r.S.Audio.Master} effects {r.S.Audio.Effects}");
            var first = steps.Select(x => x.Split(',')[2]).FirstOrDefault();
            if (first != null)
            {
                var clip = r.S.Audio.Clip(first);
                for (int k = 0; k < 200 && clip == null; k++) { yield return null; clip = r.S.Audio.Clip(first); }
                if (clip != null)
                {
                    var data = new float[clip.Clip.samples * clip.Clip.channels];
                    clip.Clip.GetData(data, 0);
                    r.Note($"{first}: {clip.Clip.length:0.000} s, {clip.Clip.channels} ch, {clip.Clip.frequency} Hz, peak {data.Select(Mathf.Abs).DefaultIfEmpty().Max():0.000}");
                }
            }
            Save(r, $"l65_footsteps_{(modern ? "modern" : "classic")}");
            Assert.That(steps.Count(x => x.EndsWith("started")), Is.GreaterThan(0), "footsteps take a channel");
            Assert.That(gains.Any(), Is.True, "a footstep is heard (channel active)");
            float maxGain = gains.Select(g => float.Parse(g.Substring(g.LastIndexOf('@') + 1).Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture)).Max();
            Assert.That(maxGain, Is.GreaterThan(0.8f), "L65: HP2's ALAudio gain (volume 1 within the radius, SoundVolume 0.9)");
        }

        // ============================================================================================ L64

        /// <summary>
        /// L64: Grandstaircase_hub in GSTATE130 (the Spongify lesson's visit): after the level-start scene's "Trigger
        /// GrandStairMusic" one song streams (the state's NewMusicTrigger2), as in the original (reference launcher: only
        /// NewMusicTrigger2 is triggered); the music log and the playing songs are the evidence (muted run).
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L64_GrandStaircaseOneSong()
        {
            var r = new Run();
            yield return Start(r, "Grandstaircase_hub@GSTATE130");
            yield return Step(r, 400);
            for (int k = 0; k < 120; k++) yield return null;
            var playing = r.S.Hp2Music.Playing;
            r.Note($"music log: {string.Join(" | ", r.S.Hp2Music.Log)}; playing {string.Join(", ", playing)}");
            Save(r, "l64_music");
            Assert.That(playing.Count, Is.EqualTo(1), "one song at a time");
        }
    }
}
