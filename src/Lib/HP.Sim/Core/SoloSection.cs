using System;
using HP.Sim.Collision;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// Player-1-only sections (owner decision AD1, docs/milestones/M4.md): spell lessons now, later broom levels,
    /// Quidditch and puzzles are played by player 1 alone; players 2 and 3 spectate. **Not the original** (HP1 has one
    /// player; with one player nothing here has any effect).
    ///
    /// While a section is active (<see cref="LevelInfo.SoloSection"/> ≠ None, saved in snapshots):
    /// • every other player pawn (PlayerIndex ≥ 1) is a spectator: hidden, not colliding with actors, still, and gets no
    ///   input (<see cref="World.GetInput"/> returns the empty frame for slots ≥ 1);
    /// • a player joining during the section starts as a spectator;
    /// • presentation shows player 1's view to the spectators (<see cref="SimHost.SoloSection"/>, events
    ///   <see cref="SoloSectionBeginEvent"/> / <see cref="SoloSectionEndEvent"/>).
    /// When it ends, each spectator gets its visibility and collision back and is placed beside player 1 (right, left,
    /// behind, in front; the first spot FarMoveActor accepts), facing player 1's way.
    /// </summary>
    public sealed partial class World
    {
        /// <summary>Custom event data when a section begins: "SoloSectionBegin:&lt;reason&gt;" (Source = player 1's pawn).</summary>
        public const string SoloSectionBeginEvent = "SoloSectionBegin";
        /// <summary>Custom event data when a section ends: "SoloSectionEnd:&lt;reason&gt;".</summary>
        public const string SoloSectionEndEvent = "SoloSectionEnd";

        /// <summary>The active player-1-only section (None when there is none).</summary>
        public Name SoloSection => Level != null ? Level.SoloSection : Name.None;

        public bool InSoloSection => !SoloSection.IsNone;

        /// <summary>Player 1's pawn (PlayerIndex 0), or null.</summary>
        public PlayerPawn PlayerOne()
        {
            foreach (var a in Actors)
                if (a is PlayerPawn p && !p.bDeleteMe && p.PlayerIndex == 0) return p;
            return null;
        }

        /// <summary>
        /// Starts a player-1-only section (<paramref name="reason"/>: e.g. "SpellLesson"). A second Begin while one is
        /// active replaces the reason and keeps the spectators.
        /// </summary>
        public void BeginSoloSection(Name reason)
        {
            if (reason.IsNone) reason = "Solo";
            bool was = InSoloSection;
            Level.SoloSection = reason;
            foreach (var a in Actors)
                if (a is PlayerPawn p && !p.bDeleteMe && p.PlayerIndex >= 1) StartSpectating(p);
            if (!was) Emit(new SimEvent(SimEventKind.Custom, PlayerOne(), SoloSectionBeginEvent + ":" + reason.Text, 0f));
        }

        /// <summary>
        /// Ends the section <paramref name="reason"/> (None: whichever is active); nothing when another one is active.
        /// </summary>
        public void EndSoloSection(Name reason = default)
        {
            if (!InSoloSection) return;
            if (!reason.IsNone && reason != Level.SoloSection) return;
            var ended = Level.SoloSection;
            Level.SoloSection = Name.None;
            var lead = PlayerOne();
            int n = 0;
            var placed = new System.Collections.Generic.List<Actor>();
            if (lead != null) placed.Add(lead);
            foreach (var a in Actors.ToArray())
                if (a is PlayerPawn p && !p.bDeleteMe && p.bSoloSpectator) { StopSpectating(p, lead, n++, placed); placed.Add(p); }
            Emit(new SimEvent(SimEventKind.Custom, lead, SoloSectionEndEvent + ":" + ended.Text, 0f));
        }

        /// <summary>Makes <paramref name="p"/> a spectator (saves and clears visibility and actor collision).</summary>
        public void StartSpectating(PlayerPawn p)
        {
            if (p == null || p.bSoloSpectator) return;
            p.bSoloSpectator = true;
            if (p.bCoopCutHidden)
            {
                // Hidden by a cut scene (co-op, CoopRules.cs): the spectator keeps the flags from before the cut scene.
                p.bCoopCutHidden = false;
                p.bSoloSavedHidden = p.bCoopSavedHidden;
                p.bSoloSavedCollideActors = p.bCoopSavedCollideActors;
                p.bSoloSavedBlockActors = p.bCoopSavedBlockActors;
                p.bSoloSavedBlockPlayers = p.bCoopSavedBlockPlayers;
            }
            else
            {
                p.bSoloSavedHidden = p.bHidden;
                p.bSoloSavedCollideActors = p.bCollideActors;
                p.bSoloSavedBlockActors = p.bBlockActors;
                p.bSoloSavedBlockPlayers = p.bBlockPlayers;
            }
            p.SetCollision(false, false, false);
            p.bHidden = true;
            p.Velocity = Vector.Zero;
            p.Acceleration = Vector.Zero;
            p.OnSoloSpectate(true);
        }

        void StopSpectating(PlayerPawn p, PlayerPawn lead, int index, System.Collections.Generic.List<Actor> others)
        {
            p.bSoloSpectator = false;
            if (lead != null && lead != p) PlaceBeside(p, lead, index, others);
            p.bHidden = p.bSoloSavedHidden;
            p.SetCollision(p.bSoloSavedCollideActors, p.bSoloSavedBlockActors, p.bSoloSavedBlockPlayers);
            if (lead != null && lead != p)
            {
                var r = new Rotator(0, lead.Rotation.Yaw, 0);
                p.SetRotation(r);
                p.DesiredRotation = r;
                p.ViewRotation = r;
            }
            p.Velocity = Vector.Zero;
            p.Acceleration = Vector.Zero;
            p.OnSoloSpectate(false);
        }

        /// <summary>
        /// Puts <paramref name="p"/> beside <paramref name="lead"/>: right, left, behind, in front (odd indices start
        /// left), one then two steps out; a spot must fit the world (FarMoveActor) and not overlap any of
        /// <paramref name="others"/> (FarMoveActor does not test actors). With <paramref name="requireFloor"/>,
        /// a walking lead on solid ground also requires a walkable floor near the new position. Last resort: the lead's own spot.
        /// </summary>
        public bool PlaceBeside(Actor p, Actor lead, int index, System.Collections.Generic.IReadOnlyList<Actor> others = null,
            bool requireFloor = false, bool lastResort = true, bool avoidHazards = false)
        {
            var groundedPawn = requireFloor && lead is Pawn leader && leader.Physics == EPhysics.PHYS_Walking &&
                HasFloorBelow(leader, leader.Location) ? p as Pawn : null;
            if (requireFloor && !lastResort && groundedPawn == null) return false;   // R1: only beside a grounded lead
            float d = lead.CollisionRadius + p.CollisionRadius + 10f;
            var c = Coords.FromRotation(new Rotator(0, lead.Rotation.Yaw, 0));
            Vector x = c.XAxis, y = c.YAxis;
            var offsets = index % 2 == 0 ? new[] { y * d, y * -d, x * -d, x * d } : new[] { y * -d, y * d, x * -d, x * d };
            for (int ring = 1; ring <= 2; ring++)
                foreach (var o in offsets)
                {
                    var spot = lead.Location + o * ring;
                    if (Overlaps(p, spot, others) || groundedPawn != null && !HasFloorBelow(groundedPawn, spot)) continue;
                    var old = p.Location;
                    if (FarMoveActor(p, spot, false, false))
                    {
                        if (Overlaps(p, p.Location, others) ||
                            groundedPawn != null && p.Location != spot && !HasFloorBelow(groundedPawn, p.Location) ||
                            avoidHazards && Hazardous(p))
                        {
                            FarMoveActor(p, old, false, true);
                            continue;
                        }
                        p.OldLocation = p.Location;
                        return true;
                    }
                }
            // R1 (co-op teleport to the host, §8a): requireFloor needs a grounded lead; no spot found → stay.
            if (!lastResort) return false;
            FarMoveActor(p, lead.Location, false, true);
            p.OldLocation = p.Location;
            return true;
        }

        /// <summary>R1 (§8a): the actor stands in a kill or pain zone (UE1 ZoneInfo) or a pain-causing PhysicsVolume (UE2).</summary>
        static bool Hazardous(Actor p) =>
            p.Region.Zone != null && (p.Region.Zone.bKillZone || p.Region.Zone.bPainZone) ||
            p.PhysicsVolume != null && p.PhysicsVolume.bPainCausing;

        bool HasFloorBelow(Pawn pawn, Vector spot)
        {
            var start = spot + new Vector(0f, 0f, 2f);
            var end = spot - new Vector(0f, 0f, pawn.MaxStepHeight + 2f);
            return !SingleLineCheck(out var floor, pawn, end, start, TraceFlags.World, pawn.GetCylinderExtent())
                && floor.Normal.Z >= pawn.fMinFloorZ;
        }

        static bool Overlaps(Actor p, Vector spot, System.Collections.Generic.IReadOnlyList<Actor> others)
        {
            if (others == null) return false;
            foreach (var o in others)
            {
                if (o == null || o == p) continue;
                var dv = o.Location - spot;
                if (dv.Size2D() < o.CollisionRadius + p.CollisionRadius && System.Math.Abs(dv.Z) < o.CollisionHeight + p.CollisionHeight) return true;
            }
            return false;
        }
    }
}

namespace HP.Sim.Engine
{
    public partial class LevelInfo
    {
        /// <summary>Co-op (AD1, not the original): the active player-1-only section (None = none); see World.BeginSoloSection.</summary>
        public Name SoloSection;
    }

    public partial class PlayerPawn
    {
        /// <summary>Co-op (AD1, not the original): spectating a player-1-only section (World.BeginSoloSection).</summary>
        public bool bSoloSpectator;
        /// <summary>Co-op: visibility and actor collision before spectating, restored when the section ends.</summary>
        public bool bSoloSavedHidden, bSoloSavedCollideActors, bSoloSavedBlockActors, bSoloSavedBlockPlayers;

        /// <summary>
        /// Hook (not the original): called after this pawn starts (true) or stops (false) spectating a player-1-only
        /// section; the game layer can idle or release its player state there.
        /// </summary>
        public virtual void OnSoloSpectate(bool spectating) { }
    }
}
