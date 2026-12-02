using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// M4.1 presentation of sim-side items: the game's LoadSelectedSlot request (a dead Harry), co-op levitation by any
    /// player without spectators (owner 2026-11-19; formerly a player-1-only section), TriggerLight brightness offline and on online clients.
    /// </summary>
    public sealed class M41PresentationPlayModeTests
    {
        readonly List<Object> _cleanup = new List<Object>();
        readonly List<InputDevice> _devices = new List<InputDevice>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.Destroy(o is Component c ? c.gameObject : o);
            _cleanup.Clear();
            foreach (var d in _devices) if (d.added) InputSystem.RemoveDevice(d);
            _devices.Clear();
            DestroySettings();
            GameContentSource.Shared?.ClearUnityObjects();
        }

        Gamepad Pad(string name) { var p = InputSystem.AddDevice<Gamepad>(name); _devices.Add(p); return p; }
        GameSession Session(SessionOptions o) { var s = GameSession.Create(o); _cleanup.Add(s); return s; }

        static string TempDir(string n)
        {
            string d = Path.Combine(Path.GetTempPath(), $"hpremake_m41_{n}_{System.Guid.NewGuid():N}");
            Directory.CreateDirectory(d);
            return d;
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator LoadSelectedSlot_LoadsTheSlot_OrRestartsTheLevelWithoutOne()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var s = Session(new SessionOptions { Map = "Lev_Tut3", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("load1") } });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.AutoSaves = false;
            s.Saves = new SaveStore(TempDir("slots"));
            s.SelectedSlot = 2;
            for (int i = 0; i < 30; i++) s.Runner.StepOnce();
            Assert.That(s.SaveTo(2, "savepoint", true), s.Message);
            int saved = s.Sim.Tick;
            for (int i = 0; i < 100; i++) s.Runner.StepOnce();

            // Harry died: the game asks for the selected slot (Custom event LoadSelectedSlot).
            s.HPSim.RequestLoadForTest();
            s.Runner.StepOnce();
            Assert.That(s.Runner.Paused, "the load waits for the frame boundary");
            yield return Frames(2);
            Assert.That(s.Runner.Paused, Is.False);
            Assert.That(s.Sim.Tick, Is.EqualTo(saved), "the selected slot's state");
            Assert.That(s.LoadLog, Has.Count.EqualTo(1));
            Assert.That(s.LoadLog[0], Does.StartWith("2:Lev_Tut3"));

            // No save in the slot: the level restarts.
            s.Saves = new SaveStore(TempDir("empty"));
            for (int i = 0; i < 50; i++) s.Runner.StepOnce();
            s.HPSim.RequestLoadForTest();
            s.Runner.StepOnce();
            yield return Frames(2);
            Assert.That(s.LoadLog, Has.Count.EqualTo(2));
            Assert.That(s.LoadLog[1], Does.StartWith("restart:Lev_Tut3"));
            Assert.That(s.Sim.Tick, Is.LessThan(5), "the level started again");
            Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3"));
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator Levitation_AnyPlayerLevitates_NobodySpectates()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var s = Session(new SessionOptions { Map = "Lev_Tut3", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("lev1"), Pad("lev2"), Pad("lev3") } });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            s.CoopCutSceneView = false;
            s.HPSim.ForcePlayer1OnlySection = null; // the simulation's own flag
            for (int i = 0; i < 5; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Assert.That(s.Locals.Players.Count, Is.EqualTo(3));
            var byslot = s.Locals.Players.ToDictionary(p => p.Slot);
            Assert.That(byslot[1].View.FollowSlot, Is.EqualTo(-1));
            // Challenge stars are ordinary sim actors: each one has a visual.
            var stars = s.Runner.CurrentStates.Where(a => string.Equals(a.ClassName, "Star", System.StringComparison.OrdinalIgnoreCase)).ToList();
            Assert.That(stars.Count, Is.EqualTo(6), "Lev_Tut3 places 6 stars");
            foreach (var st in stars) Assert.That(s.Presenter.VisualOf(st.Id), Is.Not.Null, $"star {st.Id} drawn");

            // Co-op (owner 2026-11-19, coop-rules.md §7): any player levitates; nobody spectates. Player 2 casts on a
            // block (as SPELLLEV.Touch delivers it): no player-1-only section, every view stays its own.
            var w = s.HPSim.World;
            var p2 = (HP.Game.HP1.HPBase.baseHarry)s.HPSim.Host.PawnOf(1);
            var block = (HP.Game.HP1.HPBase.baseProps)w.FindActor("WingardiumBlock3");
            var spell = w.SpawnActor(typeof(HP.Game.HP1.HPBase.SPELLLEV), p2, HP.Sim.Name.None, block.Location + new HP.Sim.Vector(0, 0, 300), default, p2);
            Assert.That(block.TakeSpellEffect((HP.Game.HP1.HPBase.baseSpell)spell), Is.True);
            spell.Destroy();
            for (int i = 0; i < 10; i++) s.Runner.StepOnce();
            yield return Frames(2);
            Assert.That(block.bIsLevitating && block.LevCaster == p2, "player 2 levitates his block");
            Assert.That(s.HPSim.InPlayer1OnlySection(), Is.False, "no Levitation section any more");
            for (int k = 0; k < 3; k++) Assert.That(byslot[k].View.FollowSlot, Is.EqualTo(-1), $"player {k + 1} keeps its own view");
            Assert.That(p2.IsInState("wingspell"));
        }

        /// <summary>
        /// Owner feedback F2 (NPCs floated, player 3's Hermione stood knee-deep): meshes are placed with KW's bAlignBottom
        /// rule (docs/specs/hp1-tut3-sim.md §4e) — the simulation's offset for the actor's own mesh, and the same rule
        /// computed from the drawn mesh for players 2/3 (Harry pawns drawn as Ron and Hermione).
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator Characters_StandOnTheFloor_MeshAlignedToTheCollisionBottom()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var s = Session(new SessionOptions { Map = "Lev_Tut3", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("f2a"), Pad("f2b"), Pad("f2c") } });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            for (int i = 0; i < 240; i++) s.Runner.StepOnce(); // past the arrival cut scene: everyone walks or stands
            s.Runner.ResetInterpolation();
            yield return Frames(3);

            var byName = s.Runner.CurrentStates.Where(a => a.Name != null).GroupBy(a => a.Name).ToDictionary(g => g.Key, g => g.First());
            void Check(SimActorState a, float expected, string what)
            {
                float off = s.Presenter.DrawnMeshOffsetZ(a.Id);
                Assert.That(off, Is.EqualTo(expected).Within(0.05f), what + " mesh offset");
                var go = s.Presenter.VisualOf(a.Id);
                Assert.That(go, Is.Not.Null, what + " has a visual");
                // The visual's origin is Location + offset (Unity up = Unreal Z · 0.02).
                float y = UnrealSpace.ToUnity(a.X, a.Y, a.Z + off).y;
                Assert.That(go.transform.position.y, Is.EqualTo(y).Within(1e-3f), what + " is drawn there");
                // Bounding-box bottom 2.5 uu below the collision cylinder's bottom = on the floor for a walking pawn.
                var mesh = go.GetComponentInChildren<Renderer>();
                Assert.That(mesh, Is.Not.Null);
            }
            // Table of hp1-tut3-sim.md §4e.
            Check(byName["Tut3Hermione0"], 17.47f, "Tut3Hermione (origin at the hips, CollisionHeight 22)");
            Check(byName["gen_male_0"], -44.31f, "gen_male_3 (origin at the feet, CollisionHeight 42)");
            Check(byName["gen_fem_0"], -44.53f, "gen_fem_4");
            Check(byName["E3Draco0"], -24.26f, "E3Draco");
            Check(byName["Tut3Flitwick1"], -24.38f, "Tut3Flitwick");
            var players = s.Runner.CurrentStates.Where(a => a.PlayerSlot >= 0).ToDictionary(a => a.PlayerSlot);
            Check(players[0], -4.87f, "player 1 (Harry)");
            Check(players[1], -2.38f, "player 2 (Harry pawn drawn as Ron)");
            Check(players[2], -2.53f, "player 3 (Harry pawn drawn as Hermione)");
            // The snapshot carries it to online clients.
            var bytes = ActorStateCodec.Encode(1, s.Runner.CurrentStates);
            var back = new List<SimActorState>();
            ActorStateCodec.Decode(bytes, back);
            Assert.That(back.First(a => a.Name == "Tut3Hermione0").MeshOffsetZ, Is.EqualTo(byName["Tut3Hermione0"].MeshOffsetZ));
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator TriggerLight_Brightness_FollowsTheSimulation_OfflineAndOnline()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            ushort port = RandomPort();
            var host = Session(new SessionOptions { Role = NetRole.Host, Port = port, Map = "Lev_Tut3b", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("tlHost") } });
            Assert.That(host.HPSim, Is.Not.Null, host.Message);
            var client = Session(new SessionOptions { Role = NetRole.Client, Port = port, Address = "127.0.0.1", Map = "Lev_Tut3b", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("tlClient") } });
            yield return Until(() => client.ClientEpoch == 0 && client.Remote.Tick > 0, 120f);
            Assert.That(client.Remote.Tick, Is.GreaterThan(0), client.Net.Status);

            // TriggerLight0 (tag Lightoutside, TriggerTurnsOn, ChangeTime 1 s, placed brightness 150) starts dark.
            yield return Until(() => client.Remote.LightBrightnessOf("TriggerLight0") >= 0, 30f);
            Assert.That(host.HPSim.LightBrightnessOf("TriggerLight0"), Is.EqualTo(0f), "starts off");
            Assert.That(client.Remote.LightBrightnessOf("TriggerLight0"), Is.EqualTo(0f), "the client gets it");
            Assert.That(host.HPSim.DebugTriggerEvent("Lightoutside"));
            yield return Until(() => host.HPSim.LightBrightnessOf("TriggerLight0") >= 150f, 30f);
            Assert.That(host.HPSim.LightBrightnessOf("TriggerLight0"), Is.EqualTo(150f), "faded on");
            yield return Until(() => client.Remote.LightBrightnessOf("TriggerLight0") >= 150f, 30f);
            Assert.That(client.Remote.LightBrightnessOf("TriggerLight0"), Is.EqualTo(150f), "the client follows");
        }

        /// <summary>
        /// Side-by-side findings 2026-11-12: (1) after a level change the old level's LightingController, destroyed at
        /// the end of the frame, switched HP_LIGHTING_LIGHTMAP off again, so every level after the first was drawn
        /// without lightmaps (much too bright); (2) movers were drawn at Location + PrePivot although the brush
        /// vertices already carry -PrePivot (doors beside their doorways); (3) the game views had no sky zone rig
        /// (backdrop surfaces showed their own brick texture).
        /// </summary>
        [UnityTest, Timeout(600000)]
        public IEnumerator LevelChange_KeepsLightmaps_MoversAtLocation_SkyZoneRig()
        {
            if (GameContentSource.Shared == null) { Assert.Ignore("HP1 data not present"); yield break; }
            TempSettings();
            var s = Session(new SessionOptions { Map = "Lev_Tut3", AutoJoinKeyboard = false, JoinGamepads = new[] { Pad("lc1") } });
            Assert.That(s.HPSim, Is.Not.Null, s.Message);
            s.Runner.AutoRun = false;
            for (int i = 0; i < 5; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Assert.That(Shader.IsKeywordEnabled("HP_LIGHTING_LIGHTMAP"), "faithful lighting on the first level");

            s.HPSim.RequestTravelForTest("Lev_Tut3b");
            s.Runner.StepOnce();
            yield return Frames(4);
            Assert.That(s.Options.Map, Is.EqualTo("Lev_Tut3b").IgnoreCase);
            for (int i = 0; i < 5; i++) s.Runner.StepOnce();
            yield return Frames(3);
            Assert.That(Shader.IsKeywordEnabled("HP_LIGHTING_LIGHTMAP"), "faithful lighting survives the old level's teardown");
            Assert.That(LightingController.Active, Is.Not.Null);
            Assert.That(LightingController.Active.Level, Is.SameAs(s.Level));

            int movers = 0, pivoted = 0;
            foreach (var st in s.Runner.CurrentStates)
            {
                var go = s.Presenter.VisualOf(st.Id);
                if (go == null || go.transform.Find("Brush") == null) continue;
                movers++;
                if (st.PrePivotX != 0f || st.PrePivotY != 0f || st.PrePivotZ != 0f) pivoted++;
                var want = UnrealSpace.ToUnity(st.X, st.Y, st.Z);
                Assert.That(Vector3.Distance(go.transform.localPosition, want), Is.LessThan(0.001f), $"mover {st.Name} drawn at its Location");
            }
            Assert.That(movers, Is.GreaterThan(0));
            TestContext.WriteLine($"Lev_Tut3b movers {movers}, with PrePivot {pivoted}");

            var cam = s.Locals.Players[0].View.Camera;
            var rig = cam.GetComponent<SkyZoneRig>();
            if (s.Level.SkyZone != null)
            {
                Assert.That(rig, Is.Not.Null, "sky zone rig on the player view");
                Assert.That(rig.Level, Is.SameAs(s.Level));
                Assert.That(rig.Sky, Is.Not.Null);
            }
        }
    }
}
