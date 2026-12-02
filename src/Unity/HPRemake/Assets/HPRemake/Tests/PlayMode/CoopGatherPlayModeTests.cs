using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP1.HPBase;
using HPRemake.Content;
using HPRemake.Game;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Co-op gather triggers (owner decision 2026-11-19, docs/specs/coop-rules.md §8; not the original), local split
    /// screen on Lev_Tut1 with two virtual pads (muted by AudioMuteSetUp, capture mode, no window focus): player 1 in
    /// Trigger19 (the door that closes behind the party) is frozen; player 2's view shows "Teleport to Harry [LB]" with
    /// his own binding of the new remappable action; his left shoulder teleports him beside player 1, the door closes,
    /// the prompt goes away. The action is on the controls page.
    /// </summary>
    public sealed class CoopGatherPlayModeTests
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

        [UnityTest, Timeout(900000)]
        public IEnumerator Gather_FrozenPlayer_PartnerSeesPromptAndTeleports()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            using var bg = new BackgroundInputScope();
            var pads = new List<Gamepad>();
            for (int i = 0; i < 2; i++) { var pad = InputSystem.AddDevice<Gamepad>($"gather_{i}"); _devices.Add(pad); pads.Add(pad); }
            var s = GameSession.Create(new SessionOptions
            {
                Map = "Lev_Tut1", AutoJoinKeyboard = false, JoinGamepads = pads.ToArray(), ReservedLocalPlayers = 2, MaxLocalPlayers = 2,
                CaptureMode = true, CaptureWidth = 960, CaptureHeight = 540,
            });
            _cleanup.Add(s);
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            Assert.That(s.Locals.Players.Count, Is.EqualTo(2));
            var ui = GameUi.Create(null, true, 960, 540);
            ui.DebugOverlay = false;
            ui.AttachSession(s);
            _cleanup.Add(ui);

            // Past the level-start cut scene.
            int guard = 0;
            while ((guard < 100 || s.HPSim.InCutScene(0)) && guard < 9000)
            {
                if (s.HPSim.InCutScene(0)) s.HPSim.SkipCutSceneLines();
                for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                guard += 5;
                if (guard % 50 == 0) yield return null;
            }
            for (int i = 0; i < 30; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Assert.That(s.HPSim.InCutScene(0), Is.False);
            var w = s.HPSim.World;
            var h1 = (baseHarry)s.HPSim.Host.PawnOf(0);
            var h2 = (baseHarry)s.HPSim.Host.PawnOf(1);
            var trig = w.FindActor("Trigger19");
            var door = (HP.Sim.Engine.Mover)w.FindActor("Mover19");
            var lp1 = s.Locals.Players.First(p => p.Slot == 0);
            var lp2 = s.Locals.Players.First(p => p.Slot == 1);
            Assert.That(ui.TeleportPromptOf(lp2) == null || ui.TeleportPromptOf(lp2).resolvedStyle.display == DisplayStyle.None, "no prompt while nobody waits");

            // Player 1 into the trigger: held for player 2, frozen.
            Assert.That(w.FarMoveActor(h1, trig.Location, false, false), "player 1 fits in Trigger19");
            h1.Velocity = h1.Acceleration = HP.Sim.Vector.Zero;
            for (int i = 0; i < 20; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Assert.That(h1.bCoopGatherFrozen, "player 1 frozen at the held trigger");
            Assert.That(door.bInterpolating || door.KeyNum != 0, Is.False, "the door waits for player 2");
            var prompt2 = ui.TeleportPromptOf(lp2);
            Assert.That(prompt2, Is.Not.Null, "player 2's view has the prompt");
            Assert.That(prompt2.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
            Debug.Log("[Gather] player 2's prompt: " + prompt2.text);
            StringAssert.StartsWith("Teleport to Harry [", prompt2.text);
            StringAssert.Contains(lp2.Controls.CoopTeleport.GetBindingDisplayString(InputBinding.MaskByGroup(lp2.Scheme)), prompt2.text);
            var prompt1 = ui.TeleportPromptOf(lp1);
            Assert.That(prompt1 == null || prompt1.resolvedStyle.display == DisplayStyle.None, "no prompt for the frozen player himself");

            // Player 1's pad pushes forward: he stays put (frozen).
            var at1 = h1.Location;
            for (int k = 0; k < 20; k++) { InputSystem.QueueStateEvent(pads[0], new GamepadState { leftStick = new Vector2(0f, 1f) }); yield return null; s.Runner.StepOnce(); s.Runner.StepOnce(); }
            InputSystem.QueueStateEvent(pads[0], new GamepadState());
            yield return null;
            Assert.That((h1.Location - at1).Size2D(), Is.LessThan(1f), "a frozen player does not move");

            // Player 2 presses his teleport (left shoulder): beside player 1, the door closes, no prompt.
            InputSystem.QueueStateEvent(pads[1], new GamepadState().WithButton(GamepadButton.LeftShoulder));
            yield return null;
            s.Runner.StepOnce();
            InputSystem.QueueStateEvent(pads[1], new GamepadState());
            yield return null;
            for (int i = 0; i < 5; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Debug.Log($"[Gather] after teleport: player 2 {(h2.Location - h1.Location).Size2D():0} uu from player 1, door moving {door.bInterpolating || door.KeyNum != 0}");
            Assert.That((h2.Location - h1.Location).Size2D(), Is.LessThan(100f), "player 2 teleported beside player 1");
            Assert.That(door.bInterpolating || door.KeyNum != 0, "the whole party is there: the door closes");
            Assert.That(h1.bCoopGatherFrozen, Is.False, "player 1 free again");
            Assert.That(s.CoopTeleportTargetSlot(lp2.Slot), Is.EqualTo(-1), "the released gate offers no teleport");
            Assert.That(lp2.View.Shown, Is.False, "the next cut scene has replaced the split screen");
            Assert.That(ui.TeleportPromptOf(lp2), Is.Null, "the hidden view has no prompt");

            for (int t = 0; s.HPSim.InCutScene(0) && t < 9000; t += 5)
            {
                s.HPSim.SkipCutSceneLines();
                for (int i = 0; i < 5; i++) s.Runner.StepOnce();
                if (t % 50 == 0) yield return null;
            }
            yield return Frames(3);
            Assert.That(lp2.View.Shown, Is.True, "split screen resumed");
            Assert.That(ui.TeleportPromptOf(lp2)?.resolvedStyle.display, Is.EqualTo(DisplayStyle.None),
                "the restored view does not show a prompt for the released gate");

            // The action is a remappable row of the controls page (U2).
            foreach (var id in new[] { "hp1pc", "hp2pc" })
                using (var layout = new ControlLayout(id))
                    Assert.That(layout.Actions.Any(a => a.name == "Co-op: teleport to waiting player"), $"teleport action on the {id} controls page");
        }
    }
}
