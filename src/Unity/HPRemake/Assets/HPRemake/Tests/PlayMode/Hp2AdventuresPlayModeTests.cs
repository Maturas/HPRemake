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
    /// H2.8 adventures in the live session (GameSession → Hp2Simulation → presenter, HUD): Adv7SlythComRoom sneaking
    /// (back to Harry, a student sees and catches him, Snape's scene, the level reset) and the Adv3DungeonQuest gate room
    /// (Flipendo on a row button flips the row's gates). Same steps as the sim goldens adv7_caught / adv3_gates
    /// (docs/milestones/H2.8.md §8). Evidence in work\logs\unity\hp2_unity\h2_8_adv\. Muted (editor tests), windowed, no
    /// cursor lock (automation).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Adventures
    /// </summary>
    public sealed class Hp2AdventuresPlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        Application.LogCallback _logErrors;

        [TearDown]
        public void TearDown()
        {
            if (_logErrors != null) Application.logMessageReceived -= _logErrors;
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "h2_8_adv");
            Directory.CreateDirectory(d);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public Func<int, int, PlayerInputFrame> Input;
            public Hp2Simulation Sim => S.Hp2Sim;
            public harry Harry => Sim?.Host.PawnOf(0) as harry;
            public void Note(string s) { Log.AppendLine($"{S?.Sim?.Tick}: {s}"); Debug.Log("[H2.8 adv] " + s); }
            public void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), S.CapturePng(Ui.UiTexture)); Note("shot " + name); }
        }

        IEnumerator Start(Run r, string map, Dictionary<string, object> travel)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            _logErrors = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            Application.logMessageReceived += _logErrors;
            var pad = InputSystem.AddDevice<Gamepad>("h28advpad0");
            _devices.Add(pad);
            r.S = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = false, Hp2Travel = travel,
                ScriptedInput = (tick, slot) => r.Input != null ? r.Input(tick, slot) : PlayerInputFrame.Neutral,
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

        static IEnumerator Control(Run r, int minTick = 0, int max = 5000)
        {
            int guard = 0;
            while (guard < max && (r.Harry == null || !r.Harry.IsInState("PlayerWalking") || r.Harry.bIsCaptured || r.S.Sim.Tick < minTick)) { yield return Step(r, 20); guard += 20; }
            r.Note($"control: harry {r.Harry?.GetStateName()} at {r.Harry?.Location}");
        }

        void Save(Run r, string name) => File.WriteAllText(Path.Combine(Dir(), name + ".log"), r.Log.ToString());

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

        static readonly Dictionary<string, object> Adv7Travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE120", ["PreviousLevelName"] = "Entryhall_hub" };
        static readonly Dictionary<string, object> Adv3Travel = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE060", ["PreviousLevelName"] = "Entryhall_hub" };

        /// <summary>
        /// Adv7SlythComRoom: Harry as Goyle beside CutScene10, the scene toggled and touched (as golden adv7_caught): back to
        /// Harry; then put in front of the common-room students: one sees him, follows, bumps him → CaughtHarry →
        /// CallSnape (Snape's scene, Harry taken to Snape) → ResetLevel: the students patrol again; Harry walks again.
        /// </summary>
        [UnityTest, Timeout(1500000)]
        public IEnumerator Adv7_SneakCaughtAndReset()
        {
            var r = new Run();
            yield return Start(r, "Adv7SlythComRoom", Adv7Travel);
            yield return Control(r, 260);   // after the arrival scene (CutScene4: Harry becomes Goyle, released ~234)
            Assert.That(r.Harry.bIsGoyle, "Harry arrives as Goyle");
            Place(r.Harry, new Vector(-1327f, -10060f, -291f), 16384);
            var back = (CutScene)Find(r, "CutScene10");
            back.Trigger(r.Harry, r.Harry);
            back.Touch(r.Harry);
            yield return Step(r, 30);
            yield return Control(r);
            Assert.That(r.Harry.bIsGoyle, Is.False, "Goyle back into Harry");
            r.Shot("adv7_back_to_harry");
            Place(r.Harry, new Vector(-1521f, -11263f, -410f), 54536);
            var snape = (CutScene)Find(r, "CutScene17");
            string catcher = null;
            bool snapeRan = false, shotChase = false;
            yield return Step(r, 1300, t =>
            {
                foreach (var a in r.Sim.World.Actors)
                    if (catcher == null && a is HChar c && c.IsInState("CaughtHarry")) { catcher = c.ObjectName.Text; r.Note($"caught by {catcher}"); }
                if (snape.IsInState("Running")) snapeRan = true;
            });
            yield return Settle(r);
            r.Shot("adv7_after_reset");
            r.Note($"Harry {r.Harry.GetStateName()} at {r.Harry.Location}; Snape scene {snape.GetStateName()}");
            Save(r, "adv7_caught");
            Assert.That(catcher, Is.Not.Null, "a student catches Harry");
            Assert.That(snapeRan, "Snape's scene (CallSnape) runs");
            Assert.That(snape.GetStateName().ToString(), Is.EqualTo("Idle"));
            Assert.That(r.Harry.GetStateName().ToString(), Is.EqualTo("PlayerWalking"));
            foreach (var n in new[] { "GFemSly9", "GMaleSly1", "GMaleSly2", "GFemSly11" })
                Assert.That(new[] { "patrol", "statePatrolPointPause" }, Does.Contain(Find(r, n).GetStateName().ToString()), n);
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// Adv7SlythComRoom spiders and ending (goldens adv7_spiders / adv7_end, H2.8 §9): Harry on Trigger6 after its
        /// 5 s ReTriggerDelay → SSHallSpiders1: SpiderSpawner9/10 spawn their small spiders (drawn); back to Harry
        /// (CutScene10 toggled and touched as in adv7_caught) turns the EndingCutScene's bump start on; Harry put into
        /// CutScene11 → ChangeLevelToTransition: the level change to Transition is requested.
        /// </summary>
        [UnityTest, Timeout(1500000)]
        public IEnumerator Adv7_SpidersAndEnding()
        {
            var r = new Run();
            yield return Start(r, "Adv7SlythComRoom", Adv7Travel);
            yield return Control(r, 600);
            Place(r.Harry, new Vector(-1838f, -7491f, -260f), 32768);
            yield return Step(r, 120);
            yield return Settle(r);
            int spiders = r.Sim.World.Actors.Count(a => a is SpiderSmall s && !s.bDeleteMe && s.Owner != null && s.Owner.ObjectName.Text.StartsWith("SpiderSpawner"));
            r.Note($"spawned spiders {spiders}; SpiderSpawner9 {Find(r, "SpiderSpawner9").GetStateName()}");
            r.Shot("adv7_spiders");
            Assert.That(spiders, Is.EqualTo(4), "SpiderSpawner9/10 spawn two spiders each");
            Place(r.Harry, new Vector(-1327f, -10060f, -291f), 16384);
            var back = (CutScene)Find(r, "CutScene10");
            back.Trigger(r.Harry, r.Harry);
            back.Touch(r.Harry);
            yield return Step(r, 30);
            yield return Control(r);
            Assert.That(r.Harry.bIsGoyle, Is.False, "Goyle back into Harry");
            Place(r.Harry, new Vector(-1327f, -6637f, -280f), 16384);
            string travel = null;
            // the session takes the level change inside the same step, so the loaded map is checked
            yield return Step(r, 120, t => { if (travel == null && (r.Sim?.PendingTravel != null || r.S.Options.Map != "Adv7SlythComRoom")) { travel = r.Sim?.PendingTravel ?? r.S.Options.Map; r.Note("travel " + travel); } });
            Save(r, "adv7_spiders_end");
            Assert.That(travel ?? "", Does.Contain("Transition"), "the ending scene changes the level to Transition");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// H2.10 (hp2boss) Adv9Aragog boss fight (golden adv9_aragog's steps, docs/milestones/H2.10.md): after the lair scene
        /// the eight web anchors are cut (Diffindo hits): attendant spiders crawl up from the pit (drawn); the fall scene;
        /// Aragog hunts in the pit; a Rictusempra hit while he rears up; at 1 health the last hit beats him → the rescue
        /// scene → Grandstaircase_hub requested. Harry takes no damage (bFraserMode, as the golden).
        /// </summary>
        [UnityTest, Timeout(2400000)]
        public IEnumerator Adv9_AragogFight()
        {
            var r = new Run();
            yield return Start(r, "Adv9Aragog", null);
            yield return Control(r, 60, 8000);
            r.Harry.bFraserMode = true;
            var ag = (Aragog)Find(r, "Aragog0");
            r.Note($"Aragog {ag.GetStateName()} anchors {ag.numAnchorsAttached}");
            Assert.That(ag.GetStateName().ToString(), Is.EqualTo("PhaseOne"));
            int attendants = 0;
            for (int i = 0; i < 8; i++)
            {
                ((AragogWebAnchor)Find(r, "AragogWebAnchor" + i)).HandleSpellDiffindo(null, default);
                // the eighth anchor starts the fall scene, which clears every spider (Aragog CutIdle.Trigger)
                yield return Step(r, i == 3 ? 60 : 90, t => attendants = Math.Max(attendants, r.Sim.World.Actors.Count(a => a is SpiderAttendent s && !s.bDeleteMe && !s.IsInState("CutIdle"))));
                if (i == 3) { yield return Settle(r); r.Shot("adv9_attendants"); }
            }
            r.Note($"attendant spiders (most at once) {attendants}; Aragog {ag.GetStateName()}");
            Assert.That(attendants, Is.GreaterThan(6), "attendant spiders came up from the pit");
            int guard = 0;
            while (!ag.IsInState("stateHarryHunting") && guard < 6000) { yield return Step(r, 30); guard += 30; }
            r.Note($"phase two at {r.S.Sim.Tick}: Aragog at {ag.Location}, locked on {r.Harry.bLockedOnTarget}");
            Assert.That(ag.IsInState("stateHarryHunting"), "the fall scene ends in phase two");
            yield return Settle(r);
            r.Shot("adv9_phase_two");
            bool rearHit = false;
            guard = 0;
            while (!rearHit && guard < 3000)
            {
                yield return Step(r, 5);
                guard += 5;
                if (ag.AnimSequence.Text == "RearsUpLoop") { ag.HandleSpellRictusempra(null, default); rearHit = true; }
            }
            r.Note($"rear-up hit: health {ag.Health}, {ag.GetStateName()}");
            Assert.That(ag.Health, Is.EqualTo(85), "a hit while he rears up takes damageVulnerable");
            yield return Step(r, 300);
            ag.Health = 1;
            ag.HandleSpellRictusempra(null, default);
            Assert.That(ag.GetStateName().ToString(), Is.EqualTo("stateBeatAragog"));
            string travel = null;
            yield return Step(r, 4000, t => { if (travel == null && (r.Sim?.PendingTravel != null || r.S.Options.Map != "Adv9Aragog")) { travel = r.Sim?.PendingTravel ?? r.S.Options.Map; r.Note("travel " + travel); } });
            Save(r, "adv9_aragog");
            Assert.That(travel ?? "", Does.Contain("Grandstaircase_hub"), "the rescue scene changes the level");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// Adv3DungeonQuest gate room: Harry on the east ledge (as golden adv3_gates), the view down on the Row1 button,
        /// Flipendo: the trigger fires Row1Gates — the four row gates toggle, the button presses in, the camera cut runs.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator Adv3_GateRoomRow1()
        {
            var r = new Run();
            yield return Start(r, "Adv3DungeonQuest", Adv3Travel);
            yield return Control(r);
            Place(r.Harry, new Vector(-1150f, -1028f, -1105f), 32605);
            yield return Step(r, 60);
            int c = r.S.Sim.Tick;
            r.Input = (t, slot) =>
            {
                var f = new PlayerInputFrame();
                int k = t - c;
                if (slot == 0 && k >= 10 && k < 120) { f.Buttons = PlayerButtons.AltFire; if (k == 10) f.Pressed = PlayerButtons.AltFire; }
                return f;
            };
            var gate = (Mover)Find(r, "Mover81");
            yield return Step(r, 200, t =>
            {
                if ((t - c) % 20 == 0) r.Note($"k={t - c} harry {r.Harry.Location} {r.Harry.GetStateName()} modern={r.Harry.ModernActive} cursor {r.Harry.SpellCursor?.GetStateName()} poss={r.Harry.SpellCursor?.aPossibleTarget?.ObjectName} cam={r.Harry.Cam.Location} rot={r.Harry.Cam.rCurrRotation} aiming={r.Harry.bIsAiming}");
                if (t - c >= 120) return;
                // the view of golden adv3_gates at its lock (yaw 32605, ~5 degrees down), held on both camera rotations
                var h = r.Harry;
                var rot = new Rotator(-900, 32605, 0);
                h.Cam.rCurrRotation = h.Cam.rDestRotation = rot;
                if (h.ModernActive) h.ViewRotation = rot;
            });
            r.Input = null;
            yield return Step(r, 100);
            yield return Settle(r);
            r.Shot("adv3_gate_row1");
            r.Note($"cursor {r.Harry.SpellCursor?.GetStateName()}; Mover81 key {gate.KeyNum}; CutScene9 {Find(r, "CutScene9").GetStateName()}");
            Save(r, "adv3_gates");
            Assert.That(gate.KeyNum, Is.EqualTo(1), "Row1 gate toggled");
            Assert.That(((Mover)Find(r, "Mover29")).KeyNum, Is.EqualTo(1), "Row1 gate toggled");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }
    }
}
