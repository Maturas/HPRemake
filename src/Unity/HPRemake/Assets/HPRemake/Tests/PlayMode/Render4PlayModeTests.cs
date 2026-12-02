using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Sim;
using HP.Sim.Engine;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Psx;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner rendering feedback, fourth round (docs/milestones/H2.md "Render fixes, round 4"): L43/L46 line artifacts on
    /// lightmapped walls/floors (HP1 Lev3_Lumos gargoyle lights, HP2 Adv1Willow), L46 the Willow gargoyles' placement and the
    /// torch "gizmo", L52 movers lighter than the walls (HP2 Grand Staircase portraits), L50 grey jelly beans, L45 the HP2
    /// health bar. Owner-like settings (faithful lighting, anisotropic filtering, FXAA, bloom, SSAO). Fixed views are drawn
    /// with a free camera copied from player 1's view; the HUD with the session's capture. Evidence (logs + PNGs, file names
    /// carry HP_RENDER4_TAG, e.g. "before"/"after") in work\logs\unity\hp2_unity\render4\. Muted (editor tests).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Render4
    /// </summary>
    public sealed class Render4PlayModeTests
    {
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();
        string _name;

        [UnityTest, Timeout(120000)]
        public IEnumerator Hp2Ps1EscapePausesAndCanChangeRenderMode()
        {
            using var input = new BackgroundInputScope();
            var settings = TempSettings();
            const string game = "hp2ps1";
            if (LauncherCatalog.DataLocation(LauncherCatalog.Find(game), settings.Current) == null)
            {
                Assert.Ignore("HP2 PS1 disc image not present");
                yield break;
            }

            var keyboard = InputSystem.AddDevice<Keyboard>("psxPause");
            _devices.Add(keyboard);
            var app = new GameObject("PS1 pause test").AddComponent<GameApp>();
            app.CaptureOverride = true;
            _cleanup.Add(app);
            yield return Frames(2);
            app.StartPs1Level("T1L4M001", game);
            var scene = app.GetComponentInChildren<PsxScene>();
            yield return Until(() => scene.Vm != null && scene.Vm.Tick > 5 && scene.Vm.FadeDarken < 0, 20f);   // P1.3: after the level's fade from black
            Assert.That(scene.Error, Is.Null);

            void AssertLevelCapture()
            {
                string path = Path.Combine(Path.GetTempPath(), $"hp-psx-{Guid.NewGuid():N}.png");
                var image = new Texture2D(2, 2);
                _cleanup.Add(image);
                try
                {
                    app.Shot(path);
                    Assert.That(image.LoadImage(File.ReadAllBytes(path)), Is.True);
                    var pixels = image.GetPixels32();
                    Assert.That(pixels.Count(p => p.r > 24 || p.g > 24 || p.b > 24), Is.GreaterThan(pixels.Length / 10),
                        $"The {scene.Mode} screenshot should contain the level");
                }
                finally
                {
                    File.Delete(path);
                }
            }
            AssertLevelCapture();

            IEnumerator Escape()
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Escape));
                yield return Frames(2);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                yield return Frames(2);
            }
            void Click(string name)
            {
                var button = app.Ui.Root.Q<Button>(name);
                Assert.That(button, Is.Not.Null);
                using var submit = NavigationSubmitEvent.GetPooled();
                submit.target = button;
                button.SendEvent(submit);
            }

            yield return Escape();
            Assert.That(app.Ui.CurrentPage, Is.EqualTo("Paused"));
            long tick = scene.Vm.Tick;
            app.Ui.Rows["Render mode"].Step(1);
            Assert.That(scene.Mode, Is.EqualTo(PsxRenderMode.Modern));
            Click("psx-pause-settings");
            Assert.That(app.Ui.CurrentPage, Does.StartWith("Settings"));
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.That(scene.Vm.Tick, Is.EqualTo(tick));

            yield return Escape();
            Assert.That(app.Ui.CurrentPage, Is.EqualTo("Paused"));
            yield return Escape();
            Assert.That(app.Ui.MenuVisible, Is.False);
            yield return Until(() => scene.Vm.Tick > tick + 3, 6f);
            Assert.That(scene.Vm.Tick, Is.GreaterThan(tick + 3));
            Assert.That(scene.Cam.targetTexture, Is.Null, "modern rendering applies when play resumes");
            AssertLevelCapture();
            Assert.That(scene.Cam.targetTexture, Is.Null, "capture restores the live camera");

            yield return Escape();
            Click("psx-pause-exit");
            yield return Frames(2);
            Click("confirm-yes");   // UI1: quitting asks first
            yield return Frames(3);
            Assert.That(app.GetComponentInChildren<PsxScene>(), Is.Null);
            Assert.That(app.Ui.MenuVisible, Is.True);
        }

        /// <summary>
        /// P1.3 (p1next): HP1 PS1 T1L1M005 started from the level list plays to its end in the game app (muted): the
        /// waypoint autopilot opens the west door with Square, the scripted entry walks Harry to the Nimbus 2000, the
        /// pickup's dialogue shows and the level hands over to the castle hub.
        /// </summary>
        [UnityTest, Timeout(180000)]
        public IEnumerator Hp1Ps1NimbusRoomPlaysToTheHub()
        {
            var settings = TempSettings();
            const string game = "hp1ps1";
            if (LauncherCatalog.DataLocation(LauncherCatalog.Find(game), settings.Current) == null)
            {
                Assert.Ignore("HP1 PS1 disc image not present");
                yield break;
            }
            var app = new GameObject("PS1 play test").AddComponent<GameApp>();
            _cleanup.Add(app);
            yield return Frames(2);
            app.StartPs1Level("T1L1M005", game);
            var scene = app.GetComponentInChildren<PsxScene>();
            scene.Autopilot = new global::Psx.Vm.PsxAutopilot(new[] { "26400,26612,w300,p8000", "10300,8000,w900,p4000" });
            yield return Until(() => scene.Vm != null, 20f);
            Assert.That(scene.Error, Is.Null);
            bool text = false;
            yield return Until(() =>
            {
                if (scene.Vm != null && scene.Vm.Text.Draws.Count > 0) text = true;
                return scene.WadName == "T1L1M001.WAD";
            }, 150f);
            Assert.That(scene.WadName, Is.EqualTo("T1L1M001.WAD"), "the broom pickup ends the level");
            Assert.That(text, Is.True, "the pickup dialogue was shown");
            Assert.That(scene.Visited, Is.EqualTo(new[] { "T1L1M001.WAD" }));
        }

        /// <summary>
        /// P1.3 round 6: the transition wipes are drawn (iris, arch, bolt; PsxWipe) in the faithful picture: a few ticks into
        /// an out-wipe the corners are black and the centre still shows the level. Captures in
        /// work\logs\unity\psx\p1more\wipes\ (iris / arch / bolt, HP1 kinds 9, 0xD, 0xF).
        /// </summary>
        [UnityTest, Timeout(120000)]
        public IEnumerator Hp1Ps1TransitionWipesAreDrawn()
        {
            var settings = TempSettings();
            const string game = "hp1ps1";
            if (LauncherCatalog.DataLocation(LauncherCatalog.Find(game), settings.Current) == null)
            {
                Assert.Ignore("HP1 PS1 disc image not present");
                yield break;
            }
            var app = new GameObject("PS1 wipe test").AddComponent<GameApp>();
            _cleanup.Add(app);
            yield return Frames(2);
            app.StartPs1Level("T1L1M005", game);
            var scene = app.GetComponentInChildren<PsxScene>();
            yield return Until(() => scene.Vm != null && scene.Vm.Tick > 5 && scene.Vm.FadeValue == -1, 20f);
            Assert.That(scene.Error, Is.Null);
            var hp1 = GameContentSource.FindHp1Root();
            string dir = Path.Combine(hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory(), "work", "logs", "unity", "psx", "p1more", "wipes");
            Directory.CreateDirectory(dir);
            foreach (var (kind, name) in new[] { (9, "iris"), (0xD, "arch"), (0xF, "bolt") })
            {
                scene.Vm.StartTransition(kind);
                long t0 = scene.Vm.Tick;
                yield return Until(() => scene.Vm.Tick >= t0 + 4, 10f);
                var shape = scene.Vm.FadeShape;
                const int w = 640, h = 480;
                var px = scene.CaptureFrame(w, h);
                Assert.That(px, Is.Not.Null);
                var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                _cleanup.Add(tex);
                tex.SetPixels32(px);
                File.WriteAllBytes(Path.Combine(dir, $"{name}_v{scene.Vm.FadeValue:X}.png"), tex.EncodeToPNG());
                int Lum(int x, int y) { var c = px[y * w + x]; return Math.Max(c.r, Math.Max(c.g, c.b)); }
                int corners = Lum(4, 4) + Lum(w - 5, 4) + Lum(4, h - 5) + Lum(w - 5, h - 5);
                int centre = 0;
                for (int y = h / 2 - 20; y <= h / 2 + 20; y += 4) for (int x = w / 2 - 20; x <= w / 2 + 20; x += 4) centre = Math.Max(centre, Lum(x, y));
                Note($"wipe {name} kind {kind:X}: shape {shape} value {scene.Vm.FadeValue:X}, corners {corners}, centre max {centre}");
                Assert.That(shape.ToString(), Is.EqualTo(name == "iris" ? "Iris" : name == "arch" ? "Arch" : "Bolt"));
                Assert.That(corners, Is.LessThan(8), $"{name}: the corners are black");
                Assert.That(centre, Is.GreaterThan(24), $"{name}: the centre still shows the level");
                yield return Until(() => scene.Vm.Ram.U32(global::Psx.Vm.StratVm.TransitionDone) != 0, 10f);
                scene.Vm.StartTransition(kind == 9 ? 0xA : kind + 1);   // the matching in-wipe back to the picture
                yield return Until(() => scene.Vm.FadeValue == -1, 10f);
            }
        }

        static string Tag =>Environment.GetEnvironmentVariable("HP_RENDER4_TAG") is string t && t.Length > 0 ? t : "run";

        [TearDown]
        public void TearDown()
        {
            if (_name != null) File.WriteAllText(Path.Combine(Dir(), $"{_name}_{Tag}.log"), _log.ToString());
            _log.Clear();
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "render4");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[Render4] " + s); }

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

        GameSession Start(string map, Unreal.Formats.Core.GameId game, int w, int h, out GameUi ui)
        {
            OwnerSettings();
            var pad = InputSystem.AddDevice<Gamepad>("render4pad");
            _devices.Add(pad);
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = game, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = w, CaptureHeight = h,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = true,
            });
            _cleanup.Add(s);
            s.AutoSaves = false;
            ui = GameUi.Create(null, true, w, h);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            _cleanup.Add(ui);
            return s;
        }

        static IEnumerator Step(GameSession s, int ticks)
        {
            s.Runner.AutoRun = false;
            for (int k = 0; k < ticks; k++)
            {
                s.Runner.StepOnce();
                if (k % 4 == 0) yield return null;
            }
            s.Runner.ResetInterpolation();
            yield return Frames(3);
        }

        static Vector3 U(Vector v) => UnrealSpace.ToUnity(v.X, v.Y, v.Z);

        /// <summary>A view from <paramref name="eye"/> at <paramref name="at"/> (Unreal units) with player 1's camera settings.</summary>
        Texture2D Shot(GameSession s, string name, Vector eye, Vector at, int w = 960, int h = 720)
        {
            var src = s.Locals.Players[0].View.Camera;
            var go = new GameObject("render4 camera");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(src);
            cam.enabled = false;
            cam.targetTexture = null;
            cam.aspect = (float)w / h;
            cam.transform.SetPositionAndRotation(U(eye), Quaternion.LookRotation(U(at) - U(eye)));
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.DefaultHDR) { name = "render4" };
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
            File.WriteAllBytes(Path.Combine(Dir(), $"{name}_{Tag}.png"), tex.EncodeToPNG());
            _lastCam = (cam.projectionMatrix * cam.worldToCameraMatrix, w, h);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            UnityEngine.Object.Destroy(go);
            Note($"shot {name}: eye {eye} at {at}; line noise {LineNoise(tex):0.0}");
            return tex;
        }

        (Matrix4x4 vp, int w, int h) _lastCam;

        Vector2? Project(Vector3 world)
        {
            var c = _lastCam.vp * new Vector4(world.x, world.y, world.z, 1f);
            if (c.w <= 0.01f) return null;
            return new Vector2((c.x / c.w * 0.5f + 0.5f) * _lastCam.w, (c.y / c.w * 0.5f + 0.5f) * _lastCam.h);
        }

        /// <summary>
        /// Row-to-row noise of a capture: mean |luma(x, y) â’ Â˝(luma(x, yâ’1) + luma(x, y+1))| over the image (0..255). The
        /// L43/L46 streaks are single rows/columns that differ from both neighbours.
        /// </summary>
        static float LineNoise(Texture2D t)
        {
            var px = t.GetPixels32();
            int w = t.width, h = t.height;
            double sum = 0; long n = 0;
            float L(int i) => 0.299f * px[i].r + 0.587f * px[i].g + 0.114f * px[i].b;
            for (int y = 1; y < h - 1; y++)
                for (int x = 0; x < w; x += 2)
                {
                    int i = y * w + x;
                    sum += Math.Abs(L(i) - 0.5f * (L(i - w) + L(i + w)));
                    n++;
                }
            return (float)(sum / Math.Max(1, n));
        }

        static Color Patch(Texture2D t, Vector2 p, int r = 6)
        {
            int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
            Color acc = Color.clear; int n = 0;
            for (int y = cy - r; y <= cy + r; y++)
                for (int x = cx - r; x <= cx + r; x++)
                    if (x >= 0 && y >= 0 && x < t.width && y < t.height) { acc += t.GetPixel(x, y); n++; }
            return n > 0 ? acc / n : Color.clear;
        }

        static string Rgb(Color c) => $"{c.r * 255:0}/{c.g * 255:0}/{c.b * 255:0}";

        void LogEditorIcons(GameSession s)
        {
            var seen = new HashSet<string>();
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                foreach (var m in r.sharedMaterials)
                {
                    var tex = m != null && m.HasProperty("_MainTex") ? m.mainTexture : null;
                    if (tex == null) continue;
                    string n = tex.name, last = n.Split('.').Last();
                    if (!(last.StartsWith("S_") || last.StartsWith("T_") || n.StartsWith("Engine.") || n.StartsWith("Editor.") || n.Contains("Missing"))) continue;
                    string path = r.transform.parent != null ? r.transform.parent.name + "/" + r.name : r.name;
                    if (seen.Add(n + " " + path)) Note($"editor-like texture drawn: {n} on {path} at {UnrealSpace.ToUnreal(r.bounds.center)}");
                }
            }
            Note($"editor-like textures drawn: {seen.Count}");
        }

        /// <summary>Adv1Willow: L46 (lines on the lit walls, the gargoyles' placement, the torch gizmo), L50 (beans), L45 (HUD).</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Hp2_Willow_LinesGargoyleGizmoBeansHud()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _name = "hp2_willow";
            var s = Start("Adv1Willow", Unreal.Formats.Core.GameId.HP2, 1720, 720, out var ui);
            Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
            yield return Frames(3);
            var sim = s.Hp2Sim;
            var harry = sim.Host.PawnOf(0) as HP.Game.HP2.hgame.harry;
            int guard = 0;
            while (guard < 4000 && (harry == null || !harry.IsInState("PlayerWalking") || harry.bIsCaptured)) { yield return Step(s, 40); guard += 40; harry = sim.Host.PawnOf(0) as HP.Game.HP2.hgame.harry; }
            Note($"control at tick {s.Sim.Tick}: harry {harry?.GetStateName()} at {harry?.Location}");
            // Wait for the opening scene and for the health group to enter after the hit.
            yield return Step(s, 60);
            var hud = (HP.Game.HP2.hgame.HPHud)harry.myHUD;
            while (guard < 4000 && (sim.InCutScene(0) || hud.bHideStatus || harry.bIsCaptured || !harry.IsInState("PlayerWalking")))
            {
                yield return Step(s, 40);
                guard += 40;
            }
            Assert.That(sim.InCutScene(0), Is.False, "the opening scene released the HUD");
            Assert.That(hud.bHideStatus, Is.False, "the level start released the status display");
            int before = harry.GetHealthCount();
            harry.TakeDamage(5, harry, harry.Location, new Vector(0f, 0f, 0f), new Name("Hurt"));
            Assert.That(harry.GetHealthCount(), Is.LessThan(before), "the hit changes health");
            yield return Step(s, 20);
            File.WriteAllBytes(Path.Combine(Dir(), $"hp2_willow_hud_{Tag}.png"), s.CapturePng(ui.UiTexture));
            var health = s.Hud.FrameOf(0)?.Items.FirstOrDefault(i => i.Texture != null && i.Texture.EndsWith("HP2HealthBlack", StringComparison.OrdinalIgnoreCase));
            Assert.That(health?.Texture, Is.Not.Null, "L45: the health bar is visible in the capture");
            Assert.That(health.Value.X, Is.EqualTo(5f).Within(0.01f), "the health bar uses height-based scaling on an ultrawide viewport");
            Note("shot hp2_willow_hud (1720x720, 21:9 like the owner's 3440x1440)");

            // Gargoyles (bStatic: drawn by the level builder).
            var garg = sim.World.Actors.Where(a => a != null && !a.bDeleteMe && a.GetType().Name == "gargoyle").ToList();
            foreach (var g in garg)
            {
                var view = s.Level.Actors.FirstOrDefault(v => v != null && v.ActorName == g.ObjectName.Text);
                var rend = view != null ? view.GetComponentInChildren<Renderer>() : null;
                Note($"{g.ObjectName}: loc {g.Location} prepivot {g.PrePivot} physics {g.Physics} static {g.bStatic} CH {g.CollisionHeight} DS {g.DrawScale} " +
                     $"align drop {g.MeshAlignOffsetZ():0.0} â†’ origin Z {g.Location.Z + g.PrePivot.Z + g.MeshAlignOffsetZ():0.0}; drawn origin Z " +
                     $"{(view != null ? UnrealSpace.ToUnreal(view.transform.position).Z.ToString("0.0") : "-")}, mesh bottom Z {(rend != null ? (rend.bounds.min.y / UnrealSpace.UnitScale).ToString("0.0") : "-")}");
            }
            // Lumos on gargoyle4 (its Event LumosLight3 turns TriggerLight5 on) and on gargoyle3 (LumosCS01 cut scene: light only).
            foreach (var g in garg.Where(x => x.ObjectName.Text == "gargoyle4"))
                if (!g.Event.IsNone) harry.TriggerEvent(g.Event, harry, harry);
            harry.TriggerEvent(new Name("LumosLight"), harry, harry);
            yield return Step(s, 180);
            foreach (var g in garg)
            {
                float yaw = g.Rotation.Yaw * Mathf.PI / 32768f;
                var fwd = new Vector(Mathf.Cos(yaw), Mathf.Sin(yaw), 0f);
                var at = g.Location + new Vector(0f, 0f, 10f);
                Shot(s, $"hp2_willow_{g.ObjectName}", at + fwd * 260f + new Vector(0f, 0f, 30f), at);
                Shot(s, $"hp2_willow_{g.ObjectName}_floor", at + fwd * 200f + new Vector(0f, 0f, 60f), at + fwd * 40f - new Vector(0f, 0f, 70f));
            }
            LogEditorIcons(s);
            foreach (var t in sim.World.Actors.Where(a => a != null && !a.bDeleteMe && a.GetType().Name.StartsWith("HogFrontTorch")).Take(2))
            {
                float yaw = t.Rotation.Yaw * Mathf.PI / 32768f;
                var fwd = new Vector(Mathf.Cos(yaw), Mathf.Sin(yaw), 0f);
                Shot(s, $"hp2_willow_torch_{t.ObjectName}", t.Location + fwd * 160f + new Vector(0f, 0f, 20f), t.Location);
            }

            // Beans.
            foreach (var a in sim.World.Actors.Where(a => a is HP.Game.HP2.hgame.Jellybean && !a.bDeleteMe))
            {
                var vis = s.Presenter.VisualOf(a.ActorId);
                var texs = vis != null ? string.Join(",", vis.GetComponentsInChildren<Renderer>().SelectMany(r => r.sharedMaterials).Where(m => m != null).Select(m => m.mainTexture != null ? m.mainTexture.name : "none").Distinct()) : "no visual";
                Note($"bean {a.ObjectName} ({a.GetType().Name}) skin {(a.Skin.IsNone ? "None" : a.Skin.Path)} mesh {a.Mesh.Path} drawn with {texs}");
                if (vis != null && !a.Skin.IsNone)
                    Assert.That(texs, Does.Contain(a.Skin.Path).IgnoreCase, $"L50: {a.ObjectName} uses its live skin");
            }
            var bean = sim.World.Actors.FirstOrDefault(a => a is HP.Game.HP2.hgame.Jellybean && !a.bDeleteMe);
            if (bean != null) Shot(s, "hp2_willow_bean", bean.Location + new Vector(60f, 0f, 25f), bean.Location);
        }

        [UnityTest, Timeout(240000)]
        public IEnumerator Hp2_DiffindoChestAndPotBeansKeepTheirSkinAndGlow()
        {
            if (GameContentSource.SharedHp2 == null) Assert.Ignore("HP2 install not present");
            var s = Start("Ch3Diffindo", Unreal.Formats.Core.GameId.HP2, 640, 480, out _);
            yield return Frames(2);
            Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
            yield return Step(s, 350);
            var world = s.Hp2Sim.World;
            var chest = (HP.Game.HP2.hgame.chestbronze)world.FindActor("ChestWood0");
            var pot = (HP.Game.HP2.hgame.GenericSpawner)world.FindActor("PlantPotSpawn0");

            foreach (var container in new HP.Game.HP2.hgame.HPawn[] { chest, pot })
            {
                Assert.That(container, Is.Not.Null);
                var existing = world.Actors.OfType<HP.Game.HP2.hgame.Jellybean>().ToHashSet();
                if (container == chest) container.HandleSpellAlohomora(null, container.Location);
                else container.HandleSpellFlipendo(null, container.Location);
                yield return Step(s, 180);
                var drops = world.Actors.OfType<HP.Game.HP2.hgame.Jellybean>().Where(bean => !existing.Contains(bean)).ToArray();
                Assert.That(drops, Is.Not.Empty, $"{container.ObjectName} ejects beans");
                foreach (var bean in drops)
                {
                    var visual = s.Presenter.VisualOf(bean.ActorId);
                    Assert.That(visual != null && visual.activeInHierarchy, Is.True, bean.ObjectName.ToString());
                    var renderer = visual.GetComponentInChildren<Renderer>();
                    Assert.That(renderer, Is.Not.Null);
                    var textures = renderer.sharedMaterials.Select(m => m?.mainTexture?.name).ToArray();
                    Assert.That(textures.Any(t => string.Equals(t, bean.Skin.Path, StringComparison.OrdinalIgnoreCase)), Is.True,
                        $"{bean.ObjectName} uses {bean.Skin.Path}, rendered with {string.Join(", ", textures)}");
                    var mesh = renderer is SkinnedMeshRenderer skinned ? skinned.sharedMesh : renderer.GetComponent<MeshFilter>().sharedMesh;
                    var colors = mesh.colors;
                    Assert.That(colors.Length, Is.Positive);
                    Assert.That(colors.Min(c => Mathf.Min(c.r, c.g, c.b)), Is.GreaterThan(0.7f), "the bean keeps its class ambient glow");
                }
            }
        }

        /// <summary>Grandstaircase_hub: L52 (movers lighter than the BSP around them) â€” the portrait wall pieces.</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Hp2_GrandStaircase_Movers()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _name = "hp2_movers";
            var s = Start("Grandstaircase_hub", Unreal.Formats.Core.GameId.HP2, 1280, 720, out _);
            Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
            yield return Frames(3);
            yield return Step(s, 120);
            foreach (var name in new[] { "Mover68", "Mover69", "Mover70", "Mover71", "Mover5", "ElevatorMover1" })
            {
                var view = s.Level.Actors.FirstOrDefault(v => v != null && v.ActorName == name);
                var mr = view != null ? view.GetComponentInChildren<MeshRenderer>() : null;
                if (mr == null) { Note($"{name}: no mover renderer"); continue; }
                var b = mr.bounds;
                var c = UnrealSpace.ToUnreal(b.center);
                var mf = mr.GetComponent<MeshFilter>();
                var cols = mf != null ? mf.sharedMesh.colors : null;
                string vc = cols != null && cols.Length > 0 ? Rgb(new Color(cols.Average(x => x.r), cols.Average(x => x.g), cols.Average(x => x.b))) + $" a {cols[0].a:0.00}" : "-";
                // Look at the largest face from 300 uu in front of it.
                var mesh = mf.sharedMesh;
                var v = mesh.vertices; var tris = mesh.triangles;
                float best = 0; Vector3 bc = b.center, bn = Vector3.forward;
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    var p0 = mr.transform.TransformPoint(v[tris[i]]); var p1 = mr.transform.TransformPoint(v[tris[i + 1]]); var p2 = mr.transform.TransformPoint(v[tris[i + 2]]);
                    var cr = Vector3.Cross(p1 - p0, p2 - p0);
                    if (cr.magnitude > best) { best = cr.magnitude; bc = (p0 + p1 + p2) / 3f; bn = cr.normalized; }
                }
                var faceU = UnrealSpace.ToUnreal(bc);
                var nU = new Vector(bn.z, bn.x, bn.y);
                var face = new Vector(faceU.X, faceU.Y, faceU.Z);
                Vector eye = face + nU * 300f;
                var tex = Shot(s, $"hp2_mover_{name}", eye, face);
                // Mover patch vs the BSP just outside its projected outline.
                float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue;
                foreach (var p in v) { var q = Project(mr.transform.TransformPoint(p)); if (q == null) continue; x0 = Mathf.Min(x0, q.Value.x); x1 = Mathf.Max(x1, q.Value.x); y0 = Mathf.Min(y0, q.Value.y); y1 = Mathf.Max(y1, q.Value.y); }
                var mid = Project(bc) ?? new Vector2(tex.width / 2f, tex.height / 2f);
                var inside = Patch(tex, mid);
                var outside = new[] { new Vector2(x0 - 12, mid.y), new Vector2(x1 + 12, mid.y), new Vector2(mid.x, y0 - 12), new Vector2(mid.x, y1 + 12) }
                    .Where(p => p.x >= 0 && p.y >= 0 && p.x < tex.width && p.y < tex.height).Select(p => Rgb(Patch(tex, p))).ToList();
                Note($"{name}: centre {c} vertex colour {vc}; screen rect {x0:0}-{x1:0} x {y0:0}-{y1:0}; mover {Rgb(inside)} | around {string.Join(" ", outside)}");
            }
        }

        /// <summary>HP1 Lev3_Lumos: L43 (lines around the gargoyles' lights) â€” GargoylePlatforms1/2/3 lights on.</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Hp1_Lumos_GargoyleLights()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            _name = "hp1_lumos";
            var s = Start("Lev3_Lumos", Unreal.Formats.Core.GameId.HP1, 1280, 720, out _);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            yield return Frames(3);
            yield return Step(s, 60);
            foreach (var e in new[] { "GargoylePlatforms1", "GargoylePlatforms2", "GargoylePlatforms3" }) s.HPSim.DebugTriggerEvent(e);
            yield return Step(s, 200);
            foreach (var g in s.HPSim.World.Actors.Where(a => a != null && !a.bDeleteMe && a.GetType().Name == "gargoyle" &&
                         (a.Tag.Text == "GargoylePlatforms1" || a.Tag.Text == "GargoylePlatforms2" || a.Tag.Text == "GargoylePlatforms3")))
            {
                float yaw = g.Rotation.Yaw * Mathf.PI / 32768f;
                var fwd = new Vector(Mathf.Cos(yaw), Mathf.Sin(yaw), 0f);
                var at = g.Location + new Vector(0f, 0f, 20f);
                Shot(s, $"hp1_lumos_{g.ObjectName}", at + fwd * 300f + new Vector(0f, 0f, 40f), at);
                Shot(s, $"hp1_lumos_{g.ObjectName}_floor", at + fwd * 220f + new Vector(0f, 0f, 80f), at + fwd * 60f - new Vector(0f, 0f, 60f));
            }
        }
    }
}

