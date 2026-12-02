using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// M4.3/M4.4 presentation paths (docs/specs/m4-3-presentation.md §1): the cloak (KW Actor.Opacity drawn see-through,
    /// Harry and wand), Harry's wand at the weapon bone, and moving lights (a spell projectile's light) — with closeup
    /// captures into work\tour\m4_3\checks\.
    /// </summary>
    public sealed class M43PresentationPlayModeTests
    {
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        const int W = 1280, H = 960;

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            FaithfulLighting.DynamicLightsEnabled = true;
            DestroySettings();
            GameContentSource.Shared?.ClearUnityObjects();
        }

        static string Dir { get { var d = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_3"), "checks"); Directory.CreateDirectory(d); return d; } }

        (GameSession s, GameUi ui) Start(string map, System.Func<int, PlayerInputFrame> input)
        {
            TempSettings();
            var pad = InputSystem.AddDevice<Gamepad>("m43check");
            _devices.Add(pad);
            var o = new SessionOptions { Map = map, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = new[] { pad } };
            o.ScriptedInput = (tick, slot) => slot == 0 ? input(tick) : (PlayerInputFrame?)null;
            var s = GameSession.Create(o);
            _cleanup.Add(s);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            var ui = GameUi.Create(null, true, W, H);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            _cleanup.Add(ui);
            return (s, ui);
        }

        static void SkipCutScenes(GameSession s, int max)
        {
            for (int i = 0; i < max && ChapterTour.HarryInCutScene(s); i++) { s.HPSim.SkipCutSceneLines(); s.Runner.StepOnce(); }
        }

        static int HarryId(GameSession s) => s.Locals.Players.First(p => p.Slot == 0).View.Target.Id;

        IEnumerator Shot(GameSession s, GameUi ui, string name)
        {
            s.Runner.ResetInterpolation();
            yield return Frames(2);
            File.WriteAllBytes(Path.Combine(Dir, name + ".png"), s.CapturePng(ui.UiTexture));
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Cloak_HarryAndWandSeeThrough_AimingShowsHim()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            InputScript script = null;
            var (s, ui) = Start("Lev4_Sneak", t => script != null ? script.FrameFor(t) : PlayerInputFrame.Neutral);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            yield return Frames(3);
            SkipCutScenes(s, 6000);
            for (int i = 0; i < 120; i++) s.Runner.StepOnce();
            Assert.That(s.HPSim.Teleport(0, -513f, 129f, -80f, 0, 120f, 40f));
            for (int i = 0; i < 60; i++) s.Runner.StepOnce();
            SkipCutScenes(s, 6000);
            for (int i = 0; i < 60; i++) s.Runner.StepOnce();
            yield return Frames(2);
            int id = HarryId(s);
            var (op, wop) = s.HPSim.PawnOpacity(0);
            Debug.Log($"[M43Check] cloak: Harry opacity {op}, wand {wop}, drawn {s.Presenter.DrawnTransparency(id)}, wand drawn {s.Presenter.WeaponOf(id) != null}");
            yield return Shot(s, ui, "cloak_invisible");
            Assert.That(op, Is.EqualTo(0.5f).Within(0.01f), "InvisibleHarry stands still with the cloak: Opacity = InvisibleValue");
            Assert.That(s.Presenter.DrawnTransparency(id), Is.EqualTo(0.5f).Within(0.01f), "drawn see-through");
            Assert.That(s.Presenter.WeaponOf(id), Is.Not.Null, "the wand is drawn");
            script = InputScript.Parse(new List<string> { $"f{s.Sim.Tick} press LeftMouse" });
            for (int i = 0; i < 40; i++) s.Runner.StepOnce();
            yield return Frames(2);
            (op, wop) = s.HPSim.PawnOpacity(0);
            Debug.Log($"[M43Check] aiming (from state {s.HPSim.PawnState(0)}): Harry opacity {op}, wand {wop}, drawn {s.Presenter.DrawnTransparency(id)}, state {s.HPSim.PawnState(0)}");
            yield return Shot(s, ui, "cloak_aiming");
            Assert.That(op, Is.EqualTo(1f).Within(0.01f), "aiming makes Harry visible");
            Assert.That(s.Presenter.DrawnTransparency(id), Is.EqualTo(0f), "drawn opaque");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator SpellProjectile_LightsTheRoom()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            InputScript script = null;
            var (s, ui) = Start("Lev3_Lumos", t => script != null ? script.FrameFor(t) : PlayerInputFrame.Neutral);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            yield return Frames(3);
            SkipCutScenes(s, 6000);
            for (int i = 0; i < 60; i++) s.Runner.StepOnce();
            Assert.That(s.HPSim.Teleport(0, -176f, 1904f, -83f, 35550, 200f, 60f));
            for (int i = 0; i < 30; i++) s.Runner.StepOnce();
            SkipCutScenes(s, 6000);
            Assert.That(s.HPSim.Teleport(0, -176f, 1904f, -83f, 35550, 200f, 60f));
            for (int i = 0; i < 30; i++) s.Runner.StepOnce();
            Debug.Log($"[M43Check] before the cast: state {s.HPSim.PawnState(0)}");
            yield return Shot(s, ui, "light_before");
            int c0 = s.Sim.Tick + 1;
            script = InputScript.Parse(new List<string> { $"f{c0} press LeftMouse", $"f{c0 + 2} press Down", $"f{c0 + 8} release Down", $"f{c0 + 14} release LeftMouse" });
            int lights = 0, k = 0;
            for (; k < 120 && lights == 0; k++) { s.Runner.StepOnce(); yield return null; lights = s.Presenter.DynamicLights; }
            for (int i = 0; i < 6; i++) s.Runner.StepOnce();
            yield return Frames(2);
            Debug.Log($"[M43Check] moving lights {s.Presenter.DynamicLights}: {FaithfulLighting.LastDynamicLights}");
            yield return Shot(s, ui, "light_on");
            FaithfulLighting.DynamicLightsEnabled = false;
            yield return Frames(2);
            yield return Shot(s, ui, "light_off");
            FaithfulLighting.DynamicLightsEnabled = true;
            Assert.That(lights, Is.GreaterThan(0), "a spell projectile's light was drawn");
        }
    }
}
