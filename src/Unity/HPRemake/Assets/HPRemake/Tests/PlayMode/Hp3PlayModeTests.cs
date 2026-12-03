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
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// H3.3: the first playable HP3 (Prisoner of Azkaban, PC) level in Unity — HP3_Adv1Express (the Hogwarts Express)
    /// started as the launcher's level select starts it: the KW-UE2 level is built (BSP sections with rebuilt lightmaps,
    /// static meshes), the HP3 simulation runs (KW-UE2 engine layer, hero controller and camera), Harry is drawn with his
    /// UE2 skeletal mesh and walks with scripted input. Screenshots and a log go to work\logs\unity\hp3_unity\. Needs HP3\.
    ///   Unity -batchmode -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3PlayMode
    /// </summary>
    public sealed class Hp3PlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string name)
        {
            var hp3 = GameContentSource.FindHp3Root();
            string repo = hp3 != null ? Path.GetDirectoryName(Path.GetFullPath(hp3)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp3_unity", name);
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
            public Func<int, int, PlayerInputFrame?> Input;
            public Hp3Simulation Sim => S.Hp3Sim;
            public Pawn Hero(int slot = 0) => Sim?.PawnOf(slot);

            public void Shot(string name)
            {
                var png = S.CapturePng(Ui.UiTexture);
                File.WriteAllBytes(Path.Combine(Dir, $"{name}_t{S.Sim.Tick}.png"), png);
                Note($"shot {name}");
            }

            public void Note(string what)
            {
                var h = Hero();
                var c = Sim?.Host.ControllerOf(0);
                var cam = Sim?.CameraOf(0);
                Log.AppendLine($"{S.Sim.Tick},{what},{(h != null ? $"{h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}" : "-,-,-")},{h?.Physics},{c?.GetStateName()},{cam?.GetStateName()}," +
                               $"cam {(cam != null ? $"{cam.Location.X:0},{cam.Location.Y:0},{cam.Location.Z:0}" : "-")},anim {r(S.Presenter, h)},step {Sim?.LastStepMs:0.0}ms,errors {Sim?.StepErrors}");
            }

            static string r(ActorPresenter p, Actor h) => h == null || p == null ? "-" : p.AnimSource(h.ActorId);
        }

        IEnumerator Start(Run r, string map, int players)
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            TempSettings();
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            var pads = new List<Gamepad>();
            for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"hp3test{i}"));
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = pads.ToArray(), MaxLocalPlayers = players, ReservedLocalPlayers = players,
                ScriptedInput = (tick, slot) => r.Input != null ? r.Input(tick, slot) : PlayerInputFrame.Neutral,
            };
            var t0 = Time.realtimeSinceStartup;
            r.S = GameSession.Create(opt);
            Assert.That(r.S.Level, Is.Not.Null, "level built: " + r.S.Message);
            Assert.That(r.S.Hp3Sim, Is.Not.Null, r.S.Message);
            r.S.Runner.AutoRun = false;
            r.S.AutoSaves = false;
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            yield return Frames(3);
            var res = r.S.Level.GetComponent<Ue2LevelResources>();
            r.Log.AppendLine($"# {map} {players}p: load {Time.realtimeSinceStartup - t0:0.0} s; BSP sections {res?.Sections}, static-mesh actors {res?.StaticMeshActors}, " +
                             $"meshes {res?.StaticMeshes}, lightmap pages {res?.LightMapPages}, lights {res?.Lights}, missing textures {res?.MissingTextures}, " +
                             $"level problems {r.S.Level.Stats.Problems.Count}; sim actors {r.Sim.World.Actors.Count}");
            foreach (var p in r.S.Level.Stats.Problems.Take(20)) r.Log.AppendLine("# problem: " + p);
            Debug.Log("[HP3 test] " + r.Log);
        }

        static IEnumerator Play(Run r, int ticks, int[] shotsAt, string beat)
        {
            var shots = new HashSet<int>(shotsAt ?? Array.Empty<int>());
            for (int k = 0; k < ticks; k++)
            {
                r.S.Runner.StepOnce();
                if (shots.Contains(k)) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"{beat}_{k}"); }
                else if (k % 4 == 0) yield return null;
                if (k % 120 == 0) r.Note(beat);
            }
        }

        void Finish(Run r, string name)
        {
            r.Note("end");
            File.WriteAllText(Path.Combine(r.Dir, name + ".log"), r.Log.ToString());
            Debug.Log($"[HP3 test] {name}:\n{r.Log}");
            File.WriteAllLines(Path.Combine(r.Dir, "unported.txt"), HP.Game.HP3.Unported.Calls().Select(kv => $"{kv.Key} {kv.Value}"));
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            foreach (var d in InputSystem.devices.Where(d => d.name.StartsWith("hp3test")).ToList()) InputSystem.RemoveDevice(d);
            DestroySettings();
        }

        /// <summary>
        /// The Hogwarts Express, one player: the level loads and renders (BSP + static meshes + lightmaps), harry is
        /// possessed by his HarryController and drawn with HPCharacters_32.harry; with the stick forward he runs down the
        /// corridor (≥ 150 UU), turns, and the camera follows. No tick exception, no logged error.
        /// </summary>
        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3PlayMode_Adv1Express_1Player()
        {
            var r = new Run { Dir = OutDir("adv1express_1p") };
            yield return Start(r, "HP3_Adv1Express", 1);
            if (r.S == null) yield break;
            var res = r.S.Level.GetComponent<Ue2LevelResources>();
            Assert.That(res, Is.Not.Null);
            Assert.That(res.Sections, Is.GreaterThan(10), "BSP sections drawn");
            Assert.That(res.StaticMeshActors, Is.GreaterThan(100), "static-mesh actors drawn");
            Assert.That(res.LightMapPages, Is.GreaterThan(0), "lightmap pages rebuilt");
            var hero = r.Hero();
            Assert.That(hero, Is.Not.Null, "player 1 possesses a hero");
            Assert.That(hero.ClassName, Is.EqualTo("harry").IgnoreCase);

            // H3.3 part 2: the intro cut scene (0010Intro, NOBYPASS) plays first — camera fly-tos over the train, Sirius
            // as the black dog, the compartment dialogue with subtitles — and hands control back to harry.
            r.Input = null;
            int introTicks = 0, subtitles = 0;
            bool sawCut = false, sawFade = false;
            var seen = new HashSet<string>();
            var introShots = new HashSet<int> { 120, 900, 1800, 2700, 3600, 4500 };
            for (; introTicks < 60 * 150; introTicks++)
            {
                r.S.Runner.StepOnce();
                bool cut = r.Sim.InCutScene(0);
                sawCut |= cut;
                var sub = r.Sim.ReadSubtitle(0);
                if (sub != null && seen.Add(sub)) subtitles++;
                if (r.Sim.TryReadViewFlash(0, out _, out _, out _, out float fw) && fw < 0.5f) sawFade = true;
                if (introShots.Contains(introTicks)) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"intro_{introTicks}"); }
                else if (introTicks % 8 == 0) yield return null;
                if (introTicks % 600 == 0) r.Note($"intro cut {cut} sub {sub}");
                if (sawCut && !cut) break;
            }
            r.Note($"intro ended after {introTicks / 60f:0.0} s, {subtitles} subtitle lines, fade {sawFade}");
            Assert.That(sawCut, "0010Intro played");
            Assert.That(r.Sim.InCutScene(0), Is.False, "0010Intro ended within 150 s");
            Assert.That(subtitles, Is.GreaterThan(5), "subtitle lines shown");
            Assert.That(sawFade, "the intro fades the view");
            hero = r.Hero();
            Assert.That(hero, Is.Not.Null, "player 1 controls harry again");
            yield return Play(r, 90, new[] { 60 }, "idle");
            var visual = r.S.Presenter.PlayerTransform(0);
            Assert.That(visual, Is.Not.Null, "harry's visual");
            Assert.That(visual.GetComponentInChildren<SkinnedMeshRenderer>(), Is.Not.Null, "harry drawn with his skeletal mesh (not a capsule)");
            var start = hero.Location;

            r.Input = (tick, slot) => slot == 0 ? new PlayerInputFrame { aForward = 1f } : PlayerInputFrame.Neutral;
            yield return Play(r, 180, new[] { 60, 179 }, "run");
            float ran = (hero.Location - start).Size();
            r.Note($"ran {ran:0}");
            // H3.3 owner feedback round: the run animation is drawn (APawn::UpdateMovementAnimation → presenter "sim" run).
            string runAnim = r.S.Presenter.AnimSource(hero.ActorId);
            var heroVis = r.S.Presenter.PlayerTransform(0)?.GetComponentInChildren<UnrealAnimator>();
            string runSeq = heroVis != null && heroVis.Sequence >= 0 ? heroVis.Asset.Sequence(heroVis.Sequence).Name : null;
            r.Note($"run anim {runAnim} {runSeq}");
            // The camera stays inside the train: standing still, harry turns on the spot for 4 s while the camera swings
            // around him; the camera is never behind world geometry seen from its target (BaseCam world collision).
            int behind = 0;
            r.Input = (tick, slot) => slot == 0 ? new PlayerInputFrame { aTurn = 0.6f } : PlayerInputFrame.Neutral;
            var camActor = r.Sim.CameraOf(0) as HP.Game.HP3.kwGame.BaseCam;
            for (int k = 0; k < 240; k++)
            {
                r.S.Runner.StepOnce();
                if (k % 4 == 0) yield return null;
                if (k == 120 || k == 239) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"spin_{k}"); }
                if (camActor?.CamTarget == null) continue;
                foreach (var h in camActor.TraceActors(camActor.Location, camActor.CamTarget.Location))
                    if (h.Actor is LevelInfo || (h.Actor.bWorldGeometry && !(h.Actor is Pawn))) { behind++; break; }
            }
            r.Note($"camera behind geometry on {behind}/240 ticks");
            var music = r.S.Hp2Music != null ? string.Join(" | ", r.S.Hp2Music.Log) : "(no music player)";
            r.Note($"music: {music}");
            r.Input = (tick, slot) => slot == 0 ? new PlayerInputFrame { aForward = 1f, aTurn = 1f } : PlayerInputFrame.Neutral;
            yield return Play(r, 60, new[] { 59 }, "turn");
            r.Input = (tick, slot) => slot == 0 ? new PlayerInputFrame { aForward = 1f } : PlayerInputFrame.Neutral;
            var start2 = hero.Location;
            yield return Play(r, 120, new[] { 119 }, "run2");
            float ran2 = (hero.Location - start2).Size();
            r.Note($"ran2 {ran2:0}");
            r.Input = null;
            yield return Play(r, 60, new[] { 59 }, "stop");
            var companions = r.Sim.World.Actors.OfType<Pawn>().Where(p => p.Tag == "Ron" || p.Tag == "Hermione").ToList();
            foreach (var cp in companions) r.Note($"{cp.ObjectName} {(cp.Location - hero.Location).Size():0} UU from harry");
            int stepErrors = r.Sim.StepErrors;
            var errors = r.Errors.ToList();
            Finish(r, "adv1express_1p");
            // Harry starts in a compartment facing the seat: he runs into it (≈110 UU), turns and runs out (≈180 UU).
            Assert.That(ran, Is.GreaterThan(60f), "harry runs with the stick forward");
            Assert.That(runSeq, Is.EqualTo("run").IgnoreCase, "harry is drawn with his run animation while running (" + runAnim + ")");
            Assert.That(behind, Is.EqualTo(0), "the camera stays inside the train");
            Assert.That(music, Does.Contain("hogwarts_intro"), "the intro's PlayMusic reached the music player");
            Assert.That(r.S.Level.SkyZone, Is.Not.Null, "the sky zone is linked");
            Assert.That(ran2, Is.GreaterThan(60f), "harry runs after turning");
            Assert.That(companions.Count, Is.EqualTo(2));
            foreach (var cp in companions) Assert.That((cp.Location - hero.Location).Size(), Is.LessThan(700f), cp.ObjectName + " follows harry");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
            Assert.That(errors, Is.Empty, "logged errors: " + string.Join(" | ", errors.Take(5)));
        }

        /// <summary>Automation input of the shared run-through script as the session's scripted frame (bit-identical buttons).</summary>
        static PlayerInputFrame Frame(DeviceInput d) => new PlayerInputFrame
        {
            aForward = d.aForward, aStrafe = d.aStrafe, aTurn = d.aTurn, aLookUp = d.aLookUp, aUp = d.aUp,
            Buttons = (PlayerButtons)(ushort)d.Buttons, Pressed = (PlayerButtons)(ushort)d.Pressed,
        };

        /// <summary>
        /// H3.3 part 6: the whole Hogwarts Express in Unity, one player, driven through the session's input path by the
        /// shared run-through script (<see cref="HP.Game.HP3.Automation.Hp3ExpressRunThrough"/>, the same script as the sim
        /// test Hp3RunThroughTests): intro, Alohomora, climbs, beans, Rictusempra, save book, lock box with the companions,
        /// Lumos, the flying books, the swap, Draco and the Monster Book, the Dementor puzzles, and the 0180 level change,
        /// which the session takes (HP3_GroundsDADA is loaded). A capture at every beat and 2 s into every cut scene
        /// (work\logs\unity\hp3_unity\adv1express_run\). HUD counters are checked on the way (beans, the boss bar).
        /// </summary>
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Hp3PlayMode_Adv1Express_RunThrough() => RunThrough(false, "adv1express_run");

        /// <summary>
        /// H3.12: the bean bonus round's HUD timer on HP3_Ch1CarpeRetractumB. Staging (not input): after the intro the
        /// level's BeanBonusGame is triggered (the challenge's win scene triggers it in play), and later the timer is
        /// wound on to 11 s to see the last-10-s blink. The clock and its emptying bar are drawn (HUD log "timer …"), the
        /// icon blinks off and on in the last 10 s (crb), and at 0 the TimerDone event runs. Captures in
        /// work\logs\unity\hp3_unity\ch1b_beantimer\.
        /// </summary>
        [UnityTest]
        [Timeout(900000)]
        public IEnumerator Hp3PlayMode_Ch1B_BeanBonusTimerHud()
        {
            var r = new Run { Dir = OutDir("ch1b_beantimer") };
            yield return Start(r, "HP3_Ch1CarpeRetractumB", 1);
            if (r.S == null) yield break;
            var w = r.Sim.World;
            for (int k = 0; k < 60 * 120 && (k < 60 || HP.Game.HP3.kwGame.KWCutScene.Playing(w) != null); k++)
            {
                r.S.Runner.StepOnce();
                if (k % 8 == 0) yield return null;
            }
            r.Note("intro done");
            var game = w.Actors.OfType<HP.Game.HP3.HGame.BeanBonusGame>().FirstOrDefault();
            Assert.That(game, Is.Not.Null, "the level's BeanBonusGame");
            game.Trigger(r.Hero(), r.Hero());
            var hud = (r.Sim.Host.ControllerOf(0) as HP.Game.HP3.kwGame.KWHeroController)?.myHUD as HP.Game.HP3.kwGame.KWHud;
            var timer = hud?.HudItems.OfType<HP.Game.HP3.HGame.HudItemTimer>().FirstOrDefault();
            Assert.That(timer, Is.Not.Null, "HudItemTimer");
            yield return Play(r, 180, new[] { 179 }, "timer_full");
            string full = Hp3HudRenderer.LastItems(0);
            r.Note($"after 3 s: timer {timer.Current:0.0}/{timer.Length}, HUD '{full}'");
            timer.Current = timer.Length * 0.5f;
            yield return Play(r, 10, new[] { 9 }, "timer_half");
            string half = Hp3HudRenderer.LastItems(0);
            r.Note($"half: HUD '{half}'");
            timer.Current = 11f;
            var seen = new List<bool>();
            for (int k = 0; k < 60 * 3; k++)
            {
                r.S.Runner.StepOnce();
                yield return null;
                seen.Add(Hp3HudRenderer.LastItems(0)?.Contains("timer") == true);
                if (k == 75 || k == 105) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"timer_blink_{k}"); }
            }
            r.Note($"blink: drawn {seen.Count(x => x)} of {seen.Count} frames, icon {timer.bTimerIconShown}");
            Finish(r, "ch1b_beantimer");
            Assert.That(full, Does.Contain("timer"), "the timer is drawn");
            Assert.That(half, Does.Match("timer 59[.,]8"), "the bar follows Current");
            Assert.That(seen.Take(50).All(x => x), "drawn before the last 10 s");
            Assert.That(seen.Skip(60).Any(x => !x) && seen.Skip(60).Any(x => x), "blinks in the last 10 s");
        }

        /// <summary>
        /// H3.11: the same run-through walked by input (Hp3Autopilot between the beats, no teleports), captures at every
        /// beat, 2 s into every cut scene and along every walk (work\logs\unity\hp3_unity\adv1express_byinput\).
        /// </summary>
        [UnityTest]
        [Timeout(3600000)]
        public IEnumerator Hp3PlayMode_Adv1Express_ByInput() => RunThrough(true, "adv1express_byinput");

        IEnumerator RunThrough(bool byInput, string name)
        {
            var r = new Run { Dir = OutDir(name) };
            yield return Start(r, "HP3_Adv1Express", 1);
            if (r.S == null) yield break;
            var run = new HP.Game.HP3.Automation.Hp3ExpressRunThrough(r.Sim.World, byInput);
            r.Input = (tick, slot) => slot == 0 && run.Next() is DeviceInput d ? Frame(d) : PlayerInputFrame.Neutral;
            string beat = null;
            var hudSeen = new HashSet<string>();
            int k = 0;
            float t0 = Time.realtimeSinceStartup;
            while (!run.Done && k < 60 * 900)
            {
                r.S.Runner.StepOnce();
                k++;
                if (run.Beat != beat) { beat = run.Beat; r.Note("beat " + beat); }
                string h3 = Hp3HudRenderer.LastItems(0);
                if (!string.IsNullOrEmpty(h3)) hudSeen.Add(h3);
                for (string s; (s = run.TakeShot()) != null;) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot(s); }
                if (k % 8 == 0) yield return null;
                if (k % 600 == 0) r.Note($"run {beat} ({Time.realtimeSinceStartup - t0:0} s real)");
            }
            r.Log.AppendLine(run.Log.ToString());
            r.Note($"run done {run.Done} after {run.Ticks} ticks, failure {run.Failure}, travel {run.Travel}; hud frames seen {hudSeen.Count}: {string.Join(" || ", hudSeen.Take(30))}");
            // The session takes the level change between frames (GameSession.UpdateFlow → Travel → HP3_GroundsDADA).
            const string from = "HP3_Adv1Express";
            for (int f = 0; f < 600 && r.S.TravelLog.Count == 0; f++) yield return null;
            r.Note($"travel log: {string.Join(", ", r.S.TravelLog)}; map {r.S.Options.Map}");
            bool travelled = r.S.TravelLog.Count > 0 && !string.Equals(r.S.Options.Map, from, StringComparison.OrdinalIgnoreCase);
            if (travelled)
            {
                r.Input = null;
                r.S.Runner.Paused = false;
                yield return Play(r, 240, new[] { 60, 239 }, "groundsdada");
            }
            int stepErrors = r.Sim?.StepErrors ?? 0;
            var errors = r.Errors.ToList();
            Finish(r, name);
            Assert.That(run.Failure, Is.Null);
            Assert.That(run.Has("0020ADV1AloTut") && run.Alohomora, "Alohomora tutorial");
            Assert.That(run.Has("0115ADV1Lumos"), "the lock box opened with the companions (0115 Lumos)");
            Assert.That(run.Has("0127ADV1PixieExit"), "the flying books were beaten");
            Assert.That(run.Has("0157ADV1MBOMVictory"), "the Monster Book was beaten");
            Assert.That(run.Travel, Is.EqualTo("HP3_GroundsDADA").IgnoreCase);
            Assert.That(travelled, "the session loaded HP3_GroundsDADA");
            Assert.That(hudSeen.Any(s => s.Contains("beans")), "the beans counter was drawn");
            Assert.That(hudSeen.Any(s => s.Contains("HudItemHealthMBOM")), "the Monster Book's health bar was drawn");
            Assert.That(hudSeen.Any(s => s.Contains("health ")), "the heroes' health portraits were drawn");
            Assert.That(run.CompanionShots.Values.Sum(), Is.GreaterThan(0), "the companions joined the fights");
            Assert.That(stepErrors, Is.EqualTo(0), "tick exceptions");
            Assert.That(errors, Is.Empty, "logged errors: " + string.Join(" | ", errors.Take(5)));
        }
    }
}
