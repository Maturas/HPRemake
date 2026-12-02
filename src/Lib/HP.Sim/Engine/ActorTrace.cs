using System.Collections.Generic;
using HP.Sim.Collision;

namespace HP.Sim.Engine
{
    /// <summary>An axis-aligned world box (KW Core.Object struct BoundingBox: Min, Max, IsValid).</summary>
    public struct CollisionBox
    {
        public Vector Min, Max;
        public bool IsValid;
        public Vector Center => (Max - Min) / 2f + Min;
    }

    /// <summary>
    /// Engine.Actor trace and visibility natives (moved from the magic port's MagicNatives in the M3 finish; behaviour
    /// unchanged, MagicTests/M3 traces prove it). docs/specs/sim-core.md §8.
    /// </summary>
    public partial class Actor
    {
        /// <summary>
        /// Engine.Actor.Trace (native 277, AActor::execTrace Engine.dll!0x10c350): ULevel::SingleLineCheck from
        /// TraceStart to TraceEnd with Extent; actors when bTraceActors (TRACE_AllColliding | TRACE_ZoneChanging), else
        /// the world only. Returns the hit actor (the LevelInfo for the level), null when nothing is hit. The script
        /// defaults (TraceStart = Location, bTraceActors = bCollideActors) are the caller's (overload below).
        /// **uncertain**: the flag choice is stock UE1 (the decompile hides the call's flag argument).
        /// </summary>
        public Actor Trace(out Vector HitLocation, out Vector HitNormal, Vector TraceEnd, Vector TraceStart, bool bTraceActors, Vector Extent = default)
        {
            uint flags = bTraceActors ? (TraceFlags.AllColliding | TraceFlags.ZoneChanging) : TraceFlags.World;
            XLevel.SingleLineCheck(out var hit, this, TraceEnd, TraceStart, flags, Extent);
            HitLocation = hit.Location;
            HitNormal = hit.Normal;
            return hit.Actor;
        }

        /// <summary>Engine.Actor.Trace with the script defaults: from Location, actors when bCollideActors.</summary>
        public Actor Trace(out Vector HitLocation, out Vector HitNormal, Vector TraceEnd)
            => Trace(out HitLocation, out HitNormal, TraceEnd, Location, bCollideActors);

        /// <summary>
        /// Engine.Actor.FastTrace (native 548, AActor::execFastTrace Engine.dll!0x10c610): Level.Model.FastLineCheck
        /// from TraceStart (default Location) to TraceEnd — true when the BSP does not block the line (actors ignored).
        /// </summary>
        public bool FastTrace(Vector TraceEnd, Vector? TraceStart = null)
        {
            var m = XLevel?.Model;
            if (m == null) return true;
            var r = CheckResult.NoHit;
            return m.LineCheck(ref r, null, TraceEnd, TraceStart ?? Location, Vector.Zero, 0);
        }

        /// <summary>
        /// foreach TraceActors(class'Actor', A, HitLoc, HitNorm, End, Start, Extent) (AActor::execTraceActors,
        /// Engine.dll!0x10dc30): ULevel::MultiLineCheck over the level and all colliding actors, nearest first; the level
        /// itself is reported as the LevelInfo. Results without an actor are skipped.
        /// </summary>
        public IEnumerable<CheckResult> TraceActors(Vector TraceEnd, Vector TraceStart, Vector Extent = default)
        {
            foreach (var h in XLevel.MultiLineCheck(TraceEnd, TraceStart, Extent, true, Level))
                if (h.Actor != null) yield return h;
        }

        /// <summary>
        /// foreach VisibleActors(class'Actor', A, Radius, Loc) (AActor::execVisibleActors, Engine.dll!0x10e2f0): every
        /// non-hidden actor (Radius 0 = unlimited, else closer than Radius) whose location the BSP does not hide from
        /// Loc (default Location; Model FastLineCheck), in actor-list order. **uncertain**: stock UE1 filter order.
        /// </summary>
        public IEnumerable<Actor> VisibleActors(float Radius = 0f, Vector? Loc = null)
        {
            var from = Loc ?? Location;
            var list = XLevel.Actors;
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                if (a == null || a.bDeleteMe || a.bHidden) continue;
                if (Radius != 0f && (a.Location - from).SizeSquared() >= Radius * Radius) continue;
                if (!FastTrace(a.Location, from)) continue;
                yield return a;
            }
        }

        /// <summary>
        /// foreach VisibleCollidingActors(class'Actor', A, Radius, Loc, bIgnoreHidden) (native 312, M4.1): every
        /// colliding actor (bCollideActors) closer than Radius to Loc (default Location) that the BSP does not hide from
        /// Loc (FastLineCheck), skipping hidden ones with bIgnoreHidden, in actor-list order. **uncertain**: UE1 takes the
        /// candidates from the collision hash (ActorRadiusCheck, its order and its exact distance test); the actor-list
        /// order and centre distance are used here.
        /// </summary>
        public IEnumerable<Actor> VisibleCollidingActors(float Radius, Vector? Loc = null, bool bIgnoreHidden = false)
        {
            var from = Loc ?? Location;
            var list = XLevel.Actors;
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                if (a == null || a.bDeleteMe || !a.bCollideActors) continue;
                if (bIgnoreHidden && a.bHidden) continue;
                if ((a.Location - from).SizeSquared() >= Radius * Radius) continue;
                if (!FastTrace(a.Location, from)) continue;
                yield return a;
            }
        }

        /// <summary>
        /// Engine.Actor.HurtRadius (script, final): every visible colliding actor within DamageRadius of HitLocation
        /// (except this one, and only where HurtRadiusCallBack agrees) takes damage scaled by 1 − max(0, (dist −
        /// its CollisionRadius)/DamageRadius), at its side facing the blast, with the scaled momentum. Re-entry guarded by
        /// bHurtEntry. The victims are collected first (the script iterator walks the hash while TakeDamage runs).
        /// </summary>
        public void HurtRadius(float DamageAmount, float DamageRadius, Name DamageName, float Momentum, Vector HitLocation)
        {
            if (bHurtEntry) return;
            bHurtEntry = true;
            var victims = new List<Actor>(VisibleCollidingActors(DamageRadius, HitLocation));
            foreach (var Victims in victims)
            {
                if (Victims == this || Victims.bDeleteMe) continue;
                if (!HurtRadiusCallBack(Victims)) continue;
                Vector dir = Victims.Location - HitLocation;
                float dist = UMath.FMax(1f, dir.Size());
                dir = dir / dist;
                float damageScale = 1f - UMath.FMax(0f, (dist - Victims.CollisionRadius) / DamageRadius);
                Victims.TakeDamage(UMath.Ftol(damageScale * DamageAmount), Instigator,
                    Victims.Location - 0.5f * (Victims.CollisionHeight + Victims.CollisionRadius) * dir,
                    damageScale * Momentum * dir, DamageName);
            }
            bHurtEntry = false;
        }

        /// <summary>Engine.Actor.HurtRadiusCallBack (KW): true = HurtRadius hurts this actor.</summary>
        public virtual bool HurtRadiusCallBack(Actor a) => true;

        /// <summary>
        /// The vertical mesh offset of USkeletalMesh::GetMeshCoords (Engine.dll!0x11aba0, M4.1 owner feedback F2), KW's
        /// bAlignBottom ("align bottoms of object visual and collision bounds, only if bCollideWorld and not CT_Shape;
        /// otherwise aligns centers", Engine/Actor.uc): when bAlignBottom and bCollideWorld (collision bits 0x20 and 0x2
        /// at actor+0x1dc), Physics ≠ PHYS_None (byte +0x30) and CollideType ≠ CT_Shape (+0x1d8 ≠ 3), the mesh is drawn
        /// at Location + PrePivot + (0, 0, (Origin.Z − BoundingBox.Min.Z)·Scale.Z·DrawScale − (CollisionHeight + 2.5)),
        /// i.e. its bounding box bottom sits 2.5 uu below the bottom of the collision cylinder; otherwise 0 (mesh origin
        /// at Location + PrePivot). World Z, before the actor rotation. 0 without mesh data.
        /// </summary>
        public float MeshAlignOffsetZ()
        {
            if (!bAlignBottom || !bCollideWorld || Physics == EPhysics.PHYS_None || CollideType == ECollideType.CT_Shape) return 0f;
            if (Mesh.IsNone || !(XLevel?.Anims is IMeshCollisionData md)) return 0f;
            if (!md.TryGetMeshCollisionBox(Mesh, DrawScale, out var min, out _)) return 0f;
            return -min.Z - (CollisionHeight + 2.5f);
        }

        /// <summary>
        /// Engine.Actor.GetWorldCollisionBox(bUseMesh) (KW native, AActor::execGetWorldCollisionBox Engine.dll!0x10a630):
        /// with bUseMesh the primitive is the actor's Mesh, else its Brush, else GetPrimitive(); without it
        /// GetPrimitive(); then the primitive's GetCollisionBoundingBox(Owner, 1) (vtable +0x60, the third argument is
        /// always 1). For a mesh that is the mesh bounding box placed in the world (<see cref="MeshWorldBox"/>).
        /// Otherwise (no mesh, or no mesh data loaded) the cylinder Location ± (R, R, H), or ± (CollisionRadius,
        /// CollisionWidth, CollisionHeight) unrotated for CT_Box. Not the original (**uncertain**): a CT_Box is
        /// rotated before its AABB is taken (UBox::GetCollisionBoundingBox !0xfde10) and a Brush (mover) takes
        /// UModel's box — neither is reached by the ported callers (Target, baseSpell: bUseMesh on chests,
        /// characters, props).
        /// </summary>
        public CollisionBox GetWorldCollisionBox(bool bUseMesh = true)
        {
            // GetPrimitive() (AActor::GetPrimitive !0x7a840) is the mesh too for a CT_Shape actor with a mesh
            if ((bUseMesh || CollideType == ECollideType.CT_Shape) && !Mesh.IsNone && MeshWorldBox(out var mb)) return mb;
            float rx = CollisionRadius, ry = CollideType == ECollideType.CT_Box ? CollisionWidth : CollisionRadius, h = CollisionHeight;
            var e = new Vector(rx, ry, h);
            return new CollisionBox { Min = Location - e, Max = Location + e, IsValid = true };
        }

        /// <summary>
        /// The mesh's bounding box in the world, GetCollisionBoundingBox(Owner, 1):
        /// * USkeletalMesh (Engine.dll!0x11b560): FBox(BoundingBox, GetMeshCoords(Owner)) — each raw corner
        ///   (p − Origin) × (DrawScale·Scale.X·Fatness/128, −DrawScale·Scale.Y·Fatness/128, DrawScale·Scale.Z)
        ///   (USkeletalMesh::GetMeshCoords !0x11aba0: Y mirrored), turned by RotOrigin, moved by PrePivot plus the
        ///   bAlignBottom drop (<see cref="MeshAlignOffsetZ"/>), turned by the actor Rotation, moved by Location;
        /// * UMesh / ULodMesh (!0xb81b0): the corners (BoundingBox − Origin) × DrawScale × Scale, turned by RotOrigin
        ///   and the actor Rotation, moved by Location + PrePivot.
        /// The result is the axis-aligned box of the eight placed corners (FBox::TransformBy). False without mesh data.
        /// </summary>
        public bool MeshWorldBox(out CollisionBox box)
        {
            box = default;
            if (Mesh.IsNone || !(XLevel?.Anims is IMeshCollisionData md) || !md.TryGetMeshBounds(Mesh, out var b)) return false;
            Vector s;
            Vector offset;
            if (b.Skeletal)
            {
                float fat = Fatness * 0.0078125f;
                s = new Vector(DrawScale * b.Scale.X * fat, -(DrawScale * b.Scale.Y * fat), DrawScale * b.Scale.Z);
                offset = PrePivot + new Vector(0f, 0f, MeshAlignOffsetZ());
            }
            else
            {
                s = new Vector(DrawScale * b.Scale.X, DrawScale * b.Scale.Y, DrawScale * b.Scale.Z);
                offset = Vector.Zero;
            }
            var ro = Coords.FromRotation(b.RotOrigin);
            var ra = Coords.FromRotation(Rotation);
            Vector min = default, max = default;
            for (int i = 0; i < 8; i++)
            {
                var c = new Vector((i & 1) == 0 ? b.Min.X : b.Max.X, (i & 2) == 0 ? b.Min.Y : b.Max.Y, (i & 4) == 0 ? b.Min.Z : b.Max.Z);
                var l = new Vector((c.X - b.Origin.X) * s.X, (c.Y - b.Origin.Y) * s.Y, (c.Z - b.Origin.Z) * s.Z);
                l = ro.XAxis * l.X + ro.YAxis * l.Y + ro.ZAxis * l.Z + offset;
                var wv = ra.XAxis * l.X + ra.YAxis * l.Y + ra.ZAxis * l.Z;
                if (!b.Skeletal) wv = wv + PrePivot;
                wv = wv + Location;
                if (i == 0) { min = max = wv; continue; }
                min = new Vector(System.Math.Min(min.X, wv.X), System.Math.Min(min.Y, wv.Y), System.Math.Min(min.Z, wv.Z));
                max = new Vector(System.Math.Max(max.X, wv.X), System.Math.Max(max.Y, wv.Y), System.Math.Max(max.Z, wv.Z));
            }
            box = new CollisionBox { Min = min, Max = max, IsValid = true };
            return true;
        }
    }
}
