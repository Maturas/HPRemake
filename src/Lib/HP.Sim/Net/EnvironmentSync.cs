using System;
using System.Collections.Generic;
using HP.Sim.Engine;

namespace HP.Sim.Net
{
    /// <summary>
    /// Not the original (M4.7 §3): what a client's mirror world needs of an actor it does not predict — where it is and
    /// how it collides. On Unity this comes from the existing actor-state snapshot section (ActorStateCodec, plus the
    /// collision flags); the engine-free tests capture it from the host world.
    /// </summary>
    public struct EnvActorState
    {
        public int Id;
        public Vector Location, Velocity;
        public Rotator Rotation;
        public float CollisionRadius, CollisionHeight;
        public EPhysics Physics;
        public EnvFlags Flags;
        /// <summary>False: the sender has no collision flags (Unity's actor-state section); the mirror keeps its own.</summary>
        public bool HasFlags;
    }

    [Flags]
    public enum EnvFlags : byte { None = 0, CollideActors = 1, BlockActors = 2, BlockPlayers = 4, Hidden = 8, CollideWorld = 16 }

    public struct EnvApplyResult
    {
        public int Applied, Moved;
        /// <summary>Colliding actors the host has and the mirror does not (ask for a full snapshot when this stays &gt; 0).</summary>
        public int MissingBlockers;
        /// <summary>Mirror actors the host no longer has (complete sets only): collision switched off.</summary>
        public int Retired;
        /// <summary>Predicted actors carried along by a moved base.</summary>
        public int Carried;
    }

    public static class EnvironmentSync
    {
        /// <summary>
        /// Host side: the environment of the dynamic actors that collide or ride on others, and the players' view targets
        /// (Harry turns and steers relative to his camera: Harry.UpdateRotation, screen-relative movement). Static geometry
        /// never moves.
        /// </summary>
        public static void Capture(World w, List<EnvActorState> into, Func<Actor, bool> skip = null)
        {
            into.Clear();
            HashSet<Actor> views = null;
            foreach (var a in w.Actors)
                if (a is PlayerPawn pp && !pp.bDeleteMe && pp.ViewTarget != null) (views ??= new HashSet<Actor>()).Add(pp.ViewTarget);
            for (int i = w.iFirstDynamicActor; i < w.Actors.Count; i++)
            {
                var a = w.Actors[i];
                if (a == null || a.bDeleteMe) continue;
                if (!a.bCollideActors && a.Base == null && (views == null || !views.Contains(a))) continue;
                if (skip != null && skip(a)) continue;
                into.Add(From(a));
            }
        }

        public static EnvActorState From(Actor a) => new EnvActorState
        {
            Id = a.ActorId,
            Location = a.Location,
            Velocity = a.Velocity,
            Rotation = a.Rotation,
            CollisionRadius = a.CollisionRadius,
            CollisionHeight = a.CollisionHeight,
            Physics = a.Physics,
            HasFlags = true,
            Flags = (a.bCollideActors ? EnvFlags.CollideActors : 0) | (a.bBlockActors ? EnvFlags.BlockActors : 0) |
                    (a.bBlockPlayers ? EnvFlags.BlockPlayers : 0) | (a.bHidden ? EnvFlags.Hidden : 0) |
                    (a.bCollideWorld ? EnvFlags.CollideWorld : 0),
        };

        /// <summary>
        /// Client side: writes the host's environment into the mirror world (fields only — no touch, encroach or base
        /// notifications; the mirror never ticks these actors). Predicted actors are left alone, except that one standing
        /// on a moved actor is carried by the same offset (as ULevel::MoveActor carries based actors). With
        /// <paramref name="complete"/> the list is every colliding dynamic actor of the host: mirror actors missing from
        /// it stop colliding.
        /// </summary>
        public static EnvApplyResult Apply(World w, IReadOnlyList<EnvActorState> states, bool complete,
                                           Dictionary<int, Actor> byIdCache = null)
        {
            var res = new EnvApplyResult();
            var byId = byIdCache ?? new Dictionary<int, Actor>(w.Actors.Count);
            byId.Clear();
            foreach (var a in w.Actors) if (a != null && !a.bDeleteMe) byId[a.ActorId] = a;
            HashSet<int> seen = complete ? new HashSet<int>() : null;
            foreach (var s in states)
            {
                seen?.Add(s.Id);
                if (!byId.TryGetValue(s.Id, out var a))
                {
                    if (s.HasFlags && (s.Flags & (EnvFlags.BlockActors | EnvFlags.BlockPlayers)) != 0 && (s.Flags & EnvFlags.CollideActors) != 0) res.MissingBlockers++;
                    continue;
                }
                if (a.bPredicted) continue;
                res.Applied++;
                var delta = s.Location - a.Location;
                bool moved = delta.X != 0f || delta.Y != 0f || delta.Z != 0f;
                if (moved)
                {
                    res.Moved++;
                    a.OldLocation = a.Location;
                    a.Location = s.Location;
                    foreach (var p in w.Actors)
                        if (p != null && p.bPredicted && p.Base == a) { p.Location = p.Location + delta; res.Carried++; }
                }
                a.Rotation = s.Rotation;
                a.Velocity = s.Velocity;
                a.CollisionRadius = s.CollisionRadius;
                a.CollisionHeight = s.CollisionHeight;
                a.Physics = s.Physics;
                a.bHidden = (s.Flags & EnvFlags.Hidden) != 0;
                if (!s.HasFlags) continue;
                a.bCollideActors = (s.Flags & EnvFlags.CollideActors) != 0;
                a.bBlockActors = (s.Flags & EnvFlags.BlockActors) != 0;
                a.bBlockPlayers = (s.Flags & EnvFlags.BlockPlayers) != 0;
            }
            if (complete)
            {
                for (int i = w.iFirstDynamicActor; i < w.Actors.Count; i++)
                {
                    var a = w.Actors[i];
                    if (a == null || a.bDeleteMe || a.bPredicted || !a.bCollideActors || seen.Contains(a.ActorId)) continue;
                    a.bCollideActors = a.bBlockActors = a.bBlockPlayers = false;
                    res.Retired++;
                }
            }
            w.InvalidateColliders();
            return res;
        }
    }

    /// <summary>
    /// Not the original (M4.7 §3): presentation-only offsets that hide prediction corrections. A correction adds
    /// (old − new) pose to the actor's offset; offsets decay exponentially with <see cref="TimeConstant"/>; a correction
    /// larger than <see cref="SnapDistance"/> (teleport, respawn, level change) snaps instead.
    /// </summary>
    public sealed class CorrectionSmoother
    {
        public struct Offset { public Vector Location; public float Yaw, Pitch, ViewYaw, ViewPitch; }

        public float TimeConstant = 0.1f;
        public float SnapDistance = 192f;
        /// <summary>Rotation offsets above this (rotator units, 8192 = 45°) snap.</summary>
        public int SnapAngle = 8192;
        readonly Dictionary<int, Offset> _off = new Dictionary<int, Offset>();

        public int Snaps { get; private set; }
        public int Corrections { get; private set; }

        public Offset Get(int id) => _off.TryGetValue(id, out var o) ? o : default;

        /// <summary>Records a correction of actor <paramref name="id"/> from the old predicted pose to the new one.</summary>
        public void Add(int id, Vector oldLoc, Vector newLoc, Rotator oldRot, Rotator newRot, Rotator oldView, Rotator newView, bool teleported)
        {
            var d = oldLoc - newLoc;
            float dy = Wrap(oldRot.Yaw - newRot.Yaw), dp = Wrap(oldRot.Pitch - newRot.Pitch);
            float vy = Wrap(oldView.Yaw - newView.Yaw), vp = Wrap(oldView.Pitch - newView.Pitch);
            if (d.X == 0f && d.Y == 0f && d.Z == 0f && dy == 0f && dp == 0f && vy == 0f && vp == 0f) return;
            Corrections++;
            var o = Get(id);
            o.Location = o.Location + d;
            o.Yaw += dy; o.Pitch += dp; o.ViewYaw += vy; o.ViewPitch += vp;
            if (teleported || o.Location.Size() > SnapDistance || Math.Abs(o.Yaw) > SnapAngle || Math.Abs(o.ViewYaw) > SnapAngle
                || Math.Abs(o.Pitch) > SnapAngle || Math.Abs(o.ViewPitch) > SnapAngle)
            {
                Snaps++;
                _off.Remove(id);
                return;
            }
            _off[id] = o;
        }

        /// <summary>
        /// Not the original (online prediction): when &gt; 0, one <see cref="Advance"/> removes at most this many units of a
        /// location offset (the drawn pose then never jumps more than that per drawn frame, whatever the frame rate; a large
        /// correction glides out over more frames). 0 = only the exponential decay.
        /// </summary>
        public float MaxStep;

        /// <summary>Decays every offset by one presentation step of <paramref name="dt"/> seconds.</summary>
        public void Advance(float dt)
        {
            if (_off.Count == 0) return;
            float k = (float)Math.Exp(-dt / TimeConstant);
            var keys = new List<int>(_off.Keys);
            foreach (var id in keys)
            {
                var o = _off[id];
                float size = o.Location.Size();
                if (MaxStep > 0f && size * (1f - k) > MaxStep) o.Location = o.Location * ((size - MaxStep) / size);
                else o.Location = o.Location * k;
                o.Yaw *= k; o.Pitch *= k; o.ViewYaw *= k; o.ViewPitch *= k;
                if (o.Location.Size() < 0.01f && Math.Abs(o.Yaw) < 1f && Math.Abs(o.ViewYaw) < 1f && Math.Abs(o.Pitch) < 1f && Math.Abs(o.ViewPitch) < 1f)
                    _off.Remove(id);
                else _off[id] = o;
            }
        }

        public void Clear() => _off.Clear();

        static float Wrap(int d) => (short)(d & 0xffff);
    }
}
