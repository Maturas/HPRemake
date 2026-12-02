using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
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
    /// H2.13 follow-up (hp2story2): HP2's story through the real launcher path in Unity, muted (editor test).
    /// <list type="bullet">
    /// <item>NewGame_FirstChapters: launcher → HP2 → Single player → Play → the book's main page → Start Game → slot 0 →
    /// Privet Drive, then the game's own level changes (GameSession travel) through the Flying Ford, the Whomping Willow,
    /// Grounds at night, the Entrance Hall (GState010), the Transition and back to the Entrance Hall (GState020) and the
    /// Grand Staircase. On the way the persistent actors (Hp2Persistence) are checked across the level changes and across
    /// a save → load of the session. What the player does is the sim story run's (H213StoryTests.Hints) — test help,
    /// labelled: cut scenes skipped with the skip key (AutoSkipHp2), teleports/touches stand in for walking between
    /// triggers, the Willow's exit is reached by a teleport.</item>
    /// <item>DuelBoard_OpensTheDuelPage: hgame.WizDuelKiosk's request (menuBook.OpenBook("DUEL")) opens the HP2 book on the
    /// duelling page and pauses the game (GameApp wiring, as the Quidditch board).</item>
    /// </list>
    /// Evidence: work\logs\unity\hp2_unity\hp2story2\ (log + screenshots).
    ///   Unity -batchmode -mute -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2StoryLauncher
    /// </summary>
    public sealed class Hp2StoryLauncherPlayModeTests
    {
        GameApp _app;
        string _saves;
        readonly StringBuilder _log = new StringBuilder();
        readonly List<string> _errors = new List<string>();
        string _name;

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "hp2story2");
            Directory.CreateDirectory(d);
            return d;
        }

        void OnLog(string msg, string st, LogType type) { if (type == LogType.Exception || type == LogType.Error) lock (_errors) _errors.Add(msg); }

        [SetUp]
        public void SetUp()
        {
            Application.logMessageReceived += OnLog;
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_hp2story2_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            if (_name != null) File.WriteAllText(Path.Combine(Dir(), _name + ".log"), _log.ToString());
            _log.Clear();
            _errors.Clear();
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            DestroySettings();
            try { if (Directory.Exists(_saves)) Directory.Delete(_saves, true); } catch (Exception) { }
        }

        GameSession S => _app?.Session;
        World W => S?.Hp2Sim?.World;
        harry Harry => S?.Hp2Sim?.Host.PawnOf(0) as harry;
        string Map => W?.LevelId ?? "";
        string Gs => (Harry?.CurrentGameState ?? "").ToUpperInvariant().Replace("GSTATE", "");

        void Note(string s)
        {
            var h = Harry;
            _log.AppendLine($"{S?.Sim?.Tick} {Map}@{Gs} {(h != null ? $"({h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}) {h.GetStateName()}" : "-")}: {s}");
            Debug.Log("[hp2story2] " + s);
        }

        void Shot(string name)
        {
            try { _app.Shot(Path.Combine(Dir(), $"{_name}_{name}.png")); Note("shot " + name); }
            catch (Exception e) { Note("shot failed " + e.Message); }
        }

        static void Submit(VisualElement b)
        {
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
        }

        IEnumerator StartApp()
        {
            TempSettings();
            _app = new GameObject("hp2story2 app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(3);
        }

        // ---- the player's beats (H213StoryTests.Hints, the first chapters; test help, labelled) ----

        static void Teleport(harry h, Vector at, int yaw)
        {
            h.XLevel.FarMoveActor(h, at);
            var r = new Rotator(0, yaw, 0);
            h.Rotation = r; h.DesiredRotation = r; h.ViewRotation = r;
            h.Velocity = Vector.Zero; h.Acceleration = Vector.Zero;
        }

        static Action<World, harry> Touch(string name) => (w, h) =>
        {
            var a = w.FindActor(name) ?? h.FindByCutName(name);
            if (a == null) return;
            Teleport(h, a.Location, h.Rotation.Yaw);
            a.Touch(h);
            if (a is CutScene cs && !cs.bPlaying) a.Bump(h);
        };

        static Action<World, harry> Trig(string name) => (w, h) => w.FindActor(name)?.Trigger(h, h);

        static List<(string text, Action<World, harry> act)> Beats(string map, string gs) => (map.ToLowerInvariant() + "@" + gs) switch
        {
            // the Willow's arrival scene changes the GState to 010 before Harry gets control (run 1 waited in vain on @000)
            "adv1willow@000" or "adv1willow@010" => new() { ("willow exit (Harry put into Trigger7)", Touch("Trigger7")) },
            "grounds_night@010" => new() { ("CutScene0", Touch("CutScene0")), ("CutScene79", Touch("CutScene79")), ("TriggerChangeLevel1", Trig("TriggerChangeLevel1")) },
            "entryhall_hub@010" => new() { ("RonToDormEnd", Touch("RonToDormEnd")), ("CutScene3", Touch("CutScene3")), ("TriggerChangeLevel14", Trig("TriggerChangeLevel14")) },
            "grandstaircase_hub@010" => new() { ("TriggerChangeLevel15", Trig("TriggerChangeLevel15")) },
            "entryhall_hub@020" => new() { ("TriggerChangeLevel1", Trig("TriggerChangeLevel1")) },
            _ => null,
        };

        /// <summary>Harry walks and no cut scene holds him (as the sim story runner's "control").</summary>
        static bool Control(harry h) => h != null && h.GetStateName().ToString() == "PlayerWalking" && h.CutNotifyActor == null;

        [UnityTest, Timeout(3000000)]
        public IEnumerator NewGame_FirstChapters_PersistentActorsAndSaves()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            _name = "newgame_first_chapters";
            yield return StartApp();
            var ui = _app.Ui;
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
            Submit(ui.Root.Q("launcher-tile-hp2pc"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage), "HP2 → its screen (UI1: the modes are tabs)");
            Submit(ui.Root.Q("launcher-single"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage), "single player → start");
            Submit(ui.Root.Q("launcher-hp2mainmenu"));
            yield return Frames(3);
            Assert.That(_app.Hp2Menu, Is.Not.Null, "HP2's book");
            Assert.That(_app.Hp2Menu.PageName, Is.EqualTo("main"), "Play → the book's main page");
            Shot("book_main");
            _app.Hp2Menu.Click("newgame");
            yield return Frames(3);
            Assert.That(_app.Hp2Menu.PageName, Is.EqualTo("slots"), "Start Game → the slot page");
            _app.Hp2Menu.Click("slot0");
            yield return Until(() => S != null && S.Hp2Sim != null && S.Sim.Tick > 2, 120f);
            Assert.That(S?.Hp2Sim, Is.Not.Null, "a new game started: " + S?.Message);
            Assert.That(Map, Is.EqualTo("PrivetDr").IgnoreCase);
            Note("new game");

            var visited = new List<string>();
            string key = null, persistentName = null;
            int beat = 0, idle = 0, guard = 0, pendingFrames = 0;
            bool persistentChecked = false, savedLoaded = false;
            float end = Time.realtimeSinceStartup + 2400f;
            while (Time.realtimeSinceStartup < end && guard++ < 2000000)
            {
                var s = S;
                if (s?.Hp2Sim == null) { yield return null; continue; }
                s.AutoSkipHp2 = true;   // the player's skip key while a cut scene plays (test help)
                string k = Map + "@" + Gs;
                if (k != key)
                {
                    key = k; beat = 0; idle = 0;
                    visited.Add(k);
                    Note("arrived");
                    Shot(Map + "_" + Gs);
                    if (Map.Equals("Grandstaircase_hub", StringComparison.OrdinalIgnoreCase) && Gs == "020") break;
                }
                // one tick per frame batch; stop stepping while a level change is pending (the session loads it)
                if (Hp2LevelFlow.PendingTravel(W) != null)
                {
                    if (++pendingFrames == 3000)
                    {
                        Note($"travel {Hp2LevelFlow.PendingTravel(W)} not taken: menu {s.MenuOpen}, paused {s.Runner.Paused}, loading {s.LoadingTravel}, info {s.LevelInfoTravel}");
                        Shot("travel_stalled");
                        Assert.Fail("the level change was not taken in " + k);
                    }
                    yield return null;
                    continue;
                }
                pendingFrames = 0;
                s.Runner.AutoRun = false;
                for (int n = 0; n < 4 && Hp2LevelFlow.PendingTravel(W) == null; n++) s.Runner.StepOnce();
                var h = Harry;
                idle = Control(h) ? idle + 4 : 0;
                // persistent actors: changed before Entryhall_hub (GState010) is left, back on the next entry (GState020)
                if (k.Equals("Entryhall_hub@010", StringComparison.OrdinalIgnoreCase) && persistentName == null)
                {
                    var p = W.Actors.FirstOrDefault(x => x != null && !x.bDeleteMe && x.bPersistent && !(x is PlayerPawn));
                    Assert.That(p, Is.Not.Null, "Entryhall_hub has persistent actors");
                    persistentName = p.ObjectName.ToString();
                    p.DrawScale = 1.37f;
                    Note($"persistent {persistentName} ({p.GetType().Name}) DrawScale → 1.37");
                }
                if (k.Equals("Entryhall_hub@020", StringComparison.OrdinalIgnoreCase) && !persistentChecked && persistentName != null)
                {
                    persistentChecked = true;
                    var back = W.FindActor(persistentName);
                    Note($"persistent {persistentName} back: DrawScale {back?.DrawScale}");
                    Assert.That(back?.DrawScale, Is.EqualTo(1.37f), "the persistent actor came back as it was left");
                }
                if (persistentChecked && !savedLoaded && idle >= 20)
                {
                    savedLoaded = true;
                    Assert.That(s.SaveTo(1, "manual"), s.Message);
                    var head = s.Saves.Read(1, true);
                    var st = GameSession.Hp2StateOf(head);
                    Assert.That(st?.EntryTravel, Is.Not.Null, "the save keeps the entry travel");
                    Assert.That(st.EntryTravel.ContainsKey(Hp2Persistence.TravelKey), "the entry travel carries the persistent-actor store");
                    W.FindActor(persistentName).DrawScale = 2f;
                    yield return Frames(2);
                    Assert.That(s.LoadFrom(1), s.Message);
                    yield return Frames(4);
                    var back = W.FindActor(persistentName);
                    Note($"after save → load: {persistentName} DrawScale {back?.DrawScale}; entry keys {string.Join(",", st.EntryTravel.Keys.Take(8))}");
                    Assert.That(back?.DrawScale, Is.EqualTo(1.37f), "the saved state is loaded back");
                    var entry = Hp2LevelFlow.EntryTravel(W);
                    Assert.That(entry != null && entry.ContainsKey(Hp2Persistence.TravelKey), "the loaded level keeps the store for its LoadGame reload and the next travel");
                    idle = 0;
                    continue;
                }
                var beats = Beats(Map, Gs);
                // stall guard: Harry free for long with no beat left and no level change → fail with the state noted
                if (idle > 3000)
                {
                    Note($"stalled: beats {beat}/{beats?.Count ?? 0}, travel {Hp2LevelFlow.PendingTravel(W)}, menu {S.MenuOpen}, paused {S.Runner.Paused}");
                    Shot("stalled");
                    Assert.Fail($"stalled in {k}: " + string.Join(" → ", visited));
                }
                if (beats != null && beat < beats.Count && idle >= 30 && (!persistentChecked || savedLoaded))
                {
                    Note("beat " + beats[beat].text);
                    beats[beat++].act(W, h);
                    idle = 0;
                    // one tick at once: a level change the beat asked for is seen by the session's after-tick flow
                    // (GameSession.AfterTickFlow), which this loop stops stepping for once a travel is pending
                    s.Runner.StepOnce();
                }
                yield return null;
            }
            Note("visited " + string.Join(" → ", visited));
            Shot("end");
            Assert.That(visited.Select(v => v.Split('@')[0].ToLowerInvariant()).Distinct(),
                Is.SupersetOf(new[] { "privetdr", "flyingfordcutscene", "adv1willow", "grounds_night", "entryhall_hub", "transition", "grandstaircase_hub" }), string.Join(" → ", visited));
            Assert.That(persistentChecked && savedLoaded, "persistent actors checked across the level change and the save/load");
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }

        [UnityTest, Timeout(1200000)]
        public IEnumerator DuelBoard_OpensTheDuelPage()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            _name = "duel_board";
            yield return StartApp();
            _app.StartHp2Level("Entryhall_hub@GSTATE080", 1, true);
            yield return Until(() => S != null && S.Hp2Sim != null && S.Sim.Tick > 2, 120f);
            Assert.That(S?.Hp2Sim, Is.Not.Null, S?.Message);
            S.AutoSkipHp2 = true;
            int idle = 0;
            for (int t = 0; t < 6000 && idle < 60; t++)
            {
                S.Runner.AutoRun = false;
                S.Runner.StepOnce();
                idle = Control(Harry) ? idle + 1 : 0;
                if (t % 4 == 0) yield return null;
            }
            Note("Harry has control");
            var kiosk = W.FindActor("WizDuelKiosk0");
            Assert.That(kiosk, Is.InstanceOf<WizDuelKiosk>(), "the duelling club's board");
            kiosk.Bump(Harry);   // Harry walks into the board (test stand-in: a bump where he stands)
            S.Runner.StepOnce();
            yield return Until(() => _app.Hp2Menu != null && _app.Hp2Menu.IsOpen, 10f);
            Assert.That(_app.Hp2Menu?.IsOpen, Is.True, "the book opened");
            Assert.That(_app.Hp2Menu.PageName, Is.EqualTo("duel"), "on the duelling page");
            Assert.That(S.Runner.Paused, "the game pauses while the book is open");
            Shot("duel_page");
            Note("log: " + string.Join(", ", _app.Hp2Menu.Log));
            _app.Hp2Menu.Close();
            yield return Frames(3);
            Assert.That(S.Runner.Paused, Is.False, "closing the book resumes the game");
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }
    }
}
