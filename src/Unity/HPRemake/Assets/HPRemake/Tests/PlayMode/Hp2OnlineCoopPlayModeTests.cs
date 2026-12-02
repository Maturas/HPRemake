using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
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
using Object = UnityEngine.Object;
using SimVector = HP.Sim.Vector;
using World = HP.Sim.World;

namespace HPRemake.Tests
{
    /// <summary>
    /// O2 (hp2net): HP2 online co-op over a real loopback link (two NGO peers in one process, muted, capture mode — no
    /// window, nothing takes focus). Each scenario walks the guest's own Harry with its pad on the host and checks that
    /// the guest's view of both Harrys matches the host's (docs/milestones/O2.md §2). Online co-op is not the original.
    /// </summary>
    public sealed class Hp2OnlineCoopPlayModeTests
    {
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();
        string _saveDir;
        BackgroundInputScope _input;

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            _input?.Dispose();
            _input = null;
            if (_saveDir != null && System.IO.Directory.Exists(_saveDir)) { try { System.IO.Directory.Delete(_saveDir, true); } catch (Exception) { } }
            _saveDir = null;
        }

        Gamepad Pad(string name)
        {
            var p = InputSystem.AddDevice<Gamepad>(name);
            _devices.Add(p);
            return p;
        }

        sealed class Peers
        {
            public GameSession Host;
            public Gamepad HostPad;
            // O2 round 2: one or two guests (machines); guest k holds slot k
            public readonly List<GameSession> Clients = new List<GameSession>();
            public readonly List<Gamepad> GuestPads = new List<Gamepad>();
            public GameSession Client => Clients[0];
            public Gamepad GuestPad => GuestPads[0];
            public int Players => 1 + Clients.Count;
            public World World => Host.Hp2Sim.World;
            public harry Lead => Host.Hp2Sim.Host.PawnOf(0) as harry;
            public harry Guest => Host.Hp2Sim.Host.PawnOf(1) as harry;
            public harry Slot(int s) => Host.Hp2Sim.Host.PawnOf(s) as harry;
        }

        static Dictionary<string, object> Travel(string gstate, string from) => new Dictionary<string, object> { ["CurrentGameState"] = gstate, ["PreviousLevelName"] = from };

        IEnumerator Start(string map, Peers into, Dictionary<string, object> travel = null, bool autoSaves = false, int guests = 1)
        {
            if (GameContentSource.SharedHp2 == null) Assert.Ignore("HP2 data not present");
            TempSettings().Set(x => x.CutSceneSkip = true);
            _input ??= new BackgroundInputScope();   // the pads count without editor focus (batch run)
            ushort port = RandomPort();
            into.HostPad = Pad("o2Host");
            for (int g = 0; g < guests; g++) into.GuestPads.Add(Pad("o2Guest" + (g + 1)));
            GameSession Create(NetRole role, Gamepad pad)
            {
                var s = GameSession.Create(new SessionOptions
                {
                    Role = role, Port = port, Address = "127.0.0.1", Map = map, Game = GameId.HP2, CaptureMode = true,
                    // one local player per machine: in one process the other machine's pad must not join this one
                    AutoJoinKeyboard = false, JoinGamepads = new[] { pad }, MaxLocalPlayers = 1, Hp2Travel = role == NetRole.Host ? travel : null,
                });
                _cleanup.Add(s);
                return s;
            }
            into.Host = Create(NetRole.Host, into.HostPad);
            Assert.That(into.Host.Hp2Sim, Is.Not.Null, into.Host.Message);
            into.Host.AutoSaves = autoSaves;
            if (autoSaves)
            {
                _saveDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hpremake_o2_{Guid.NewGuid():N}");
                into.Host.Saves = new SaveStore(_saveDir);
            }
            for (int g = 0; g < guests; g++)
            {
                int slot = g + 1;
                var c = Create(NetRole.Client, into.GuestPads[g]);
                into.Clients.Add(c);
                yield return Until(() => c.Locals.Players.Count > 0 && c.Locals.Players[0].Slot == slot && into.Host.Hp2Sim?.Host.PawnOf(slot) != null
                    && TryPose(c.ClientPoses, slot, out _), 60f);
                Assert.That(c.Locals.Players.Count > 0 ? c.Locals.Players[0].Slot : -1, Is.EqualTo(slot), c.Message);
                Assert.That(into.Slot(slot), Is.Not.Null, $"guest {slot}'s Harry on the host");
            }
        }

        static bool TryPose(IPoseSource src, int slot, out SimActorState state)
        {
            state = default;
            if (src == null) return false;
            var ids = new List<int>();
            src.CollectIds(ids);
            foreach (var id in ids)
                if (src.TryGetPose(id, out state) && state.PlayerSlot == slot) return true;
            return false;
        }

        /// <summary>Runs <paramref name="act"/> inside the host's next simulation tick (as the game's own code runs).</summary>
        static IEnumerator InTick(Peers p, Action<World> act)
        {
            bool done = false;
            var w = p.World;
            // the level loop keeps the callback for the rest of this tick's actors: run the action once
            w.TickTimer = (_, _) => { if (done) return; done = true; w.TickTimer = null; act(w); };
            yield return Until(() => done, 10f);
            Assert.That(done, "the host's tick ran");
        }

        /// <summary>
        /// Skips player 1's cut scenes as a player does (L12: the host pad's jump button presses HP2's own skip key while a
        /// scene holds player 1) until none has run for half a second.
        /// </summary>
        IEnumerator SkipCutScenes(Peers p, float seconds = 120f)
        {
            float end = Time.realtimeSinceStartup + seconds;
            int quiet = 0, frame = 0;
            while (Time.realtimeSinceStartup < end && quiet < 30)
            {
                var sim = p.Host.Hp2Sim;
                bool cut = sim != null && sim.InCutScene(0);
                quiet = cut ? 0 : quiet + 1;
                bool press = cut && (frame++ % 12) < 3;
                InputSystem.QueueStateEvent(p.HostPad, press ? new GamepadState().WithButton(GamepadButton.South) : default(GamepadState));
                yield return null;
            }
            InputSystem.QueueStateEvent(p.HostPad, default(GamepadState));
            yield return Frames(2);
        }

        /// <summary>
        /// The pawn of <paramref name="slot"/> walks under its own pad (the host's or the guest's, through the link) and the
        /// guest's view of it catches up with the host's position.
        /// </summary>
        static IEnumerator Walks(Peers p, int slot, string label)
        {
            var pad = slot == 0 ? p.HostPad : p.GuestPads[slot - 1];
            harry Pawn() => p.Host.Hp2Sim.Host.PawnOf(slot) as harry;
            yield return Until(() => Pawn() != null && Pawn().IsInState("PlayerWalking") && !p.Host.Hp2Sim.InCutScene(0) && !p.Host.Hp2Sim.World.InSoloSection, 30f);
            Assert.That(Pawn()?.GetStateName().ToString(), Is.EqualTo("PlayerWalking"), $"{label}: slot {slot} walking");
            var from = Pawn().Location;
            float moved = 0f;
            foreach (var stick in new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left })
            {
                // 150 simulation ticks per direction (the editor runs two sessions and their captures: slow frames)
                int tickEnd = p.Host.Sim.Tick + 150;
                float end = Time.realtimeSinceStartup + 30f;
                while (Time.realtimeSinceStartup < end && p.Host.Sim.Tick < tickEnd && moved < 60f)
                {
                    InputSystem.QueueStateEvent(pad, new GamepadState { leftStick = stick });
                    yield return null;
                    moved = (Pawn().Location - from).Size2D();
                }
                InputSystem.QueueStateEvent(pad, default(GamepadState));
                if (moved >= 60f) break;
            }
            yield return Frames(5);
            Assert.That(moved, Is.GreaterThanOrEqualTo(60f), $"{label}: slot {slot} moved {moved:0} uu from {from} (state {Pawn().GetStateName()}, tick {p.Host.Sim.Tick}, fps {1f / Mathf.Max(1e-4f, Time.smoothDeltaTime):0})");
            // each guest's view: its interpolated pose of this Harry reaches the host's position once the pad is released
            var errs = new List<string>();
            for (int g = 0; g < p.Clients.Count; g++)
            {
                var client = p.Clients[g];
                float err = float.MaxValue;
                float until = Time.realtimeSinceStartup + 6f;
                while (Time.realtimeSinceStartup < until)
                {
                    var at = Pawn().Location;
                    if (TryPose(client.ClientPoses, slot, out var s)) err = (new SimVector(s.X, s.Y, s.Z) - at).Size();
                    if (err < 20f) break;
                    yield return null;
                }
                Assert.That(err, Is.LessThan(20f), $"{label}: guest {g + 1}'s view of slot {slot} is {err:0} uu off the host's");
                Assert.That(client.ClientEpoch, Is.EqualTo(p.Host.NetEpoch), $"{label}: guest {g + 1}'s epoch");
                errs.Add(err.ToString("0.0"));
            }
            Debug.Log($"[O2] {label}: slot {slot} walked {moved:0} uu, guest views within {string.Join("/", errs)} uu, map {p.Host.Options.Map}/{string.Join("/", p.Clients.Select(c => c.Options.Map))}");
        }

        /// <summary>Logs the lesson's progress every 5 s until the level changes (diagnostics for slow editor frames).</summary>
        static IEnumerator LessonDiag(Peers p)
        {
            float end = Time.realtimeSinceStartup + 600f, next = 0f;
            while (Time.realtimeSinceStartup < end && string.Equals(p.Host.Options.Map, "Grandstaircase_hub", StringComparison.OrdinalIgnoreCase))
            {
                if (Time.realtimeSinceStartup >= next)
                {
                    next = Time.realtimeSinceStartup + 5f;
                    var t = p.World.FindActor("SpellLessonTrigger1");
                    Debug.Log($"[O2] lesson: tick {p.Host.Sim.Tick}, trigger {t?.GetStateName()}, harry {p.Lead?.GetStateName()}, solo {p.World.SoloSection}, cut {p.Host.Hp2Sim.InCutScene(0)}, fps {1f / Mathf.Max(1e-4f, Time.smoothDeltaTime):0}");
                }
                yield return null;
            }
        }

        /// <summary>Every guest's Harry, then player 1's, walks under its own pad (each guest's view checked).</summary>
        /// <summary>Every guest machine knows it spectates player 1's section (its own slot), and every guest's Harry on the host is a hidden spectator.</summary>
        static bool AllSpectating(Peers p)
        {
            for (int g = 0; g < p.Clients.Count; g++)
                if (!p.Clients[g].IsSpectating(g + 1) || !(p.Slot(g + 1) is harry h) || !h.bSoloSpectator || !h.bHidden) return false;
            return true;
        }

        static IEnumerator BothWalk(Peers p, string label)
        {
            for (int s = p.Players - 1; s >= 1; s--) yield return Walks(p, s, label);
            yield return Walks(p, 0, label);
        }

        static IEnumerator Arrived(Peers p, string map, float seconds)
        {
            yield return Until(() => string.Equals(p.Host.Options.Map, map, StringComparison.OrdinalIgnoreCase)
                && p.Clients.All(c => string.Equals(c.Options.Map, map, StringComparison.OrdinalIgnoreCase) && c.ClientEpoch == p.Host.NetEpoch)
                && p.Host.Hp2Sim?.Host.PawnOf(p.Players - 1) != null, seconds);
            Assert.That(p.Host.Options.Map, Is.EqualTo(map).IgnoreCase, $"host travel log {string.Join(", ", p.Host.TravelLog)}");
            for (int g = 0; g < p.Clients.Count; g++)
            {
                Assert.That(p.Clients[g].Options.Map, Is.EqualTo(map).IgnoreCase, $"guest {g + 1} followed");
                Assert.That(p.Clients[g].ClientEpoch, Is.EqualTo(p.Host.NetEpoch), $"guest {g + 1} is on the host's level epoch");
            }
        }

        /// <summary>
        /// Story chain online: Grandstaircase_hub (GSTATE020) → Snape's lesson trigger → the lesson (the guest spectates on
        /// both machines, one attempt) → its end scene → level transition to Ch1Rictusempra (the guest learnt the spell) →
        /// the arrival scene → both walk → the chapter's exit → hub travel back to a hub → both walk.
        /// </summary>
        [UnityTest, Timeout(1500000)]
        public IEnumerator LessonThenLevelTransitionThenHubTravel([Values(1, 2)] int guests)
        {
            var p = new Peers();
            yield return Start("Grandstaircase_hub", p, Travel("GSTATE020", "Entryhall_hub"), guests: guests);
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "Grandstaircase_hub");
            p.Host.Hp2Sim.LessonOneAttempt = true;
            yield return InTick(p, w => ((SpellLessonTrigger)w.FindActor("SpellLessonTrigger1")).Trigger(null, null));
            yield return Until(() => p.World.InSoloSection, 30f);
            Assert.That(p.World.InSoloSection, "the lesson is a player-1 section");
            yield return Until(() => AllSpectating(p), 10f);
            Assert.That(AllSpectating(p), "every guest spectates the lesson on its own machine");
            yield return LessonDiag(p);
            yield return Arrived(p, "Ch1Rictusempra", 600f);
            for (int s = 1; s < p.Players; s++)
                Assert.That(p.Slot(s).IsInSpellBook(ESpellType.SPELL_Rictusempra), $"guest {s} learnt the lesson's spell");
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "Ch1Rictusempra");
            string hub = null;
            yield return InTick(p, w =>
            {
                var exit = w.AllActors<TriggerChangeLevel>().First(t => t.IsInState("Waiting"));
                hub = exit.NewMapName;
                exit.ProcessTrigger();
            });
            yield return Arrived(p, Hp2LevelFlow.MapOfUrl(hub), 90f);
            yield return SkipCutScenes(p);
            yield return BothWalk(p, hub);
            Debug.Log($"[O2] travel log {string.Join(", ", p.Host.TravelLog)}");
        }

        /// <summary>
        /// Adv7 with a partner online (AD1: sneaking is co-op): the guest's Harry walks into the common room in the students'
        /// view, is caught, Snape's scene runs for the party, then both stand at the restart point and walk.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Adv7GuestCaughtRestartsTheParty([Values(1, 2)] int guests)
        {
            var p = new Peers();
            yield return Start("Adv7SlythComRoom", p, Travel("GSTATE120", "Entryhall_hub"), guests: guests);
            yield return SkipCutScenes(p);
            yield return Walks(p, 1, "Adv7 arrival");
            // back to Harry (as Hp2AdventuresPlayModeTests.Adv7_SneakCaughtAndReset): CutScene10 toggled and touched with the
            // party beside player 1 (its bump start waits for the party)
            yield return InTick(p, w =>
            {
                var lead = (harry)w.PlayerOf(0);
                var guest = (harry)w.PlayerOf(1);
                w.FarMoveActor(lead, new SimVector(-1327f, -10060f, -291f));
                lead.Rotation = lead.DesiredRotation = lead.ViewRotation = new HP.Sim.Rotator(0, 16384, 0);
                w.FarMoveActor(guest, lead.Location, false, true);   // on player 1's spot (no actor check): present for the party gate
                if (w.PlayerOf(2) is harry third) w.FarMoveActor(third, lead.Location, false, true);
                var back = (CutScene)w.FindActor("CutScene10");
                back.Trigger(lead, lead);
                back.Touch(lead);
                string Who(Actor a) => a is PlayerPawn pp ? $"{pp.ObjectName}#{pp.PlayerIndex} at {pp.Location} active={World.IsActivePartyMember(pp)}" : a?.ObjectName.ToString();
                Debug.Log($"[O2] Adv7 back: CutScene10 at {back.Location}, present={w.PartyPresent(back)}, held [{string.Join(",", w.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))}], players {string.Join("; ", w.Actors.OfType<PlayerPawn>().Select(Who))}");
            });
            yield return SkipCutScenes(p, 60f);
            yield return Until(() => Enumerable.Range(0, p.Players).All(s => !p.Slot(s).bIsGoyle), 30f);
            Assert.That(Enumerable.Range(0, p.Players).Any(s => p.Slot(s).bIsGoyle), Is.False,
                $"both Harrys are themselves again (lead Goyle {p.Lead.bIsGoyle} {p.Lead.GetStateName()}, guest Goyle {p.Guest.bIsGoyle}, CutScene10 {p.World.FindActor("CutScene10").GetStateName()}, held {string.Join(",", p.World.Level.CoopHeldGates.Where(g => g != null).Select(g => g.ObjectName))})");
            var snape = p.World.FindActor("CutScene17");
            bool caught = false, ran = false;
            yield return InTick(p, w =>
            {
                var g = (harry)w.PlayerOf(1);
                w.FarMoveActor(g, new SimVector(-1521f, -11263f, -410f));
                g.Rotation = g.DesiredRotation = g.ViewRotation = new HP.Sim.Rotator(0, 54536, 0);
            });
            float end = Time.realtimeSinceStartup + 90f;
            while (Time.realtimeSinceStartup < end && !(ran && snape.IsInState("Idle")))
            {
                foreach (var kid in p.World.AllActors<HChar>())
                    if (kid.GetStateName().ToString() == "CaughtHarry" && kid.SneakTarget == p.Guest) caught = true;
                if (snape.IsInState("Running")) ran = true;
                yield return null;
            }
            Assert.That(caught, "a student caught the guest's Harry");
            Assert.That(ran, "Snape's scene ran");
            yield return SkipCutScenes(p, 30f);
            for (int s = 1; s < p.Players; s++)
                Assert.That((p.Slot(s).Location - p.Lead.Location).Size(), Is.LessThan(200f), $"guest {s} stands beside player 1 at the restart");
            yield return BothWalk(p, "Adv7 restart");
        }

        /// <summary>
        /// Potion mixing online (owner HD2: player 1's): Entryhall_hub after the lesson, the guest's bump does nothing, player
        /// 1's bump mixes the party's ingredients; the guest's HUD reads the party's potions; both walk on.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator PotionMixingIsPlayerOnesAndShared([Values(1, 2)] int guests)
        {
            var p = new Peers();
            yield return Start("Entryhall_hub", p, Travel("GSTATE050", "Grandstaircase_hub"), guests: guests);
            yield return SkipCutScenes(p);
            yield return Walks(p, 1, "Entryhall_hub GSTATE050");
            CauldronMixing cauldron = null;
            yield return InTick(p, w =>
            {
                cauldron = (CauldronMixing)w.FindActor("CauldronMixing1");
                cauldron.StartMixOn = CauldronMixing.EStartMixOn.StartMixOn_Bump;
                cauldron.bMixingEnabled = true;
                var ms = ((harry)w.PlayerOf(0)).managerStatus;
                ms.IncrementCount(typeof(StatusGroupPotionIngr), typeof(StatusItemWiggenBark), 2);
                ms.IncrementCount(typeof(StatusGroupPotionIngr), typeof(StatusItemFlobberMucus), 2);
                for (int s = 1; s < p.Players; s++) cauldron.Bump(w.PlayerOf(s));
            });
            Assert.That(cauldron.IsInState("Mixing"), Is.False, "the guest's bump mixes nothing");
            yield return InTick(p, w => cauldron.Bump(w.PlayerOf(0)));
            Assert.That(cauldron.IsInState("Mixing"), "player 1's bump mixes");
            yield return Until(() => !cauldron.IsInState("Mixing"), 120f);
            Assert.That(cauldron.IsInState("Mixing"), Is.False, "the mixing ended");
            Assert.That(p.Lead.PotionsCount(), Is.EqualTo(2));
            Assert.That(p.Guest.CoopPartyStatus, Is.SameAs(p.Lead.managerStatus), "the guest drinks from and counts the party's potions");
            // O2 round 2: the counters every partner's HUD and menu read are the party's (player 1's beans, cards, points,
            // potions); the health is each Harry's own.
            yield return InTick(p, w =>
            {
                var lead = (harry)w.PlayerOf(0);
                lead.managerStatus.IncrementCount(typeof(StatusGroupJellybeans), typeof(StatusItemJellybeans), 25);
                lead.managerStatus.IncrementCount(typeof(StatusGroupWizardCards), typeof(StatusItemBronzeCards), 2);
                lead.managerStatus.IncrementCount(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts), 10);
                var g = (harry)w.PlayerOf(1);
                g.AddHealth(-10);
            });
            var sim = p.Host.Hp2Sim;
            var h0 = sim.ReadHud(0);
            var m0 = sim.ReadMenu(0);
            Assert.That(h0.Beans, Is.GreaterThanOrEqualTo(25));
            Assert.That(h0.BronzeCards, Is.GreaterThanOrEqualTo(2));
            Assert.That(m0.Potions, Is.EqualTo(2));
            for (int s = 1; s < p.Players; s++)
            {
                var hs = sim.ReadHud(s);
                var ms = sim.ReadMenu(s);
                Assert.That((hs.Beans, hs.BronzeCards, hs.SilverCards, hs.GoldCards, hs.Gryffindor, hs.Stars), Is.EqualTo((h0.Beans, h0.BronzeCards, h0.SilverCards, h0.GoldCards, h0.Gryffindor, h0.Stars)), $"slot {s}'s HUD counters are the party's");
                Assert.That((ms.Beans, ms.Gryffindor, ms.Potions, ms.Mucus, ms.Bark), Is.EqualTo((m0.Beans, m0.Gryffindor, m0.Potions, m0.Mucus, m0.Bark)), $"slot {s}'s menu counts are the party's");
                Assert.That(hs.Health, Is.EqualTo(p.Slot(s).GetHealthCount()), $"slot {s}'s HUD health is his own");
            }
            Assert.That(sim.ReadHud(1).Health, Is.LessThan(h0.Health), "the guest's own (hurt) health, not player 1's");
            Debug.Log($"[O2] HUD counters: lead beans {h0.Beans} cards {h0.BronzeCards} points {h0.Gryffindor} health {h0.Health}; guest health {sim.ReadHud(1).Health}");
            yield return BothWalk(p, "after mixing");
        }

        /// <summary>
        /// Duel01 online (owner HD1): the guest spectates player 1's duel on both machines; player 1 loses (forced), the lost
        /// scene and the travel back follow, and the guest walks again on the next level.
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator DuelIsSpectatedByTheGuest([Values(1, 2)] int guests)
        {
            var p = new Peers();
            yield return Start("Duel01", p, guests: guests);
            yield return Until(() => p.Lead != null && p.Lead.bInDuelingMode, 60f);
            Assert.That(p.Lead.bInDuelingMode, "the duel started");
            yield return Until(() => AllSpectating(p), 10f);
            Assert.That(AllSpectating(p), "every guest spectates the duel on its own machine, hidden on the host");
            yield return InTick(p, w =>
            {
                var h = (harry)w.PlayerOf(0);
                // Duel01 loaded directly: the health saved at the duel's start is the empty default (a duel entered from a
                // hub saves the travelled health); the loss restores it, so give him a full bar to come back with
                h.nHealthSave = h.managerStatus.GetHealthPotentialCount();
                h.AddHealth(-h.GetHealthCount());
                h.CheckIfHarryLostDuel();
            });
            yield return Until(() => !p.World.InSoloSection, 10f);
            for (int s = 1; s < p.Players; s++) Assert.That(p.Slot(s).bSoloSpectator, Is.False, $"guest {s} is back after the duel");
            string from = p.Host.Options.Map;
            yield return Until(() => !string.Equals(p.Host.Options.Map, from, StringComparison.OrdinalIgnoreCase), 60f);
            yield return Arrived(p, p.Host.Options.Map, 60f);
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "after the duel");
        }

        /// <summary>
        /// Checkpoints online: Ch1Rictusempra with automatic saves; a manual save and its reload, then player 1's death and
        /// the guest's death each reload the checkpoint for both machines (new epoch, both walk on, the guest's view in step).
        /// </summary>
        [UnityTest, Timeout(1500000)]
        public IEnumerator SaveReloadAndDeathReloadKeepBothMoving([Values(1, 2)] int guests)
        {
            var p = new Peers();
            yield return Start("Ch1Rictusempra", p, Travel("GSTATE030", "Grandstaircase_hub"), autoSaves: true, guests: guests);
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "Ch1 start");
            Assert.That(p.Host.SaveTo(1, "o2 test"), p.Host.Message);
            yield return Walks(p, 1, "before load");
            int epoch = p.Host.NetEpoch;
            Assert.That(p.Host.LoadFrom(1), p.Host.Message);
            Assert.That((int)p.Host.NetEpoch, Is.Not.EqualTo(epoch));
            yield return Arrived(p, "Ch1Rictusempra", 30f);
            yield return BothWalk(p, "after load");

            foreach (int dying in Enumerable.Range(0, p.Players))
            {
                int loads = p.Host.LoadLog.Count;
                epoch = p.Host.NetEpoch;
                yield return InTick(p, w =>
                {
                    var h = (harry)w.PlayerOf(dying);
                    h.TakeDamage(1000, h, h.Location, SimVector.Zero, new HP.Sim.Name("Hurt"));
                });
                yield return Until(() => p.Host.LoadLog.Count > loads, 90f);
                Assert.That(p.Host.LoadLog.Count, Is.GreaterThan(loads), $"slot {dying}'s death reloads (load log {string.Join(", ", p.Host.LoadLog)}; harry {p.Host.Hp2Sim.Host.PawnOf(dying)?.GetStateName()} health {(p.Host.Hp2Sim.Host.PawnOf(dying) as harry)?.GetHealthCount()}, reload asked {Hp2LevelFlow.IsReload(p.World)}, saves {string.Join(", ", p.Host.SaveLog)}, selected {p.Host.SelectedSlot})");
                Assert.That((int)p.Host.NetEpoch, Is.Not.EqualTo(epoch));
                yield return Arrived(p, "Ch1Rictusempra", 30f);
                yield return SkipCutScenes(p);
                yield return BothWalk(p, $"after slot {dying}'s death");
            }
        }

        // ============================================================== O2 round 2 (hp2net2): bosses and broom levels online

        /// <summary>Gives every Harry bFraserMode (HP2's debug flag: harry.TakeDamage takes no health), so a boss's hits never
        /// reload the level mid-scenario (deaths and reloads online are SaveReloadAndDeathReloadKeepBothMoving's).</summary>
        static IEnumerator NoDeaths(Peers p) => InTick(p, w => { foreach (var h in w.AllActors<harry>()) h.bFraserMode = true; });

        /// <summary>Travels the host's party to <paramref name="map"/> (the original's level change: LevelInfo.NextURL).</summary>
        static IEnumerator TravelTo(Peers p, string map) => InTick(p, w => w.Level.NextURL = map + ".unr");

        /// <summary>
        /// The broom levels online (owner AD1, O2 round 2: player-1-only sections, partners spectate): Quidditch_Intro — the
        /// guest is a hidden spectator on the host and knows it on its machine, its pad moves nothing while player 1 flies;
        /// then a Quidditch match (the guest spectates again on the new map); then a hub, where both walk again.
        /// </summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator BroomLevelsArePlayerOnesAndTheGuestSpectates()
        {
            var p = new Peers();
            yield return Start("Quidditch_Intro", p);
            foreach (var map in new[] { "Quidditch_Intro", "Quidditch" })
            {
                if (map != "Quidditch_Intro")
                {
                    yield return TravelTo(p, map);
                    yield return Arrived(p, map, 120f);
                }
                yield return Until(() => AllSpectating(p), 30f);
                Assert.That(AllSpectating(p), $"{map}: the guest spectates player 1's broom level on both machines");
                Assert.That(p.World.SoloSection.ToString(), Is.EqualTo("Broom"));
                Assert.That(p.Lead, Is.InstanceOf<BroomHarry>());
                Assert.That(p.Guest, Is.InstanceOf<BroomHarry>());
                // the guest pushes its pad for 120 ticks: its spectating Harry stays where it is, player 1 flies on
                var guestAt = p.Guest.Location;
                var leadAt = p.Lead.Location;
                int until = p.Host.Sim.Tick + 120;
                float end = Time.realtimeSinceStartup + 60f;
                while (p.Host.Sim.Tick < until && Time.realtimeSinceStartup < end)
                {
                    InputSystem.QueueStateEvent(p.GuestPad, new GamepadState { leftStick = Vector2.up }.WithButton(GamepadButton.South));
                    yield return null;
                }
                InputSystem.QueueStateEvent(p.GuestPad, default(GamepadState));
                Assert.That((p.Guest.Location - guestAt).Size(), Is.LessThan(1f), $"{map}: the spectating guest's Harry stays put");
                Assert.That(p.Guest.bHidden && !p.Guest.bCollideActors, $"{map}: the guest's Harry is hidden and touches nothing");
                Assert.That(p.Client.IsSpectating(1), $"{map}: still spectating on the guest's machine");
                Debug.Log($"[O2] {map}: guest spectating, player 1 {p.Lead.GetStateName()} moved {(p.Lead.Location - leadAt).Size():0} uu, guest still");
            }
            yield return TravelTo(p, "Grandstaircase_hub");
            yield return Arrived(p, "Grandstaircase_hub", 120f);
            Assert.That(p.World.InSoloSection, Is.False, "no section on the hub");
            Assert.That(p.Guest, Is.Not.InstanceOf<BroomHarry>());
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "hub after the broom levels");
        }

        /// <summary>
        /// Adv9Aragog online (bosses are co-op, AD1): the lair scene, both walk in phase one; the eight web anchors cut (as
        /// golden adv9_aragog), the fall scene hides the guest and places it beside player 1; both walk in phase two
        /// (player 1's boss encounter); Aragog beaten, the rescue scene, the travel to the hub; both walk there.
        /// </summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator AragogFightOnline()
        {
            var p = new Peers();
            yield return Start("Adv9Aragog", p);
            yield return NoDeaths(p);
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "Aragog phase one");
            for (int i = 0; i < 8; i++)
            {
                int k = i;
                yield return InTick(p, w => ((HPawn)w.FindActor("AragogWebAnchor" + k))?.HandleSpellDiffindo(null, default));
                yield return Frames(20);
            }
            var aragog = (Aragog)p.World.FindActor("Aragog0");
            yield return Until(() => aragog.bPhaseOneOver, 60f);
            Assert.That(aragog.bPhaseOneOver, $"phase one over ({aragog.GetStateName()}, anchors {aragog.numAnchorsAttached})");
            yield return SkipCutScenes(p);
            yield return NoDeaths(p);
            yield return BothWalk(p, "Aragog phase two");
            Assert.That(p.Lead.BossTarget, Is.SameAs(aragog), "player 1's boss encounter");
            // as golden adv9_aragog: Health 1, then a Rictusempra hit (Aragog.BeatBoss zeroes Health before its hit, so
            // stateBeatAragog is never entered — as in the original)
            yield return InTick(p, w => { var a = (Aragog)w.FindActor("Aragog0"); a.Health = 1; a.HandleSpellRictusempra(null, default); });
            string from = p.Host.Options.Map;
            float end = Time.realtimeSinceStartup + 180f;
            while (Time.realtimeSinceStartup < end && string.Equals(p.Host.Options.Map, from, StringComparison.OrdinalIgnoreCase))
                yield return SkipCutScenes(p, 5f);
            yield return Arrived(p, p.Host.Options.Map, 60f);
            Assert.That(p.Host.Options.Map, Is.Not.EqualTo(from).IgnoreCase, "the level changed after the rescue scene");
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "after Aragog");
        }

        /// <summary>
        /// Adv12Chamber online: both pads push forward down the entrance corridor into the chamber, the intro starts from the
        /// party's touch, every seat walks and fires a sword in both battles, then the victory scene and travel run.
        /// </summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator BasiliskFightOnline([Values(1, 2)] int guests)
        {
            var p = new Peers();
            yield return Start("Adv12Chamber", p, guests: guests);
            yield return NoDeaths(p);
            float end = Time.realtimeSinceStartup + 240f;
            int frame = 0;
            while (Time.realtimeSinceStartup < end && !p.Host.Hp2Sim.InCutScene(0))
            {
                InputSystem.QueueStateEvent(p.HostPad, new GamepadState { leftStick = Vector2.up });
                for (int i = 0; i < guests; i++)
                {
                    // A side seat can meet the corridor wall. Use the waiting player's teleport prompt to gather.
                    var pad = new GamepadState { leftStick = Vector2.up };
                    if (frame % 20 < 5 && p.Clients[i].CoopTeleportTargetSlot(i + 1) >= 0)
                        pad = pad.WithButton(GamepadButton.LeftShoulder);
                    InputSystem.QueueStateEvent(p.GuestPads[i], pad);
                }
                frame++;
                yield return null;
            }
            InputSystem.QueueStateEvent(p.HostPad, default(GamepadState));
            foreach (var pad in p.GuestPads) InputSystem.QueueStateEvent(pad, default(GamepadState));
            Assert.That(p.Host.Hp2Sim.InCutScene(0), "the party started the intro, " + string.Join("; ",
                Enumerable.Range(0, p.Players).Select(slot => $"slot {slot} at {p.Slot(slot).Location}, frozen {p.Slot(slot).bCoopGatherFrozen}, teleport {p.Host.CoopTeleportTargetSlot(slot)}")));
            yield return SkipCutScenes(p);
            Assert.That(p.Guest.GetHealthCount(), Is.GreaterThan(0), "the hidden guest did not fall into the pit");
            yield return BothWalk(p, "Basilisk first battle");
            yield return PartyFiresSword(p);
            foreach (string battle in new[] { "second battle", "victory" })
            {
                yield return InTick(p, w => ((Basilisk)w.FindActor("Basilisk1")).BeatBoss());
                if (battle == "victory") break;
                yield return Frames(30);
                yield return SkipCutScenes(p);
                yield return NoDeaths(p);
                yield return BothWalk(p, "Basilisk " + battle);
                yield return PartyFiresSword(p);
            }
            string from = p.Host.Options.Map;
            end = Time.realtimeSinceStartup + 180f;
            while (Time.realtimeSinceStartup < end && string.Equals(p.Host.Options.Map, from, StringComparison.OrdinalIgnoreCase))
                yield return SkipCutScenes(p, 5f);
            yield return Arrived(p, p.Host.Options.Map, 60f);
            Assert.That(p.Host.Options.Map, Is.Not.EqualTo(from).IgnoreCase, "the level changed after the victory scene");
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "after the Basilisk");
            for (int slot = 0; slot < p.Players; slot++) Assert.That(p.Slot(slot).bHarryUsingSword, Is.False);
        }

        static IEnumerator PartyFiresSword(Peers p)
        {
            for (int slot = 0; slot < p.Players; slot++)
            {
                var player = p.Slot(slot);
                var wand = (baseWand)player.Weapon;
                Assert.That(player.bHarryUsingSword && wand.bUsingSword, $"slot {slot} has a sword");
                var view = slot == 0 ? p.Host : p.Clients[slot - 1];
                bool ShowsBossHealth() => view.Hud?.FrameOf(slot)?.Items.Any(item =>
                    item.Texture?.IndexOf("HP2EnemyHealthBasilisk", StringComparison.OrdinalIgnoreCase) >= 0) == true;
                yield return Until(ShowsBossHealth, 15f);
                Assert.That(ShowsBossHealth(), $"slot {slot} sees the Basilisk health bar");
                foreach (var peer in p.Clients)
                {
                    bool HasSwordPose() => TryPose(peer.ClientPoses, slot, out var pose)
                        && pose.WeaponMesh?.IndexOf("skGryf_SwordMesh", StringComparison.OrdinalIgnoreCase) >= 0;
                    yield return Until(HasSwordPose, 15f);
                    Assert.That(HasSwordPose(), $"peer displays slot {slot}'s sword");
                }
                var pad = slot == 0 ? p.HostPad : p.GuestPads[slot - 1];
                var previous = wand.LastCastedSpell;
                InputSystem.QueueStateEvent(pad, new GamepadState { rightTrigger = 1f });
                yield return Until(() => wand.ChargingLevel() > 0.9f, 30f);
                Assert.That(wand.ChargingLevel(), Is.GreaterThan(0.9f), $"slot {slot}'s own input charges the sword");
                InputSystem.QueueStateEvent(pad, default(GamepadState));
                bool Fired() => wand.LastCastedSpell is spellSwordFire && !ReferenceEquals(wand.LastCastedSpell, previous);
                yield return Until(Fired, 30f);
                Assert.That(Fired(), $"slot {slot}'s own input fires the sword on the host");
            }
        }

        /// <summary>
        /// Ch2Skurge's Peeves online: the party walks into CutScene11 together (bump start, waits for the party), the scene
        /// hides the guest; player 1's boss encounter, both walk during the fight; five Skurge hits beat Peeves.
        /// </summary>
        [UnityTest, Timeout(900000)]
        public IEnumerator PeevesBossOnline()
        {
            var p = new Peers();
            yield return Start("Ch2Skurge", p, Travel("GSTATE060", "Grandstaircase_hub"));
            yield return NoDeaths(p);
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "Ch2Skurge arrival");
            yield return InTick(p, w =>
            {
                var cs = w.FindActor("CutScene11");
                var lead = w.PlayerOf(0);
                w.FarMoveActor(lead, cs.Location);
                w.PlaceBeside(w.PlayerOf(1), lead, 0, new List<Actor> { lead });
            });
            yield return Until(() => p.Host.Hp2Sim.InCutScene(0), 30f);
            Assert.That(p.Host.Hp2Sim.InCutScene(0), "Peeves' scene started with the party in it");
            yield return SkipCutScenes(p);
            var peeves = p.World.AllActors<BossRailMove>().First();
            yield return Until(() => p.Lead.BossTarget == peeves, 30f);
            Assert.That(p.Lead.BossTarget, Is.SameAs(peeves), "player 1's boss encounter");
            yield return NoDeaths(p);
            yield return BothWalk(p, "Peeves fight");
            for (int i = 0; i < 5 && peeves.iNumHits < peeves.iNumHitsToBeat; i++)
            {
                yield return InTick(p, w => peeves.HandleSpellSkurge(null, peeves.Location));
                yield return Frames(60);
            }
            yield return Until(() => p.Lead.BossTarget == null, 60f);
            Assert.That(peeves.iNumHits, Is.GreaterThanOrEqualTo(peeves.iNumHitsToBeat), "Peeves beaten");
            Assert.That(p.Lead.BossTarget, Is.Null, "the encounter ended");
            yield return SkipCutScenes(p);
            yield return BothWalk(p, "after Peeves");
        }
    }

    static class O2WorldExt
    {
        public static PlayerPawn PlayerOf(this World w, int slot)
        {
            foreach (var a in w.Actors) if (a is PlayerPawn p && !p.bDeleteMe && p.PlayerIndex == slot) return p;
            return null;
        }
    }
}
