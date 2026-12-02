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
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// M4.0 §3: spectator viewports for players 2/3 during player-1-only sections (AD1), local and online; level-flow
    /// presentation (the original's LOADING frame, the labelled broom-level skip notice).
    /// </summary>
    public sealed class M4SpectatorFlowPlayModeTests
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

        Gamepad Pad(string name)
        {
            var p = InputSystem.AddDevice<Gamepad>(name);
            _devices.Add(p);
            return p;
        }

        GameSession Session(SessionOptions o)
        {
            var s = GameSession.Create(o);
            _cleanup.Add(s);
            return s;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Spectator_LocalViews_FollowPlayer1_DuringPlayer1OnlySection()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var s = Session(new SessionOptions { Map = "Lev_Tut1b", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("spec1"), Pad("spec2"), Pad("spec3") } });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.CoopCutSceneView = false; // isolate the spectator rule from the cut-scene follow rule
            yield return Frames(3);
            Assert.That(s.Locals.Players.Count, Is.EqualTo(3));

            s.HPSim.ForcePlayer1OnlySection = false;
            for (int i = 0; i < 5; i++) s.Runner.StepOnce();
            yield return Frames(2);
            foreach (var p in s.Locals.Players) Assert.That(p.View.FollowSlot, Is.EqualTo(-1), $"P{p.Slot + 1} own view outside a section");

            s.HPSim.ForcePlayer1OnlySection = true;
            for (int i = 0; i < 5; i++) s.Runner.StepOnce();
            yield return Frames(2);
            var byslot = s.Locals.Players.ToDictionary(p => p.Slot);
            Assert.That(byslot[0].View.FollowSlot, Is.EqualTo(-1), "player 1 keeps its own view");
            Assert.That(byslot[1].View.FollowSlot, Is.EqualTo(0), "player 2 spectates player 1");
            Assert.That(byslot[2].View.FollowSlot, Is.EqualTo(0), "player 3 spectates player 1");
            Assert.That(s.IsSpectating(1) && s.IsSpectating(2) && !s.IsSpectating(0));
            yield return Frames(2);
            Assert.That(byslot[1].View.ActorId, Is.EqualTo(byslot[0].View.ActorId), "view 2 resolves player 1's pawn");
            Assert.That(Vector3.Distance(byslot[1].View.transform.position, byslot[0].View.transform.position), Is.LessThan(1e-3f), "same camera as player 1");
            Assert.That(s.Hud.FollowFrameOf(1), Is.Not.Null, "player 1's HUD drawn for view 2");

            // Without the force: the simulation's flag, else player 1 in the spell lesson (state SpellLearning).
            s.HPSim.ForcePlayer1OnlySection = null;
            Debug.Log($"[M4Spectator] unforced: section {s.HPSim.InPlayer1OnlySection()}, pawn state {s.HPSim.PawnState(0)}");
            s.SpectatorViews = false;
            s.HPSim.ForcePlayer1OnlySection = true;
            yield return Frames(2);
            Assert.That(byslot[1].View.FollowSlot, Is.EqualTo(-1), "switch off: own views");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Spectator_OnlineClient_FollowsPlayer1()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            ushort port = RandomPort();
            var host = Session(new SessionOptions { Role = NetRole.Host, Port = port, Map = "Lev_Tut1b", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("specHost") } });
            Assert.That(host.HPSim, Is.Not.Null, host.Message);
            var client = Session(new SessionOptions { Role = NetRole.Client, Port = port, Address = "127.0.0.1", Map = "Lev_Tut1b", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("specClient") } });
            host.CoopCutSceneView = false;
            client.CoopCutSceneView = false;
            yield return Until(() => client.ClientEpoch == 0 && client.Remote.Tick > 0 && client.Locals.Players[0].Slot == 1, 120f);
            Assert.That(client.Locals.Players[0].Slot, Is.EqualTo(1), client.Message + " / " + client.Net.Status);
            var view = client.Locals.Players[0].View;
            host.HPSim.ForcePlayer1OnlySection = false;
            yield return Until(() => client.Remote.Tick > host.NetTick - 5 && !client.Presentation.InPlayer1OnlySection(), 30f);
            yield return Frames(2);
            Assert.That(view.FollowSlot, Is.EqualTo(-1));

            host.HPSim.ForcePlayer1OnlySection = true;
            yield return Until(() => client.Presentation.InPlayer1OnlySection(), 30f);
            yield return Frames(3);
            Assert.That(client.Presentation.InPlayer1OnlySection(), "the flag reaches the client");
            Assert.That(view.FollowSlot, Is.EqualTo(0), "the client's player 2 spectates player 1");
            Assert.That(client.IsSpectating(1));
            yield return Until(() => client.Hud.FollowFrameOf(1) != null, 30f);
            Assert.That(client.Hud.FollowFrameOf(1), Is.Not.Null, "the host draws player 1's HUD for the client's view");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator LevelFlow_BroomLevelIsSkipped_WithLoadingFrameAndNotice()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var s = Session(new SessionOptions { Map = "Lev_Tut1b", AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = 640, CaptureHeight = 480, JoinGamepads = new[] { Pad("flow1") } });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            var ui = GameUi.Create(null, true, 640, 480);
            _cleanup.Add(ui);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            s.Runner.AutoRun = false;
            for (int i = 0; i < 10; i++) s.Runner.StepOnce();
            yield return Frames(2);

            // The skip is now the option PlayBroomFlights = false (default on since M4.10): set for this world.
            var flowRules = HP.Game.HP1.Hp1LevelFlow.Of(s.HPSim.World);
            Assert.That(flowRules, Is.Not.Null);
            flowRules.PlayBroomFlights = false;
            // The game's own request (CutScene5 CHANGELEVEL Lev_Tut2, as HP.Game.HP1 raises it).
            s.HPSim.RequestTravelForTest("Lev_Tut2");
            s.Runner.StepOnce();
            Assert.That(s.Runner.Paused, "a level change pauses the level");
            yield return null;
            Assert.That(s.LoadingTravel, Is.EqualTo("Lev_Tut2"), "one frame shows the loading picture first");
            Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut1b"));
            var canvas = ui.Root.Q<CanvasView>("canvas-p1");
            Assert.That(canvas?.Frame, Is.Not.Null, "the LOADING canvas");
            Assert.That(canvas.Frame.Items.Count, Is.GreaterThanOrEqualTo(7), "the glyphs of LOADING");
            yield return null;
            Assert.That(s.LoadingTravel, Is.Null);
            Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3"), "Lev_Tut2 (broom) continues to Lev_Tut3");
            Assert.That(s.SkipLog.Count, Is.EqualTo(1));
            Assert.That(s.TravelLog.Last(), Does.StartWith("Lev_Tut1b→Lev_Tut3"));
            Assert.That(s.FlowNotice, Does.Contain("Lev_Tut2"));
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            for (int i = 0; i < 30; i++) s.Runner.StepOnce();
            Assert.That(s.Sim.Tick, Is.GreaterThanOrEqualTo(30));
        }
    }
}
