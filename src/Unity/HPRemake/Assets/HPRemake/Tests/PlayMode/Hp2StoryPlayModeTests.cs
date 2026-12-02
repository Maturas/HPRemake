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
    /// HP2 levels in story order in Unity (agent hp2unity, 2026-11-14; queue item 4): Privet Drive's cut scenes through
    /// the Flying Ford to the Whomping Willow with no input (owner feedback L11 / L13 / L14 checked on the way), then each
    /// map the HP2 simulation supports started as our level select starts it (story values), its cut scenes skipped with
    /// HP2's skip key, played with automation input; 1 and 3 local players. Logs, screenshots and the unported-function
    /// list go to work\logs\unity\hp2_unity\story\. Needs the HP2 install.
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2StoryPlayModeTests
    /// </summary>
    public sealed class Hp2StoryPlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string name)
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "story", name);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public string Dir;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public readonly List<string> Maps = new List<string>();
            public Func<int, int, PlayerInputFrame?> Input;
            public Hp2Simulation Sim => S.Hp2Sim;
            public harry Harry(int slot = 0) => Sim?.Host.PawnOf(slot) as harry;
            public int StepErrors;

            public void Shot(string name)
            {
                File.WriteAllBytes(Path.Combine(Dir, $"{name}_t{S.Sim.Tick}.png"), S.CapturePng(Ui.UiTexture));
                Note("shot " + name);
            }

            public void Note(string what)
            {
                var h = Harry();
                var hud = Sim != null ? Sim.ReadHud(0) : default;
                var cuts = Sim != null ? string.Join(" ", Sim.World.Actors.OfType<CutScene>().Where(x => !x.bDeleteMe && x.bPlaying).Select(x => x.ObjectName.Text)) : "";
                Log.AppendLine($"{S.Sim.Tick},{S.Options.Map},{what},{(h != null ? $"{h.Location.X:0} {h.Location.Y:0} {h.Location.Z:0}" : "-")},{h?.GetStateName()}," +
                               $"gs {h?.CurrentGameState} health {hud.Health}/{hud.MaxHealth} beans {hud.Beans} score {hud.ChallengeScore} gryff {hud.Gryffindor},cuts [{cuts}],sub {Sim?.ReadSubtitle(0)},step {Sim?.LastStepMs:0.0}ms");
            }
        }

        IEnumerator Start(Run r, string entry, int players, bool story)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) lock (r.Errors) r.Errors.Add(msg); };
            var pads = new List<Gamepad>();
            for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"hp2story{i}"));
            string map = Hp2Simulation.SplitStoryEntry(entry, out var state);
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, Hp2StoryValues = story, Hp2StoryState = state,
                AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = pads.ToArray(), MaxLocalPlayers = players, ReservedLocalPlayers = players,
                ScriptedInput = (tick, slot) => r.Input != null ? r.Input(tick, slot) : PlayerInputFrame.Neutral,
            };
            r.S = GameSession.Create(opt);
            Assert.That(r.S.Hp2Sim, Is.Not.Null, r.S.Message);
            Assert.That(r.S.Level, Is.Not.Null, "level built");
            r.S.Runner.AutoRun = false;
            r.S.AutoSaves = false;
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            r.Maps.Add(map);
            yield return Frames(3);
            r.Note($"start {entry} {players}p: sim actors {r.Sim.World.Actors.Count}, level actors {r.S.Level.Actors.Count}, mirrors {r.S.Level.Mirrors.Count}, sky {r.S.Level.SkyZone?.name}");
        }

        /// <summary>Steps <paramref name="ticks"/> ticks, following level changes; shots every <paramref name="shotEvery"/> ticks.</summary>
        static IEnumerator Play(Run r, int ticks, int shotEvery, string beat, Func<bool> stop = null, Action each = null, Func<int, bool> extraShot = null)
        {
            for (int k = 1; k <= ticks; k++)
            {
                string map = r.S.Options.Map;
                var sim = r.Sim;
                r.S.Runner.StepOnce();
                if (sim != null) r.StepErrors = Math.Max(r.StepErrors, sim.StepErrors);
                each?.Invoke();
                if (k % 3 == 0) yield return null;
                if (r.S.Options.Map != map || r.Sim != sim)
                {
                    yield return Frames(3);
                    r.Maps.Add(r.S.Options.Map);
                    r.Note($"travel {map} -> {r.S.Options.Map}; mirrors {r.S.Level?.Mirrors.Count}, sky {r.S.Level?.SkyZone?.name}");
                }
                if ((shotEvery > 0 && k % shotEvery == 0) || (extraShot != null && extraShot(r.S.Sim.Tick))) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"{beat}_{r.S.Options.Map}"); }
                if (k % 300 == 0) r.Note(beat);
                if (stop != null && stop()) break;
            }
        }

        /// <summary>Automation input (as GameApp -autoinput) plus HP2's skip key held while the player watches a cut scene.</summary>
        static PlayerInputFrame? AutoInput(Run r, int tick, int slot)
        {
            int t = tick + 37 * slot;
            var f = new PlayerInputFrame { aForward = 1f, aTurn = 0.25f - 0.2f * slot };
            if (t % 120 < 6) { f.Buttons |= PlayerButtons.Jump; if (t % 120 == 0) f.Pressed |= PlayerButtons.Jump; }
            if (t % 180 >= 90 && t % 180 < 130) { f.Buttons |= PlayerButtons.AltFire; if (t % 180 == 90) f.Pressed |= PlayerButtons.AltFire; f.aForward = 0f; }
            if (slot == 0 && r.Sim != null && r.Sim.InCutScene(0)) { f.Buttons |= PlayerButtons.SkipCutScene; if (tick % 20 == 0) f.Pressed |= PlayerButtons.SkipCutScene; }
            return f;
        }

        /// <summary>Spawned or placed mesh visuals drawn with the missing-texture checker (owner feedback L11).</summary>
        static List<string> Untextured(Run r)
        {
            var miss = r.S.Level?.Source?.Textures.Missing;
            var list = new List<string>();
            if (miss == null) return list;
            foreach (var smr in r.S.Presenter.GetComponentsInChildren<Renderer>())
            {
                if (!smr.enabled || !smr.gameObject.activeInHierarchy) continue;
                foreach (var m in smr.sharedMaterials)
                    if (m != null && m.HasProperty("_MainTex") && m.GetTexture("_MainTex") == miss) { list.Add(smr.transform.parent != null ? smr.transform.parent.name : smr.name); break; }
            }
            return list;
        }

        void Finish(Run r, string name)
        {
            File.WriteAllText(Path.Combine(r.Dir, name + ".csv"), "tick,map,what,pos,state,hud,cuts,subtitle,step\n" + r.Log);
            File.WriteAllLines(Path.Combine(r.Dir, name + "_unported.txt"), HP.Game.HP2.Unported.Calls().Select(kv => $"{kv.Key} {kv.Value}"));
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            foreach (var d in InputSystem.devices.Where(d => d.name.StartsWith("hp2story")).ToList()) InputSystem.RemoveDevice(d);
            DestroySettings();
        }

        /// <summary>
        /// A new story: PrivetDr (Part 1: Dobby in Harry's room — the mirror, L13; Part 2: Diagon Alley and Flourish &amp;
        /// Blotts — the students' skins, L11, and the street's background, L14; the GSTATE010 reload; Part 3) →
        /// FlyingFordCutScene → Adv1Willow, no input, a screenshot every 300 ticks.
        /// </summary>
        [UnityTest, Timeout(5400000)]
        public IEnumerator Story_PrivetDrToWillow()
        {
            var r = new Run { Dir = OutDir("privetdr_to_willow") };
            yield return Start(r, "PrivetDr", 1, false);
            int mirrorTicks = 0, untexturedMax = 0, bordersSeen = 0;
            var untexturedNames = new HashSet<string>();
            int k = 0;
            yield return Play(r, 16000, 300, "story", () => r.S.Options.Map == "Adv1Willow" && r.Maps.Count(m => m == "Adv1Willow") == 1 && ++k > 400, () =>
            {
                var cam = r.S.Locals.Players.FirstOrDefault()?.View?.Camera;
                var rig = cam != null ? cam.GetComponent<MirrorRig>() : null;
                if (rig != null && rig.Active != null) mirrorTicks++;
                if (Hp2HudRenderer.BordersDrawn.TryGetValue(0, out var bd) && bd) bordersSeen++;
                if (r.S.Sim.Tick % 60 == 0)
                {
                    var u = Untextured(r);
                    untexturedMax = Math.Max(untexturedMax, u.Count);
                    foreach (var n in u) untexturedNames.Add(n);
                }
            }, t => r.S.Options.Map == "PrivetDr" && r.Maps.Count == 1 && t >= 4200 && t <= 4520 && t % 40 == 0); // L14: the Diagon Alley street after the Floo fade
            r.Note($"maps {string.Join(" > ", r.Maps)}; mirror reflected on {mirrorTicks} ticks; border frames {bordersSeen}; untextured visuals max {untexturedMax}: {string.Join(", ", untexturedNames.Take(20))}; step errors {r.StepErrors}");
            Debug.Log($"[HP2 story] PrivetDr→Willow: maps {string.Join(" > ", r.Maps)}; mirror ticks {mirrorTicks}; borders {bordersSeen}; untextured {untexturedMax} ({string.Join(", ", untexturedNames.Take(10))}); step errors {r.StepErrors}; errors {r.Errors.Count}");
            var errors = r.Errors.ToList();
            int stepErrors = r.StepErrors;
            var maps = r.Maps.ToList();
            Finish(r, "privetdr_to_willow");
            Assert.That(maps, Does.Contain("FlyingFordCutScene"), "Privet Drive travels to the Flying Ford");
            Assert.That(maps, Does.Contain("Adv1Willow"), "the Flying Ford travels to the Whomping Willow");
            Assert.That(mirrorTicks, Is.GreaterThan(0), "the bedroom mirror reflects (L13)");
            Assert.That(untexturedMax, Is.EqualTo(0), "no untextured meshes (L11): " + string.Join(", ", untexturedNames));
            Assert.That(stepErrors, Is.EqualTo(0), "no tick exceptions");
            Assert.That(errors, Is.Empty, "no errors logged: " + string.Join(" | ", errors.Take(5)));
        }

        static readonly object[] Levels =
        {
            new object[] { "Adv1Willow", 1 },
            new object[] { "Grounds_Night", 1 },
            new object[] { "Transition", 1 },
            new object[] { "Entryhall_hub", 1 },
            new object[] { "Grandstaircase_hub", 1 },
            new object[] { "Ch1Rictusempra", 1 },
            new object[] { "Grandstaircase_hub@GSTATE050", 1 },
            new object[] { "Ch2Skurge", 1 },
            new object[] { "Entryhall_hub", 3 },
            new object[] { "Ch1Rictusempra", 3 },
            new object[] { "Ch2Skurge", 3 },
        };

        /// <summary>
        /// One map of the story from our level select (story values), cut scenes skipped, 2,400 ticks of automation input
        /// (run, turn, jump, cast) for every local player: no tick exceptions, no errors; HUD frames drawn; level changes
        /// followed.
        /// </summary>
        [UnityTest, Timeout(3600000)]
        public IEnumerator Story_Level([ValueSource(nameof(Levels))] object[] args)
        {
            string entry = (string)args[0];
            int players = (int)args[1];
            string name = entry.Replace("@", "_") + "_" + players + "p";
            var r = new Run { Dir = OutDir(name) };
            yield return Start(r, entry, players, true);
            r.Input = (t, s) => AutoInput(r, t, s);
            int hudFrames = 0, bordersSeen = 0, viewsShown = 0;
            yield return Play(r, 2400, 600, "auto", null, () =>
            {
                var f = r.S.Hud?.FrameOf(0);
                if (f != null && f.Items.Count > 0) hudFrames++;
                if (Hp2HudRenderer.BordersDrawn.TryGetValue(0, out var bd) && bd) bordersSeen++;
                viewsShown = Math.Max(viewsShown, r.S.Locals.Players.Count(p => p.View != null && p.View.Shown));
            });
            var pawns = Enumerable.Range(0, players).Select(i => r.Harry(i)).ToList();
            r.Note($"maps {string.Join(" > ", r.Maps)}; players {pawns.Count(p => p != null)}/{players} ({string.Join(" | ", pawns.Select(p => p == null ? "-" : $"{p.GetStateName()} {p.Location.X:0},{p.Location.Y:0},{p.Location.Z:0}"))}); views {viewsShown}; HUD frames with items {hudFrames}; border frames {bordersSeen}; step errors {r.StepErrors}; errors {r.Errors.Count}");
            Debug.Log($"[HP2 story] {name}: maps {string.Join(" > ", r.Maps)}; HUD frames {hudFrames}; borders {bordersSeen}; step errors {r.StepErrors}; errors {r.Errors.Count}");
            var errors = r.Errors.ToList();
            int stepErrors = r.StepErrors;
            int alive = pawns.Count(p => p != null && !p.bDeleteMe);
            Finish(r, name);
            Assert.That(alive, Is.EqualTo(players), "every local player has a Harry");
            Assert.That(hudFrames, Is.GreaterThan(0), "HP2's HUD drawn");
            Assert.That(stepErrors, Is.EqualTo(0), "no tick exceptions");
            Assert.That(errors, Is.Empty, "no errors logged: " + string.Join(" | ", errors.Take(5)));
        }
    }
}
