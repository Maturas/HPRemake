using System.Collections;
using System.Collections.Generic;
using System.IO;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using UnityEngine.InputSystem;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.5 presentation checks (docs/specs/m4-5-presentation.md): the procedural textures (Fire.dll port) animate in
    /// place — the cauldron bubbles (HP_FX Particles.spin, a Wheel FireTexture), the potion cauldron fire
    /// (General.CauldronFire), the spell-lesson backdrop (General.les_spellbackgrnd, an IceTexture), a WetTexture.
    /// Frames: work\tour\m4_5\checks\.
    /// </summary>
    public sealed class M45PresentationPlayModeTests
    {
        [UnityTest, Timeout(300000)]
        public IEnumerator ProceduralTextures_Animate()
        {
            var src = GameContentSource.Shared;
            if (src == null) { Assert.Ignore("HP1 data not present"); yield break; }
            // PERF round 4: no renderer draws these textures here, so step them all (the drawn-only rule is off).
            ProceduralTextures.OnlyDrawn = false;
            try
            {
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_5"), "checks");
            Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder();
            foreach (var path in new[] { "HPParticle.hp_fx.Particles.spin", "HPParticle.hp_fx.General.CauldronFire", "HPParticle.hp_fx.General.les_spellbackgrnd", "HPParticle.hp_fx.General.Furnace" })
            {
                var a = src.Textures.Get(path);
                Assert.That(a, Is.Not.Null, path);
                Assert.That(a.Data.Procedural, Is.Not.Null, path + " is procedural");
                int s0 = ProceduralTextures.StepsOf(a.Texture);
                Assert.That(s0, Is.GreaterThanOrEqualTo(0), path + " animates");
                byte[] first = a.Texture.GetPixelData<byte>(0).ToArray();
                File.WriteAllBytes(Path.Combine(dir, "proc_" + path.Substring(path.LastIndexOf('.') + 1) + "_a.png"), a.Texture.EncodeToPNG());
                yield return Until(() => false, 1f);
                int s1 = ProceduralTextures.StepsOf(a.Texture);
                byte[] later = a.Texture.GetPixelData<byte>(0).ToArray();
                File.WriteAllBytes(Path.Combine(dir, "proc_" + path.Substring(path.LastIndexOf('.') + 1) + "_b.png"), a.Texture.EncodeToPNG());
                Assert.That(s1, Is.GreaterThan(s0), path + " steps");
                Assert.That(later, Is.Not.EqualTo(first), path + " pixels change");
                log.AppendLine($"{path}: {a.Texture.width}x{a.Texture.height} {a.Data.Procedural.Kind}, steps {s0}→{s1}");
            }
            File.WriteAllText(Path.Combine(dir, "procedural.txt"), log.ToString());
            }
            finally { ProceduralTextures.OnlyDrawn = true; }
        }

        /// <summary>
        /// Co-op U2 (owner: "the wand is held downward"): Harry on Lev_Tut1 holding the cast button (the "wave" loop, wand
        /// raised), drawn with the four candidate wand frames (ActorPresenter.WeaponFrameVariant) for the comparison with
        /// the original's captures (wand_v0..3.png in work/tour/m4_5/checks/).
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Wand_FrameVariants()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            string dir = Path.Combine(HPRemake.Tour.TourRunner.DefaultOutDir("m4_5"), "checks");
            Directory.CreateDirectory(dir);
            TempSettings();
            var pad = InputSystem.AddDevice<Gamepad>("wandcheck");
            GameSession s = null;
            GameUi ui = null;
            try
            {
                InputScript script = null;
                var o = new SessionOptions { Map = "Lev3_Lumos", AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = 1280, CaptureHeight = 960, JoinGamepads = new[] { pad } };
                o.ScriptedInput = (tick, slot) => slot == 0 ? (script != null ? script.FrameFor(tick) : PlayerInputFrame.Neutral) : (PlayerInputFrame?)null;
                s = GameSession.Create(o);
                s.Runner.AutoRun = false;
                s.AutoSaves = false;
                ui = GameUi.Create(null, true, 1280, 960);
                ui.DebugOverlay = false;
                ui.AttachSession(s);
                yield return Frames(3);
                for (int i = 0; i < 6000 && ChapterTour.HarryInCutScene(s); i++) { s.HPSim.SkipCutSceneLines(); s.Runner.StepOnce(); }
                for (int i = 0; i < 60; i++) s.Runner.StepOnce();
                Assert.That(s.HPSim.Teleport(0, -176f, 1904f, -83f, 35550, 200f, 60f));
                for (int i = 0; i < 30; i++) s.Runner.StepOnce();
                for (int i = 0; i < 6000 && ChapterTour.HarryInCutScene(s); i++) { s.HPSim.SkipCutSceneLines(); s.Runner.StepOnce(); }
                Assert.That(s.HPSim.Teleport(0, -176f, 1904f, -83f, 35550, 200f, 60f));
                for (int i = 0; i < 30; i++) s.Runner.StepOnce();
                script = InputScript.Parse(new List<string> { $"f{s.Sim.Tick + 1} press LeftMouse" });
                for (int i = 0; i < 30; i++) { s.Runner.StepOnce(); yield return null; }
                int id = s.Locals.Players[0].View.Target.Id;
                Assert.That(s.Presenter.WeaponOf(id), Is.Not.Null, "the wand is drawn (state " + s.HPSim.PawnState(0) + ")");
                for (int v = 0; v < 4; v++)
                {
                    ActorPresenter.WeaponFrameVariant = v;
                    s.Runner.ResetInterpolation();
                    yield return Frames(3);
                    var w = s.Presenter.WeaponOf(id);
                    UnityEngine.Debug.Log($"[WandCheck] variant {v}: wand rot {(w != null ? w.transform.rotation.eulerAngles.ToString() : "-")} pos {(w != null ? w.transform.position.ToString() : "-")}");
                    File.WriteAllBytes(Path.Combine(dir, $"wand_v{v}.png"), s.CapturePng(ui.UiTexture));
                }
            }
            finally
            {
                ActorPresenter.WeaponFrameVariant = 0;
                if (ui != null) UnityEngine.Object.Destroy(ui.gameObject);
                if (s != null) UnityEngine.Object.Destroy(s.gameObject);
                if (pad.added) InputSystem.RemoveDevice(pad);
                DestroySettings();
            }
        }
    }
}
