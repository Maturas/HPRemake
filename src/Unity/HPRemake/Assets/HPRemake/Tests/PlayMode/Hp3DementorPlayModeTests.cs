using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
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
    /// FB1210 D1/D2 (hp3dementors), muted, hidden batch editor: HP3_DementorBattle (GState085) past its opening scene, then
    /// rendered frame by frame at 144 frames a second (2.4 frames per 60 Hz tick, so the presenter's interpolation is
    /// exercised) while one Dementor approaches the hero, is frozen by a full Patronus (HandleFreezeSpell) and dies with the
    /// rest of its wave. Per rendered frame the Dementor's drawn pose (its bones), the presenter's animation source and the
    /// UE2 overlay channels drawn are logged; the pose must change from frame to frame in every phase (no freeze), the
    /// action channel's Hit must be drawn after the hit, and the Dementor sounds must reach the audio device ("started").
    /// Captures/log: work\logs\unity\hp3_unity\hp3dementors\.
    ///   Unity -batchmode -mute -projectPath src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp3Dementor
    /// </summary>
    public sealed class Hp3DementorPlayModeTests
    {
        const int W = 1280, H = 720;
        const double FrameDt = 1.0 / 144.0;

        sealed class Phase
        {
            public string Name;
            public int Frames, Visible, Changed, LongestStill, Still, Fading;
            public readonly HashSet<string> Sources = new HashSet<string>(), Channels = new HashSet<string>();
        }

        GameSession _s;
        GameUi _ui;
        string _dir;
        readonly StringBuilder _log = new StringBuilder();
        Vector4 _lastPose;
        bool _havePose;

        static Vector4 PoseSignature(UnrealAnimator an)
        {
            var sig = Vector4.zero;
            if (an?.Bones == null) return sig;
            for (int i = 0; i < an.Bones.Length; i++)
            {
                var b = an.Bones[i];
                if (b == null) continue;
                var q = b.localRotation;
                sig += new Vector4(q.x, q.y, q.z, q.w) * (1 + i % 7) + (Vector4)(b.localPosition * 0.01f);
            }
            return sig;
        }

        void Shot(string name)
        {
            var png = _s.CapturePng(_ui.UiTexture);
            File.WriteAllBytes(Path.Combine(_dir, $"{name}_t{_s.Sim.Tick}.png"), png);
            _log.AppendLine($"{_s.Sim.Tick},shot {name}");
        }

        /// <summary>One rendered frame: the runner advanced 1/144 s, the hero turned toward <paramref name="d"/>, the frame
        /// drawn; the Dementor's drawn pose compared with the last frame's.</summary>
        IEnumerator Frame(DementorBoss d, Phase p)
        {
            _s.Runner.Advance(FrameDt);
            yield return null;
            if (d == null || d.bDeleteMe) yield break;
            var an = _s.Presenter.AnimatorOf(d.ActorId);
            var smr = an != null ? an.SkinnedRenderer : null;
            bool visible = smr != null && smr.isVisible;
            var sig = PoseSignature(an);
            bool changed = _havePose && (sig - _lastPose).sqrMagnitude > 1e-12f;
            _lastPose = sig; _havePose = true;
            p.Frames++;
            if (an != null && an.CrossFading) p.Fading++;
            string src = _s.Presenter.AnimSource(d.ActorId) ?? "-";
            p.Sources.Add(src);
            _s.Presenter.Ue2ChannelsNow.TryGetValue(d.ActorId, out var chans);
            if (!string.IsNullOrEmpty(chans)) foreach (var c in chans.Split(' ')) p.Channels.Add(c.Split('@')[0]);
            if (visible)
            {
                p.Visible++;
                if (changed) { p.Changed++; p.Still = 0; }
                else p.LongestStill = Math.Max(p.LongestStill, ++p.Still);
            }
            _log.AppendLine(FormattableString.Invariant(
                $"{_s.Sim.Tick},{p.Name},{d.GetStateName()},{d.AnimSequence}@{d.AnimFrame:0.000},{an?.SequenceName}@{an?.Time:0.000},{src},{(visible ? 1 : 0)},{(changed ? 1 : 0)},{(an != null && an.CrossFading ? 1 : 0)},{chans}"));
        }

        void Turn(DementorBoss d)
        {
            // The hero (held by the manager: StateNoPawnMoveCanTurn) faces the Dementor, so the camera behind him sees it.
            var hc = Hp3Game.GetHeroController(_s.Hp3Sim.World);
            var hero = hc?.Pawn;
            if (hero == null || d == null || d.bDeleteMe) return;
            var r = (d.Location - hero.Location).Rotation();
            r.Pitch = 0; r.Roll = 0;
            hero.SetRotation(r);
            hc.SetRotation(r);
        }

        [UnityTest]
        public IEnumerator Hp3Dementor_BattleAnimationsAdvanceAndSoundsStart()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 install (HP3\\) not present"); yield break; }
            var hp3 = GameContentSource.FindHp3Root();
            _dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_unity", "hp3dementors");
            Directory.CreateDirectory(_dir);
            foreach (var f in Directory.GetFiles(_dir, "*.png")) File.Delete(f);
            TempSettings();
            var pad = InputSystem.AddDevice<Gamepad>("hp3dementorpad0");
            var opt = new SessionOptions
            {
                Map = "HP3_DementorBattle", Game = Unreal.Formats.Core.GameId.HP3, Hp3GameState = "GSTATE085", AutoJoinKeyboard = false,
                CaptureMode = true, CaptureWidth = W, CaptureHeight = H, JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                ScriptedInput = (tick, slot) => PlayerInputFrame.Neutral,
            };
            _s = GameSession.Create(opt);
            var phases = new List<Phase>();
            try
            {
                Assert.That(_s.Hp3Sim, Is.Not.Null, _s.Message);
                _s.Runner.AutoRun = false;
                _s.AutoSaves = false;
                _ui = GameUi.Create(null, true, W, H);
                _ui.DebugOverlay = false;
                _ui.AttachSession(_s);
                _s.Audio.EventLog = new List<string>();
                yield return Frames(3);
                var w = _s.Hp3Sim.World;

                // The opening scene (8710DemEncAIntroPARTTWO) and the first wave's entrance, fast.
                DementorBoss d = null;
                for (int k = 0, quiet = 0; k < 60 * 180 && d == null; k++)
                {
                    _s.Runner.StepOnce();
                    quiet = KWCutScene.Playing(w) == null ? quiet + 1 : 0;
                    if (quiet > 60)
                        d = w.Actors.OfType<DementorBoss>().Where(x => !x.bDeleteMe && x.IsInState("stateMoveTowards2"))
                            .OrderBy(x => (x.Location - Hp3Game.GetHeroController(w).Pawn.Location).Size2D()).FirstOrDefault();
                    if (k % 600 == 0) yield return null;
                }
                Assert.That(d, Is.Not.Null, "a Dementor of the first wave should be closing in");
                _log.AppendLine($"tick,phase,state,sim,drawn,source,visible,changed,fading,channels  (Dementor {d.ObjectName} tag {d.Tag})");

                var approach = new Phase { Name = "approach" }; phases.Add(approach);
                for (int i = 0; i < 144 * 2; i++) { Turn(d); yield return Frame(d, approach); }
                Shot("01_approach");

                // A main-channel tween (stateMoveTowards2 switching to Flee2 within ArmsUpAnimFarDistance, LoopAnim with a
                // tween; back to its idle loop with another): drawn as a blend from the last pose.
                var flee = new Phase { Name = "tween" }; phases.Add(flee);
                d.LoopAnim("Flee2", 1f, 1f);
                for (int i = 0; i < 144; i++) { Turn(d); yield return Frame(d, flee); }

                var hit = new Phase { Name = "hit" }; phases.Add(hit);
                d.HandleFreezeSpell();   // a full-charge Patronus (DementorBoss.OnHandleSpell, currentCIndex 2)
                for (int i = 0; i < 144 * 3; i++)
                {
                    Turn(d); yield return Frame(d, hit);
                    if (i == 144 / 2) Shot("02_hit");
                }
                Shot("03_hitswat");

                // The rest of the wave frozen: all frozen at once → they die (stateFrozen.TellAllDementorsToDie).
                var death = new Phase { Name = "death" }; phases.Add(death);
                foreach (var o in w.Actors.OfType<DementorBoss>().Where(x => !x.bDeleteMe && x.Tag == d.Tag && x != d && x.IsActive()).ToList()) o.HandleFreezeSpell();
                bool deathEffect = false;
                for (int i = 0; i < 144 * 8 && !d.bDeleteMe; i++)
                {
                    Turn(d); yield return Frame(d, death);
                    if (d.IsInState("stateDie") && death.Name == "death") { death.Name = "dying"; Shot("04_dying"); }
                }
                for (int i = 0; i < 20; i++)
                {
                    _s.Runner.Advance(FrameDt);
                    yield return null;
                    deathEffect |= w.Actors.OfType<DementorDeathEffect>().Any(e => !e.bDeleteMe);
                }
                Shot("05_dead");

                foreach (var p in phases)
                    _log.AppendLine($"PHASE {p.Name}: frames {p.Frames} visible {p.Visible} changed {p.Changed} longest still {p.LongestStill} cross-fading {p.Fading} sources [{string.Join(" ", p.Sources)}] channels [{string.Join(" ", p.Channels)}]");
                var dementorSounds = _s.Audio.EventLog.Where(l => l.Contains("dementor_") || l.Contains("obelisk_engage04") || l.Contains("mbom_page_death01")).ToList();
                foreach (var l in dementorSounds) _log.AppendLine("SOUND " + l);
                _log.AppendLine("MISSING " + string.Join(" ", _s.Audio.MissingClips));

                Assert.That(d.bDeleteMe, Is.True, "the frozen wave should die");
                Assert.That(deathEffect, Is.True, "stateDie spawns a DementorDeathEffect");
                foreach (var p in phases)
                {
                    Assert.That(p.Visible, Is.GreaterThan(p.Frames / 3), $"{p.Name}: the Dementor should be on screen");
                    Assert.That(p.Sources.All(s => s == "sim"), Is.True, $"{p.Name}: posed from the simulation's sequence ({string.Join(" ", p.Sources)})");
                    // 2.4 rendered frames per tick: a frame drawn twice or thrice in a row is a tick whose animation the presenter
                    // cannot interpolate (a sequence restarted at frame 0); a freeze is a run of many ticks.
                    Assert.That(p.LongestStill, Is.LessThan(6), $"{p.Name}: the drawn pose should change from frame to frame (longest still run {p.LongestStill})");
                }
                Assert.That(flee.Fading, Is.GreaterThan(60), "the tween is drawn as a blend from the last pose");
                Assert.That(hit.Channels.Contains("13:Hit"), Is.True, "the action channel's Hit is drawn after the freeze");
                Assert.That(dementorSounds.Any(l => l.Contains("dementor_explode01") && l.EndsWith("started")), Is.True, "the death explosion is played");
                Assert.That(dementorSounds.Any(l => l.Contains("obelisk_engage04") && l.EndsWith("started")), Is.True, "the freeze sound is played");
                Assert.That(_s.Audio.MissingClips.Any(c => c.IndexOf("dementor", StringComparison.OrdinalIgnoreCase) >= 0), Is.False, "every dementor sound loads");
            }
            finally
            {
                File.WriteAllText(Path.Combine(_dir, "hp3dementors.log"), _log.ToString());
                Debug.Log($"[HP3 dementors test]\n{string.Join("\n", _log.ToString().Split('\n').Where(l => l.StartsWith("PHASE") || l.StartsWith("SOUND") || l.StartsWith("MISSING")))}");
                if (_ui != null) UnityEngine.Object.Destroy(_ui.gameObject);
                if (_s != null) UnityEngine.Object.Destroy(_s.gameObject);
                InputSystem.RemoveDevice(pad);
                DestroySettings();
            }
        }
    }
}
