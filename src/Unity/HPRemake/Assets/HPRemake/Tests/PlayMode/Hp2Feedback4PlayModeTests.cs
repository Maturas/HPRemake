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
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// Owner feedback L47 / L49 / L54 / L55 on HP2 (docs/milestones/H2.md "fourth round", fixes "L fixes, round 4") in the
    /// live session (GameSession → Hp2Simulation → presenter, HUD). Evidence (logs + screenshots) in
    /// work\logs\unity\hp2_unity\l_fixes4\. Muted (editor tests), windowed, no cursor lock (automation).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Feedback4
    /// </summary>
    public sealed class Hp2Feedback4PlayModeTests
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "l_fixes4");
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
            public harry P2 => Sim?.Host.PawnOf(1) as harry;
            public void Note(string s) { Log.AppendLine($"{S?.Sim?.Tick}: {s}"); Debug.Log("[L fixes 4] " + s); }
            public void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), S.CapturePng(Ui.UiTexture)); Note("shot " + name); }
        }

        IEnumerator Start(Run r, string map, int players = 1, bool story = true, Dictionary<string, object> travel = null)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            _logErrors = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            Application.logMessageReceived += _logErrors;
            var pads = new List<Gamepad>();
            for (int i = 0; i < players; i++) { var pad = InputSystem.AddDevice<Gamepad>("lfix4pad" + i); _devices.Add(pad); pads.Add(pad); }
            r.S = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = pads.ToArray(), MaxLocalPlayers = players, ReservedLocalPlayers = players, Hp2StoryValues = story,
                Hp2Travel = travel,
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

        static IEnumerator Control(Run r, int minTick, int max = 5000)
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

        static PlayerInputFrame CastFrame(int k)
        {
            var f = new PlayerInputFrame();
            if (k >= 10 && k < 60) { f.Buttons = PlayerButtons.AltFire; if (k == 10) f.Pressed = PlayerButtons.AltFire; }
            return f;
        }

        /// <summary>
        /// L47: Adv3DungeonQuest, Harry where golden adv3_lumos stands him, Lumos at gargoyle3: the spell (its Lumos_fly
        /// particles) leaves the wand and reaches the gargoyle, which turns green; the wand lights.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator Adv3_LumosFlies()
        {
            var r = new Run();
            yield return Start(r, "Adv3DungeonQuest", 1, false);
            yield return Control(r, 100);
            var g = Find(r, "gargoyle3");
            Place(r.Harry, new Vector(-1300f, -4640f, 290f), 0);
            int c = r.S.Sim.Tick;
            Vector? from = null;
            float flew = 0f;
            bool shot = false;
            r.Input = (t, slot) => slot == 0 ? CastFrame(t - c) : PlayerInputFrame.Neutral;
            yield return Step(r, 160, t =>
            {
                if (t - c < 60) r.Sim.AimCameraAt(0, "gargoyle3");
                foreach (var a in r.Sim.World.Actors)
                    if (a is spellLumos s && !s.bDeleteMe) { from ??= s.Location; flew = Mathf.Max(flew, (s.Location - from.Value).Size()); }
            });
            r.Input = null;
            yield return Settle(r);
            r.Shot("l47_lumos_lit");
            r.Note($"Lumos flew {flew:0} uu; gargoyle {g.GetStateName()}; wand light {r.Harry.bLumosOn}");
            Save(r, "adv3_lumos");
            Assert.That(flew, Is.GreaterThan(150f), "L47: the Lumos ball leaves the wand");
            Assert.That(g.GetStateName().ToString(), Is.EqualTo("Green"));
            Assert.That(r.Harry.bLumosOn, "the wand lights");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L49: Grounds_hub, Fred (as golden hub_vendor): the vendor bar is drawn in the HUD with the cursor free; a mouse
        /// over Yes (the HUD's pointer → harry.VendorBarPointer) and the cast button buy the Nimbus; Harry walks again.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator Grounds_VendorTrade()
        {
            using var input = new BackgroundInputScope();
            var r = new Run();
            yield return Start(r, "Grounds_hub", travel: new Dictionary<string, object>
            {
                ["CurrentGameState"] = "GSTATE040",
                ["PreviousLevelName"] = "Entryhall_hub",
            });
            yield return Control(r, 700);
            r.Harry.managerStatus.AddBeans(800);
            Place(r.Harry, new Vector(802f, 140f, 60f), 16384);
            int c = r.S.Sim.Tick;
            r.Input = (t, slot) => { var f = new PlayerInputFrame(); if (slot == 0 && t - c >= 20 && t - c < 60) f.aForward = 1f; return f; };
            int guard = 0;
            while (guard < 1600 && !r.Harry.bConsoleVendorBar) { yield return Step(r, 20); guard += 20; }
            r.Input = null;
            r.Note($"vendor bar up {r.Harry.bConsoleVendorBar} after {guard} ticks; cursor locked {ModernCursor.Locked}");
            Assert.That(r.Harry.bConsoleVendorBar, "the trade reaches the vendor bar");
            yield return Settle(r);
            var hud = r.S.Hud?.FrameOf(0);
            var tex = hud?.Items.Select(i => i.Texture).Where(t => t != null).Distinct().ToList() ?? new List<string>();
            r.Note($"HUD textures: {string.Join(", ", tex.Take(20))}");
            // The mouse over Yes: the canvas point of the button's centre on this view (480 high).
            var mouse = InputSystem.AddDevice<Mouse>("lfix4mouse");
            _devices.Add(mouse);
            var px = r.S.Locals.Players[0].View.Camera.pixelRect;
            int sizeX = Mathf.RoundToInt(HudPresenter.CanvasHeight * px.width / px.height);
            float f = sizeX / 640f, k = px.height / HudPresenter.CanvasHeight;
            float cx = VendorManager.VendorBarX(sizeX) + (246 + 46) * f, cy = VendorManager.VendorBarY(sizeX) + (20 + 12) * f;
            var mp = new Vector2(px.x + cx * k, px.yMax - cy * k);
            void PointAtYes() { InputState.Change(mouse, new MouseState { position = mp }); mouse.MakeCurrent(); }
            PointAtYes();
            r.S.Runner.StepOnce();
            r.Note($"pointer {r.Harry.VendorBarPointer} at canvas ({cx:0},{cy:0}) of {sizeX}, screen {mouse.position.ReadValue()} in {px}");
            r.Shot("l49_vendor_bar_yes");
            byte pointer = r.Harry.VendorBarPointer;
            c = r.S.Sim.Tick;
            r.Input = (t, slot) =>
            {
                PointAtYes();
                var fr = new PlayerInputFrame();
                if (slot == 0 && t - c >= 2 && t - c < 12) { fr.Buttons = PlayerButtons.AltFire; if (t - c == 2) fr.Pressed = PlayerButtons.AltFire; }
                return fr;
            };
            yield return Step(r, 40);
            r.Input = null;
            guard = 0;
            while (guard < 1500 && r.Harry.bKeepStationary) { yield return Step(r, 20); guard += 20; }
            yield return Settle(r);
            r.Shot("l49_after_trade");
            r.Note($"after: nimbus {r.Harry.bHaveNimbus2001} beans {r.Harry.managerStatus.GetBeanCount()} stationary {r.Harry.bKeepStationary} state {r.Harry.GetStateName()}");
            Save(r, "grounds_vendor");
            Assert.That(tex.Any(t => t.IndexOf("HP2VendorBarLeft", StringComparison.OrdinalIgnoreCase) >= 0), "L49: the vendor bar is drawn");
            Assert.That(tex.Any(t => t.IndexOf("HP2ConfirmYes", StringComparison.OrdinalIgnoreCase) >= 0), "L49: its buttons are drawn");
            Assert.That(pointer, Is.EqualTo((byte)1), "L49: the mouse points at Yes");
            Assert.That(r.Harry.bHaveNimbus2001, "L49: the purchase completes");
            Assert.That(r.Harry.bKeepStationary, Is.False, "L49: Harry is released");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L54: Ch4Spongify, Harry where golden ch4_challenge teleports him at 2580: Imp3 leaves its patrol, runs at him
        /// (its run animation drawn from the simulation) — the imps no longer stand still.
        /// </summary>
        [UnityTest, Timeout(1200000)]
        public IEnumerator Ch4_ImpsAttack()
        {
            var r = new Run();
            yield return Start(r, "Ch4Spongify");
            yield return Control(r, 2350);
            var imp = Find(r, "Imp3");
            var start = imp.Location;
            var above = start + new Vector(0f, -120f, 60f);
            var floor = r.Harry.Trace(out var floorHit, out _, above - new Vector(0f, 0f, 160f), above, false);
            Assert.That(floor, Is.Not.Null, "there is a floor on the imp's level");
            Place(r.Harry, floorHit + new Vector(0f, 0f, r.Harry.CollisionHeight + 2.5f), 16384);
            var states = new List<string>();
            var anims = new HashSet<string>();
            yield return Step(r, 150, t =>
            {
                var s = imp.GetStateName().ToString();
                if (states.Count == 0 || states[states.Count - 1] != s) states.Add(s);
                anims.Add(imp.AnimSequence.Text);
            });
            yield return Settle(r);
            string source = r.S.Presenter.AnimSource(imp.ActorId);
            r.Shot("l54_imp_runs");
            r.Note($"Imp3 states {string.Join(" > ", states)}; anims {string.Join(",", anims)}; moved {(imp.Location - start).Size():0} uu; presenter {source}");
            Save(r, "ch4_imps");
            Assert.That(states, Does.Contain("stateMoveTowardHarry"), "L54: the imp goes for Harry");
            Assert.That(anims, Does.Contain("run"), "L54: the imp plays its chase animation");
            Assert.That((imp.Location - start).Size(), Is.GreaterThan(10f), "L54: the imp moves");
            Assert.That(source, Does.StartWith("sim"), "the imp's animation is drawn from the simulation");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L55 (co-op, not the original): two local players in Ch2Skurge. Ron (player 2) is drawn with Harry's animation
        /// set (the visual's animator takes HPModels.skharryMesh's sequences: run, Jump, fall, CastAim/cast channels), runs,
        /// jumps, and casts Alohomora at a chest (his cursor aims from his own camera): the chest opens.
        /// </summary>
        [UnityTest, Timeout(1500000)]
        public IEnumerator Ch2_CoopRonCastsAndAnimates()
        {
            var r = new Run();
            yield return Start(r, "Ch2Skurge", 2);
            yield return Control(r, 2300);
            Assert.That(r.P2, Is.Not.Null, "player 2 joined");
            var chest = (chestbronze)Find(r, "chestbronze1");
            var runStart = r.Harry.Location + new Vector(0f, 75f, 0f);
            Place(r.P2, runStart, r.Harry.Rotation.Yaw);
            yield return Settle(r);
            var go = r.S.Presenter.VisualOf(r.P2.ActorId);
            var anim = go != null ? go.GetComponentInChildren<UnrealAnimator>() : null;
            r.Note($"Ron visual {go?.name}: mesh {anim?.Asset?.Key} animations of {anim?.AnimAsset?.Key}");
            // Run and jump (player 2's input), sampling the drawn sequence.
            var drawn = new HashSet<string>();
            int c = r.S.Sim.Tick;
            r.Input = (t, slot) =>
            {
                var f = new PlayerInputFrame();
                if (slot != 1) return f;
                int k = t - c;
                if (k < 40) f.aForward = 1f;
                if (k == 20) { f.Buttons = PlayerButtons.Jump; f.Pressed = PlayerButtons.Jump; }
                return f;
            };
            bool shotJump = false;
            for (int i = 0; i < 25; i++)
            {
                yield return Step(r, 3);
                if (anim != null && anim.SequenceName != null) drawn.Add(anim.SequenceName);
                if (!shotJump && r.P2.Physics == EPhysics.PHYS_Falling) { shotJump = true; yield return Settle(r); r.Shot("l55_ron_jump"); }
            }
            r.Input = null;
            yield return Step(r, 40);
            // The cast.
            Place(r.P2, new Vector(1151.23f, 1238.39f, 44f), (chest.Location - new Vector(1151.23f, 1238.39f, 44f)).Rotation().Yaw);
            c = r.S.Sim.Tick;
            string locked = null;
            bool shotAim = false;
            r.Input = (t, slot) => slot == 1 ? CastFrame(t - c) : PlayerInputFrame.Neutral;
            yield return Step(r, 60, t =>
            {
                r.Sim.AimCameraAt(1, chest.ObjectName.Text);
                if (r.P2.SpellCursor?.aCurrentTarget == chest) locked ??= (r.P2.Weapon as baseWand)?.CurrentSpell?.Name;
            });
            if (!shotAim) { yield return Settle(r); r.Shot("l55_ron_aims"); }
            r.Input = null;
            yield return Step(r, 200);
            yield return Settle(r);
            r.Shot("l55_ron_chest_open");
            r.Note($"Ron drew {string.Join(",", drawn)}; locked {locked}; chest opened {chest.bOpened}");
            Save(r, "ch2_coop_ron");
            Assert.That(anim, Is.Not.Null);
            Assert.That(anim.AnimAsset?.Key ?? "", Does.Contain("skharryMesh").IgnoreCase, "L55: Ron is driven by Harry's animation set");
            Assert.That(drawn.Any(s => s.Equals("run", StringComparison.OrdinalIgnoreCase)), "L55: Ron runs with Harry's run");
            Assert.That(drawn.Any(s => s.StartsWith("Jump", StringComparison.OrdinalIgnoreCase) || s.Equals("fall", StringComparison.OrdinalIgnoreCase)), "L55: Ron jumps/falls");
            Assert.That(locked, Is.EqualTo("spellAlohomora"), "L55: Ron's cursor locks on");
            Assert.That(chest.bOpened, "L55: Ron's Alohomora opens the chest");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }
    }
}
