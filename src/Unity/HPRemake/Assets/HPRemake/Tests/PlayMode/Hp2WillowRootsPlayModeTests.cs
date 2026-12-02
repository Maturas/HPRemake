using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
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
    /// Owner bug (willowfix, 2026-11-14): in HP2's Adv1Willow the Whomping Willow's big roots did not move, so the root
    /// collision boxes blocked the way and the level could not be progressed (hgame.WhompingWillow / WhompWRController were
    /// stubs). The owner's path: launcher → HP2 → Single player → Select level → The Whomping Willow; the arrival cut scenes
    /// play out, then Harry is placed beside Root1 and then Root2 (the roots on the route) and runs with a held W key on a virtual keyboard: each root rises (its bones move in the drawn willow), its
    /// boxes open, Harry gets across. Evidence: work\logs\unity\hp2_unity\willowfix\ (log + screenshots).
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2WillowRoots
    /// </summary>
    public sealed class Hp2WillowRootsPlayModeTests
    {
        InputSettings.BackgroundBehavior _bg;
        InputSettings.EditorInputBehaviorInPlayMode _ed;
        Keyboard _kb;
        GameApp _app;
        string _saves;
        readonly StringBuilder _log = new StringBuilder();

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "willowfix");
            Directory.CreateDirectory(d);
            return d;
        }

        [SetUp]
        public void SetUp()
        {
            _bg = InputSystem.settings.backgroundBehavior;
            _ed = InputSystem.settings.editorInputBehaviorInPlayMode;
            // Batch mode has no focused window: keyboard events go through as a focused game would get them.
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _kb = InputSystem.AddDevice<Keyboard>("willowkb");
            _kb.MakeCurrent();
            _saves = Path.Combine(Path.GetTempPath(), "hpremake_willow_" + Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            if (_app != null) { _app.EndSession(); UnityEngine.Object.Destroy(_app.gameObject); _app = null; }
            if (_kb != null && _kb.added) InputSystem.RemoveDevice(_kb);
            InputSystem.settings.backgroundBehavior = _bg;
            InputSystem.settings.editorInputBehaviorInPlayMode = _ed;
            DestroySettings();
            try { if (Directory.Exists(_saves)) Directory.Delete(_saves, true); } catch (Exception) { }
        }

        void Note(string s) { _log.AppendLine($"{_app?.Session?.Sim?.Tick}: {s}"); Debug.Log("[willowfix] " + s); }

        static void Submit(VisualElement b)
        {
            using (var e = NavigationSubmitEvent.GetPooled()) { e.target = b; b.SendEvent(e); }
        }

        /// <summary>Steps the simulation by hand (several ticks per frame, the keyboard state read on every tick).</summary>
        IEnumerator Step(int ticks, Func<int, bool> each = null)
        {
            var s = _app.Session;
            s.Runner.AutoRun = false;
            for (int k = 0; k < ticks; k++)
            {
                s.Runner.StepOnce();
                if (each != null && each(s.Sim.Tick)) yield break;
                if (k % 3 == 0) yield return null;
            }
        }

        static float Angle(Quaternion a, Quaternion b) => Quaternion.Angle(a, b);

        [UnityTest, Timeout(1800000)]
        public IEnumerator Willow_RootsMove_HarryCrosses()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            string dir = Dir();
            TempSettings();
            _app = new GameObject("Willow test app").AddComponent<GameApp>();
            _app.CaptureOverride = true;
            _app.SaveDirOverride = _saves;
            yield return Frames(3);

            // The launcher path: HP2 tile → Single player → Select level → The Whomping Willow.
            var ui = _app.Ui;
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherPage));
            Submit(ui.Root.Q("launcher-tile-hp2pc"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherModesPage), "HP2 → play mode");
            Submit(ui.Root.Q("launcher-single"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LauncherStartPage), "single player → start");
            Submit(ui.Root.Q("launcher-levelselect"));
            yield return Frames(2);
            Assert.That(ui.CurrentPage, Is.EqualTo(GameUi.LevelOverlayPage), "start → level select");
            var button = ui.Root.Q<Button>("level-Adv1Willow");
            Assert.That(button, Is.Not.Null, "the level select lists Adv1Willow");
            Submit(button);
            yield return Frames(2);
            if (_app.Session == null && ui.LevelOverlayOpen) ui.PlayChosenLevel("Adv1Willow", 1);   // submit not routed in this UI Toolkit version
            yield return Until(() => _app.Session != null && _app.Session.Hp2Sim != null && _app.Session.Sim.Tick > 5, 120f);
            var s = _app.Session;
            Assert.That(s?.Hp2Sim, Is.Not.Null, "the level select started HP2: " + s?.Message);
            Assert.That(s.Options.Map, Is.EqualTo("Adv1Willow").IgnoreCase);
            var sim = s.Hp2Sim;
            var world = sim.World;

            // The arrival cut scenes (FlyingFordEndingCutScene, WWStart) until Harry is under control (2130 in the golden).
            harry H() => sim.Host.PawnOf(0) as harry;
            yield return Step(3000, t => H() != null && H().IsInState("PlayerWalking") && t > 2140);
            var h = H();
            Assert.That(h != null && h.IsInState("PlayerWalking"), "Harry is under control after the arrival");
            Note($"control at tick {s.Sim.Tick}, Harry at {h.Location}");

            var willow = world.AllActors<WhompingWillow>().First(w => w.ObjectName.Text == "WhompingWillow1");
            var anim = s.Presenter.AnimatorOf(willow.ActorId);
            Assert.That(anim, Is.Not.Null, "the willow is drawn skeletal");
            s.Runner.ResetInterpolation();
            yield return Frames(3);
            _app.Shot(Path.Combine(dir, "a_start_roots_down.png"));

            // The route (map triggers): across Root1 (north of the trunk) westwards - Trigger15 behind it disables Root1 -
            // then across Root2 (south-west) towards the south-east - Trigger16 disables Root2 - to the PreWhompFree bump
            // cut scene by Root3 that frees Ron (and triggers the willow off: SaveRon).
            var r1 = new Crossing();
            yield return Cross(1, +1, r1, willow, anim, dir);
            var r2 = new Crossing();
            yield return Cross(2, -1, r2, willow, anim, dir);
            File.WriteAllText(Path.Combine(dir, "willow_roots.log"), _log.ToString());
            foreach (var (n, r) in new[] { (1, r1), (2, r2) })
            {
                Assert.That(r.Wake, Is.InRange(r.T0, r.T0 + 40), $"Root{n} wakes when Harry comes within 500 uu");
                Assert.That(r.Seqs.ToString(), Does.Contain($"Root{n}UP@").And.Contain($"Root{n}Loop@").And.Contain($"Root{n}Down@"));
                Assert.That(r.Open, Is.GreaterThan(r.Wake), $"Root{n}'s boxes open while it is raised");
                Assert.That(r.MaxBone, Is.GreaterThan(10f), $"the drawn willow's Root{n} bones move");
                Assert.That(r.Crossed, Is.GreaterThan(0), $"Harry gets across Root{n}");
                Assert.That(r.Reblock, Is.GreaterThan(r.Open), $"Root{n}'s boxes block again when it lands");
            }
        }

        sealed class Crossing
        {
            public int T0, Wake = -1, Open = -1, Crossed = -1, Reblock = -1;
            public float MaxBone;
            public readonly StringBuilder Seqs = new StringBuilder();
        }

        /// <summary>
        /// Harry and his camera are turned across root <paramref name="n"/>, 200 uu from its middle box on the side
        /// <paramref name="side"/> (+1: along the box's X axis), then W is held on the virtual keyboard until he is 60 uu
        /// past the box on the other side (or 900 ticks).
        /// </summary>
        IEnumerator Cross(int n, int side, Crossing r, WhompingWillow willow, UnrealAnimator anim, string dir)
        {
            var s = _app.Session;
            var h = s.Hp2Sim.Host.PawnOf(0) as harry;
            var root = s.Hp2Sim.World.AllActors<WhompWRController>().First(c => c.Owner == willow && c.WhichRoot == n);
            var box = root.ColObj[1];
            Assert.That(box, Is.Not.Null, $"Root{n}'s middle box");
            Assert.That(root.IsInState("stateIdle") && !root.bGoDisabled && box.bBlockPlayers, $"Root{n} rests on the ground, its boxes block");
            // skWhompingWIllowMesh subtrees: Root1 -> Bone12 -> Bone13; Root2 -> Bone02 -> Bone03.
            string boneName = n == 1 ? "Bone13" : n == 2 ? "Bone03" : "Bone08";
            var bone = anim.Bones.First(b => b != null && b.name == boneName);
            var rest = bone.localRotation;

            // Test set-up (not input): the place and the facing.
            GetAxes(box.Rotation, out var vX);
            var start = box.Location + vX * (200f * side);
            int yaw = (box.Rotation.Yaw + (side > 0 ? 32768 : 0)) & 0xFFFF;
            h.XLevel.FarMoveActor(h, new Vector(start.X, start.Y, -455f));
            h.Rotation = h.DesiredRotation = h.ViewRotation = new Rotator(0, yaw, 0);
            h.Velocity = h.Acceleration = Vector.Zero;
            h.Cam?.InitRotation(new Rotator(0, yaw, 0));
            r.T0 = s.Sim.Tick;
            Note($"Root{n}: placed at {h.Location} yaw {yaw}; box {box.Location} yaw {box.Rotation.Yaw}");

            // Real input: W held on the virtual keyboard.
            InputSystem.QueueStateEvent(_kb, new KeyboardState(Key.W));
            yield return Frames(2);
            string lastSeq = null;
            bool shot = false;
            yield return Step(900, t =>
            {
                if (r.Wake < 0 && root.IsInState("ThrashingAndSmashing")) r.Wake = t;
                string q = root.AnimSequence.IsNone ? "None" : root.AnimSequence.Text;
                if (q != lastSeq) { r.Seqs.Append(q).Append('@').Append(t).Append(' '); lastSeq = q; }
                if (r.Open < 0 && !box.bBlockPlayers) r.Open = t;
                if (r.Crossed < 0 && Vector.Dot(h.Location - box.Location, vX) * side < -60f) r.Crossed = t;
                r.MaxBone = Mathf.Max(r.MaxBone, Angle(rest, bone.localRotation));
                if (!shot && q == $"Root{n}Loop") { shot = true; _app.Shot(Path.Combine(dir, $"b_root{n}_up.png")); }
                if (r.Crossed > 0 && r.Reblock < 0 && r.Open > 0 && box.bBlockPlayers) r.Reblock = t;
                return r.Crossed > 0 && r.Reblock > 0 && t > r.Crossed + 30;   // across, and the root has slammed down again
            });
            InputSystem.QueueStateEvent(_kb, new KeyboardState());
            yield return Frames(2);
            s.Runner.ResetInterpolation();
            yield return Frames(3);
            _app.Shot(Path.Combine(dir, $"c_root{n}_crossed.png"));
            Note($"Root{n} woke {r.Wake}, boxes open {r.Open}, Harry across {r.Crossed}, boxes closed {r.Reblock} (Harry at {h.Location}, health {h.GetHealthCount()}), " +
                 $"bone {boneName} turned up to {r.MaxBone:0.0} deg; sequences {r.Seqs}; channels drawn {s.Presenter.ChannelsDrawn}");
        }

        static void GetAxes(Rotator r, out Vector x) => HP.Sim.UScript.GetAxes(r, out x, out _, out _);
    }
}
