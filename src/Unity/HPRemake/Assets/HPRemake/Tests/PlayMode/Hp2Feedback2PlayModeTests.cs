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
    /// Owner feedback L11–L28 on HP2 build hp_2026-11-13i (docs/milestones/H2.md "L fixes, round 2"). Evidence (log +
    /// screenshots) in work\logs\unity\hp2_unity\l_fixes2\. Needs the HP2 install.
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Feedback2
    /// </summary>
    public sealed class Hp2Feedback2PlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();

        [TearDown]
        public void TearDown()
        {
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "l_fixes2");
            Directory.CreateDirectory(d);
            return d;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public Func<int, PlayerInputFrame> Input;
            public Hp2Simulation Sim => S.Hp2Sim;
            public harry Harry => Sim?.Host.PawnOf(0) as harry;
            public void Note(string s) { Log.AppendLine($"{S?.Sim?.Tick}: {s}"); Debug.Log("[L fixes 2] " + s); }
            public void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), S.CapturePng(Ui.UiTexture)); Note("shot " + name); }
        }

        IEnumerator Start(Run r, string map, bool story)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            var pad = InputSystem.AddDevice<Gamepad>("lfix2pad");
            _devices.Add(pad);
            r.S = GameSession.Create(new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = story,
                ScriptedInput = (tick, slot) => r.Input != null && slot == 0 ? r.Input(tick) : PlayerInputFrame.Neutral,
            });
            _cleanup.Add(r.S);
            Assert.That(r.S.Hp2Sim, Is.Not.Null, r.S.Message);
            r.S.AutoSaves = false;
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

        void Save(Run r, string name) => File.WriteAllText(Path.Combine(Dir(), name + ".log"), r.Log.ToString());

        static Actor Find(Run r, string name) => r.Sim.World.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && a.ObjectName.Text == name);

        static void Place(Pawn h, Vector at, int yaw)
        {
            h.XLevel.FarMoveActor(h, at);
            var rot = new Rotator(0, yaw, 0);
            h.Rotation = rot; h.DesiredRotation = rot;
            if (h is PlayerPawn pp) pp.ViewRotation = rot;
            h.Velocity = Vector.Zero; h.Acceleration = Vector.Zero;
        }

        /// <summary>
        /// L17 + L23 + L22 + L28 + L19 in Ch1Rictusempra (level-select story values): the HUD canvas has items (status icons,
        /// challenge score); Harry aims at an upright fire crab — the spell sign (RictusWet1) shows and the cast is
        /// spellRictusempra; the final star turns and has its GoldstarFinal sparkle; one wand only (no wand actor drawn).
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Ch1_SignHudStarWand()
        {
            var r = new Run();
            yield return Start(r, "Ch1Rictusempra", true);
            int guard = 0;
            while (guard < 4000 && (r.Harry == null || !r.Harry.IsInState("PlayerWalking") || guard < 2300)) { yield return Step(r, 20); guard += 20; }
            r.Note($"control: harry {r.Harry?.GetStateName()} at {r.Harry?.Location}; spells R={r.Harry?.IsInSpellBook(ESpellType.SPELL_Rictusempra)}");
            yield return Settle(r);
            var hud = r.S.Hud?.FrameOf(0);
            r.Note($"HUD canvas items {hud?.Items.Count ?? -1}: {string.Join(", ", hud?.Items.Select(i => i.Texture).Where(t => t != null).Distinct().Take(12) ?? Array.Empty<string>())}");
            r.Shot("l28_hud_ch1");
            // A crab: Harry 250 uu south of it facing north, the camera pointed at it while LeftMouse is held.
            var crab = Find(r, "firecrabSmall0");
            Place(r.Harry, crab.Location + new Vector(0f, 250f, 40f), 49152);
            int c = r.S.Sim.Tick;
            r.Input = t => { int k = t - c; var f = new PlayerInputFrame(); if (k >= 30 && k < 90) { f.Buttons = PlayerButtons.AltFire; if (k == 30) f.Pressed = PlayerButtons.AltFire; } return f; };
            string locked = null, sign = null; bool signShown = false;
            yield return Step(r, 80, t =>
            {
                r.Sim.AimCameraAt(0, "firecrabSmall0");
                var cur = r.Harry.SpellCursor;
                if (cur?.aCurrentTarget == crab) { locked ??= (r.Harry.Weapon as baseWand)?.CurrentSpell?.Name; sign = cur.SpellGesture?.Texture.Path; signShown |= cur.SpellGesture != null && !cur.SpellGesture.bHidden; }
            });
            yield return Settle(r);
            r.Shot("l17_sign_locked");
            var spells = new List<string>();
            yield return Step(r, 60, t => { foreach (var a in r.Sim.World.Actors) if (a is baseSpell s && !spells.Contains(s.GetType().Name)) spells.Add(s.GetType().Name); });
            r.Note($"crab: locked spell {locked}, sign {sign} shown {signShown}; spells cast {string.Join(",", spells)}");
            // The final star.
            var star = Find(r, "FinalStar0");
            int yaw0 = star.Rotation.Yaw;
            Place(r.Harry, star.Location + new Vector(-220f, 0f, 0f), 0);
            r.Input = null;
            yield return Step(r, 30);
            yield return Settle(r);
            bool sparkle = r.Sim.World.Actors.Any(a => a is HP.Game.HP2.Engine.ParticleFX fx && fx.Owner == star && !fx.bDeleteMe);
            r.Note($"final star yaw {yaw0} -> {star.Rotation.Yaw}, sparkle {sparkle}");
            r.Shot("l22_final_star");
            // One wand: the held wand is drawn on the hand only.
            var states = new List<SimActorState>();
            r.Sim.ReadActors(states);
            int wandActors = states.Count(s => s.ClassName == "baseWand");
            r.Note($"wand actors presented: {wandActors}; Harry's WeaponMesh {states.FirstOrDefault(s => s.PlayerSlot == 0).WeaponMesh}");
            Save(r, "ch1_sign_hud_star");
            Assert.That(hud, Is.Not.Null, "HP2 HUD frame");
            Assert.That(hud.Items.Count, Is.GreaterThan(0), "HP2 HUD draws its status icons");
            Assert.That(locked, Is.EqualTo("spellRictusempra"));
            Assert.That(sign, Is.EqualTo("SpellShapes.SpellFX.RictusWet1"));
            Assert.That(spells, Does.Contain("spellRictusempra"));
            Assert.That(star.Rotation.Yaw, Is.Not.EqualTo(yaw0), "the final star turns");
            Assert.That(sparkle, "the final star's sparkle");
            Assert.That(wandActors, Is.EqualTo(0), "no second wand");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L11 / L13 / L14 diagnosis: Privet Drive from its start, a screenshot every 300 ticks (Harry's room mirror, the
        /// Diagon Alley / bookshop sequence) and the untextured skeletal meshes the presenter reports.
        /// </summary>
        [UnityTest, Timeout(3600000)]
        public IEnumerator PrivetDr_Shots()
        {
            var r = new Run();
            yield return Start(r, "PrivetDr", false);
            for (int i = 1; i <= 16; i++)
            {
                yield return Step(r, 300);
                if (r.Sim.PendingTravel != null) { r.Note("travel " + r.Sim.PendingTravel); break; }
                yield return Settle(r);
                var cut = r.Sim.World.Actors.OfType<CutScene>().Where(x => x.bPlaying).Select(x => x.ObjectName.Text);
                r.Note($"cut scenes {string.Join(",", cut)}; harry at {r.Harry?.Location}; sub \"{r.Sim.ReadSubtitle(0)}\"");
                r.Shot($"privetdr_{i:00}");
            }
            Save(r, "privetdr_shots");
        }
    }
}
