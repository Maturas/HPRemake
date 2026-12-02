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
    /// Owner feedback L30–L41 on HP2 (docs/milestones/H2.md "third round", fixes "L fixes, round 3"). Each test plays the
    /// level in the live session (GameSession → Hp2Simulation → presenter, HUD, audio mixer) with player input frames
    /// (AltFire held while the camera is pointed at the target, as a player aiming with the mouse). Evidence (logs +
    /// screenshots) in work\logs\unity\hp2_unity\l_fixes3\. Audio is checked by state (the mixer's event log), never heard.
    ///   Unity -batchmode -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2Feedback3
    /// </summary>
    public sealed class Hp2Feedback3PlayModeTests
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
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", "l_fixes3");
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
            public void Note(string s) { Log.AppendLine($"{S?.Sim?.Tick}: {s}"); Debug.Log("[L fixes 3] " + s); }
            public void Shot(string name) { File.WriteAllBytes(Path.Combine(Dir(), name + ".png"), S.CapturePng(Ui.UiTexture)); Note("shot " + name); }
        }

        IEnumerator Start(Run r, string map, bool story = true)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            var pad = InputSystem.AddDevice<Gamepad>("lfix3pad");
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

        /// <summary>Until Harry walks freely (the arrival scene over, no capture), at least <paramref name="minTick"/>.</summary>
        static IEnumerator Control(Run r, int minTick, int max = 5000)
        {
            int guard = 0;
            while (guard < max && (r.Harry == null || !r.Harry.IsInState("PlayerWalking") || r.Harry.bIsCaptured || r.S.Sim.Tick < minTick)) { yield return Step(r, 20); guard += 20; }
            r.Note($"control: harry {r.Harry?.GetStateName()} at {r.Harry?.Location}");
        }

        void Save(Run r, string name) => File.WriteAllText(Path.Combine(Dir(), name + ".log"), r.Log.ToString());

        static Actor Find(Run r, string name) => r.Sim.World.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && a.ObjectName.Text == name);

        static void Place(Pawn h, Vector at, Actor faceTo)
        {
            h.XLevel.FarMoveActor(h, at);
            var rot = new Rotator(0, faceTo != null ? (faceTo.Location - at).Rotation().Yaw : h.Rotation.Yaw, 0);
            h.Rotation = rot; h.DesiredRotation = rot;
            if (h is PlayerPawn pp) pp.ViewRotation = rot;
            h.Velocity = Vector.Zero; h.Acceleration = Vector.Zero;
        }

        sealed class CastLog
        {
            public string Locked, Sign;
            public bool SignShown, SignDrawn;
            public readonly List<string> Spells = new List<string>();
        }

        /// <summary>
        /// A player's cast: LeftMouse (AltFire) pressed 10 ticks in and held 50 ticks while the camera is pointed at the
        /// target (the mouse, as AimCameraAt), then released (the cast); <paramref name="after"/> more ticks.
        /// </summary>
        static IEnumerator Cast(Run r, Actor target, CastLog log, int after = 90, Action<int> each = null, string shotWhileLocked = null)
        {
            int c = r.S.Sim.Tick;
            r.Input = t => { int k = t - c; var f = new PlayerInputFrame(); if (k >= 10 && k < 60) { f.Buttons = PlayerButtons.AltFire; if (k == 10) f.Pressed = PlayerButtons.AltFire; } return f; };
            bool shot = false;
            yield return Step(r, 60, t =>
            {
                r.Sim.AimCameraAt(0, target.ObjectName.Text);
                var cur = r.Harry.SpellCursor;
                if (cur?.aCurrentTarget == target)
                {
                    log.Locked ??= (r.Harry.Weapon as baseWand)?.CurrentSpell?.Name;
                    log.Sign = cur.SpellGesture?.Texture.Path;
                    log.SignShown |= cur.SpellGesture != null && !cur.SpellGesture.bHidden;
                }
                each?.Invoke(t);
            });
            if (shotWhileLocked != null && !shot)
            {
                yield return Settle(r);
                var g = r.Harry.SpellCursor?.SpellGesture;
                if (g != null) log.SignDrawn = r.S.Presenter.VisualOf(g.ActorId) is GameObject go && go.activeInHierarchy;
                r.Shot(shotWhileLocked);
            }
            r.Input = null;
            yield return Step(r, after, t =>
            {
                foreach (var a in r.Sim.World.Actors) if (a is baseSpell s && !log.Spells.Contains(s.GetType().Name)) log.Spells.Add(s.GetType().Name);
                each?.Invoke(t);
            });
            r.Note($"cast at {target.ObjectName}: locked {log.Locked}, sign {log.Sign} shown {log.SignShown} drawn {log.SignDrawn}, spells {string.Join(",", log.Spells)}; target state {target.GetStateName()} deleted {target.bDeleteMe}");
        }

        static List<string> Voices(Run r, string contains) => r.S.Audio.EventLog.Where(x => x.Contains(contains)).ToList();

        /// <summary>
        /// Ch1Rictusempra (level-select story values): L30 Harry says the spell (PC_Hry_SpellCast_* starts in the mixer with
        /// the cast sound); L31 the spell sign is drawn while locked on (screenshot, the gesture sprite's visual active);
        /// L34 Flipendo tips a bronze cauldron (turnover, 'tipped', beans); L33 Rictusempra flips a fire crab (DoFlip, the
        /// flip animation drawn from the simulation), then Flipendo pushes the flipped crab.
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Ch1_VoiceSignCauldronCrab()
        {
            var r = new Run();
            yield return Start(r, "Ch1Rictusempra");
            yield return Control(r, 2300);
            // L34: the cauldron (placement found by the sim test Hp2Feedback3SimTests.L34).
            var cauldron = (bronzecauldron)Find(r, "bronzecauldron0");
            Place(r.Harry, new Vector(2243.45f, -2858.61f, 44f), cauldron);
            var lc = new CastLog();
            yield return Cast(r, cauldron, lc, 150);
            yield return Settle(r);
            r.Shot("l34_cauldron_tipped");
            int beans = r.Sim.World.Actors.Count(a => a is Jellybean && !a.bDeleteMe);
            r.Note($"cauldron: state {cauldron.GetStateName()} anim {cauldron.AnimSequence} beans in level {beans}; voices {string.Join(" | ", Voices(r, "PC_Hry_SpellCast"))}");
            // L31 + L30 + L33: the crab.
            var crab = (firecrabSmall)Find(r, "firecrabSmall0");
            Place(r.Harry, crab.Location + new Vector(0f, 250f, 40f), crab);
            var lr = new CastLog();
            string crabAnims = "";
            yield return Cast(r, crab, lr, 90, t => { var s = crab.AnimSequence.Text; if (!crabAnims.EndsWith(s + ";")) crabAnims += s + ";"; }, "l31_sign_locked_crab");
            yield return Settle(r);
            string crabSource = r.S.Presenter.AnimSource(crab.ActorId);
            r.Shot("l33_crab_flipped");
            r.Note($"crab after Rictusempra: state {crab.GetStateName()} vulnerable {crab.eVulnerableToSpell} anims {crabAnims} presenter anim source {crabSource}");
            var crabAt = crab.Location;
            var lf = new CastLog();
            yield return Cast(r, crab, lf, 90);
            yield return Settle(r);
            r.Shot("l33_crab_flipendo");
            r.Note($"crab after Flipendo: moved {(crab.Location - crabAt).Size():0.0} uu, state {crab.GetStateName()}");
            var voices = Voices(r, "PC_Hry_SpellCast");
            var casts = Voices(r, "Magic_sfx.cast_");
            r.Note($"voices {string.Join(" | ", voices)}; cast sounds {string.Join(" | ", casts)}");
            Save(r, "ch1_voice_sign_cauldron_crab");
            Assert.That(lc.Locked, Is.EqualTo("spellFlipendo"));
            Assert.That(cauldron.IsInState("turnover") && cauldron.AnimSequence.Text.Equals("tipped", StringComparison.OrdinalIgnoreCase), "L34: the cauldron tips over");
            Assert.That(lr.Locked, Is.EqualTo("spellRictusempra"));
            Assert.That(lr.SignShown && lr.Sign == "SpellShapes.SpellFX.RictusWet1", "L31: the Rictusempra sign shows while locked");
            Assert.That(lr.SignDrawn, "L31: the sign's sprite is drawn");
            Assert.That(voices.Any(x => x.Contains("PC_Hry_SpellCast_06") && x.EndsWith("started")), "L30: Harry says Rictusempra");
            Assert.That(voices.Any(x => x.Contains("PC_Hry_SpellCast_02") && x.EndsWith("started")), "L30: Harry says Flipendo");
            Assert.That(casts.Any(x => x.Contains("cast_Rictusempra") && x.EndsWith("started")), "L30: the cast sound");
            Assert.That(crabAnims, Does.Contain("flip2back").IgnoreCase, "L33: the crab flips");
            Assert.That(lf.Locked, Is.EqualTo("spellFlipendo"), "L33: a flipped crab takes Flipendo");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// Ch2Skurge: L37 Alohomora opens a chest (and a cigar box); L32 a Skurge-hit ectoplasm shrinks on screen (the
        /// presenter's drawn scale follows DrawScale); L39 the Flipendo swing bar turns (ElevatorMover9, the brush drawn
        /// rotated); L38 after Peeves' cut scene the boss fight runs (boss camera, health bar, Peeves patrols and throws,
        /// Harry's Skurge hits him).
        /// </summary>
        [UnityTest, Timeout(2400000)]
        public IEnumerator Ch2_ChestEctoSwingBarPeeves()
        {
            var r = new Run();
            yield return Start(r, "Ch2Skurge");
            yield return Control(r, 2300);
            // L37: a chest.
            var chest = (chestbronze)Find(r, "chestbronze1");
            Place(r.Harry, new Vector(1151.23f, 1238.39f, 44f), chest);
            var la = new CastLog();
            yield return Cast(r, chest, la, 200);
            yield return Settle(r);
            r.Shot("l37_chest_open");
            r.Note($"chest: opened {chest.bOpened} state {chest.GetStateName()} anim {chest.AnimSequence}; voices {string.Join(" | ", Voices(r, "PC_Hry_SpellCast_01"))}");
            // L37: the cigar box (Lives 2).
            var box = (GenericSpawner)Find(r, "CigarBoxSpawn0");
            var fwd = box.Rotation.Vector() * 110f;
            Place(r.Harry, box.Location + new Vector(fwd.X, fwd.Y, 30f), box);
            var lb = new CastLog();
            yield return Cast(r, box, lb, 120);
            r.Note($"cigar box: lives {box.Lives} state {box.GetStateName()}");
            // L32: the doorway ectoplasm EctoplasmaBIG8.
            var ecto = (Ectoplasma)Find(r, "EctoplasmaBIG8");
            Place(r.Harry, new Vector(0f, 700f, 812.5f), ecto);   // where golden ch2_ecto locks it (H26SkurgeTests)
            var le = new CastLog();
            var ratios = new List<float>();
            bool midShot = false;
            yield return Cast(r, ecto, le, 150, t =>
            {
                if (ecto.IsInState("stateHiding") && !ecto.bHidden)
                {
                    ratios.Add(r.S.Presenter.DrawnScaleRatio(ecto.ActorId));
                }
            });
            yield return Settle(r);
            r.Note($"ecto: state {ecto.GetStateName()} hidden {ecto.bHidden} DrawScale {ecto.DrawScale}; drawn scale ratios while shrinking {string.Join(",", ratios.Select(x => x.ToString("0.00")))}");
            if (!midShot) r.Shot("l32_ecto_after");
            // L39: the swing bar — a Flipendo spell touching spellTrigger1 (where Harry stands to hit it is not checked here).
            var trig = Find(r, "spellTrigger1");
            var bar = Find(r, "ElevatorMover9");
            int yaw0 = bar.Rotation.Yaw;
            var sp = r.Harry.Spawn(typeof(spellFlipendo), r.Harry, default, trig.Location, new Rotator(0, 0, 0));
            trig.Touch(sp);
            yield return Step(r, 420);
            yield return Settle(r);
            var barGo = r.S.Presenter.VisualOf(bar.ActorId);
            var brush = barGo != null ? barGo.transform.Find("Brush") : null;
            r.Note($"swing bar: yaw {yaw0} -> {bar.Rotation.Yaw}, drawn brush rotation {(brush != null ? brush.localRotation.eulerAngles.ToString() : "none")}, state {bar.GetStateName()}");
            Place(r.Harry, bar.Location + new Vector(0f, -300f, 60f), bar);
            yield return Step(r, 10);
            yield return Settle(r);
            r.Shot("l39_swing_bar_turned");
            // L38: Peeves.
            var peeves = (BossRailMove)Find(r, "BossRailMove0");
            var cut = Find(r, "CutScene11");
            Place(r.Harry, cut.Location, null);
            int guard = 0;
            while (guard < 1500 && r.Harry.BossTarget != peeves) { yield return Step(r, 20); guard += 20; }
            r.Note($"peeves: encounter {(r.Harry.BossTarget == peeves)} after {guard} ticks, state {peeves.GetStateName()}, cam {r.Harry.Cam.GetStateName()}");
            yield return Step(r, 90);
            yield return Settle(r);
            r.Shot("l38_peeves_fight");
            var hud = r.S.Hud?.FrameOf(0);
            r.Note($"hud manager {(r.Harry.myHUD as HPHud)?.managerEnemyHealth?.GetStateName()} enemy {(r.Harry.myHUD as HPHud)?.managerEnemyHealth?.Enemy?.ObjectName}; hud textures {string.Join(",", hud?.Items.Select(i => i.Texture).Where(t => t != null).Distinct().Take(20) ?? Enumerable.Empty<string>())}");
            bool bar1 = hud != null && hud.Items.Any(i => i.Texture != null && i.Texture.Contains("EnemyHealthPeeves"));
            var states = new HashSet<string>();
            int hits0 = peeves.iNumHits;
            var lp = new CastLog();
            for (int k = 0; k < 3 && peeves.iNumHits == hits0; k++)
                yield return Cast(r, peeves, lp, 120, t => states.Add(peeves.GetStateName().Text));
            yield return Settle(r);
            r.Shot("l38_peeves_hit");
            r.Note($"peeves: states {string.Join(",", states)}, hits {hits0} -> {peeves.iNumHits}, locked {lp.Locked}, health bar drawn {bar1}");
            Save(r, "ch2_chest_ecto_bar_peeves");
            Assert.That(la.Locked, Is.EqualTo("spellAlohomora"));
            Assert.That(chest.bOpened, "L37: the chest opens");
            Assert.That(box.Lives, Is.EqualTo(1), "L37: the cigar box opens");
            Assert.That(ratios.Count, Is.GreaterThan(3), "L32: the ectoplasm shrinks over several ticks");
            Assert.That(ratios.Any(x => x > 0.2f && x < 0.9f), "L32: drawn part-shrunk");
            Assert.That((bar.Rotation.Yaw - yaw0) & 0xffff, Is.EqualTo(32768), "L39: the swing bar turned half a circle");
            Assert.That(r.Harry.BossTarget, Is.EqualTo(peeves), "L38: the boss encounter started after the cut scene");
            Assert.That(bar1, "L38: Peeves' health bar");
            Assert.That(peeves.iNumHits, Is.GreaterThan(hits0), "L38: Harry's Skurge hits Peeves");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>
        /// L41: the Entrance Hall with the cheats' "learn every spell" (the owner's way to try them): Diffindo cuts a web.
        /// Then the new level-select entries Ch3Diffindo / Ch4Spongify load with Diffindo / Spongify known (story values).
        /// </summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Entryhall_DiffindoWithCheat()
        {
            var r = new Run();
            yield return Start(r, "Entryhall_hub");
            yield return Control(r, 300);
            r.Note(r.S.CheatAllSpells());
            var web = Find(r, "DiffindoWeb0");
            Place(r.Harry, new Vector(63.68f, -1901.69f, 44f), web);
            var ld = new CastLog();
            yield return Cast(r, web, ld, 120, null, "l41_diffindo_locked");
            yield return Settle(r);
            r.Shot("l41_web_cut");
            r.Note($"web cut {web.bDeleteMe}; voices {string.Join(" | ", Voices(r, "PC_Hry_SpellCast_05"))}");
            Save(r, "entryhall_diffindo");
            Assert.That(ld.Locked, Is.EqualTo("spellDiffindo"));
            Assert.That(web.bDeleteMe, "L41: Diffindo cuts the web");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>L41: Ch4Spongify from the level select — Spongify known; it enables a pad.</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Ch4_Spongify()
        {
            var r = new Run();
            yield return Start(r, "Ch4Spongify");
            yield return Control(r, 2300);
            bool knows = r.Harry.IsInSpellBook(ESpellType.SPELL_Spongify) && r.Harry.IsInSpellBook(ESpellType.SPELL_Diffindo);
            var pad = Find(r, "SpongifyPad0");
            r.Note($"spells Spongify/Diffindo {knows}; pad {pad?.GetStateName()} hidden {pad?.bHidden} at {pad?.Location}");
            var lsp = new CastLog();
            // Where golden ch4_pad casts from: the slope west of the pit, the camera pitched down at the pad.
            Place(r.Harry, new Vector(-1450f, 0f, -200f), pad);
            yield return Cast(r, pad, lsp, 120);
            yield return Settle(r);
            r.Shot("l41_spongify_pad");
            r.Note($"pad after the cast: {pad.GetStateName()}");
            Save(r, "ch4_spongify");
            Assert.That(knows, "the level select's story values know Spongify and Diffindo");
            Assert.That(lsp.Locked, Is.EqualTo("spellSpongify"));
            Assert.That(pad.GetStateName().Text, Does.StartWith("stateGoingToEnabled").Or.StartWith("stateEnabled"), "L41: Spongify enables the pad");
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>L40: a gnome thrown into a garden-wall hole (Despawner0; the vines in front cut) is swallowed (stateDied, then gone).</summary>
        [UnityTest, Timeout(1800000)]
        public IEnumerator Grounds_GnomeHole()
        {
            var r = new Run();
            yield return Start(r, "Grounds_hub");
            yield return Control(r, 1000);
            var hole = Find(r, "Despawner0");
            Find(r, "DiffindoVines3")?.Destroy();
            var g = r.Sim.World.Actors.OfType<GNOME>().First(x => !x.bDeleteMe);
            Place(r.Harry, hole.Location + new Vector(0f, -320f, 40f), hole);
            // The thrown gnome (hgame.GNOME stateBeingThrown, as harry's throw leaves it) flying into the hole.
            g.GotoState("stateBeingThrown");
            var from = hole.Location + new Vector(0f, -150f, 10f);
            g.SetLocation(from);
            g.SetPhysics(EPhysics.PHYS_Falling);
            g.Velocity = (hole.Location - from).SafeNormal() * 400f;
            bool despawned = false; string state = null;
            yield return Step(r, 12, t => despawned |= g.bDespawned);
            yield return Settle(r);
            r.Shot("l40_gnome_in_hole");
            yield return Step(r, 200, t => { despawned |= g.bDespawned; state = g.bDeleteMe ? "destroyed" : g.GetStateName().Text; });
            r.Note($"gnome {g.ObjectName}: despawned {despawned}, state {state}, drawn {(r.S.Presenter.VisualOf(g.ActorId) != null)}");
            Save(r, "grounds_gnome_hole");
            Assert.That(despawned, "L40: the hole marks the gnome despawned");
            Assert.That(state, Is.EqualTo("stateDied").Or.EqualTo("destroyed"));
            Assert.That(r.Errors, Is.Empty, string.Join(" | ", r.Errors.Take(5)));
        }

        /// <summary>L36: HP2's main page has no level list (Start Game, Options, Exit; our additions apart).</summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator MainPage_NoLevelList()
        {
            var r = new Run();
            yield return Start(r, "Ch1Rictusempra");
            yield return Step(r, 30);
            var host = Hp2MenuHost.Create(null, r.Ui);
            _cleanup.Add(host);
            Assert.That(host.OpenMain(1), "the main page opens");
            yield return Frames(4);
            var ids = host.ButtonIds;
            r.Note($"main page buttons: {string.Join(",", ids)}");
            r.Shot("l36_main_page");
            host.Close();
            Save(r, "l36_main_page");
            // Round-4 follow-up (L53): + Options and our labelled additions; still no level list.
            Assert.That(ids, Is.EquivalentTo(new[] { "newgame", "loadgame", "options", "exit", "remake-levels", "remake-online", "remake-settings", "remake-credits" }));
        }
    }
}
