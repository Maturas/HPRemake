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
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Unreal.Formats.Core;
using static HPRemake.Tests.GameTestUtil;

namespace HPRemake.Tests
{
    /// <summary>
    /// FB1210 HP3 co-op (coopfix1; docs/milestones/FB1210.md, docs/specs/coop-rules.md §8a/§12), muted, hidden batch editor:
    /// • C7: an online guest draws the beans the host's simulation spawns (static-mesh actors; actor-state v8 sends
    ///   their mesh).
    /// • C10: while one player controls a Draconifors bird, the others' views follow it (local split screen and an online
    ///   guest); the spectate action (V / right stick press) toggles back to the own view.
    /// • C6: the wizard cracker's sounds (throw, land, swell, the pulsing fuse, the explosion) start as often on an online
    ///   guest as on the host.
    /// Logs: work\logs\unity\hp3_unity\coopfix1\.
    /// </summary>
    public sealed class Hp3CoopFb1210PlayModeTests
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
        }

        void Note(string s)
        {
            _log.AppendLine(s);
            Debug.Log("[HP3 coopfix1] " + s);
        }

        void SaveLog(string name)
        {
            var hp3 = GameContentSource.FindHp3Root();
            if (hp3 == null) return;
            string dir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(hp3)), "work", "logs", "unity", "hp3_unity", "coopfix1");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, name + ".log"), _log.ToString());
        }

        Gamepad Pad(string name)
        {
            var p = InputSystem.AddDevice<Gamepad>(name);
            _devices.Add(p);
            return p;
        }

        GameSession Online(NetRole role, ushort port, string map, params Gamepad[] pads)
        {
            var s = GameSession.Create(new SessionOptions
            {
                Role = role, Port = port, Address = "127.0.0.1", Map = map, Game = GameId.HP3, CaptureMode = true,
                AutoJoinKeyboard = false, JoinGamepads = pads, MaxLocalPlayers = pads.Length, ReservedLocalPlayers = pads.Length,
            });
            _cleanup.Add(s);
            return s;
        }

        GameSession Local(string map, params Gamepad[] pads)
        {
            var s = GameSession.Create(new SessionOptions
            {
                Map = map, Game = GameId.HP3, AutoJoinKeyboard = false, CaptureMode = true,
                JoinGamepads = pads, MaxLocalPlayers = pads.Length, ReservedLocalPlayers = pads.Length,
                ScriptedInput = (tick, slot) => PlayerInputFrame.Neutral,
            });
            _cleanup.Add(s);
            return s;
        }

        /// <summary>Steps the host by hand until <paramref name="cond"/> (or <paramref name="seconds"/> of real time).</summary>
        static IEnumerator StepUntil(GameSession host, Func<bool> cond, float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!cond() && Time.realtimeSinceStartup < end)
            {
                host.Runner.StepOnce();
                yield return null;
            }
        }

        /// <summary>Every seated slot's controller has its hero (none held by a scene).</summary>
        static bool AllSeatsHavePawns(GameSession host)
        {
            var h = host.Hp3Sim.Host;
            for (int s = 0; s < HP.Sim.SimHost.MaxPlayers; s++)
                if (h.HasPlayer(s) && h.PlayerPawnOf(s) == null) return false;
            return h.PlayerPawnOf(0) != null;
        }

        /// <summary>Lets the level's opening scenes play out (skipped where they can be) until the lead hero is free.</summary>
        static IEnumerator PastTheOpening(GameSession host, float seconds = 120f)
        {
            var w = host.Hp3Sim.World;
            int quiet = 0;
            float end = Time.realtimeSinceStartup + seconds;
            while (quiet < 60 && Time.realtimeSinceStartup < end)
            {
                for (int k = 0; k < 4; k++) host.Runner.StepOnce();
                KWCutScene.GetLastTriggeredCutScene(w)?.ForceFinish();
                quiet = KWCutScene.Playing(w) == null && AllSeatsHavePawns(host) ? quiet + 4 : 0;
                yield return null;
            }
        }

        // ------------------------------------------------------------------------------------------------ C7

        [UnityTest, Timeout(600000)]
        public IEnumerator C7_OnlineGuestSeesTheBeans()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 data not present"); yield break; }
            TempSettings();
            using var bg = new BackgroundInputScope();
            ushort port = RandomPort();
            var host = Online(NetRole.Host, port, "HP3_Ch3Glacius", Pad("c7host"));
            Assert.That(host.Hp3Sim, Is.Not.Null, host.Message);
            host.Runner.AutoRun = false;
            yield return PastTheOpening(host);
            var guest = Online(NetRole.Client, port, "HP3_Ch3Glacius", Pad("c7guest"));
            yield return StepUntil(host, () => guest.Locals.Players.Count > 0 && guest.Locals.Players[0].Slot > 0 && guest.Remote != null && guest.Remote.Tick > 0, 120f);
            Assert.That(guest.Locals.Players[0].Slot, Is.GreaterThan(0), guest.Message);
            yield return PastTheOpening(host, 60f);
            var w = host.Hp3Sim.World;
            var lead = host.Hp3Sim.Host.PlayerPawnOf(0);
            var bean = w.SpawnActor(typeof(Jellybean), null, HP.Sim.Name.None, lead.Location + new HP.Sim.Vector(260f, 0f, 20f), lead.Rotation, null);
            Assert.That(bean, Is.Not.Null);
            Note($"bean {bean.ActorId} {bean.StaticMesh.Path} draw {bean.DrawType} at {bean.Location}");
            Renderer Drawn(GameSession s) => s.Presenter?.VisualOf(bean.ActorId)?.GetComponentsInChildren<Renderer>().FirstOrDefault(r => r.enabled);
            yield return StepUntil(host, () => bean.bDeleteMe || Drawn(host) != null && Drawn(guest) != null, 60f);
            Note($"host drawn {Drawn(host) != null}, guest drawn {Drawn(guest) != null}, guest pose mesh {(guest.Poses.TryGetPose(bean.ActorId, out var st) ? st.StaticMesh : "-")}");
            SaveLog("c7_beans");
            Assert.That(bean.bDeleteMe, Is.False, "the bean was taken before both drew it");
            Assert.That(Drawn(host), Is.Not.Null, "the host draws the bean");
            Assert.That(Drawn(guest), Is.Not.Null, "the guest draws the bean (FB1210 C7)");
        }

        // ------------------------------------------------------------------------------------------------ C10

        /// <summary>The partner in <paramref name="slot"/> casts Draconifors (the statue's spell hit) and flies the bird.</summary>
        static AviforPawn GiveBird(GameSession host, int slot)
        {
            var w = host.Hp3Sim.World;
            var statue = w.AllActors<DraconisForsStatue>().First(s => !s.bDeleteMe);
            var caster = (host.Hp3Sim.Host.ControllerOf(slot) as KWHeroController)?.Pawn;
            Assert.That(caster, Is.Not.Null, $"slot {slot} has no hero");
            statue.OnHandleSpell(null, statue.Location, caster);
            return (host.Hp3Sim.Host.ControllerOf(slot) as KWHeroController)?.Pawn as AviforPawn;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator C10_LocalSeatsFollowThePartnersBird()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 data not present"); yield break; }
            TempSettings();
            using var bg = new BackgroundInputScope();
            var pads = new[] { Pad("c10a"), Pad("c10b"), Pad("c10c") };
            var s = Local("HP3_Ch2Draconifors", pads);
            Assert.That(s.Hp3Sim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            yield return PastTheOpening(s);
            Assert.That(s.Locals.Players.Count, Is.EqualTo(3));
            Assert.That(s.CreatureSlot(), Is.EqualTo(-1));
            var bird = GiveBird(s, 1);
            Assert.That(bird, Is.Not.Null, "slot 1 flies the bird it cast (C11)");
            yield return StepUntil(s, () => false, 0.5f);
            yield return Frames(2);
            var seats = s.Locals.Players.ToDictionary(p => p.Slot);
            Note($"creature slot {s.CreatureSlot()}, follow 0→{seats[0].View.FollowSlot} 1→{seats[1].View.FollowSlot} 2→{seats[2].View.FollowSlot}");
            Assert.That(s.CreatureSlot(), Is.EqualTo(1));
            Assert.That(seats[0].View.FollowSlot, Is.EqualTo(1), "seat 1 follows the bird by default");
            Assert.That(seats[2].View.FollowSlot, Is.EqualTo(1), "seat 3 follows the bird by default");
            Assert.That(seats[1].View.FollowSlot, Is.EqualTo(-1), "the bird's player keeps his view");
            // Seat 3 presses the spectate toggle (right stick press): back to his own view; seat 1 still follows.
            int padOf2 = Array.IndexOf(pads, (Gamepad)seats[2].Devices[0]);
            yield return Tap(pads[padOf2], GamepadButton.RightStick);
            yield return Frames(2);
            Note($"after the toggle: follow 0→{seats[0].View.FollowSlot} 2→{seats[2].View.FollowSlot}");
            Assert.That(seats[2].View.FollowSlot, Is.EqualTo(-1), "the toggle gives seat 3 his own view");
            Assert.That(seats[0].View.FollowSlot, Is.EqualTo(1));
            // The bird given back: everyone sees his own view again, and the next creature is followed again.
            bird.EndPossess(true, null);
            yield return StepUntil(s, () => false, 0.3f);
            yield return Frames(2);
            Assert.That(s.CreatureSlot(), Is.EqualTo(-1));
            Assert.That(seats[0].View.FollowSlot, Is.EqualTo(-1));
            Assert.That(seats[2].CreatureOwnView, Is.False, "the own-view choice ends with the creature");
            SaveLog("c10_local");
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator C10_OnlineGuestFollowsTheHostsBird()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 data not present"); yield break; }
            TempSettings();
            using var bg = new BackgroundInputScope();
            ushort port = RandomPort();
            var host = Online(NetRole.Host, port, "HP3_Ch2Draconifors", Pad("c10host"));
            Assert.That(host.Hp3Sim, Is.Not.Null, host.Message);
            host.Runner.AutoRun = false;
            yield return PastTheOpening(host);
            var guestPad = Pad("c10guest");
            var guest = Online(NetRole.Client, port, "HP3_Ch2Draconifors", guestPad);
            yield return StepUntil(host, () => guest.Locals.Players.Count > 0 && guest.Locals.Players[0].Slot > 0 && guest.Remote != null && guest.Remote.Tick > 0, 120f);
            int g = guest.Locals.Players[0].Slot;
            Assert.That(g, Is.GreaterThan(0), guest.Message);
            yield return PastTheOpening(host, 60f);
            var bird = GiveBird(host, 0);
            Assert.That(bird, Is.Not.Null);
            yield return StepUntil(host, () => guest.Remote.Current.Hp3CreatureSlot == 0, 30f);
            yield return Frames(2);
            var seat = guest.Locals.Players[0];
            Note($"guest slot {g}: creature slot {guest.Remote.Current.Hp3CreatureSlot}, follow {guest.FollowSlotFor(g)}, view {seat.View.FollowSlot}");
            Assert.That(guest.Remote.Current.Hp3CreatureSlot, Is.EqualTo(0));
            Assert.That(seat.View.FollowSlot, Is.EqualTo(0), "the guest's view follows the host's bird");
            yield return Tap(guestPad, GamepadButton.RightStick);
            yield return StepUntil(host, () => false, 0.2f);
            Assert.That(seat.View.FollowSlot, Is.EqualTo(-1), "the guest's toggle gives him his own view");
            bird.EndPossess(true, null);
            yield return StepUntil(host, () => guest.Remote.Current.Hp3CreatureSlot == -1, 30f);
            yield return Frames(2);
            Assert.That(seat.View.FollowSlot, Is.EqualTo(-1));
            Assert.That(seat.CreatureOwnView, Is.False);
            SaveLog("c10_online");
        }

        // ------------------------------------------------------------------------------------------------ C6

        /// <summary>Counts audio source starts per sound containing <paramref name="match"/> (a new generation on a source).</summary>
        sealed class StartCounter
        {
            readonly GameSession _s;
            readonly string _match;
            int[] _gen;
            public readonly Dictionary<string, int> Starts = new Dictionary<string, int>();
            public StartCounter(GameSession s, string match) { _s = s; _match = match; }

            public void Sample()
            {
                var dev = _s.Audio?.Ue2;
                if (dev == null) return;
                _gen ??= dev.Sources.Select(x => x.Generation).ToArray();
                for (int i = 0; i < dev.Sources.Length; i++)
                {
                    var src = dev.Sources[i];
                    if (src.Generation == _gen[i]) continue;
                    _gen[i] = src.Generation;
                    if (src.Sound == null || src.Sound.IndexOf(_match, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    Starts[src.Sound] = Starts.TryGetValue(src.Sound, out int n) ? n + 1 : 1;
                }
            }

            public string Describe() => string.Join(", ", Starts.OrderBy(k => k.Key).Select(k => $"{k.Key.Split('.').Last()}×{k.Value}"));
        }

        [UnityTest, Timeout(900000)]
        public IEnumerator C6_OnlineGuestHearsTheCrackerAsTheHostDoes()
        {
            if (GameContentSource.SharedHp3 == null) { Assert.Ignore("HP3 data not present"); yield break; }
            TempSettings();
            using var bg = new BackgroundInputScope();
            ushort port = RandomPort();
            var host = Online(NetRole.Host, port, "HP3_Ch1CarpeRetractum", Pad("c6host"));
            Assert.That(host.Hp3Sim, Is.Not.Null, host.Message);
            host.Runner.AutoRun = false;
            yield return PastTheOpening(host);
            var guest = Online(NetRole.Client, port, "HP3_Ch1CarpeRetractum", Pad("c6guest"));
            yield return StepUntil(host, () => guest.Locals.Players.Count > 0 && guest.Locals.Players[0].Slot > 0 && guest.Remote != null && guest.Remote.Tick > 0, 120f);
            int g = guest.Locals.Players[0].Slot;
            yield return PastTheOpening(host, 60f);
            var w = host.Hp3Sim.World;
            var lead = host.Hp3Sim.Host.PlayerPawnOf(0);
            var partner = host.Hp3Sim.Host.PlayerPawnOf(g);
            Assert.That(lead, Is.Not.Null);
            Assert.That(partner, Is.Not.Null);
            // The guest stands beside the host: both listeners hear the same crackers.
            w.PlaceBeside(partner, lead, 0, new List<Actor> { lead }, requireFloor: true);
            yield return StepUntil(host, () => false, 0.5f);
            var hostCount = new StartCounter(host, "wizard_cracker");
            var guestCount = new StartCounter(guest, "wizard_cracker");
            host.Audio.EventLog = new List<string>();
            guest.Audio.EventLog = new List<string>();
            hostCount.Sample(); guestCount.Sample();
            var simSounds = new List<string>();
            // Three crackers "thrown by an imp" land 100 UU behind the host (the Carpe start faces a pit), swell, pulse on
            // their fuse and explode.
            for (int k = 0; k < 3; k++)
            {
                var at = lead.Location - lead.Rotation.Vector() * 100f + new HP.Sim.Vector(0f, 0f, 20f);
                var c = w.SpawnActor(typeof(WizardCracker), null, HP.Sim.Name.None, at, lead.Rotation, null) as WizardCracker;
                Assert.That(c, Is.Not.Null);
                c.bThrownByImp = true;
                c.SetCrackerParams(0f, 2.5f, 1f);
                c.SetPhysics(EPhysics.PHYS_Falling);
                c.OnEvent("thrown");
                float end = Time.realtimeSinceStartup + 90f;
                int ticks = 0;
                while ((!c.bDeleteMe || ticks < 90) && Time.realtimeSinceStartup < end && ticks < 60 * 12)
                {
                    for (int s = 0; s < 3; s++)
                    {
                        host.Runner.StepOnce();
                        ticks++;
                        foreach (var e in w.Events)
                            if (e.Source is WizardCracker && (e.Kind == HP.Sim.SimEventKind.PlaySound || e.Kind == HP.Sim.SimEventKind.StopSound))
                                simSounds.Add($"t{w.FrameCount} {e.Kind} {e.Asset}");
                    }
                    yield return null;
                    hostCount.Sample(); guestCount.Sample();
                    if (ticks % 60 < 3 && !c.bDeleteMe) Note($"  t{w.FrameCount} cracker at {c.Location} phys {c.Physics} ground {c.bOnGround} amb {c.AmbientSound.Path}");
                }
                Note($"cracker {k}: exploded {c.bDeleteMe} after {ticks} ticks; host {hostCount.Describe()}; guest {guestCount.Describe()}");
            }
            for (int k = 0; k < 60; k++) { yield return null; hostCount.Sample(); guestCount.Sample(); }
            Note($"host: {hostCount.Describe()}");
            Note($"guest: {guestCount.Describe()}");
            Note("sim cracker sounds:\n  " + string.Join("\n  ", simSounds));
            Note("host audio events:\n  " + string.Join("\n  ", host.Audio.EventLog.Where(l => l.IndexOf("cracker", StringComparison.OrdinalIgnoreCase) >= 0)));
            Note("guest audio events:\n  " + string.Join("\n  ", guest.Audio.EventLog.Where(l => l.IndexOf("cracker", StringComparison.OrdinalIgnoreCase) >= 0)));
            SaveLog("c6_cracker_sounds");
            Assert.That(hostCount.Starts.Keys.Any(k => k.IndexOf("pulse", StringComparison.OrdinalIgnoreCase) >= 0), Is.True, "the host hears the fuse pulse");
            Assert.That(guest.Audio.EventLog.Where(l => l.IndexOf("cracker", StringComparison.OrdinalIgnoreCase) >= 0),
                Is.EqualTo(host.Audio.EventLog.Where(l => l.IndexOf("cracker", StringComparison.OrdinalIgnoreCase) >= 0)), "the guest plays the cracker's sound events as the host does");
            foreach (var kv in guestCount.Starts)
            {
                hostCount.Starts.TryGetValue(kv.Key, out int h);
                Assert.That(kv.Value, Is.LessThanOrEqualTo(Math.Max(3, h * 2)), $"the guest restarts {kv.Key} {kv.Value} times (host {h})");
            }
        }
    }
}
