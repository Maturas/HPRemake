using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HP.Game.HP1;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Coverage
{
    /// <summary>Options of one smoke run (M4.0 §2 "all-maps smoke test").</summary>
    public sealed class SmokeOptions
    {
        /// <summary>Ticks stepped after BeginPlay (60 Hz; the first one only advances the clock, sim-core §1).</summary>
        public int Ticks = 600;
        /// <summary>Player slots joined before the first tick (1–3; co-op Harrys are spawned beside player 1).</summary>
        public int Players = 1;
        /// <summary>Save a snapshot at the end, restore it into a freshly loaded world, step both and compare.</summary>
        public bool SnapshotCheck = true;
        /// <summary>Ticks both worlds are stepped after the restore.</summary>
        public int SnapshotTicks = 30;
        /// <summary>Called after each tick with the world and the tick number (1-based).</summary>
        public Action<World, int> OnTick;
    }

    /// <summary>What one map did in a smoke run.</summary>
    public sealed class SmokeResult
    {
        public string Map;
        public int Players;
        public int PlacedActors, ActorsAfterBeginPlay, FinalActors, Spawned, Destroyed;
        public int TicksRun;
        /// <summary>null when the run had no exception; else "Type: message @ frame".</summary>
        public string Error;
        public string FailStage;
        public int FailTick = -1;
        /// <summary>Unported functions reached ("Pkg.Class[.State].Func" → calls).</summary>
        public List<KeyValuePair<string, int>> Unported = new List<KeyValuePair<string, int>>();
        public int SoundEvents, CustomEvents;
        /// <summary>The first level change requested (Level.NextURL), null if none.</summary>
        public string Travel;
        public int TravelTick = -1;
        public bool SnapshotChecked, SnapshotOk;
        public string SnapshotError;
        public int SnapshotBytes;
        public double Milliseconds;
        /// <summary>H3.1: player 1's pawn Z after joining and after the last tick, its final Physics, and the BSP surface
        /// below it (a short trace down; -1 = nothing). Null physics = no player pawn.</summary>
        public float PlayerStartZ, PlayerEndZ;
        public string PlayerPhysics;
        public bool PlayerOverBsp;
        /// <summary>H3.1b: how the player got its pawn (UE2: "main" = KWGame.Login's bIsMainPlayer pawn, "fallback" =
        /// spawned at a PlayerStart; null for UE1 maps), the pawn's class, and what it stands on at the end: a cylinder
        /// trace MaxStepHeight + 2 down — "BSP", "static mesh", "terrain", "volume", another class name, or null when
        /// nothing walkable is there — with the gap between the feet and that floor.</summary>
        public string PlayerJoin, PlayerClass, PlayerFloor;
        public float PlayerFloorGap = -1f;
        /// <summary>H3.1b: PHYS_Walking on a walkable floor (normal Z ≥ the pawn's walkable Z) within 2.4 units.</summary>
        public bool PlayerOnFloor;
        /// <summary>H3.1b: why the player is not on a floor (data facts: outside the world, immovable, its physics), null when it is.</summary>
        public string PlayerNotOnFloorWhy;
        public bool Ok => Error == null && (!SnapshotChecked || SnapshotOk);
    }

    /// <summary>
    /// Loads an HP1 map with the HP1 classes (Hp1Classes.LoadLevel), begins play, joins player slots (SimHost.AddPlayer,
    /// PlayerClass = the ported Harry) and steps it with no input, recording exceptions, unported functions reached,
    /// spawns/destroys, events and level-change requests; optionally checks that a snapshot restores and resumes
    /// bit-identically. Runs are sequential (the unported-call record is process-wide).
    /// </summary>
    public static class MapSmoke
    {
        public const float Dt = SimHost.TickSeconds;

        public static World Load(GameData game, ClassRegistry reg, string map)
        {
            // H2.0: HP2 maps load with the generated HP2 classes (no content services yet).
            if (game.Game == GameId.HP2) return HP.Game.HP2.Hp2Classes.LoadLevel(game, reg, map);
            if (game.Game == GameId.HP3) return HP.Game.HP3.Hp3Classes.LoadLevel(game, reg, map, cutScenes: false);   // H3.3: the smoke checks the engine; cut scenes off
            if (GestureLibrary.Count == 0) GestureLibrary.Load(reg);
            return Hp1Classes.LoadLevel(game, reg, map);
        }

        public static SimHost Host(World w) => Host(w, GameId.HP1);

        /// <summary>Host whose player class is the game's <c>harry</c> class when it is a PlayerPawn (HP1 ported Harry, HP2 hgame.harry skeleton).</summary>
        public static SimHost Host(World w, GameId gameId)
        {
            var host = new SimHost(w);
            var t = (gameId == GameId.HP3 ? HP.Game.HP3.Hp3Classes.CreateResolver() : gameId == GameId.HP2 ? HP.Game.HP2.Hp2Classes.CreateResolver() : Hp1Classes.CreateResolver()).Find("harry");
            if (t != null && typeof(PlayerPawn).IsAssignableFrom(t)) host.PlayerClass = t;
            if (gameId == GameId.HP3) HP.Game.HP3.Hp3Coop.Attach(host);   // H3.2: co-op heroes (H3D1)
            return host;
        }

        public static SmokeResult Run(GameData game, ClassRegistry reg, string map, SmokeOptions o = null)
        {
            o = o ?? new SmokeOptions();
            var r = new SmokeResult { Map = map, Players = o.Players };
            var sw = Stopwatch.StartNew();
            bool hp2 = game.Game == GameId.HP2;
            bool hp3 = game.Game == GameId.HP3;
            if (hp3) HP.Game.HP3.Unported.Reset(); else if (hp2) HP.Game.HP2.Unported.Reset(); else Unported.Reset();
            World w = null;
            string stage = "load";
            int tick = 0;
            try
            {
                w = Load(game, reg, map);
                r.PlacedActors = w.Actors.Count;
                stage = "beginplay";
                w.BeginPlay();
                r.ActorsAfterBeginPlay = w.Actors.Count(a => a != null && !a.bDeleteMe);
                var host = Host(w, game.Game);
                stage = "addplayer";
                for (int s = 0; s < o.Players; s++) host.AddPlayer(s);
                Pawn p1 = hp3 ? host.PlayerPawnOf(0) : w.Actors.OfType<PlayerPawn>().FirstOrDefault(a => !a.bDeleteMe);
                if (hp3) r.PlayerJoin = host.Ue2JoinKind;
                if (p1 != null) r.PlayerStartZ = p1.Location.Z;
                var seen = new HashSet<int>(w.Actors.Where(a => a != null && !a.bDeleteMe).Select(a => a.ActorId));
                var start = new HashSet<int>(seen);
                stage = "tick";
                for (tick = 1; tick <= o.Ticks; tick++)
                {
                    host.Step(host.Tick, null);
                    foreach (var e in w.Events)
                    {
                        if (e.Kind == SimEventKind.PlaySound) r.SoundEvents++;
                        else if (e.Kind == SimEventKind.Custom) r.CustomEvents++;
                    }
                    foreach (var a in w.Actors) if (a != null && !a.bDeleteMe && seen.Add(a.ActorId)) r.Spawned++;
                    if (r.Travel == null && Hp1LevelFlow.PendingTravel(w) is string url) { r.Travel = url; r.TravelTick = tick; }
                    o.OnTick?.Invoke(w, tick);
                    r.TicksRun = tick;
                }
                if (p1 != null && !p1.bDeleteMe)
                {
                    r.PlayerEndZ = p1.Location.Z;
                    r.PlayerPhysics = p1.Physics.ToString();
                    r.PlayerOverBsp = w.Model != null && PlayerOverBsp(w, p1);
                    r.PlayerClass = p1.ClassName;
                    FloorUnder(w, p1, r);
                }
                var live = new HashSet<int>(w.Actors.Where(a => a != null && !a.bDeleteMe).Select(a => a.ActorId));
                r.FinalActors = live.Count;
                r.Destroyed = seen.Count(id => !live.Contains(id));
                if (o.SnapshotCheck)
                {
                    stage = "snapshot";
                    r.SnapshotChecked = true;
                    CheckSnapshot(game, reg, map, w, host, o.SnapshotTicks, r);
                }
            }
            catch (Exception e)
            {
                r.Error = Describe(e);
                r.FailStage = stage;
                r.FailTick = stage == "tick" ? tick : -1;
            }
            r.Unported = hp3 ? HP.Game.HP3.Unported.Calls() : hp2 ? HP.Game.HP2.Unported.Calls() : Unported.Calls();
            r.Milliseconds = sw.Elapsed.TotalMilliseconds;
            return r;
        }

        /// <summary>Whether a zero-extent trace 4096 units straight down from the pawn hits the level BSP.</summary>
        static bool PlayerOverBsp(World w, Actor p)
        {
            var hit = new HP.Sim.Collision.CheckResult();
            // UE1 convention: LineCheck returns true when nothing was hit.
            return !w.Model.LineCheck(ref hit, null, p.Location - new Vector(0, 0, 4096), p.Location, new Vector(0, 0, 0), 0);
        }

        /// <summary>
        /// H3.1b: what the pawn stands on — the world trace (level, movers, UE2 level geometry: static meshes, terrain,
        /// blocking volumes) of its cylinder from its location down by MaxStepHeight + 2, the walking physics' floor probe.
        /// </summary>
        static void FloorUnder(World w, Pawn p, SmokeResult r)
        {
            float probe = p.MaxStepHeight + 2f;
            w.SingleLineCheck(out var hit, p, p.Location - new Vector(0, 0, probe), p.Location, HP.Sim.Collision.TraceFlags.World, p.GetCylinderExtent());
            float minZ = w.IsUE2 ? p.fMinFloorZ : 0.7f;
            if (hit.Time >= 1f || hit.Actor == null || hit.Normal.Z < minZ) { r.PlayerFloor = null; r.PlayerFloorGap = -1f; }
            else
            {
                r.PlayerFloorGap = hit.Time * probe;
                var a = hit.Actor;
                r.PlayerFloor = a is LevelInfo ? "BSP"
                    : w.IsUE2 && w.TerrainPrimitive(a) != null ? "terrain"
                    : w.IsUE2 && w.StaticMeshPrimitive(a) != null ? "static mesh"
                    : a is Volume ? "volume"
                    : a is Mover ? "mover"
                    : a.ClassName;
            }
            r.PlayerOnFloor = p.Physics == EPhysics.PHYS_Walking && r.PlayerFloor != null && r.PlayerFloorGap <= 2.4f;
            if (!r.PlayerOnFloor)
                r.PlayerNotOnFloorWhy = w.Model != null && p.Region.ZoneNumber == 0 ? "outside the world (BSP zone 0)"
                    : !p.bMovable ? "immovable (bMovable False)"
                    : p.Physics != EPhysics.PHYS_Walking ? p.Physics.ToString()
                    : "no floor";
        }

        static void CheckSnapshot(GameData game, ClassRegistry reg, string map, World w, SimHost host, int ticks, SmokeResult r)
        {
            try
            {
                var bytes = host.Snapshot();
                r.SnapshotBytes = bytes.Length;
                var w2 = Load(game, reg, map);
                Snapshot.Restore(w2, bytes);
                var again = Snapshot.Save(w2);
                if (!bytes.AsSpan().SequenceEqual(again)) { r.SnapshotError = "save→restore→save differs"; return; }
                var host2 = Host(w2, game.Game);
                for (int i = 0; i < ticks; i++)
                {
                    host.Step(host.Tick, null);
                    host2.Step(host2.Tick, null);
                }
                var a = Snapshot.Save(w);
                var b = Snapshot.Save(w2);
                if (!a.AsSpan().SequenceEqual(b)) { r.SnapshotError = $"restored world differs after {ticks} ticks"; return; }
                r.SnapshotOk = true;
            }
            catch (Exception e)
            {
                r.SnapshotError = Describe(e);
            }
        }

        static string Describe(Exception e)
        {
            var frame = (e.StackTrace ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            int i = frame.IndexOf(" in ", StringComparison.Ordinal);
            if (i > 0) frame = frame.Substring(0, i);
            return $"{e.GetType().Name}: {e.Message} @ {frame}";
        }
    }
}
