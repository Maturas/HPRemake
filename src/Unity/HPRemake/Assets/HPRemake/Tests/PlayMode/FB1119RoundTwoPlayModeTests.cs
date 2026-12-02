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
    /// Owner feedback FB1119 round 2, agent fbplay (docs/milestones/FB1119.md): L67 climbs drawn without floating (HP1 and
    /// HP2), L68 the options pages replaced by shortcuts to the remake's settings (HP2's book), L69 the modern camera in a
    /// boss fight (Ch2Skurge's Peeves, manual aim), L70 the beaten Peeves (bar, exit, music). Live sessions (GameSession →
    /// simulation → presenter/HUD/audio), muted; evidence (logs + screenshots) in work\logs\unity\fbplay\.
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter FB1119RoundTwo -mute
    /// </summary>
    public sealed class FB1119RoundTwoPlayModeTests
    {
        const int W = 1280, H = 720;
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();
        readonly List<string> _errors = new List<string>();
        string _tag;
        GameSession _s;
        GameUi _ui;
        Func<int, PlayerInputFrame> _input;

        void OnLog(string msg, string st, LogType type) { if (type == LogType.Exception || type == LogType.Error) _errors.Add(msg); }

        [SetUp] public void SetUp() { Application.logMessageReceived += OnLog; }

        [TearDown]
        public void TearDown()
        {
            Application.logMessageReceived -= OnLog;
            if (_tag != null) File.WriteAllText(Path.Combine(Dir(), _tag + ".log"), _log.ToString());
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            _log.Clear();
            _errors.Clear();
            _tag = null; _s = null; _ui = null; _input = null;
        }

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "fbplay");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine($"{_s?.Sim?.Tick}: {s}"); Debug.Log("[fbplay] " + s); }
        void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), _s.CapturePng(_ui.UiTexture)); Note("shot " + name); }

        IEnumerator Start(string map, Unreal.Formats.Core.GameId game, bool story = true)
        {
            var pad = InputSystem.AddDevice<Gamepad>("fbplaypad");
            _devices.Add(pad);
            _s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = game, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1, Hp2StoryValues = story, DisableCutSceneSkip = true,
                ScriptedInput = (tick, slot) => _input != null && slot == 0 ? _input(tick) : PlayerInputFrame.Neutral,
            });
            _cleanup.Add(_s);
            _s.AutoSaves = false;
            _s.Audio.EventLog = new List<string>();
            _ui = GameUi.Create(null, true, W, H);
            _ui.DebugOverlay = false;
            _ui.AttachSession(_s);
            _cleanup.Add(_ui);
            _s.Runner.AutoRun = false;
            yield return Frames(3);
        }

        IEnumerator Step(int ticks, Action<int> each = null)
        {
            for (int k = 0; k < ticks; k++)
            {
                _s.Runner.StepOnce();
                each?.Invoke(_s.Sim.Tick);
                if (k % 3 == 0) yield return null;
            }
        }

        IEnumerator Settle() { _s.Runner.ResetInterpolation(); yield return Frames(3); }

        static void Place(Pawn h, Vector at, int yaw)
        {
            h.XLevel.FarMoveActor(h, at);
            var rot = new Rotator(0, yaw, 0);
            h.Rotation = rot; h.DesiredRotation = rot;
            if (h is PlayerPawn pp) pp.ViewRotation = rot;
            h.Velocity = Vector.Zero; h.Acceleration = Vector.Zero;
        }

        /// <summary>A camera beside the actor (its right side, at its height), looking at it — the climb seen from the side.</summary>
        void SideShot(Vector loc, int yaw, string name, float dist = 260f)
        {
            var go = new GameObject("side camera");
            try
            {
                var cam = go.AddComponent<Camera>();
                var rt = new RenderTexture(W, H, 24);
                cam.targetTexture = rt;
                cam.fieldOfView = 45f;
                cam.nearClipPlane = 0.02f;
                double a = (yaw & 0xffff) * (2 * Math.PI / 65536.0);
                // Unreal right of the facing (yaw + 90°), raised a little.
                var side = new Vector(-(float)Math.Sin(a), (float)Math.Cos(a), 0f);
                var target = UnrealSpace.ToUnity(loc.X, loc.Y, loc.Z + 20f);
                go.transform.position = UnrealSpace.ToUnity(loc.X + side.X * dist, loc.Y + side.Y * dist, loc.Z + 40f);
                go.transform.LookAt(target);
                cam.Render();
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), tex.EncodeToPNG());
                UnityEngine.Object.Destroy(tex);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
                Note($"shot {name}");
            }
            finally { UnityEngine.Object.Destroy(go); }
        }

        // ============================================================================================ L67 climbs

        /// <summary>Unreal Z of the drawn root bone (the skeleton's bone 0, as posed by the presenter this frame).</summary>
        static float DrawnRootZ(UnrealAnimator anim) => anim != null && anim.Bones != null && anim.Bones.Length > 0 ? UnrealSpace.ToUnreal(anim.Bones[0].position).Z : float.NaN;

        /// <summary>
        /// Harry walks into a ledge: per frame the drawn root bone's height (presenter) and Harry's location; the climb is
        /// drawn rising to where it rests (no overshoot above the rest height, no drop at the end). Side screenshots at the
        /// start, the middle and the end of the climb. <paramref name="hold"/> ticks of forward input.
        /// </summary>
        IEnumerator Climb(Actor harry, int yaw, string name, int hold, Func<int, PlayerInputFrame> input)
        {
            int c = _s.Sim.Tick;
            _input = t => input(t - c);
            var anim = _s.Presenter.AnimatorOf(harry.ActorId);
            Assert.That(anim, Is.Not.Null, "Harry's visual");
            var rows = new List<(int t, string seq, float frame, bool move, float loc, float drawn)>();
            int climbStart = -1, climbEnd = -1;
            for (int k = 0; k < hold + 240; k++)
            {
                _s.Runner.StepOnce();
                _s.Runner.ResetInterpolation();
                yield return null;   // the presenter poses this tick
                bool climbing = harry.IsInState("FallingMount") || harry.IsInState("Mounting") || harry.IsInState("MountFinish");
                rows.Add((k, harry.AnimSequence.Text, harry.AnimFrame, harry.bAnimMove, harry.Location.Z, DrawnRootZ(anim)));
                if (climbing && climbStart < 0) { climbStart = k; SideShot(harry.Location, harry.Rotation.Yaw, name + "_1_start"); }
                if (climbing && climbStart >= 0 && k == climbStart + 40) { SideShot(harry.Location, harry.Rotation.Yaw, name + "_2_mid"); Shot(name + "_2_mid_game"); }
                if (!climbing && climbStart >= 0 && climbEnd < 0) { climbEnd = k; SideShot(harry.Location, harry.Rotation.Yaw, name + "_3_end"); }
                if (climbEnd >= 0 && k > climbEnd + 10) break;
            }
            Note($"{name}: climb ticks {climbStart}..{climbEnd}, root bone LockRoot {anim.LockRoot}");
            foreach (var r in rows.Where(r => climbStart >= 0 && r.t >= climbStart - 2 && (r.t - climbStart) % 4 == 0))
                Note(FormattableString.Invariant($"  t{r.t} {r.seq,-13} {r.frame:0.000} move {r.move} loc {r.loc:0.0} drawn root {r.drawn:0.0}"));
            Assert.That(climbStart, Is.GreaterThanOrEqualTo(0), name + ": Harry climbed");
            Assert.That(climbEnd, Is.GreaterThan(climbStart), name + ": the climb ended");
            float rest = rows.First(r => r.t == climbEnd + 3).drawn;
            float max = rows.Where(r => r.t >= climbStart && r.t < climbEnd && r.move).Max(r => r.drawn);
            float last = rows.Last(r => r.t < climbEnd).drawn;
            Note(FormattableString.Invariant($"{name}: drawn root rest {rest:0.0}, highest during the climb {max:0.0} (overshoot {max - rest:0.0}), last climb frame {last:0.0} (drop {last - rest:0.0})"));
            Assert.That(max - rest, Is.LessThanOrEqualTo(4f), name + ": the drawn root does not rise above where it rests");
            Assert.That(Math.Abs(last - rest), Is.LessThanOrEqualTo(4f), name + ": no snap at the end of the climb");
            _input = null;
        }

        /// <summary>
        /// L67 (HP1): Lev_Tut1's climbing room — the golden traces' 64-unit ledge (mount64: teleport (3060, −4600), yaw
        /// 32768, forward held) and the running jump onto the 96-unit ledge (jump_mount96), after the intro scene.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L67_Hp1_ClimbIsDrawnWithoutFloating()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            _tag = "l67_hp1_climb";
            TempSettings();
            yield return Start("Lev_Tut1", Unreal.Formats.Core.GameId.HP1);
            Assert.That(_s.HPSim, Is.Not.Null, _s.Message);
            yield return Step(3540);   // the intro hands control to the player at 3461
            var h = (Pawn)_s.HPSim.Host.PawnOf(0);
            Place(h, new Vector(3060f, -4600f, 478f), 32768);
            yield return Step(60);
            yield return Climb(h, 32768, "l67_hp1_mount64", 240, k => new PlayerInputFrame { aForward = k < 240 ? 1f : 0f });
            Place(h, new Vector(-32f, -4100f, 94f), -16384);
            yield return Step(60);
            yield return Climb(h, -16384, "l67_hp1_jump_mount96", 200, k =>
                new PlayerInputFrame { aForward = k < 200 ? 1f : 0f, Buttons = k >= 20 && k < 24 ? PlayerButtons.Jump : 0, Pressed = k == 20 ? PlayerButtons.Jump : 0 });
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }

        /// <summary>
        /// L67 (HP2): Grounds_hub's mountable ledges (HP.Coverage LedgeAudit.Reachable, sim test L67Hp2ClimbIsDrawnWithoutFloating):
        /// a 63-unit, a 91-unit and a 42-unit wall walked into.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator L67_Hp2_ClimbIsDrawnWithoutFloating()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _tag = "l67_hp2_climb";
            TempSettings();
            yield return Start("Grounds_hub", Unreal.Formats.Core.GameId.HP2);
            Assert.That(_s.Hp2Sim, Is.Not.Null, _s.Message);
            yield return Step(1100);
            var h = (harry)_s.Hp2Sim.Host.PawnOf(0);
            foreach (var (name, x, y, z, yaw) in Hp2Ledges)
            {
                Place(h, new Vector(x, y, z), yaw);
                h.Cam.rCurrRotation.Yaw = yaw; h.Cam.rDestRotation.Yaw = yaw;   // input is camera-relative
                yield return Step(20);
                yield return Climb(h, yaw, name, 60, k => new PlayerInputFrame { aForward = k < 60 ? 1f : 0f });
            }
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }

        /// <summary>Start spots (24 units in front of the wall, facing it) of Grounds_hub ledges from the sim's ledge audit.</summary>
        static readonly (string name, float x, float y, float z, int yaw)[] Hp2Ledges =
        {
            ("l67_hp2_climb64", 1324.8f, -1841f, 107.7f, 49152),   // surface 1786, 63 units
            ("l67_hp2_climb96", 1107.2f, -1841f, 79.9f, 49152),    // surface 1786, 91 units
            ("l67_hp2_climb32", 1909.2f, 2970.3f, -193.3f, 28159), // surface 2121, 42 units
        };

        // ============================================================================================ L68 options

        /// <summary>
        /// L68 (HP2): the book's options pages are gone from the player's path — the in-game page's Options (FEInputPage) and
        /// Sound/Video (FESoundVideoPage) icons and the main page's Options open the remake's settings over the book, which
        /// stays on its page (Back there returns to it). The main page's buttons are not changed here (front-end flow: agent menumig).
        /// </summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator L68_Hp2_OptionsOpenTheRemakeSettings()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _tag = "l68_hp2_options";
            TempSettings();
            yield return Start("Ch1Rictusempra", Unreal.Formats.Core.GameId.HP2);
            yield return Step(60);
            var host = Hp2MenuHost.Create(null, _ui);
            _cleanup.Add(host);
            Assert.That(host.OpenInGame(_s), "the in-game page opens");
            yield return Frames(4);
            Shot("l68_ingame_page");
            foreach (var icon in new[] { "input", "soundvideo" })
            {
                host.Click(icon);
                yield return Frames(4);
                Note($"in-game '{icon}': book page {host.PageName}, our menu {_ui.MenuVisible} '{_ui.CurrentPage}'");
                Shot($"l68_ingame_{icon}_settings");
                Assert.That(_ui.MenuVisible && _ui.CurrentPage.StartsWith("Settings"), $"{icon}: the remake's settings open");
                Assert.That(host.PageName, Is.EqualTo("ingame"), $"{icon}: the book stays on the in-game page");
                _ui.CloseMenu();
                yield return Frames(3);
                Assert.That(host.PageName, Is.EqualTo("ingame"), "back on the in-game page");
            }
            host.Click("back");
            yield return Frames(2);
            host.Close();
            Assert.That(host.OpenMain(1), "the main page opens");
            yield return Frames(4);
            var ids = host.ButtonIds;
            Note("main page buttons: " + string.Join(",", ids));
            Shot("l68_main_page");
            host.Click("options");
            yield return Frames(4);
            Note($"main 'options': book page {host.PageName}, our menu {_ui.MenuVisible} '{_ui.CurrentPage}'");
            Shot("l68_main_options_settings");
            Assert.That(_ui.MenuVisible && _ui.CurrentPage.StartsWith("Settings"), "Options: the remake's settings open");
            Assert.That(host.PageName, Is.EqualTo("main"));
            _ui.CloseMenu();
            Note("book log: " + string.Join(", ", host.Log));
            Assert.That(host.Log, Does.Not.Contain("page soundvideo").And.Not.Contain("page input"), "the old options pages never opened");
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }

        // ============================================================================================ L69 / L70 Peeves

        /// <summary>
        /// L69 + L70 (HP2 Ch2Skurge, modern controls): after Peeves' entrance (CutScene11) the fight keeps the over-the-shoulder
        /// camera (no boss camera, Harry not turned to Peeves); Skurge cast with the crosshair on Peeves hits him, aimed away
        /// it does not (no auto-aim). Beaten, his bar goes, CutScene17 flies him off and he is removed; his song plays until
        /// Harry walks out past the bars (NewMusicTrigger1, as the original).
        /// </summary>
        [UnityTest, Timeout(2400000)]
        public IEnumerator L69_L70_Hp2_PeevesModernFightAndDefeat()
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install not present"); yield break; }
            _tag = "l69_l70_peeves";
            var settings = TempSettings();
            settings.Set(c => c.Hp2Pc.ModernControls = true);
            yield return Start("Ch2Skurge", Unreal.Formats.Core.GameId.HP2);
            int cast0 = -1;
            bool aimAway = false;
            _input = t =>
            {
                var f = new PlayerInputFrame { Buttons = PlayerButtons.ModernControls };
                if (cast0 >= 0)
                {
                    int k = t - cast0;
                    if (k >= 0 && (k % 120) < 40) { f.Buttons |= PlayerButtons.AltFire; if (k % 120 == 0) f.Pressed = PlayerButtons.AltFire; }
                }
                return f;
            };
            yield return Step(2900);
            var w = _s.Hp2Sim.World;
            var h = (harry)_s.Hp2Sim.Host.PawnOf(0);
            h.AddToSpellBook(typeof(spellSkurge));   // learnt in the Skurge lesson (the story)
            var peeves = w.Actors.OfType<BossRailMove>().First();
            var cut11 = w.FindActor("CutScene11");
            Place(h, cut11.Location, h.Rotation.Yaw);
            int guard = 0;
            while (guard < 1500 && h.BossTarget != peeves) { yield return Step(20); guard += 20; }
            Assert.That(h.BossTarget, Is.EqualTo(peeves), "the encounter starts after CutScene11");
            yield return Step(30);
            yield return Settle();
            Note($"encounter: cam {h.Cam.GetStateName()}, modern {h.ModernActive}, harry yaw {h.Rotation.Yaw & 0xffff}");
            Shot("l69_fight_modern_camera");
            Assert.That(h.ModernActive, "the modern aim in the boss fight");
            Assert.That(h.Cam.IsInState("StateStandardCam"), "the standard (modern) camera, not StateBossCam");

            // Aim by hand: the view at Peeves (as the mouse would), one cast aimed 90° away.
            int hitsBeforeAway = -1, hitsAfterAway = -1;
            cast0 = _s.Sim.Tick + 10;
            bool lockedShot = false;
            for (int k = 0; k < 2400 && peeves.iNumHits < peeves.iNumHitsToBeat; k++)
            {
                int c = _s.Sim.Tick - cast0;
                aimAway = c >= 210 && c < 340;
                if (c == 210) hitsBeforeAway = peeves.iNumHits;
                if (c == 340) hitsAfterAway = peeves.iNumHits;
                var target = peeves.Location + new Vector(0f, 0f, peeves.CollisionHeight * 0.3f);
                var rot = (target - ModernAim.Pivot(h.Location, h.ViewRotation.Yaw, h.ModernShoulder)).Rotation();
                if (aimAway) rot.Yaw += 16384;
                rot.Roll = 0;
                h.Cam.rCurrRotation = rot; h.Cam.rDestRotation = rot; h.ViewRotation = rot;
                _s.Runner.StepOnce();
                if (k % 3 == 0) yield return null;
                if (!lockedShot && h.SpellCursor != null && h.SpellCursor.aCurrentTarget == peeves)
                {
                    lockedShot = true;
                    yield return Settle();
                    Shot("l69_crosshair_on_peeves");
                }
                if (aimAway && c == 300) { yield return Settle(); Shot("l69_aimed_away"); }
            }
            cast0 = -1;
            Note($"hits {peeves.iNumHits}/{peeves.iNumHitsToBeat}; aimed away: {hitsBeforeAway} -> {hitsAfterAway}");
            Assert.That(peeves.iNumHits, Is.EqualTo(peeves.iNumHitsToBeat), "aimed Skurge casts beat Peeves");
            Assert.That(hitsAfterAway, Is.EqualTo(hitsBeforeAway), "aimed away, no hit (no auto-aim)");

            // L70: the bar, CutScene17, his removal, the music.
            yield return Step(3);
            yield return Settle();
            var hud = _s.Hud?.FrameOf(0);
            bool barDrawn = hud != null && hud.Items.Any(i => i.Texture != null && i.Texture.Contains("EnemyHealth"));
            Note($"after the defeat: manager {(h.myHUD as HPHud)?.managerEnemyHealth?.GetStateName()}, bar drawn {barDrawn}");
            Shot("l70_defeated_no_bar");
            Assert.That((h.myHUD as HPHud)?.managerEnemyHealth, Is.Null, "the bar's manager ended (EnemyHealthManager.End)");
            Assert.That(barDrawn, Is.False, "no boss bar drawn");
            var cut17 = (CutScene)w.FindActor("CutScene17");
            bool midShot = false;
            guard = 0;
            while (guard < 900 && (cut17.bPlaying || guard < 30))
            {
                yield return Step(10);
                guard += 10;
                if (!midShot && !peeves.bDeleteMe && peeves.IsInState("stateMovingToLoc") && guard > 90) { midShot = true; yield return Settle(); Shot("l70_peeves_flies_off"); }
            }
            yield return Settle();
            bool drawn = _s.Presenter.VisualOf(peeves.ActorId) is GameObject g && g.activeInHierarchy;
            Note($"CutScene17 over after {guard} ticks: peeves deleted {peeves.bDeleteMe}, visual drawn {drawn}");
            Shot("l70_after_exit_scene");
            Assert.That(peeves.bDeleteMe, "Peeves removed (HPawn.stateDestroy)");
            Assert.That(drawn, Is.False, "Peeves no longer drawn");
            var music = _s.Hp2Music;
            Note("music before leaving: " + string.Join(" | ", music?.Log.Skip(Math.Max(0, (music?.Log.Count ?? 0) - 6)) ?? Enumerable.Empty<string>()));
            // Out through the opened bars: NewMusicTrigger1 (FadeOutAllSongs) fades his song, as in the original.
            var nmt = w.FindActor("NewMusicTrigger1");
            int logBefore = music?.Log.Count ?? 0;
            Place(h, new Vector(nmt.Location.X, nmt.Location.Y - 200f, nmt.Location.Z + 10f), 16384);
            h.Cam.rCurrRotation = new Rotator(0, 16384, 0); h.Cam.rDestRotation = h.Cam.rCurrRotation; h.ViewRotation = h.Cam.rCurrRotation;
            _input = t => new PlayerInputFrame { aForward = 1f, Buttons = PlayerButtons.ModernControls };
            yield return Step(90);
            _input = t => new PlayerInputFrame { Buttons = PlayerButtons.ModernControls };
            yield return Step(150);
            yield return Settle();
            var after = music?.Log.Skip(logBefore).ToList() ?? new List<string>();
            Note("music walking out: " + string.Join(" | ", after));
            Shot("l70_walked_out");
            Assert.That(after.Any(l => l.Contains("stop #0")), "his song fades at NewMusicTrigger1");
            Assert.That(_errors, Is.Empty, string.Join(" | ", _errors.Take(5)));
        }
    }
}
