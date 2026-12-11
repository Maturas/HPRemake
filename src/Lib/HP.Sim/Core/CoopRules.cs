using System.Collections.Generic;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>What a touch volume does, for the co-op party rule (<see cref="World.CoopTouchGate"/>).</summary>
    public enum CoopPartyKind : byte { None, CutScene, LevelChange, ClosingMover, SoloSection }

    /// <summary>
    /// Co-op rules from the owner's online test (2026-11-12, work/BRIEF_COOP_FIXES.md C1–C3; spec
    /// docs/specs/coop-rules.md). **Not the original** (HP1 has one player): with one player nothing here changes
    /// anything (no touch is held, no pawn is hidden or moved).
    ///
    /// C1/C2 — cut scenes: the original's single "a cut scene is running" flag is player 1's HUD cut-scene mode
    /// (HPBase.baseHud.bCutSceneMode, read by the game layer through <see cref="PlayerPawn.CoopCutSceneRunning"/>).
    /// While it is on, every other player pawn is hidden, has no actor collision (touches nothing, blocks nothing) and
    /// gets no input; when it goes off they are placed beside player 1 (World.PlaceBeside, FindSpot as last resort),
    /// facing his way, and walk again. Synchronised once per tick before the actor loop (and at once on a cut-scene
    /// capture/release and on a join), so late joins, level-start scenes and snapshot restores are covered.
    ///
    /// C3 — party triggers: a touch by a player pawn on a volume whose effect is a cut scene, a level change or a closing
    /// mover is held until every living, active player pawn is present (touching the volume,
    /// or within <see cref="CoopPartyMargin"/> of its cylinder); a held volume is re-checked every tick while a player
    /// still touches it and fires as soon as the party is complete. Every other touch is delivered as before.
    /// </summary>
    public sealed partial class World
    {
        /// <summary>Horizontal/vertical slack (uu) around a party volume's cylinder within which a player counts as present.</summary>
        public const float CoopPartyMargin = 64f;

        /// <summary>True while player 1 is in a cut scene (co-op: the other players are hidden and frozen).</summary>
        public bool InCoopCutScene => Level != null && Level.bCoopCutScene;

        /// <summary>
        /// A pawn that counts for the party: a possessed player, not hidden by a cut scene, not spectating, alive, and able
        /// to touch volumes (actor collision on — a pawn that cannot touch anything is never waited for).
        /// </summary>
        public static bool IsActivePartyMember(Actor a) =>
            a is Pawn p && !p.bDeleteMe && PartySlot(p) >= 0 && p.Health > 0 && p.bCollideActors
            && (!(p is PlayerPawn player) || (!player.bSoloSpectator && !player.bCoopCutHidden));

        static int PartySlot(Pawn pawn) => pawn is PlayerPawn player ? player.PlayerIndex
            : pawn.XLevel?.IsUE2 == true && pawn.Controller is PlayerController controller ? controller.PlayerIndex : -1;

        int CountParty()
        {
            int n = 0;
            for (int ai = 0; ai < Actors.Count; ai++) if (IsActivePartyMember(Actors[ai])) n++;   // PERF round 3: index loops in this file (IL2CPP enumerator write barrier)
            return n;
        }

        // ------------------------------------------------------------------------------------------------ C1/C2

        /// <summary>
        /// Once per tick before the actor loop (and on cut-scene capture/release and joins): applies player 1's cut-scene
        /// mode to the other players (hide/freeze or place beside him and release) and re-checks held party volumes.
        /// </summary>
        public void CoopSync()
        {
            if (Level == null) return;
            PlayerPawn lead = null;
            bool coop = false;
            int ue2Players = 0;
            for (int ai = 0; ai < Actors.Count; ai++)
            {
                var a = Actors[ai];
                if (a is PlayerPawn p && !p.bDeleteMe)
                {
                    if (p.PlayerIndex == 0 && lead == null) lead = p;
                    else if (p.PlayerIndex >= 1) coop = true;
                }
                else if (IsUE2 && IsActivePartyMember(a)) ue2Players++;
            }
            bool cut = lead != null && lead.CoopCutSceneRunning();
            Level.bCoopCutScene = cut;
            // FB1210 C4/C8 (co-op, not the original): the UE2 game layer's cut-scene rule (HP3: partners hidden while a
            // scene holds the leading hero, placed beside him when it ends).
            if (IsUE2) Ue2CoopSync?.Invoke(this);
            if (coop)
            {
                int n = 0;
                List<Actor> placed = null;
                foreach (var a in Actors.ToArray())
                {
                    if (!(a is PlayerPawn p) || p.bDeleteMe || p.PlayerIndex < 1 || p.bSoloSpectator) continue;
                    if (cut && !p.bCoopCutHidden) HideForCutScene(p);
                    else if (!cut && p.bCoopCutHidden)
                    {
                        if (placed == null) { placed = new List<Actor>(); if (lead != null) placed.Add(lead); }
                        ReleaseAfterCutScene(p, lead, n++, placed);
                        placed.Add(p);
                    }
                    // Safety net: no cut scene, not hidden, not spectating — the pawn must be playable (e.g. hidden by a
                    // cut scene, then spectating a lesson the scene started, then shown again by the section's end).
                    else if (!cut && !p.bCoopCutHidden) p.CoopEnsureReleased();
                }
            }
            bool gather = coop || ue2Players > 1;
            if (gather) CoopTeleports();
            RecheckPartyGates();
            UpdateGatherFreeze(gather);
        }

        // ------------------------------------------------------------------------------------------------ gather (§8)

        /// <summary>
        /// FB1210 C4/C8 (co-op, not the original): the UE2 game's cut-scene rule, run by every <see cref="CoopSync"/> before
        /// the teleports and held volumes (HP3: HP.Game.HP3.Hp3Coop.SyncScenes, set by Hp3Coop.Attach). Null: none.
        /// </summary>
        [NonSnapshot] public System.Action<World> Ue2CoopSync;

        /// <summary>Players frozen at a held party volume, one bit per PlayerIndex (recomputed by every CoopSync).</summary>
        [NonSnapshot] uint _coopFrozenMask;

        /// <summary>
        /// Co-op gather triggers (owner decision 2026-11-19, docs/specs/coop-rules.md §8; not the original): a player
        /// touching a held party volume is frozen in place until the party is complete (or the volume is dropped) — he
        /// turns and looks, but does not move, strafe, jump or duck. Recomputed once per tick before the actor loop from
        /// the held volumes, so it is the same on every machine that runs the simulation. With one player nobody is held.
        /// </summary>
        void UpdateGatherFreeze(bool coop)
        {
            uint previous = _coopFrozenMask;
            _coopFrozenMask = 0;
            if (!coop)
            {
                // a partner left: whoever was frozen is free (one player is never held)
                for (int ai = 0; ai < Actors.Count; ai++) if (Actors[ai] is PlayerPawn q && q.bCoopGatherFrozen) q.bCoopGatherFrozen = false;
                return;
            }
            bool party = CountParty() > 1;
            for (int ai = 0; ai < Actors.Count; ai++)
            {
                if (!(Actors[ai] is Pawn p) || p.bDeleteMe) continue;
                int slot = PartySlot(p);
                if ((uint)slot >= 32) continue;
                bool frozen = party && WaitingForParty(p);
                bool wasFrozen = p is PlayerPawn oldPlayer ? oldPlayer.bCoopGatherFrozen : (previous & (1u << slot)) != 0;
                if (frozen && !wasFrozen)
                {
                    // stop where he stands (the walk's momentum would carry him out of the volume)
                    p.Velocity = new Vector(0f, 0f, p.Velocity.Z);
                    p.Acceleration = Vector.Zero;
                }
                if (p is PlayerPawn player) player.bCoopGatherFrozen = frozen;
                if (frozen) _coopFrozenMask |= 1u << slot;
            }
        }

        /// <summary>The movement part of a frozen player's input is dropped; turning, looking and the buttons stay.</summary>
        void CoopFreezeInput(ref InputFrame f)
        {
            f.aBaseY = 0f; f.aForward = 0f; f.aStrafe = 0f; f.aUp = 0f; f.aBaseZ = 0f; f.aArrowUp = 0f;
            f.bStrafe = 0; f.bDuck = 0;
            if (IsUE2 && f.ExecJump) f.ExecAltFire = false;  // HP3's jump binding also invokes WingFlap/AltFire.
            f.ExecJump = false;
        }

        /// <summary>
        /// The player <paramref name="p"/> would teleport to (co-op gather, §8): the lowest-slot other active party member
        /// frozen at a held party volume; null when <paramref name="p"/> is frozen himself, not an active party member, or
        /// nobody waits.
        /// </summary>
        public Pawn CoopTeleportTarget(Pawn p)
        {
            if (!IsActivePartyMember(p) || GatherFrozen(p)) return null;
            Pawn best = null;
            for (int ai = 0; ai < Actors.Count; ai++)
                if (Actors[ai] is Pawn q && q != p && IsActivePartyMember(q) && GatherFrozen(q) && (best == null || PartySlot(q) < PartySlot(best))) best = q;
            return best;
        }

        bool GatherFrozen(Pawn pawn)
        {
            if (pawn is PlayerPawn player) return player.bCoopGatherFrozen;
            int slot = PartySlot(pawn);
            return (uint)slot < 32 && (_coopFrozenMask & (1u << slot)) != 0;
        }

        /// <summary>The slot of <see cref="CoopTeleportTarget"/> (−1: no teleport offered to <paramref name="p"/>).</summary>
        public int CoopTeleportTargetSlot(Pawn p) => CoopTeleportTarget(p) is Pawn target ? PartySlot(target) : -1;

        /// <summary>Custom event data of a co-op teleport: "CoopTeleport:&lt;from slot&gt;:&lt;to slot&gt;" (Source = the teleported pawn).</summary>
        public const string CoopTeleportEvent = "CoopTeleport";

        /// <summary>
        /// Owner rule R1 (2026-12-10, docs/specs/coop-rules.md §8a; **not the original**): in online co-op a guest's teleport
        /// action always works — with nobody waiting at a gather trigger it brings him beside the host (player 1). Set by
        /// the presentation on the online host's simulation (GameSession); off offline and in local co-op. The prompt stays
        /// gather-only (<see cref="CoopTeleportTarget"/> is unchanged).
        /// </summary>
        [NonSnapshot] public bool CoopTeleportToHostAlways;

        /// <summary>
        /// R1: the host's pawn <paramref name="p"/> may teleport to with nobody waiting — player 1's pawn when it is an active
        /// party member standing on the ground (not jumping, flying, swimming or held by a cut scene), and
        /// <paramref name="p"/> is another active party member who is not frozen at a gather trigger, while no cut scene
        /// or player-1-only section runs. Null otherwise.
        /// </summary>
        public Pawn CoopHostTeleportTarget(Pawn p)
        {
            if (!CoopTeleportToHostAlways || InCoopCutScene || InSoloSection) return null;
            if (!IsActivePartyMember(p) || PartySlot(p) <= 0 || GatherFrozen(p)) return null;
            for (int ai = 0; ai < Actors.Count; ai++)
                if (Actors[ai] is Pawn q && q != p && PartySlot(q) == 0 && IsActivePartyMember(q))
                    return q.Physics == EPhysics.PHYS_Walking && !q.bHidden ? q : null;
            return null;
        }

        /// <summary>
        /// Co-op gather (§8): every player whose input this tick has the teleport edge (InputFrame.ExecCoopTeleport) and
        /// who has a target is placed beside it (World.PlaceBeside: right, left, behind, in front; fits the world),
        /// facing its way. Runs in CoopSync before the held volumes are re-checked, so a teleport that completes the party
        /// fires the volume in the same tick.
        /// </summary>
        void CoopTeleports()
        {
            bool requested = false;
            foreach (var input in Inputs)
                if ((input.ExecCustom & InputFrame.ExecCoopTeleport) != 0) { requested = true; break; }
            if (!requested) return;
            List<Actor> placed = null;
            int n = 0;
            foreach (var a in Actors.ToArray())
            {
                if (!(a is Pawn p) || p.bDeleteMe) continue;
                int slot = PartySlot(p);
                if (slot < 0 || (GetInput(slot).ExecCustom & InputFrame.ExecCoopTeleport) == 0) continue;
                var target = CoopTeleportTarget(p);
                bool toHost = false;
                if (target == null && (target = CoopHostTeleportTarget(p)) != null) toHost = true;   // R1 (§8a)
                if (target == null) continue;
                if (placed == null)
                {
                    placed = new List<Actor>();
                    foreach (var b in Actors) if (b is Pawn f && GatherFrozen(f)) placed.Add(f);
                }
                // R1: beside the host only on a floor, never in a pain/kill zone, never on the host's own spot (no fallback):
                // without such a spot nothing happens.
                if (toHost)
                {
                    if (!placed.Contains(target)) placed.Add(target);
                    if (!PlaceBeside(p, target, n, placed, requireFloor: true, lastResort: false, avoidHazards: true)) continue;
                    n++;
                }
                else PlaceBeside(p, target, n++, placed);
                placed.Add(p);
                var r = new Rotator(0, target.Rotation.Yaw, 0);
                p.SetRotation(r);
                p.DesiredRotation = r;
                if (p is PlayerPawn player) player.ViewRotation = r;
                else if (p.Controller is PlayerController controller) { controller.SetRotation(r); controller.DesiredRotation = r; }
                p.Velocity = Vector.Zero;
                p.Acceleration = Vector.Zero;
                Emit(new SimEvent(SimEventKind.Custom, p, CoopTeleportEvent + ":" + slot + ":" + PartySlot(target), 0f));
            }
        }

        void HideForCutScene(PlayerPawn p)
        {
            p.bCoopCutHidden = true;
            p.bCoopSavedHidden = p.bHidden;
            p.bCoopSavedCollideActors = p.bCollideActors;
            p.bCoopSavedBlockActors = p.bBlockActors;
            p.bCoopSavedBlockPlayers = p.bBlockPlayers;
            p.SetCollision(false, false, false);
            p.bHidden = true;
            p.Velocity = Vector.Zero;
            p.Acceleration = Vector.Zero;
            p.OnCoopCutScene(true);
        }

        void ReleaseAfterCutScene(PlayerPawn p, PlayerPawn lead, int index, List<Actor> placed)
        {
            p.bCoopCutHidden = false;
            if (lead != null && lead != p)
            {
                PlaceBeside(p, lead, index, placed);
                var r = new Rotator(0, lead.Rotation.Yaw, 0);
                p.SetRotation(r);
                p.DesiredRotation = r;
                p.ViewRotation = r;
            }
            p.bHidden = p.bCoopSavedHidden;
            p.SetCollision(p.bCoopSavedCollideActors, p.bCoopSavedBlockActors, p.bCoopSavedBlockPlayers);
            p.Velocity = Vector.Zero;
            p.Acceleration = Vector.Zero;
            p.OnCoopCutScene(false);
        }

        // ------------------------------------------------------------------------------------------------ C3

        /// <summary>
        /// Called by <see cref="Actor.Touch"/> before a touch is delivered: false holds the touch of
        /// <paramref name="other"/> on <paramref name="gate"/> (a party volume while the party is not complete).
        /// </summary>
        public bool CoopTouchGate(Actor gate, Actor other)
        {
            if (IsUE2 && gate is not Trigger) return true;
            if (!(other is Pawn pp) || PartySlot(pp) < 0) return true;
            if (CountParty() <= 1) return true;
            if (gate is Trigger tr && !tr.IsRelevant(other)) return true;
            var kind = CoopPartyGateKind(gate);
            // A player-1-only section gathers the party itself (partners spectate, then stand beside player 1 when it
            // ends): holding its start only kept chess / the potion puzzle from starting (lead, Chapter 5 tour 2026-11-13).
            if (kind == CoopPartyKind.None || kind == CoopPartyKind.SoloSection) return true;
            if (PartyPresent(gate)) return true;
            HoldPartyGate(gate);
            return false;
        }

        /// <summary>The party effect of touching <paramref name="gate"/> (the classification table of docs/specs/coop-rules.md §3).</summary>
        public static CoopPartyKind CoopPartyGateKind(Actor gate)
        {
            var k = gate.CoopPartyEffect(true, false);
            if (k != CoopPartyKind.None) return k;
            // Engine.Trigger.Touch → Activate: everything its Event reaches (through Dispatchers and Counters).
            if (gate is Trigger t) return ChainKind(t, t.bTriggerOnceOnly, 0, new HashSet<Actor>());
            return CoopPartyKind.None;
        }

        static CoopPartyKind ChainKind(Actor relay, bool onceOnly, int depth, HashSet<Actor> seen)
        {
            if (depth > 6 || !seen.Add(relay)) return CoopPartyKind.None;
            var tags = new List<Name>();
            if (relay is Dispatcher d) { foreach (var n in d.OutEvents) if (!n.IsNone) tags.Add(n); }
            else if (!relay.Event.IsNone) tags.Add(relay.Event);
            foreach (var tag in tags)
                foreach (var target in relay.XLevel.AllActors<Actor>(tag))
                {
                    var k = target.CoopPartyEffect(false, onceOnly);
                    if (k == CoopPartyKind.None && (target is Dispatcher || target is Counter))
                        k = ChainKind(target, onceOnly, depth + 1, seen);
                    if (k != CoopPartyKind.None) return k;
                }
            return CoopPartyKind.None;
        }

        /// <summary>Every active party member touches <paramref name="gate"/> or stands within the margin of its cylinder.</summary>
        public bool PartyPresent(Actor gate)
        {
            for (int ai = 0; ai < Actors.Count; ai++)
            {
                var a = Actors[ai];
                if (!IsActivePartyMember(a)) continue;
                bool touching = false;
                for (int i = 0; i < 4; i++) if (gate.Touching[i] == a) touching = true;
                if (touching) continue;
                if (IsKwV79 && gate.CollideType == ECollideType.CT_Box)
                {
                    // HP2 has narrow, rotated party volumes. Use their actual collision shape for the margin.
                    if (a.IsOverlappingKw(gate, CoopPartyMargin)) continue;
                    return false;
                }
                var dv = a.Location - gate.Location;
                if (dv.Size2D() < gate.CollisionRadius + a.CollisionRadius + CoopPartyMargin
                    && System.Math.Abs(dv.Z) < gate.CollisionHeight + a.CollisionHeight + CoopPartyMargin) continue;
                return false;
            }
            return true;
        }

        /// <summary>Whether this player is touching a trigger held for the rest of the party.</summary>
        public bool WaitingForParty(Pawn player)
        {
            if (Level == null || !IsActivePartyMember(player)) return false;
            foreach (var gate in Level.CoopHeldGates)
            {
                if (gate == null || gate.bDeleteMe || !gate.bCollideActors) continue;
                foreach (var touching in gate.Touching)
                    if (touching == player) return true;
            }
            return false;
        }

        void HoldPartyGate(Actor gate)
        {
            var held = Level.CoopHeldGates;
            int free = -1;
            for (int i = 0; i < held.Length; i++)
            {
                if (held[i] == gate) return;
                if (free < 0 && (held[i] == null || held[i].bDeleteMe)) free = i;
            }
            if (free >= 0) held[free] = gate;
        }

        void RecheckPartyGates()
        {
            var held = Level.CoopHeldGates;
            for (int i = 0; i < held.Length; i++)
            {
                var g = held[i];
                if (g == null) continue;
                if (g.bDeleteMe || !g.bCollideActors) { held[i] = null; continue; }
                // Player 1's touch first (O2: HP2 cut scenes start only from player 1's touch — a partner's delivered touch
                // would be ignored and the held scene lost while player 1 still stands in it), else the first partner's.
                Actor toucher = null;
                for (int j = 0; j < 4; j++)
                    if (IsActivePartyMember(g.Touching[j]) && (toucher == null || PartySlot((Pawn)g.Touching[j]) == 0)) toucher = g.Touching[j];
                if (toucher == null) { held[i] = null; continue; }
                if (CountParty() > 1 && !PartyPresent(g)) continue;
                held[i] = null;
                // The original first-touch check must not suppress a touch already accepted before the party arrived.
                if (IsUE2 && g is Trigger trigger) trigger.ProcessTrigger(toucher, (Pawn)toucher);
                else g.Touch(toucher);
            }
        }
    }
}

namespace HP.Sim.Engine
{
    public partial class LevelInfo
    {
        /// <summary>Co-op (not the original): player 1 is in a cut scene (World.CoopSync).</summary>
        public bool bCoopCutScene;
        /// <summary>Co-op (not the original): party volumes whose touch is held until the whole party is present.</summary>
        public Actor[] CoopHeldGates = new Actor[8];
    }

    public partial class Actor
    {
        /// <summary>
        /// Co-op party rule (not the original): what this actor does when a player touches it (<paramref name="touched"/>)
        /// or when a touched Engine.Trigger's Event reaches it (<paramref name="onceOnly"/>: that trigger is one-shot).
        /// Game classes override it (cut scenes, level changes, player-1-only sections).
        /// </summary>
        public virtual CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly) => CoopPartyKind.None;
    }

    public partial class Mover
    {
        /// <summary>
        /// Co-op party rule (not the original): a toggle mover (TriggerToggle and the KW variants) moved by a one-shot
        /// touch trigger is a permanent change of the way (a door or gate closing behind Harry, a floor giving way): it
        /// waits for the party. Timed/controlled movers (TriggerOpenTimed, TriggerControl, TriggerPound, bump movers)
        /// reopen by themselves and stay per Harry.
        /// </summary>
        public override CoopPartyKind CoopPartyEffect(bool touched, bool onceOnly)
        {
            if (touched || !onceOnly) return CoopPartyKind.None;
            var s = GetStateName().Text;
            return s != null && s.EndsWith("TriggerToggle", System.StringComparison.OrdinalIgnoreCase) ? CoopPartyKind.ClosingMover : CoopPartyKind.None;
        }
    }

    public partial class PlayerPawn
    {
        /// <summary>Co-op (not the original): hidden and frozen while player 1 is in a cut scene (World.CoopSync).</summary>
        public bool bCoopCutHidden;
        /// <summary>Co-op: visibility and actor collision before the cut scene, restored when it ends.</summary>
        public bool bCoopSavedHidden, bCoopSavedCollideActors, bCoopSavedBlockActors, bCoopSavedBlockPlayers;
        /// <summary>
        /// Co-op gather (not the original, owner 2026-11-19): frozen at a held party volume — turns and looks, does not
        /// move (World.UpdateGatherFreeze); the other players are offered a teleport to him.
        /// </summary>
        public bool bCoopGatherFrozen;

        /// <summary>
        /// Co-op hook (not the original): true while this pawn (player 1's) is in a cut scene — the game's single source
        /// of truth (HP1: baseHud.bCutSceneMode). Default false.
        /// </summary>
        public virtual bool CoopCutSceneRunning() => false;

        /// <summary>Co-op hook (not the original): called after this pawn was hidden for (true) / released after (false) a cut scene.</summary>
        public virtual void OnCoopCutScene(bool hidden) { }

        /// <summary>
        /// Co-op hook (not the original): called every tick for players 2/3 while no cut scene runs and they are neither
        /// hidden nor spectating; the game layer leaves any cut-scene state it put them in.
        /// </summary>
        public virtual void CoopEnsureReleased() { }
    }
}
