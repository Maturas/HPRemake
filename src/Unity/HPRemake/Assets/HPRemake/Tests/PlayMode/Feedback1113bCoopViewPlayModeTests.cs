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
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback on build hp1_2026-11-13b, local co-op (not the original: HP1 has one view):
    /// 1. during player 1's cut scene only player 1's view is drawn, full screen; the split returns when it ends;
    /// 2. every player's view looks through its own camera actor (HPBase.BaseCam with P = its own Harry) — in 2- and
    ///    3-player sessions, on Lev2_HogFront (the first Hogwarts grounds level) and Lev_Tut1, after a cut scene and after
    ///    a level change. Evidence (log, captures): work\logs\unity\fb1113b\.
    /// </summary>
    public sealed class Feedback1113bCoopViewPlayModeTests
    {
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

        static string EvidenceDir()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
            // An agent's project copy lives under work\...\src\Unity\HPRemake: evidence goes to the repository's work\logs.
            int w = root.Replace('/', '\\').IndexOf("\\work\\", System.StringComparison.OrdinalIgnoreCase);
            if (w >= 0) root = root.Substring(0, w);
            string d = Path.Combine(root, "work", "logs", "unity", "fb1113b");
            Directory.CreateDirectory(d);
            return d;
        }

        static string NextMap(string map) => map == "Lev_Tut1" ? "Lev_Tut1b" : "Lev2_Inc_A";

        [UnityTest, Timeout(1200000)]
        public IEnumerator CoopViews_OwnCameras_SingleViewDuringCutScenes([Values("Lev2_HogFront", "Lev_Tut1")] string map, [Values(2, 3)] int players)
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            // As the launcher's local co-op seats them: one device per player here (virtual pads), all seats reserved.
            var pads = new List<Gamepad>();
            for (int i = 0; i < players; i++) { var pad = InputSystem.AddDevice<Gamepad>($"fb1113b_{i}"); _devices.Add(pad); pads.Add(pad); }
            const int W = 960, H = 540;
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, AutoJoinKeyboard = false, JoinGamepads = pads.ToArray(), ReservedLocalPlayers = players, MaxLocalPlayers = players,
                CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
            });
            _cleanup.Add(s);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            Assert.That(s.Locals.Players.Count, Is.EqualTo(players));
            string dir = EvidenceDir();
            string tag = $"{map}_{players}p";
            var log = new List<string>();
            void Log(string l) { log.Add(l); Debug.Log("[FB1113b] " + l); }
            void Shot(string name)
            {
                foreach (var lp in s.Locals.Players)
                    if (lp.View != null && lp.View.Camera.enabled && lp.View.Camera.targetTexture != null) { lp.View.UpdateNow(); lp.View.Camera.Render(); }
                File.WriteAllBytes(Path.Combine(dir, $"{tag}_{name}.png"), s.CapturePng());
                Log($"capture {tag}_{name}.png at tick {s.Sim.Tick}");
            }
            IEnumerator Step(int ticks) { for (int i = 0; i < ticks; i++) s.Runner.StepOnce(); yield return Frames(2); }

            try
            {
                // 1. The level-start cut scene (both maps open with one holding Harry): one view, player 1's, full screen.
                Log($"joined, tick {s.Sim.Tick}: cameras {Cams(s)}");
                int guard = 0;
                // Failed before the fix on Lev2_HogFront: player 2's camera did not fit behind him (HPSimulation.GiveOwnCamera),
                // so baseHarry.cam of player 2 was player 1's PotCam ("s1#…cam=#8").
                foreach (var lp in s.Locals.Players)
                {
                    var h = (baseHarry)s.HPSim.Host.PawnOf(lp.Slot);
                    Assert.That(h.Cam != null && h.Cam.P == h, $"player {lp.Slot + 1} joins with a camera of its own ({Cams(s)})");
                }
                while (!s.HPSim.InCutScene(0) && guard < 900) { s.Runner.StepOnce(); guard++; if (guard % 10 == 0) yield return null; }
                Log($"cut scene starts at tick {s.Sim.Tick}: cameras {Cams(s)}");
                Assert.That(s.HPSim.InCutScene(0), "the level starts with a cut scene");
                yield return Step(30);
                Log($"cut scene at tick {s.Sim.Tick}: {Views(s)}");
                AssertSingleView(s, "level-start cut scene");
                Shot("1_cutscene");

                // 2. Skipped to its end: the split returns and every view follows its own Harry through its own camera.
                yield return EndCutScenes(s, Log);
                yield return Step(60);
                Log($"after the cut scene, tick {s.Sim.Tick}: {Views(s)}");
                AssertSplit(s, players, "after the cut scene");
                AssertOwnCameras(s, "after the cut scene", Log);
                Shot("2_split_after_cutscene");

                // The partners walk off on their own: each camera follows its own Harry.
                for (int i = 1; i < players; i++)
                    for (int k = 0; k < 40; k++) InputSystem.QueueStateEvent(pads[i], new UnityEngine.InputSystem.LowLevel.GamepadState { leftStick = new Vector2(0.4f * i, 1f) });
                for (int k = 0; k < 45; k++) { InputSystem.QueueStateEvent(pads[1], new UnityEngine.InputSystem.LowLevel.GamepadState { leftStick = new Vector2(0.6f, 1f) }); if (players > 2) InputSystem.QueueStateEvent(pads[2], new UnityEngine.InputSystem.LowLevel.GamepadState { leftStick = new Vector2(-0.6f, 1f) }); yield return null; s.Runner.StepOnce(); s.Runner.StepOnce(); }
                foreach (var pad in pads) InputSystem.QueueStateEvent(pad, new UnityEngine.InputSystem.LowLevel.GamepadState());
                yield return Step(20);
                Log($"after walking, tick {s.Sim.Tick}: {Views(s)}");
                AssertOwnCameras(s, "after walking", Log);
                Shot("3_split_walked");

                // 3. A level change: the next level's cut scene is single-view again, then the split and own cameras.
                string next = NextMap(map);
                s.Travel(next);
                yield return Step(5);
                Log($"travelled to {next}, tick {s.Sim.Tick}: {Views(s)}");
                guard = 0;
                while (!s.HPSim.InCutScene(0) && guard < 600) { yield return Step(10); guard += 10; }
                if (s.HPSim.InCutScene(0))
                {
                    yield return Step(20);
                    Log($"{next} cut scene, tick {s.Sim.Tick}: {Views(s)}");
                    AssertSingleView(s, $"{next} cut scene");
                    Shot("4_next_level_cutscene");
                    yield return EndCutScenes(s, Log);
                }
                else Log($"{next}: no level-start cut scene within 600 ticks");
                yield return Step(60);
                Log($"{next} after its cut scene, tick {s.Sim.Tick}: {Views(s)}");
                AssertSplit(s, players, $"{next}");
                AssertOwnCameras(s, $"{next}", Log);
                Shot("5_next_level_split");
            }
            finally
            {
                File.WriteAllLines(Path.Combine(dir, $"{tag}.log"), log);
            }
        }

        /// <summary>
        /// The player path of the lead's check (HPRemake.exe -local -map Lev2_HogFront -autoinput 3 -capture): GameApp
        /// .StartSession with the options -autoinput gives (three pads, no keyboard, no skip, automatic saves), a fresh
        /// settings file, the session running in real time on its own (SimRunner.AutoRun) and the capture made by
        /// GameApp.Shot. During the opening cut scene the shot is player 1's view alone; once it is over (lines skipped as
        /// -autoskipcuts does) every view has its own camera.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator GameAppLocalAutoInputPath_HogFront3p_SingleViewThenOwnCameras()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var pads = new List<Gamepad>();
            for (int i = 0; i < 3; i++) { var pad = InputSystem.AddDevice<Gamepad>($"HPRemakeAutoPad{i + 1}"); _devices.Add(pad); pads.Add(pad); }
            var app = new GameObject("FB1113b app").AddComponent<GameApp>();
            _cleanup.Add(app);
            app.CaptureOverride = true;
            app.SaveDirOverride = Path.Combine(Path.GetTempPath(), "hpremake_fb1113b_" + System.Guid.NewGuid().ToString("N"));
            yield return Frames(3);
            app.StartSession(new SessionOptions { Map = "Lev2_HogFront", AutoJoinKeyboard = false, JoinGamepads = pads.ToArray(), DisableCutSceneSkip = true,
                                                  CaptureMode = true, CaptureWidth = 1280, CaptureHeight = 720 });
            var s = app.Session;
            Assert.That(s?.HPSim, Is.Not.Null, s?.Message);
            string dir = EvidenceDir();
            var log = new List<string>();
            try
            {
                yield return Until(() => s.HPSim.InCutScene(0) && s.Sim.Tick > 60, 60f);
                yield return Frames(3);
                log.Add($"cut scene, tick {s.Sim.Tick}: {Views(s)} | {Cams(s)}");
                Assert.That(s.HPSim.InCutScene(0), "the opening cut scene runs");
                AssertSingleView(s, "GameApp path, opening cut scene");
                app.Shot(Path.Combine(dir, "gameapp_hogfront_3p_cutscene.png"));
                foreach (var lp in s.Locals.Players)
                {
                    var h = (baseHarry)s.HPSim.Host.PawnOf(lp.Slot);
                    Assert.That(h.Cam != null && h.Cam.P == h, $"player {lp.Slot + 1} has a camera of its own ({Cams(s)})");
                }
                float end = Time.realtimeSinceStartup + 90f;
                while (s.HPSim.InCutScene(0) && Time.realtimeSinceStartup < end) { s.HPSim.SkipCutSceneLines(); yield return Frames(5); }
                Assert.That(s.HPSim.InCutScene(0), Is.False, "the cut scene ends");
                int t = s.Sim.Tick;
                yield return Until(() => s.Sim.Tick > t + 90, 30f);
                log.Add($"after, tick {s.Sim.Tick}: {Views(s)} | {Cams(s)}");
                AssertSplit(s, 3, "GameApp path, after the cut scene");
                AssertOwnCameras(s, "GameApp path, after the cut scene", log.Add);
                app.Shot(Path.Combine(dir, "gameapp_hogfront_3p_split.png"));
            }
            finally
            {
                File.WriteAllLines(Path.Combine(dir, "gameapp_hogfront_3p.log"), log);
                app.EndSession();
                try { Directory.Delete(app.SaveDirOverride, true); } catch (System.Exception) { }
            }
        }

        static IEnumerator EndCutScenes(GameSession s, System.Action<string> log)
        {
            int guard = 0;
            while (s.HPSim.InCutScene(0) && guard < 6000)
            {
                s.HPSim.SkipCutSceneLines();
                for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                guard += 5;
                if (guard % 50 == 0) yield return null;
            }
            yield return Frames(2);
            log($"cut scene over after {guard} ticks (tick {s.Sim.Tick})");
            Assert.That(s.HPSim.InCutScene(0), Is.False, "the cut scene ends");
        }

        static bool Subtitle(GameSession s) => (s.HPSim.Host.PawnOf(0) as baseHarry)?.CutHud() is baseHud h && h.curIconMessage.valid;

        /// <summary>
        /// Owner decision (after build hp1_2026-11-13e, Lev2_HogFront's Hagrid line "Yeh better get to yer Herbology
        /// lesson…" ~40 s in): only a real cut scene (player 1's baseHud.bCutSceneMode, InCutScene(0)) collapses local
        /// co-op to player 1's view. A subtitle-only line (Hagrid's bump line, HPBase.baseChar.Bump; hints; lesson
        /// instructions) draws player 1's letterbox (baseHud.DrawCutSceneBoarder: bCutSceneMode || curIconMessage.valid)
        /// but keeps the split. Then a mid-level cut scene started on the same map collapses it again.
        /// </summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator HogFront3p_BumpLineKeepsSplit_MidLevelCutSceneCollapses()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var pads = new List<Gamepad>();
            for (int i = 0; i < 3; i++) { var pad = InputSystem.AddDevice<Gamepad>($"fb1113e_{i}"); _devices.Add(pad); pads.Add(pad); }
            var s = GameSession.Create(new SessionOptions
            {
                Map = "Lev2_HogFront", AutoJoinKeyboard = false, JoinGamepads = pads.ToArray(), ReservedLocalPlayers = 3, MaxLocalPlayers = 3,
                DisableCutSceneSkip = true, CaptureMode = true, CaptureWidth = 960, CaptureHeight = 540,
            });
            _cleanup.Add(s);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            string dir = EvidenceDir();
            var log = new List<string>();
            void Log(string l) { log.Add(l); Debug.Log("[FB1113e] " + l); }
            void Shot(string name)
            {
                foreach (var lp in s.Locals.Players)
                    if (lp.View != null && lp.View.Camera.enabled && lp.View.Camera.targetTexture != null) { lp.View.UpdateNow(); lp.View.Camera.Render(); }
                File.WriteAllBytes(Path.Combine(dir, $"hogfront_3p_{name}.png"), s.CapturePng());
            }
            try
            {
                // 1. The opening cut scene, unskipped (~35 s, as on the player path): one view throughout.
                int t = 0;
                while (t < 3600 && (t < 30 || s.HPSim.InCutScene(0)))
                {
                    for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                    t += 5;
                    yield return null; // GameSession.Update → UpdateCutSceneView
                    if (s.HPSim.InCutScene(0)) AssertSingleView(s, $"tick {s.Sim.Tick}, opening cut scene");
                }
                Assert.That(s.HPSim.InCutScene(0), Is.False, "the opening cut scene ends");
                Log($"opening cut scene over at tick {s.Sim.Tick}");

                // 2. Player 1 bumps Hagrid, as the -autoinput pads' wandering Harry does: his line letterboxes player 1's
                //    view without cut-scene mode, and the split stays.
                var p1 = s.HPSim.Host.PawnOf(0);
                var hagrid = s.HPSim.World.Actors.OfType<baseChar>()
                    .FirstOrDefault(c => c != null && !c.bDeleteMe && c.bUseBumpLine && c.ClassName.IndexOf("hagrid", System.StringComparison.OrdinalIgnoreCase) >= 0);
                Assert.That(hagrid, Is.Not.Null, "Hagrid (bump lines) is on Lev2_HogFront");
                hagrid.Bump(p1);
                Log($"tick {s.Sim.Tick}: player 1 bumps {hagrid.ClassName}#{hagrid.ActorId}");
                int subtitleTicks = 0;
                for (int k = 0; k < 600 && (k < 10 || Subtitle(s)); k += 5)
                {
                    for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                    yield return null;
                    Assert.That(s.HPSim.InCutScene(0), Is.False, "the bump line is not a cut scene");
                    if (!Subtitle(s)) continue;
                    subtitleTicks += 5;
                    AssertSplit(s, 3, $"tick {s.Sim.Tick}, Hagrid's bump line");
                    if (subtitleTicks == 60) { Shot("bumpline_split"); Log($"tick {s.Sim.Tick}: bump line, split: {Views(s)}"); }
                }
                Assert.That(subtitleTicks, Is.GreaterThan(0), "Hagrid's bump line drew a subtitle (player 1's letterbox)");
                Log($"bump line subtitle for {subtitleTicks} ticks, split throughout");

                // 3. A real mid-level cut scene (the first of the map's other CutScenes that captures Harry when started,
                //    as its trigger would): one view while it holds player 1, then the split again.
                bool collapsed = false;
                foreach (var cut in s.HPSim.World.Actors.OfType<CutScene>().Where(c => c != null && !c.bDeleteMe && !c.bPlaying).ToList())
                {
                    cut.StartPlaying();
                    for (int k = 0; k < 120 && !s.HPSim.InCutScene(0); k++) s.Runner.StepOnce();
                    if (!s.HPSim.InCutScene(0)) { Log($"{cut.ObjectName.Text}: does not capture player 1"); continue; }
                    yield return Frames(2);
                    Log($"tick {s.Sim.Tick}: {cut.ObjectName.Text} holds player 1: {Views(s)}");
                    AssertSingleView(s, $"mid-level cut scene {cut.ObjectName.Text}");
                    Shot("midlevel_cutscene");
                    collapsed = true;
                    int before = s.Sim.Tick;
                    yield return EndCutScenes(s, Log);
                    if (s.Sim.Tick < before)
                    {
                        // That scene ends the level (CHANGELEVEL): the next level's opening scene, then the split.
                        Log($"{cut.ObjectName.Text} changed the level to {s.Options.Map}");
                        yield return Step(s, 30);
                        yield return EndCutScenes(s, Log);
                    }
                    yield return Step(s, 30);
                    AssertSplit(s, 3, $"after {cut.ObjectName.Text}");
                    break;
                }
                Assert.That(collapsed, "a mid-level cut scene captured player 1");
            }
            finally
            {
                File.WriteAllLines(Path.Combine(dir, "hogfront_3p_bumpline.log"), log);
            }
        }

        static IEnumerator Step(GameSession s, int ticks) { for (int i = 0; i < ticks; i++) s.Runner.StepOnce(); yield return Frames(2); }

        static string Views(GameSession s) => string.Join("; ", s.Locals.Players.Select(p =>
        {
            var v = p.View;
            if (v == null) return $"L{p.LocalIndex} no view";
            string cam = "-";
            if (v.HasTarget && v.Target.CameraId > 0)
            {
                var a = Actor(s, v.Target.CameraId) as BaseCam;
                cam = $"#{v.Target.CameraId} P={(a?.P != null ? a.P.PlayerIndex.ToString() : "null")}";
            }
            return $"L{p.LocalIndex} slot {p.Slot} vslot {v.Slot} follow {v.FollowSlot} on {v.Camera.enabled} rect {v.ViewportRect} target {(v.HasTarget ? v.Target.Id + "/s" + v.Target.PlayerSlot : "-")} cam {cam} src {v.CameraSource}";
        }));

        /// <summary>Every BaseCam: id, name, followed Harry's slot (P), owner's slot; and which camera each player's baseHarry.cam is.</summary>
        static string Cams(GameSession s)
        {
            var w = s.HPSim.World;
            var cams = w.Actors.OfType<BaseCam>().Where(c => !c.bDeleteMe)
                .Select(c => $"#{c.ActorId} {c.ObjectName.Text} P={(c.P != null ? c.P.PlayerIndex.ToString() : "null")} owner={(c.Owner is HP.Sim.Engine.PlayerPawn o ? o.PlayerIndex.ToString() : c.Owner?.ClassName ?? "-")} state={c.GetStateName()}");
            var harrys = w.Actors.OfType<baseHarry>().Where(h => !h.bDeleteMe && h.PlayerIndex >= 0)
                .Select(h => $"s{h.PlayerIndex}#{h.ActorId}.cam={(h.Cam != null ? "#" + h.Cam.ActorId : "null")} vt={(h.ViewTarget != null ? "#" + h.ViewTarget.ActorId : "null")} state={h.GetStateName()}");
            return string.Join(", ", cams) + " | " + string.Join(", ", harrys);
        }

        static HP.Sim.Engine.Actor Actor(GameSession s, int id) => s.HPSim.World.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && a.ActorId == id);

        static void AssertSingleView(GameSession s, string when)
        {
            var ps = s.Locals.Players.OrderBy(p => p.LocalIndex).ToList();
            Assert.That(s.SingleCutSceneView, $"{when}: the session shows one view");
            Assert.That(ps[0].View.ViewportRect, Is.EqualTo(new Rect(0, 0, 1, 1)), $"{when}: player 1's view is full screen");
            Assert.That(ps[0].View.Camera.enabled, $"{when}: player 1's camera draws");
            for (int i = 1; i < ps.Count; i++) Assert.That(ps[i].View.Camera.enabled, Is.False, $"{when}: player {i + 1}'s view is not drawn");
        }

        static void AssertSplit(GameSession s, int players, string when)
        {
            var ps = s.Locals.Players.OrderBy(p => p.LocalIndex).ToList();
            var rects = SplitscreenLayout.Rects(players, SettingsService.Instance.Current.SplitLayout, SettingsService.Instance.Current.SplitLayout3);
            Assert.That(s.SingleCutSceneView, Is.False, $"{when}: split again");
            for (int i = 0; i < ps.Count; i++)
            {
                Assert.That(ps[i].View.ViewportRect, Is.EqualTo(rects[i]), $"{when}: player {i + 1}'s split rect");
                Assert.That(ps[i].View.Camera.enabled, $"{when}: player {i + 1}'s view draws");
            }
        }

        /// <summary>Every view: its own Harry, a camera actor no other view uses, whose BaseCam.P is that Harry, and the Unity camera at it.</summary>
        static void AssertOwnCameras(GameSession s, string when, System.Action<string> log)
        {
            var cams = new HashSet<int>();
            foreach (var p in s.Locals.Players)
            {
                var v = p.View;
                v.UpdateNow();
                Assert.That(v.FollowSlot, Is.EqualTo(-1), $"{when}: P{p.Slot + 1} follows itself");
                Assert.That(v.HasTarget && v.Target.PlayerSlot == p.Slot, $"{when}: P{p.Slot + 1}'s view targets its own Harry");
                Assert.That(v.Target.CameraId, Is.GreaterThan(0), $"{when}: P{p.Slot + 1} has a camera actor");
                Assert.That(cams.Add(v.Target.CameraId), $"{when}: P{p.Slot + 1}'s camera #{v.Target.CameraId} is its own (not shared)");
                var cam = Actor(s, v.Target.CameraId) as BaseCam;
                Assert.That(cam, Is.Not.Null, $"{when}: P{p.Slot + 1}'s camera is a BaseCam");
                Assert.That(cam.P, Is.SameAs(s.HPSim.Host.PawnOf(p.Slot)), $"{when}: P{p.Slot + 1}'s camera follows its own Harry (P = slot {cam.P?.PlayerIndex})");
                Assert.That(v.CameraSource, Is.Not.EqualTo("placeholder").And.Not.EqualTo("none"), $"{when}: P{p.Slot + 1} views its camera actor");
                var want = UnrealSpace.ToUnity(cam.Location.X, cam.Location.Y, cam.Location.Z);
                Assert.That(Vector3.Distance(v.transform.position, want), Is.LessThan(2f), $"{when}: P{p.Slot + 1}'s Unity camera is at its camera actor");
            }
            log($"{when}: own cameras ok ({string.Join(",", cams)})");
        }
    }
}
