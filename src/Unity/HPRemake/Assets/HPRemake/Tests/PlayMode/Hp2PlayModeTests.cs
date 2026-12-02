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
    /// The partly ported HP2 (Chamber of Secrets, PC) in Unity (owner 2026-11-13: "the partial HP2 playable"): a level
    /// started as the launcher's level select starts it (Hp2Simulation story values), played with scripted input,
    /// screenshots and a log to work\logs\unity\hp2_unity\. Needs the HP2 install (work\hp2\install).
    ///   Unity -batchmode -projectPath work\nb\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2PlayMode
    /// </summary>
    public sealed class Hp2PlayModeTests
    {
        const int W = 1280, H = 720;

        static string OutDir(string name)
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp2_unity", name);
            Directory.CreateDirectory(d);
            foreach (var f in Directory.GetFiles(d, "*.png")) File.Delete(f);
            return d;
        }

        static Actor Find(World w, string name) => w.Actors.FirstOrDefault(a => a != null && !a.bDeleteMe && !a.ObjectName.IsNone && string.Equals(a.ObjectName.Text, name, StringComparison.OrdinalIgnoreCase));

        static void Teleport(Pawn h, float x, float y, float z, int yaw)
        {
            h.XLevel.FarMoveActor(h, new HP.Sim.Vector(x, y, z));
            var r = new Rotator(0, yaw, 0);
            h.Rotation = r; h.DesiredRotation = r;
            if (h is PlayerPawn pp) pp.ViewRotation = r;
            h.Velocity = HP.Sim.Vector.Zero; h.Acceleration = HP.Sim.Vector.Zero;
        }

        sealed class Run
        {
            public GameSession S;
            public GameUi Ui;
            public string Dir;
            public readonly StringBuilder Log = new StringBuilder();
            public readonly List<string> Errors = new List<string>();
            public Func<int, int, PlayerInputFrame?> Input;
            public Hp2Simulation Sim => S.Hp2Sim;
            public harry Harry(int slot = 0) => Sim?.Host.PawnOf(slot) as harry;

            public void Shot(string name)
            {
                var png = S.CapturePng(Ui.UiTexture);
                File.WriteAllBytes(Path.Combine(Dir, $"{name}_t{S.Sim.Tick}.png"), png);
                Note($"shot {name}");
            }

            public void Note(string what)
            {
                var h = Harry();
                var hud = Sim != null ? Sim.ReadHud(0) : default;
                Log.AppendLine($"{S.Sim.Tick},{S.Options.Map},{what},{(h != null ? $"{h.Location.X:0},{h.Location.Y:0},{h.Location.Z:0}" : "-,-,-")},{h?.GetStateName()},{h?.AnimSequence}," +
                               $"health {hud.Health}/{hud.MaxHealth} beans {hud.Beans} score {hud.ChallengeScore} stars {hud.Stars}/{hud.MaxStars} gryff {hud.Gryffindor},cut {Sim?.InCutScene(0)},sub {Sim?.ReadSubtitle(0)},step {Sim?.LastStepMs:0.0}ms");
            }
        }

        IEnumerator Start(Run r, string map, int players)
        {
            if (GameContentSource.SharedHp2 == null) { Assert.Ignore("HP2 install (work\\hp2\\install) not present"); yield break; }
            TempSettings();
            Application.logMessageReceived += (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) r.Errors.Add(msg); };
            var pads = new List<Gamepad>();
            for (int i = 0; i < players; i++) pads.Add(InputSystem.AddDevice<Gamepad>($"hp2test{i}"));
            var opt = new SessionOptions
            {
                Map = map, Game = Unreal.Formats.Core.GameId.HP2, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = W, CaptureHeight = H,
                JoinGamepads = pads.ToArray(), MaxLocalPlayers = players, ReservedLocalPlayers = players,
                ScriptedInput = (tick, slot) => r.Input != null ? r.Input(tick, slot) : PlayerInputFrame.Neutral,
            };
            r.S = GameSession.Create(opt);
            Assert.That(r.S.Hp2Sim, Is.Not.Null, r.S.Message);
            Assert.That(r.S.Level, Is.Not.Null, "level built");
            r.S.Runner.AutoRun = false;
            r.S.AutoSaves = false;
            r.Ui = GameUi.Create(null, true, W, H);
            r.Ui.DebugOverlay = false;
            r.Ui.AttachSession(r.S);
            yield return Frames(3);
            Debug.Log($"[HP2 test] {map} {players}p: level actors {r.S.Level.Actors.Count}, sim actors {r.Sim.World.Actors.Count}");
        }

        /// <summary>Steps <paramref name="ticks"/> ticks (a few per rendered frame), shots at the given offsets.</summary>
        static IEnumerator Play(Run r, int ticks, int[] shotsAt, string beat, Action<int> each = null)
        {
            int start = r.S.Sim.Tick;
            var shots = new HashSet<int>(shotsAt ?? Array.Empty<int>());
            for (int k = 0; k < ticks; k++)
            {
                string map = r.S.Options.Map;
                r.S.Runner.StepOnce();
                each?.Invoke(k);
                if (r.S.Options.Map != map) { r.Note($"travel {map}->{r.S.Options.Map}"); yield return Frames(2); }
                if (shots.Contains(k)) { r.S.Runner.ResetInterpolation(); yield return Frames(2); r.Shot($"{beat}_{k}"); }
                else if (k % 4 == 0) yield return null;
                if (k % 300 == 0) r.Note(beat);
            }
        }

        /// <summary>Automation input (as GameApp -autoinput): run forward while turning, jump every 2 s, cast every 3 s.</summary>
        static PlayerInputFrame? AutoInput(int tick, int slot)
        {
            int t = tick + 37 * slot;
            var f = new PlayerInputFrame { aForward = 1f, aTurn = 0.25f - 0.2f * slot };
            if (t % 120 < 6) { f.Buttons |= PlayerButtons.Jump; if (t % 120 == 0) f.Pressed |= PlayerButtons.Jump; }
            if (t % 180 >= 90 && t % 180 < 130) { f.Buttons |= PlayerButtons.AltFire; if (t % 180 == 90) f.Pressed |= PlayerButtons.AltFire; f.aForward = 0f; }
            return f;
        }

        void Finish(Run r)
        {
            File.WriteAllText(Path.Combine(r.Dir, "log.csv"), "tick,map,what,x,y,z,state,anim,hud,cut,subtitle,step\n" + r.Log);
            if (r.Sim != null)
                File.WriteAllLines(Path.Combine(r.Dir, "unported.txt"), HP.Game.HP2.Unported.Calls().Select(kv => $"{kv.Key} {kv.Value}"));
            if (r.Ui != null) UnityEngine.Object.Destroy(r.Ui.gameObject);
            if (r.S != null) UnityEngine.Object.Destroy(r.S.gameObject);
            foreach (var d in InputSystem.devices.Where(d => d.name.StartsWith("hp2test")).ToList()) InputSystem.RemoveDevice(d);
            DestroySettings();
        }

        /// <summary>
        /// Ch1Rictusempra (the first spell challenge) from our level select, single player: the level music streams
        /// (NewMusicTrigger → StreamMusic → Music\*.ogg playing, muted), then golden ch1_crab's input (H25CreatureTests;
        /// tick t = recorded frame − 41): the walk to the pit edge, AltFire with the camera on firecrabSmall25 (stands in for
        /// the recorded mouse aim) → Rictusempra cast on release with its particles drawn (Rictusempra_fly through HP.Fx),
        /// the crab's stateHitBySpell. No exceptions.
        /// </summary>
        [UnityTest, Timeout(3600000)]
        public IEnumerator Hp2PlayMode_Ch1Rictusempra_SpellAndMusic()
        {
            var r = new Run { Dir = OutDir("ch1rictusempra_spell") };
            yield return Start(r, "Ch1Rictusempra", 1);
            int castTick = -1, hitTick = -1, flyFx = 0, maxParticles = 0, maxSystems = 0;
            var fxSeen = new HashSet<string>();
            Actor crab = null;
            r.Input = (t, s) =>
            {
                if (s != 0) return PlayerInputFrame.Neutral;
                var f = new PlayerInputFrame { aForward = (t >= 2459 && t < 2619) || (t >= 4229 && t < 4349) ? 1f : 0f };
                if (t >= 4379 && t < 4429) { f.Buttons = PlayerButtons.AltFire; if (t == 4379) f.Pressed = PlayerButtons.AltFire; }
                return f;
            };
            var particles = r.S.Particles;
            yield return Play(r, 4560, new[] { 600, 4400, 4425, 4436, 4442, 4450, 4470, 4492, 4500 }, "crab", k =>
            {
                int tick = r.S.Sim.Tick;
                var hh = r.Harry();
                if (hh == null) return;
                crab ??= Find(r.Sim.World, "firecrabSmall25");
                if (crab != null && !crab.bDeleteMe && hh.Cam != null && tick >= 4379 && tick <= 4429)
                {
                    var d = (crab.Location + new HP.Sim.Vector(0f, 0f, crab.CollisionHeight * 0.5f) - hh.Cam.Location).Rotation();
                    int cy = hh.Cam.rCurrRotation.Yaw; d.Yaw = cy + (short)(d.Yaw - cy); hh.Cam.rDestRotation = d;
                }
                if (castTick < 0 && r.Sim.World.AllActors<spellRictusempra>().Any()) castTick = tick;
                if (hitTick < 0 && crab != null && !crab.bDeleteMe && crab.IsInState("stateHitBySpell")) hitTick = tick;
                if (tick >= 4370)
                {
                    flyFx = Math.Max(flyFx, r.Sim.CountParticleFX("Rictusempra_fly"));
                    foreach (var a in r.Sim.World.Actors) if (a is HP.Game.HP2.Engine.ParticleFX fx && !fx.bDeleteMe && fx.bEmit) fxSeen.Add(fx.ClassName);
                    if (particles != null) { maxParticles = Math.Max(maxParticles, particles.LiveParticles); maxSystems = Math.Max(maxSystems, particles.LiveSystems); }
                }
            });
            var music = r.S.Hp2Music;
            yield return Until(() => music != null && music.Playing.Count > 0, 20f);
            string musicLog = music != null ? string.Join(" | ", music.Log) : "no music player";
            string playing = music != null ? string.Join(",", music.Playing) : "";
            r.Note($"cast {castTick} hit {hitTick} crab {crab?.GetStateName()}; Rictusempra_fly {flyFx}; emitting FX {string.Join(",", fxSeen)}; drawn systems {maxSystems} particles {maxParticles}; music [{musicLog}] playing [{playing}]");
            Debug.Log($"[HP2 test] spell+music: cast {castTick}, hit {hitTick}, Rictusempra_fly {flyFx}, FX {string.Join(",", fxSeen)}, drawn systems {maxSystems} particles {maxParticles}; music {musicLog}; playing {playing}; step errors {r.Sim.StepErrors}");
            int errs = r.Sim.StepErrors;
            Finish(r);
            Assert.That(castTick, Is.GreaterThan(0), "Rictusempra cast (spellRictusempra spawned)");
            Assert.That(hitTick, Is.GreaterThan(0), "the fire crab reacts to Rictusempra (stateHitBySpell)");
            Assert.That(flyFx, Is.GreaterThan(0), "the spell's Rictusempra_fly particles exist while it flies");
            Assert.That(maxParticles, Is.GreaterThan(0), "particles drawn (HP.Fx through ParticlePresenter)");
            Assert.That(playing, Is.Not.Empty, "the level's music is playing (muted): " + musicLog);
            Assert.That(errs, Is.EqualTo(0), "no tick exceptions");
            Assert.That(r.Errors, Is.Empty, "no errors logged: " + string.Join(" | ", r.Errors.Take(5)));
        }
    }
}
