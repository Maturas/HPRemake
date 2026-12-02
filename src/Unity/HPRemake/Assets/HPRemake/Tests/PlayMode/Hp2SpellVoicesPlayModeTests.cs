using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HP.Game.HP1.HPBase;
using HPRemake.Content;
using HPRemake.Game;
using HPRemake.Simulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using static HPRemake.Tests.GameTestUtil;
using SimEventSim = HP.Sim.SimEvent;

namespace HPRemake.Tests
{
    /// <summary>
    /// Not the original (option "HP2 spell voice lines" in HP1, owner 2026-11-19; docs/specs/hp2-models-in-hp1.md §11):
    /// Lev_Tut1 with the option on — HP1's own spell classes say their incantation (PlayIncantateSound, as baseWand.CastSpell
    /// calls it), the events go through the session's SimAudio, and the clip chosen is checked by name, channel and source
    /// package. **Muted**: the test asserts on the selected clip, never by ear (the assembly's AudioMute set-up and -mute).
    /// Evidence: work\logs\unity\hp1voices\hp1voices.log. Needs HP1 and the HP2 install.
    ///   Unity -batchmode -mute -projectPath &lt;worktree&gt;\src\Unity\HPRemake -runTests -testPlatform PlayMode -testFilter Hp2SpellVoices
    /// </summary>
    public sealed class Hp2SpellVoicesPlayModeTests
    {
        readonly List<UnityEngine.Object> _cleanup = new List<UnityEngine.Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        readonly StringBuilder _log = new StringBuilder();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            _log.Clear();
        }

        static string Dir()
        {
            var hp1 = GameContentSource.FindHp1Root();
            string repo = hp1 != null ? Path.GetDirectoryName(Path.GetFullPath(hp1)) : Directory.GetCurrentDirectory();
            string d = Path.Combine(repo, "work", "logs", "unity", "hp1voices");
            Directory.CreateDirectory(d);
            return d;
        }

        void Note(string s) { _log.AppendLine(s); Debug.Log("[Hp1Voices] " + s); }

        /// <summary>HP.Sim event → presentation event (as HPSimulation.Convert).</summary>
        static SimEvent Convert(int tick, in SimEventSim e) => new SimEvent
        {
            Tick = tick, ActorId = e.Source?.ActorId ?? 0, Type = e.Kind.ToString(), Data = e.Asset,
            X = e.Location.X, Y = e.Location.Y, Z = e.Location.Z, A = e.A, B = e.B, C = e.C,
            Volume = e.A, Pitch = e.B, Radius = e.C, Slot = e.Slot, SoundId = e.Id, Duration = e.Duration, NoOverride = e.NoOverride,
            SourcePlayer = -1,
        };

        /// <summary>
        /// One incantation: the spell class spawned by Harry's wand (its Owner chain leads to Harry, as ProjectileFire's),
        /// PlayIncantateSound(sneak), its PlaySound fed to SimAudio. Returns (HP1 sound the simulation chose, the sound the
        /// mixer channel plays, the channel's actor, its slot); nulls when the take plays nothing (SPELLLEV's Rand(7) = 4).
        /// </summary>
        static (string hp1, string played, int actor, int slot, int spellId) Cast(GameSession s, Type cls, bool sneak)
        {
            var w = s.HPSim.World;
            var h = s.HPSim.Host.PawnOf(0);
            var owner = h.Weapon ?? (HP.Sim.Engine.Actor)h;
            var spell = (baseSpell)w.SpawnActor(cls, owner, HP.Sim.Name.None, h.Location + new HP.Sim.Vector(0, 0, 100), default, h);
            Assert.That(spell, Is.Not.Null, cls.Name);
            int n0 = w.Events.Count;
            spell.PlayIncantateSound(sneak);
            var evs = w.Events.Skip(n0).Where(e => e.Kind == HP.Sim.SimEventKind.PlaySound).Select(e => Convert(s.Sim.Tick, e)).ToList();
            w.Events.RemoveRange(n0, w.Events.Count - n0);
            int id = spell.ActorId;
            string hp1 = evs.Count > 0 ? evs[0].Data : null;
            string played = null; int actor = 0, slot = -1;
            if (evs.Count > 0)
            {
                s.Audio.Mixer.StopAll();
                s.Audio.OnTick(evs);
                foreach (var c in s.Audio.Mixer.Channels)
                    if (c.Active && c.Sound != null) { played = c.Sound; actor = c.ActorId; slot = (c.Id >> 1) & 7; break; }
            }
            spell.Destroy();
            return (hp1, played, actor, slot, id);
        }

        [UnityTest, Timeout(1800000)]
        public IEnumerator Lev_Tut1_SharedSpellsSayHp2Lines_Hp1OnlyKeepHp1()
        {
            if (GameContentSource.Shared == null || GameContentSource.SharedHp2 == null) { Assert.Ignore("HP1 data or the HP2 install not present"); yield break; }
            var settings = TempSettings();
            Assert.That(settings.Current.Hp1Pc.Hp2SpellVoices, Is.False, "the option is off by default");
            settings.Set(c => { c.Hp1Pc.Hp2SpellVoices = true; c.Hp1Pc.Hp2CharacterModels = true; });
            var errors = new List<string>();
            Application.LogCallback onLog = (msg, st, type) => { if (type == LogType.Exception || type == LogType.Error) errors.Add(msg); };
            Application.logMessageReceived += onLog;
            try
            {
                var pad = InputSystem.AddDevice<Gamepad>("hp1voices0");
                _devices.Add(pad);
                var s = GameSession.Create(new SessionOptions
                {
                    Map = "Lev_Tut1", Game = Unreal.Formats.Core.GameId.HP1, AutoJoinKeyboard = false, CaptureMode = true, CaptureWidth = 640, CaptureHeight = 360,
                    JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, ReservedLocalPlayers = 1,
                });
                _cleanup.Add(s);
                s.Runner.AutoRun = false;
                s.AutoSaves = false;
                Assert.That(s.HPSim, Is.Not.Null, s.Message);
                for (int i = 0; i < 10; i++) s.Runner.StepOnce();
                yield return Frames(3);
                Assert.That(s.Audio.Hp2VoiceContent, Is.SameAs(GameContentSource.SharedHp2), "the option hands SimAudio the HP2 install");
                Assert.That(AudioListener.volume, Is.EqualTo(0f), "muted run");
                int harry = s.HPSim.Host.PawnOf(0).ActorId;
                int k = 0;
                s.Audio.SpellVoiceRand = n => k++ % n;   // a/b/c in turn (HP2 itself draws Rand(3))

                // Let every HP2 line finish decoding (prefetched by the option).
                float t0 = Time.realtimeSinceStartup;
                while (Hp2SpellVoices.AllHp2Lines().Any(p => s.Audio.Clip(p) == null) && Time.realtimeSinceStartup - t0 < 60f) yield return null;

                // Shared spells: every spoken take → HP2's line for that spell, on Harry, SLOT_Talk, read from HP2's package.
                foreach (var sp in Hp2SpellVoices.Shared)
                {
                    var cls = sp.Hp1Class == "spellFlip" ? typeof(spellFlip) : sp.Hp1Class == "spellAloho" ? typeof(spellAloho) : typeof(spelllumas);
                    var hp1Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    var hp2Seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < 30; i++)
                    {
                        var r = Cast(s, cls, false);
                        Assert.That(r.hp1, Does.StartWith("HPSounds.Har_inc."), $"{sp.Name}: the simulation still picks HP1's take");
                        string want = $"{Hp2SpellVoices.Prefix}AllDialog.Int.PC_Hry_SpellCast_0{sp.Hp2Number}";
                        Assert.That(r.played, Does.StartWith(want), $"{sp.Name}: {r.hp1} → HP2 line");
                        Assert.That(r.actor, Is.EqualTo(harry), $"{sp.Name}: played on Harry (the caster), as HP2 plays it");
                        Assert.That(r.slot, Is.EqualTo(SimAudio.SlotTalk), $"{sp.Name}: SLOT_Talk");
                        hp1Seen.Add(r.hp1); hp2Seen.Add(r.played);
                    }
                    Note($"{sp.Name} ({sp.Hp1Class}): HP1 takes {string.Join(", ", hp1Seen)} → {string.Join(", ", hp2Seen)}");
                    Assert.That(hp2Seen.Count, Is.EqualTo(3), $"{sp.Name}: HP2's three takes");
                    foreach (var p in hp2Seen)
                    {
                        var a = s.Audio.Clip(p);
                        string key = p.Substring(Hp2SpellVoices.Prefix.Length);
                        Assert.That(a, Is.Not.Null, p);
                        Assert.That(a.Data.LipSync, Is.Not.Null.And.Not.Empty, p + ": HP2 lip-sync data");
                        Assert.That(GameContentSource.Shared.Audio.DecodeAsync(key).Result, Is.Null, key + " is not an HP1 sound (the clip comes from HP2's AllDialog)");
                        Assert.That(GameContentSource.SharedHp2.Audio.Get(key).Clip, Is.SameAs(a.Clip), key + ": HP2's clip");
                        Note($"  {p}: {a.Clip.length:0.00} s, {a.Data.LipSync.Length} lip-sync bytes, source HP2 AllDialog.uax");
                    }
                }

                // Whispered (sneaking) takes stay HP1's.
                foreach (var cls in new[] { typeof(spellFlip), typeof(spellAloho), typeof(spelllumas) })
                {
                    var r = Cast(s, cls, true);
                    Note($"{cls.Name} sneaking: {r.hp1} → {r.played}");
                    Assert.That(r.played, Is.EqualTo(r.hp1).And.Contains("_q"), cls.Name + " whispered take unchanged");
                }

                // HP1-only spells (no HP2 line): HP1's takes on the spell actor, unchanged.
                foreach (var cls in new[] { typeof(spellIncendio), typeof(SPELLLEV) })
                {
                    var seen = new HashSet<string>();
                    for (int i = 0; i < 20; i++)
                    {
                        var r = Cast(s, cls, false);
                        if (r.hp1 == null) continue;   // SPELLLEV's silent case 4
                        Assert.That(r.played, Is.EqualTo(r.hp1), $"{cls.Name}: HP1's take kept");
                        Assert.That(r.actor, Is.EqualTo(r.spellId), $"{cls.Name}: on the spell actor, as HP1");
                        seen.Add(r.played);
                    }
                    Note($"{cls.Name} (HP1 only): {string.Join(", ", seen)}");
                    Assert.That(seen, Is.Not.Empty);
                }

                // Lip sync (with the HP2-models option): Harry's HP2 mouth follows the HP2 line's own data.
                s.Audio.Mixer.StopAll();
                var fr = Cast(s, typeof(spellFlip), false);
                var mouths = new List<(int Owner, string Root, string Sequence, float Frame)>();
                float maxOpen = 0f;
                int drawn = 0;
                for (int i = 0; i < 40; i++)
                {
                    yield return null;
                    if (!s.Audio.Mixer.Channels.Any(c => c.Active && c.Sound == fr.played)) break;
                    mouths.Clear();
                    s.Audio.ReadMouths(mouths);
                    foreach (var m in mouths) if (m.Owner == harry && m.Sequence == "mouth_anim") maxOpen = Math.Max(maxOpen, m.Frame);
                    if (s.Presenter.MouthsDrawn > 0) drawn++;
                }
                Note($"lip sync: {fr.played} on Harry → mouth_anim up to {maxOpen:0.00}, mouth channel drawn {drawn} frames");
                Assert.That(maxOpen, Is.GreaterThan(0.1f), "Harry's mouth opens with the HP2 line");
                Assert.That(drawn, Is.GreaterThan(0), "the HP2 mouth channel is drawn");

                // Subtitles: neither game shows an incantation; the swapped line is not a dialogue line of the running game.
                var ids = new List<string>();
                s.Audio.PlayingDialogIds(ids);
                Assert.That(ids, Is.Empty, "no subtitle/speaker lookup for an incantation");

                // Option off: the simulation's HP1 sound, unchanged, on the spell actor.
                settings.Set(c => c.Hp1Pc.Hp2SpellVoices = false);
                s.Runner.StepOnce();
                yield return Frames(2);
                Assert.That(s.Audio.Hp2VoiceContent, Is.Null);
                for (int i = 0; i < 6; i++)
                {
                    var r = Cast(s, typeof(spellFlip), false);
                    Assert.That(r.played, Is.EqualTo(r.hp1), "option off: HP1's take");
                    Assert.That(r.actor, Is.EqualTo(r.spellId), "option off: on the spell actor");
                }
                Note("option off: Flipendo plays HP1's takes on the spell actor");
                s.Audio.Mixer.StopAll();
                Assert.That(errors, Is.Empty, string.Join(" | ", errors.Take(5)));
            }
            finally
            {
                Application.logMessageReceived -= onLog;
                File.WriteAllText(Path.Combine(Dir(), "hp1voices.log"), _log.ToString());
            }
        }
    }
}
