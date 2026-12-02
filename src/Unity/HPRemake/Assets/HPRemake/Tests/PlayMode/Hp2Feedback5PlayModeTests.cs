using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Sim.Engine;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback round 4, follow-up (docs/milestones/H2.md "Round-4 follow-up", agent hp2fb): L53 HP2's front end
    /// (main page, the options page FESoundVideoPage, in-game page → options → back), L42 Hagrid drawn with HP2's model in
    /// the HP2-models option (HP1 Lev2_fire1 and Lev3_Quid2). L52 (Mover5) is captured by Render4PlayModeTests
    /// Hp2_GrandStaircase_Movers (HP_RENDER4_TAG). Evidence in work\logs\unity\hp2_unity\fb5\. Muted (editor tests).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Feedback5
    /// </summary>
    public sealed class Hp2Feedback5PlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();
        readonly List<string> _errors = new List<string>();
        string _name;

        void OnLog(string msg, string st, LogType type) { if (type == LogType.Exception || type == LogType.Error) _errors.Add(msg); }

        [SetUp] public void SetUp() { Application.logMessageReceived += OnLog; }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            if (_name != null) File.WriteAllText(Path.Combine(Dir(), _name + ".log"), _log.ToString());
            _log.Clear();
            _errors.Clear();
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "fb5");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[fb5] " + s); }

        GameSession Start(string map, Unreal.Formats.Core.GameId game, out GameUi ui)
        {
            var pad = InputSystem.AddDevice<Gamepad>("fb5pad");
            _devices.Add(pad);
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = game, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = true, DisableCutSceneSkip = true,
            });
            _cleanup.Add(s);
            s.AutoSaves = false;
            ui = GameUi.Create(null, true, W, H);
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

        void Shot(GameSession s, GameUi ui, string name)
        {
            File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), s.CapturePng(ui.UiTexture));
            Note("shot " + name);
        }

        /// <summary>L53: HP2's main page, the options page from it and from the in-game page, Esc/Back between pages.</summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator L53_FrontEndPages()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _name = "l53_front_end";
            var settings = TempSettings();
            var s = Start("Ch1Rictusempra", Unreal.Formats.Core.GameId.HP2, out var ui);
            Assert.That(s.Hp2Sim, Is.Not.Null, s.Message);
            yield return Step(s, 60);
            var host = Hp2MenuHost.Create(null, ui);
            _cleanup.Add(host);
            host.ReplaceOptionsPages = false;   // the ported FESoundVideoPage (L68 opens the remake's settings instead)

            Assert.That(host.OpenMain(1), "the main page opens");
            yield return Frames(4);
            var ids = host.ButtonIds;
            Note($"main page buttons: {string.Join(",", ids)}; canvas items {host.Frame?.Items.Count}");
            Note("main page texts/fonts: " + string.Join(" | ", host.Texts));
            Shot(s, ui, "l53_main");
            Assert.That(ids, Is.EquivalentTo(new[] { "newgame", "loadgame", "options", "exit", "remake-levels", "remake-online", "remake-settings", "remake-credits" }));
            Assert.That(host.Texts.Any(t => t.Contains("not in the original")), "our additions are captioned");
            Assert.That(host.Texts.Any(t => t.EndsWith("@UWindow.FontHPMenuLarge")), "FEMainPage's font 4 (UWindow.FontHPMenuLarge)");

            host.Click("options");
            yield return Frames(4);
            Assert.That(host.PageName, Is.EqualTo("soundvideo"));
            Note("options page texts: " + string.Join(" | ", host.Texts));
            Note("options page textures: " + string.Join(",", host.Frame?.Items.Select(i => i.Texture).Where(t => t != null).Distinct() ?? Enumerable.Empty<string>()));
            Shot(s, ui, "l53_options");
            host.SetSlider("musicvolume", 40);
            host.SetSlider("soundvolume", 70);
            yield return Frames(3);
            Note($"music slider {host.SliderValue("musicvolume")}, settings MusicVolume {settings.Current.MusicVolume:0.00}; sound {host.SliderValue("soundvolume")}, EffectsVolume {settings.Current.EffectsVolume:0.00}");
            Shot(s, ui, "l53_options_volumes");
            Assert.That(settings.Current.MusicVolume, Is.EqualTo(0.4f).Within(0.001f));
            Assert.That(settings.Current.EffectsVolume, Is.EqualTo(0.7f).Within(0.001f));
            host.Escape();
            yield return Frames(2);
            Assert.That(host.PageName, Is.EqualTo("main"), "Esc on the options page returns to the main page (FEBook.ChangePagePrevious)");
            host.Escape();
            yield return Frames(3);
            Shot(s, ui, "l53_main_exit_confirm");
            host.Click("no");
            host.Close();
            yield return Frames(2);

            Assert.That(host.OpenInGame(s), "the in-game page opens");
            yield return Frames(4);
            Shot(s, ui, "l53_ingame");
            host.Click("soundvideo");
            yield return Frames(3);
            Assert.That(host.PageName, Is.EqualTo("soundvideo"));
            Shot(s, ui, "l53_ingame_options");
            host.Click("back");
            yield return Frames(2);
            Assert.That(host.PageName, Is.EqualTo("ingame"), "the back button returns to the in-game page");
            host.Click("back");
            yield return Frames(2);
            Assert.That(host.IsOpen, Is.False);
            Assert.That(s.Runner.Paused, Is.False, "the game runs again");
            Note("log: " + string.Join(", ", host.Log));
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }

        /// <summary>L42: Hagrid (HP1 H2Hagrid / hagrid, mesh skhagridMesh) drawn with HP2's skHagridMesh when the option is on.</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L42_HagridHp2Model()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            _name = "l42_hagrid";
            var settings = TempSettings();
            settings.Set(c => c.Hp1Pc.Hp2CharacterModels = true);
            foreach (var map in new[] { "Lev2_fire1", "Lev3_Quid2" })
            {
                var s = Start(map, Unreal.Formats.Core.GameId.HP1, out var ui);
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                yield return Step(s, 30);
                var hagrids = s.HPSim.World.Actors.Where(a => a != null && !a.bDeleteMe && a.Mesh.Path != null && a.Mesh.Path.IndexOf("hagrid", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                foreach (var a in hagrids)
                {
                    var c = s.Presenter.Hp2CharacterOf(a.ActorId);
                    var vis = s.Presenter.VisualOf(a.ActorId);
                    Note($"{map} {a.ObjectName} ({a.GetType().Name}) mesh {a.Mesh.Path} hidden {a.bHidden} drawType {a.DrawType}: HP2 {c?.Name ?? "-"}, visual {(vis != null ? vis.name : "none")}");
                }
                var plain = hagrids.Where(a => string.Equals(a.Mesh.Path, "HarryPotter.skhagridMesh", StringComparison.OrdinalIgnoreCase)).ToList();
                Assert.That(plain, Is.Not.Empty, $"{map}: a Hagrid with skhagridMesh");
                // Show him: a camera in front of the first one.
                var h = plain[0];
                var p = s.Locals.Players[0].View.Camera;
                yield return Frames(2);
                float yaw = h.Rotation.Yaw * Mathf.PI / 32768f;
                var eye = h.Location + new HP.Sim.Vector(Mathf.Cos(yaw) * 220f, Mathf.Sin(yaw) * 220f, 40f);
                var go = new GameObject("fb5 camera");
                var cam = go.AddComponent<Camera>();
                cam.CopyFrom(p);
                cam.enabled = false;
                var rt = new RenderTexture(960, 720, 24);
                cam.targetTexture = rt;
                cam.transform.SetPositionAndRotation(UnrealSpace.ToUnity(eye.X, eye.Y, eye.Z), Quaternion.LookRotation(UnrealSpace.ToUnity(h.Location.X, h.Location.Y, h.Location.Z + 30f) - UnrealSpace.ToUnity(eye.X, eye.Y, eye.Z)));
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(960, 720, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 960, 720), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(Dir(), $"l42_{map}_hagrid.png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex); rt.Release(); UnityEngine.Object.Destroy(rt); UnityEngine.Object.Destroy(go);
                foreach (var a in plain) Assert.That(s.Presenter.Hp2CharacterOf(a.ActorId)?.Name, Is.EqualTo("Hagrid"), $"{map} {a.ObjectName} drawn with HP2's Hagrid");
                _cleanup.Remove(s); UnityEngine.Object.Destroy(s.gameObject);
                _cleanup.Remove(ui); UnityEngine.Object.Destroy(ui.gameObject);
                yield return Frames(3);
            }
            Assert.That(_errors.Where(e => !e.Contains("[Canvas]")), Is.Empty, string.Join(" | ", _errors.Take(5)));
        }
    }
}
