using System;
using System.Collections.Generic;

namespace HP.Sim.Engine
{
    public partial class Actor
    {
        /// <summary>
        /// Not the original (M4.7 online prediction): this actor belongs to the predicted set of a client's mirror world.
        /// While <see cref="World.PredictingSubset"/> is on, actors without it ignore probe events (Actor.IsProbing).
        /// Not saved; the predictor sets it.
        /// </summary>
        [NonSnapshot] public bool bPredicted;
    }
}

namespace HP.Sim
{
    using HP.Sim.Engine;

    /// <summary>
    /// Not the original (M4.7 online prediction, docs/milestones/M4.7.md §3–§4): ULevel::Tick restricted to the predicted
    /// set of a client's mirror world. Same clock, clamp, time dilation, parity, list order and owner-first rule as
    /// <see cref="Tick"/>; every other actor counts as already ticked and ignores probe events (touch, bump, trigger,
    /// timer...), so only the host decides about them. Actors spawned during a predicted tick get ids from
    /// <see cref="PredictedSpawnIdBase"/> on (never colliding with host ids); those spawned by a predicted actor are
    /// predicted too (World.SpawnActor), the others are destroyed silently at the end of the tick.
    /// </summary>
    public sealed partial class World
    {
        /// <summary>True during <see cref="TickPredicted"/> (and silent removals): events of unpredicted actors are muted.</summary>
        public bool PredictingSubset { get; private set; }

        /// <summary>First id handed to actors spawned while predicting (host ids stay far below).</summary>
        public const int PredictedSpawnIdBase = 1 << 30;
        int _predictedNextId = PredictedSpawnIdBase;

        readonly List<Actor> _predSpawned = new List<Actor>();

        /// <summary>
        /// One predicted tick: advances the world clock like <see cref="Tick"/> and ticks the actors flagged
        /// <see cref="Actor.bPredicted"/> (and predicted spawns) in list order. <paramref name="set"/> is updated:
        /// predicted spawns are appended, destroyed members removed. Inputs come from <see cref="Inputs"/> as usual.
        /// </summary>
        public void TickPredicted(List<Actor> set, float DeltaSeconds, ELevelTick TickType = ELevelTick.LEVELTICK_All)
        {
            Events.Clear();
            InvalidateColliders();
            if (DeltaSeconds < 0.005f) DeltaSeconds = 0.005f;
            else if (0.1f <= DeltaSeconds) DeltaSeconds = 0.1f;
            DeltaSeconds = DeltaSeconds * Level.TimeDilation;
            TimeFixed += (long)((double)DeltaSeconds * 4294967296.0);
            Level.TimeSeconds = (float)(TimeFixed * (1.0 / 4294967296.0));

            // Everything outside the set counts as ticked this frame (AActor::Tick returns at the parity test, so the
            // owner-first rule never ticks an unpredicted owner).
            // Party gates are host-driven. Rebuild the input mask from the freeze flags in the authoritative pawn state.
            _coopFrozenMask = 0;
            for (int i = 0; i < Actors.Count; i++)
            {
                var a = Actors[i];
                if (a != null && !a.bPredicted) a.bTicked = Ticked;
                else if (a is PlayerPawn p && !p.bDeleteMe && p.bCoopGatherFrozen && (uint)p.PlayerIndex < 32)
                    _coopFrozenMask |= 1u << p.PlayerIndex;
            }
            int hostNextId = NextActorId;
            NextActorId = _predictedNextId;
            int count0 = Actors.Count;
            PredictingSubset = true;
            InTick = true;
            try
            {
                for (int i = iFirstDynamicActor; i < Actors.Count; i++)
                {
                    var a = Actors[i];
                    if (a == null || a.bDeleteMe) continue;
                    if (i >= count0) { _predSpawned.Add(a); if (!a.bPredicted) continue; }
                    else if (!a.bPredicted) continue;
                    a.TickActor(DeltaSeconds, TickType);
                }
            }
            finally
            {
                InTick = false;
                _predictedNextId = NextActorId;
                NextActorId = hostNextId;
            }
            // Spawns: predicted ones join the set; the rest (a spell's effects, a pickup's sparkle...) are the host's.
            foreach (var a in _predSpawned)
            {
                if (a.bDeleteMe) continue;
                if (a.bPredicted) { if (!set.Contains(a)) set.Add(a); }
                else DestroyActor(a);
            }
            _predSpawned.Clear();
            PredictingSubset = false;
            // Audio device update as in Tick (song time of the predicted players; the host's MusicEvents set the songs).
            float realDt = Level.TimeDilation != 0f ? DeltaSeconds / Level.TimeDilation : DeltaSeconds;
            foreach (var a in set)
                if (a is PlayerPawn pp && !pp.bDeleteMe) pp.UpdateSong(realDt);
            Ticked = !Ticked;
            FrameCount++;
            CompactActors();
            set.RemoveAll(a => a == null || a.bDeleteMe);
        }

        /// <summary>Destroys an actor of the mirror world with its events muted (a predicted actor the host no longer has).</summary>
        public void RemoveSilently(Actor a)
        {
            if (a == null || a.bDeleteMe) return;
            bool was = PredictingSubset;
            PredictingSubset = true;
            a.bPredicted = false;
            a.bNoDelete = false;
            a.bStatic = false;
            DestroyActor(a);
            PredictingSubset = was;
            if (!InTick) CompactActors();
        }

        /// <summary>Removes actors flagged bDeleteMe from the list (outside a tick).</summary>
        internal void CompactDeleted() { if (!InTick) CompactActors(); }
    }
}
