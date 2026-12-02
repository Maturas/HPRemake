using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP.Game.HP1.HPBase;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Not the original (modern option "Modern subtitles", owner 2026-11-13): with the option on there is no cut-scene /
    /// dialogue border in any view's HUD and each view's subtitle (its own player's HUD line, same text and timing) is a
    /// modern label over the full picture; off, the original border and subtitle are drawn and no label shows. Checked on
    /// Lev2_HogFront in single player and three-player split screen: the opening cut scene (co-op: player 1's single view)
    /// and Hagrid's bump line (co-op: split). Captures: work\logs\unity\modern_subs\.
    /// </summary>
    public sealed class ModernSubtitlesPlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            GameContentSource.Shared?.ClearUnityObjects();
        }

        static string Dir()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
            int w = root.Replace('/', '\\').IndexOf("\\work\\", System.StringComparison.OrdinalIgnoreCase);
            if (w >= 0) root = root.Substring(0, w);
            string d = Path.Combine(root, "work", "logs", "unity", "modern_subs");
            Directory.CreateDirectory(d);
            return d;
        }

        static int BorderItems(GameSession s, int slot) =>
            s.Hud.FrameOf(slot)?.Items.Count(it => it.Texture == "HPBase.Icons.leftPanel" && it.H > 0.5f) ?? 0;

        [UnityTest, Timeout(900000)]
        public IEnumerator HogFront_CutSceneAndBumpLine([Values(false, true)] bool modern, [Values(1, 3)] int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            SettingsService.Instance.Set(c => c.ModernSubtitles = modern);
            var pads = new List<Gamepad>();
            for (int i = 0; i < players; i++) { var pad = InputSystem.AddDevice<Gamepad>($"msub_{i}"); _devices.Add(pad); pads.Add(pad); }
            var s = GameSession.Create(new SessionOptions
            {
                Map = "Lev2_HogFront", AutoJoinKeyboard = false, JoinGamepads = pads.ToArray(), ReservedLocalPlayers = players, MaxLocalPlayers = players,
                DisableCutSceneSkip = true, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
            });
            _cleanup.Add(s);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            var ui = GameUi.Create(null, true, W, H);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            _cleanup.Add(ui);
            Assert.That(s.Hud.ModernSubtitles, Is.EqualTo(modern), "the setting reaches the HUD");
            string tag = $"{(modern ? "on" : "off")}_{players}p";
            string dir = Dir();
            var log = new List<string>();
            Label Sub(int localIndex) => ui.Root.Q<Label>($"subtitle-p{localIndex + 1}");
            IEnumerator Shot(string name)
            {
                s.Runner.ResetInterpolation();
                yield return Frames(3);
                File.WriteAllBytes(Path.Combine(dir, $"{tag}_{name}.png"), s.CapturePng(ui.UiTexture));
                log.Add($"capture {tag}_{name}.png at tick {s.Sim.Tick}");
            }
            void Check(string when, string line)
            {
                var l = Sub(0);
                Assert.That(l, Is.Not.Null, $"{when}: player 1's view has a subtitle label");
                string tail = line.Length > 12 ? line.Substring(line.Length - 12) : line;
                if (modern)
                {
                    Assert.That(BorderItems(s, 0), Is.EqualTo(0), $"{when}: no border in player 1's HUD");
                    Assert.That(l.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), $"{when}: the modern subtitle shows");
                    Assert.That(l.text, Does.Contain(tail), $"{when}: the modern subtitle is the original's line");
                }
                else
                {
                    Assert.That(BorderItems(s, 0), Is.GreaterThan(0), $"{when}: the original border is drawn");
                    Assert.That(l.resolvedStyle.display, Is.EqualTo(DisplayStyle.None), $"{when}: no modern label");
                }
                for (int i = 1; i < s.Locals.Players.Count; i++)
                {
                    var p = s.Locals.Players.First(x => x.LocalIndex == i);
                    var li = Sub(i);
                    if (li == null) continue; // view hidden (single cut-scene view)
                    bool own = s.HPSim.ReadSubtitle(p.Slot) != null;
                    Assert.That(li.resolvedStyle.display == DisplayStyle.Flex, Is.EqualTo(modern && own), $"{when}: player {i + 1}'s label shows its own player's subtitle only");
                    if (modern) Assert.That(BorderItems(s, p.Slot), Is.EqualTo(0), $"{when}: no border in player {i + 1}'s HUD");
                }
                log.Add($"{when}: P1 line \"{line}\", border items {BorderItems(s, 0)}, label \"{l.text}\" ({l.resolvedStyle.display}, {l.resolvedStyle.fontSize:0.#}px)");
            }
            try
            {
                // 1. The opening cut scene with a line on screen (co-op: player 1's single view).
                int guard = 0;
                while ((!s.HPSim.InCutScene(0) || s.HPSim.ReadSubtitle(0) == null || guard < 120) && guard < 2400)
                {
                    for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                    guard += 5;
                    yield return null;
                }
                string line = s.HPSim.ReadSubtitle(0);
                Assert.That(s.HPSim.InCutScene(0) && line != null, "a line of the opening cut scene is on screen");
                for (int i = 0; i < 40; i++) s.Runner.StepOnce(); // the original border slides in
                yield return Frames(3);
                line = s.HPSim.ReadSubtitle(0) ?? line;
                Check("opening cut scene", line);
                yield return Shot("cutscene");

                // 2. The opening runs to its end (unskipped: a skipped opening leaves Hagrid without his bump lines), then
                //    player 1 bumps Hagrid: his line without cut-scene mode (co-op: split).
                guard = 0;
                while ((s.HPSim.InCutScene(0) || s.HPSim.ReadSubtitle(0) != null) && guard < 6000)
                {
                    for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                    guard += 5;
                    if (guard % 50 == 0) yield return null;
                }
                for (int i = 0; i < 40; i++) s.Runner.StepOnce();
                yield return Frames(3);
                Assert.That(BorderItems(s, 0), Is.EqualTo(0), "free play: no border either way");
                Assert.That(Sub(0).resolvedStyle.display, Is.EqualTo(DisplayStyle.None), "free play: no modern label");
                var hagrid = s.HPSim.World.Actors.OfType<baseChar>()
                    .FirstOrDefault(c => c != null && !c.bDeleteMe && c.bUseBumpLine && c.ClassName.IndexOf("hagrid", System.StringComparison.OrdinalIgnoreCase) >= 0);
                Assert.That(hagrid, Is.Not.Null, "Hagrid (bump lines) is on Lev2_HogFront");
                hagrid.Bump(s.HPSim.Host.PawnOf(0));
                for (int i = 0; i < 60; i++) s.Runner.StepOnce();
                yield return Frames(3);
                line = s.HPSim.ReadSubtitle(0);
                Assert.That(line, Is.Not.Null, "Hagrid's bump line is on screen");
                Assert.That(s.HPSim.InCutScene(0), Is.False, "the bump line is not a cut scene");
                if (players > 1) Assert.That(s.SingleCutSceneView, Is.False, "the bump line keeps the split");
                Check("Hagrid's bump line", line);
                yield return Shot("bumpline");
            }
            finally
            {
                File.WriteAllLines(Path.Combine(dir, $"{tag}.log"), log);
            }
        }
    }
}
