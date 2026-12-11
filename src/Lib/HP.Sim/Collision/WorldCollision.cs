using System;
using System.Collections.Generic;
using HP.Sim.Collision;
using HP.Sim.Engine;

namespace HP.Sim
{
    // ULevel collision and movement natives (Engine.dll UnLevAct.cpp / UnTrace.cpp ports). The collision hash is
    // replaced by a scan of the actor list in list order; results are sorted by Time like the original.
    public sealed partial class World
    {
        // ------------------------------------------------------------------------------------------------
        // Colliding actors (stands in for FCollisionHash, Engine.dll UnActCol.cpp): the actors with bCollideActors in
        // actor-list order, so query results and their tie order are the same as scanning the whole list. Rebuilt
        // lazily after anything that can change membership: each tick, spawn/destroy/compaction, SetCollision, restore.
        // (bCollideActors is `const` in Actor.uc: scripts change it only through SetCollision.)

        Actor[] _colliders = Array.Empty<Actor>();
        readonly List<PhysicsVolume> _physicsVolumes = new List<PhysicsVolume>();
        bool _collidersDirty = true;

        /// <summary>Marks the collider list stale (actor list or collision flags changed).</summary>
        public void InvalidateColliders() { _collidersDirty = true; ActorListStamp++; }

        /// <summary>
        /// PERF round 4 (not the original; no effect on the simulation): changes whenever <see cref="Actors"/> may have
        /// changed membership or order — every such change calls <see cref="InvalidateColliders"/> (spawn, destroy,
        /// compaction, restore); <see cref="SortActorList"/> and <see cref="CreateLevelInfo"/> bump it themselves (without
        /// marking the colliders dirty, as before). SimHost's player index (PawnOf/ControllerOf) is rebuilt when it or the
        /// list's count changes.
        /// </summary>
        public int ActorListStamp { get; private set; }

        /// <summary>Actors with bCollideActors, in actor-list order (may contain actors deleted since the rebuild).</summary>
        public Actor[] Colliders()
        {
            if (!_collidersDirty) return _colliders;
            // PERF round 3: index loops (IL2CPP's List enumerator pays a GC write barrier per element), and an unchanged
            // list keeps its array (before: a new ~7 KB array every tick in Grandstaircase_hub). The array is only reused
            // when every entry is the same, so callers still iterating it see no change; the collider grid is rebuilt as
            // before (ColliderGrid.cs: once per new list — forced here, since the array object stays).
            var actors = Actors;
            int n = 0;
            for (int i = 0; i < actors.Count; i++) { var a = actors[i]; if (a != null && !a.bDeleteMe && a.bCollideActors) n++; }
            var arr = _colliders;
            bool same = arr.Length == n;
            if (same)
            {
                int k = 0;
                for (int i = 0; i < actors.Count && same; i++)
                {
                    var a = actors[i];
                    if (a != null && !a.bDeleteMe && a.bCollideActors && !ReferenceEquals(arr[k++], a)) same = false;
                }
            }
            if (same) _gridFor = null;
            else
            {
                arr = new Actor[n];
                n = 0;
                for (int i = 0; i < actors.Count; i++) { var a = actors[i]; if (a != null && !a.bDeleteMe && a.bCollideActors) arr[n++] = a; }
            }
            _colliders = arr;
            _collidersDirty = false;
            // H3.1b (UE2): the PhysicsVolumes among them, in the same order (GetPhysicsVolume).
            if (IsUE2)
            {
                _physicsVolumes.Clear();
                foreach (var a in arr) if (a is PhysicsVolume pv) _physicsVolumes.Add(pv);
            }
            return arr;
        }

        /// <summary>
        /// ULevel::MultiLineCheck (Engine.dll!0xac300). Level BSP first; actor checks along the (possibly shortened)
        /// line; all hits sorted by Time (stable sort; the original uses appQsort, so equal times may order differently).
        /// </summary>
        public List<CheckResult> MultiLineCheck(Vector end, Vector start, Vector extent, bool bCheckActors, LevelInfo level, uint extraNodeFlags = 0) =>
            MultiLineCheck(new List<CheckResult>(), end, start, extent, bCheckActors, level, extraNodeFlags);

        // PERF round 2 (not the original; docs/milestones/PERF.md): the result lists of the engine's own checks
        // (SingleLineCheck, MoveActor, SinglePointCheck) come from a per-world pool and go back when the caller is done:
        // Grandstaircase_hub made ~76 KB of CheckResult arrays per tick (a GC hitch source in IL2CPP). Re-entrant: a
        // MoveActor inside a Touch/Bump of another rents its own list. Public MultiLineCheck/MultiPointCheck callers
        // (iterators, BaseCam) still get lists of their own.
        readonly Stack<List<CheckResult>> _checkLists = new Stack<List<CheckResult>>();

        List<CheckResult> RentChecks() => _checkLists.Count > 0 ? _checkLists.Pop() : new List<CheckResult>(16);

        void ReturnChecks(List<CheckResult> l)
        {
            if (l == null) return;
            l.Clear();
            if (_checkLists.Count < 64) _checkLists.Push(l);
        }

        /// <summary><see cref="MultiLineCheck(Vector, Vector, Vector, bool, LevelInfo, uint)"/> into <paramref name="hits"/> (cleared first).</summary>
        List<CheckResult> MultiLineCheck(List<CheckResult> hits, Vector end, Vector start, Vector extent, bool bCheckActors, LevelInfo level, uint extraNodeFlags)
        {
            hits.Clear();
            float timeScale = 1f;
            bool onlyMovers = false;

            CheckResult lh = CheckResult.NoHit;
            if (level != null && Model != null)
            {
                if (!Model.LineCheck(ref lh, null, end, start, extent, extraNodeFlags))
                {
                    lh.Actor = level;

                    float dz = lh.Location.Z - start.Z, dy = lh.Location.Y - start.Y, dx = lh.Location.X - start.X;
                    float dist = UMath.Sqrt(dz * dz + dy * dy + dx * dx);
                    timeScale = ((dist + 5f) * lh.Time) / (dist + 0.0001f);
                    if (1f <= timeScale) timeScale = 1f;
                    end = new Vector((end.X - start.X) * timeScale + start.X, start.Y + (end.Y - start.Y) * timeScale, (end.Z - start.Z) * timeScale + start.Z);
                    if (!(0.01f <= lh.Time || 30f <= dist)) onlyMovers = true;
                    hits.Add(lh);
                }
            }
            // H3.1b, UE2: terrain is level geometry (checked with the level, whatever its bCollideActors).
            if (level != null && IsUE2 && _terrainActors.Count > 0) Ue2TerrainLineChecks(hits, end, start, extent, timeScale);
            bool zeroExtent = extent.X == 0f && extent.Y == 0f && extent.Z == 0f;
            if (bCheckActors || level != null)
            {
                // Broad-phase constants of this line, computed once (H2.1 perf; the per-actor test is unchanged).
                var seg = new LineSeg(start, end, extent);
                if (VerifyBrushBox) { _verifyExtent = extent; _verifyFlags = extraNodeFlags; }
                var cols = Colliders();
                // L1 (not the original, performance): the collider grid narrows the list to the colliders this line may
                // reach (ColliderGrid.cs); visited in list order with the same per-actor tests. −1: scan them all.
                int candidates = ColliderGridCandidates(cols, in seg);
                int count = candidates >= 0 ? candidates : cols.Length;
                for (int ci = 0; ci < count; ci++)
                {
                    var a = cols[candidates >= 0 ? _gridCandidates[ci] : ci];
                    if (a == null || a.bDeleteMe || !a.bCollideActors) continue;
                    // H3.1b, UE2: world geometry (static meshes, blocking volumes) is traced with the level like movers
                    // (stock UE2 TRACE_World includes TRACE_LevelGeometry); the per-trace-kind blocking flags.
                    bool isMover = a is Mover || (level != null && a.bWorldGeometry && IsUE2);
                    if (IsUE2 && (zeroExtent ? !a.bBlockZeroExtentTraces : !a.bBlockNonZeroExtentTraces)) continue;
                    if (!bCheckActors && !isMover) continue;
                    if (onlyMovers && !isMover) continue;
                    // Broad phase (M4.0 perf, not in the original: FCollisionHash did this job): skip a primitive whose
                    // bounding sphere the swept box cannot reach; exact, the skipped ones cannot be hit.
                    if (!LineMayHit(a, in seg)) continue;
                    var r = CheckResult.NoHit;
                    if (ActorLineCheck(a, ref r, end, start, extent, extraNodeFlags)) continue;
                    if (hits.Count >= 64) break;
                    r.Time = timeScale * r.Time;
                    hits.Add(r);
                }
            }
            if (hits.Count > 1) StableSortByTime(hits);
            return hits;
        }

        static void StableSortByTime(List<CheckResult> l)
        {
            for (int i = 1; i < l.Count; i++)
            {
                var x = l[i];
                int j = i - 1;
                while (j >= 0 && l[j].Time > x.Time) { l[j + 1] = l[j]; j--; }
                l[j + 1] = x;
            }
        }

        /// <summary>
        /// Conservative broad phase for <see cref="ActorLineCheck"/> (same primitive choice): false only when the line
        /// from <paramref name="start"/> to <paramref name="end"/> stays farther from the primitive's centre than its
        /// bounding sphere radius plus the extent box's half diagonal (+1 uu). Brush primitives are always checked.
        /// </summary>
        /// <summary>The line of a <see cref="MultiLineCheck"/> with the values <see cref="LineMayHit"/> needs per actor.</summary>
        readonly struct LineSeg
        {
            public readonly double SX, SY, SZ, DX, DY, DZ, Len2, ExtRad;
            /// <summary>The swept box's world AABB (segment AABB grown by the extent; PERF round 2 brush box test).</summary>
            public readonly double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public LineSeg(Vector start, Vector end, Vector extent)
            {
                SX = start.X; SY = start.Y; SZ = start.Z;
                DX = (double)end.X - start.X; DY = (double)end.Y - start.Y; DZ = (double)end.Z - start.Z;
                Len2 = DX * DX + DY * DY + DZ * DZ;
                ExtRad = Math.Sqrt((double)extent.X * extent.X + (double)extent.Y * extent.Y + (double)extent.Z * extent.Z);
                MinX = Math.Min((double)start.X, end.X) - extent.X; MaxX = Math.Max((double)start.X, end.X) + extent.X;
                MinY = Math.Min((double)start.Y, end.Y) - extent.Y; MaxY = Math.Max((double)start.Y, end.Y) + extent.Y;
                MinZ = Math.Min((double)start.Z, end.Z) - extent.Z; MaxZ = Math.Max((double)start.Z, end.Z) + extent.Z;
            }
        }

        bool LineMayHit(Actor a, Vector start, Vector end, Vector extent) => LineMayHit(a, new LineSeg(start, end, extent));

        bool LineMayHit(Actor a, in LineSeg l)
        {
            if (!BoundSphere(a, out double cx, out double cy, out double cz, out double r2)) return true;
            if (!SegmentNear(in l, cx, cy, cz, Math.Sqrt(r2) + l.ExtRad + 2.0)) return false;
            if (a.BrushModel != null && BrushBoxBroadPhase && !BrushBoxMayHit(a, in l))
            {
                if (!VerifyBrushBox) return false;
                // Test mode: the skipped check is run anyway; a hit there is a broad-phase miss (must stay 0).
                var r = CheckResult.NoHit;
                if (!ActorLineCheck(a, ref r, new Vector((float)(l.SX + l.DX), (float)(l.SY + l.DY), (float)(l.SZ + l.DZ)), new Vector((float)l.SX, (float)l.SY, (float)l.SZ),
                                    _verifyExtent, _verifyFlags)) BrushBoxMisses++;
                else BrushBoxSkips++;
                return true;
            }
            return true;
        }

        // ------------------------------------------------------------------------------------------------
        // PERF round 2 (docs/milestones/PERF.md; not the original, performance — FCollisionHash did this job): movers'
        // brush line checks were 1,740 of Grandstaircase_hub's ~3,000 primitive checks per tick (0.85 of a 2.9 ms tick;
        // the moving staircases' bounding spheres are huge, so the sphere test above rarely rejects them) and hit ~0.
        // A check of an unscaled brush is now also skipped when the swept box's AABB misses the box that bounds every hit
        // such a check can produce, through ToWorld, +2 uu (BrushHullBounds: for an extent check the brush's leaf hulls
        // pushed out by the extent, for a zero-extent check the cells of the leaves that can be solid). Not
        // GetCollisionBoundingBox (perf2): movers' hulls are clipped by no bounding box and reach past it — that changed
        // the H213 corridor/forest/story and Hp3 Ch1 runs. Scaled or sheared brushes and models with an open hull or cell
        // are always checked; the grid files brushes under their spheres as before. Exact with respect to the hits:
        // <see cref="VerifyBrushBox"/> runs every skipped check and counts the ones that hit (tests: 0).

        /// <summary>Use the brush box test (tests compare with it off). Per thread (H3.29, as <see cref="ColliderGridEnabled"/>).</summary>
        public static bool BrushBoxBroadPhase { get => !_brushBoxOff; set => _brushBoxOff = !value; }
        [ThreadStatic] static bool _brushBoxOff;
        /// <summary>Tests: run the checks the brush box test skipped and count those that hit (<see cref="BrushBoxMisses"/>).</summary>
        [ThreadStatic] public static bool VerifyBrushBox;
        [ThreadStatic] public static long BrushBoxMisses, BrushBoxSkips;
        [ThreadStatic] static Vector _verifyExtent;
        [ThreadStatic] static uint _verifyFlags;

        sealed class BrushBox
        {
            public BspModel Model;
            public double Reach;
            public Vector Location, PrePivot;
            public Rotator Rotation;
            public double MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
            public bool Valid;
        }

        /// <summary>Per brush, its boxes by reach (a handful of distinct extents per level).</summary>
        readonly Dictionary<Actor, List<BrushBox>> _brushBoxes = new Dictionary<Actor, List<BrushBox>>(RefEq.Instance);
        /// <summary>Local hit bounds per (model, reach); null = unbounded.</summary>
        readonly Dictionary<(BspModel, double), double[]> _hullBounds = new Dictionary<(BspModel, double), double[]>();

        bool BrushBoxMayHit(Actor a, in LineSeg l)
        {
            var c = BrushBoxOf(a, l.ExtRad);
            if (c == null) return true;
            return l.MinX <= c.MaxX && c.MinX <= l.MaxX && l.MinY <= c.MaxY && c.MinY <= l.MaxY && l.MinZ <= c.MaxZ && c.MinZ <= l.MaxZ;
        }

        static bool IsUnit(in FScale s) => s.Scale.X == 1f && s.Scale.Y == 1f && s.Scale.Z == 1f && (s.SheerAxis == 0 || s.SheerRate == 0f);

        /// <summary>The world box (+2 uu) bounding every hit of an extent check of half diagonal up to
        /// <paramref name="extRad"/> against this brush (cached until it moves); null: none (always check).</summary>
        BrushBox BrushBoxOf(Actor a, double extRad)
        {
            if (!(a is Brush br) || !(a.BrushModel is BspModel bm) || !IsUnit(br.MainScale) || !IsUnit(br.PostScale)) return null;
            // Reach 0: zero-extent checks (solid leaf cells); else the extent's half diagonal rounded up (pushed hulls).
            double reach = extRad == 0 ? 0 : Math.Ceiling((extRad + 1.0) / 8.0) * 8.0;
            if (!_brushBoxes.TryGetValue(a, out var list)) _brushBoxes[a] = list = new List<BrushBox>(2);
            BrushBox c = null;
            for (int k = 0; k < list.Count; k++) if (list[k].Reach == reach) { c = list[k]; break; }   // PERF round 3: no enumerator (IL2CPP write barrier)
            if (c == null) list.Add(c = new BrushBox { Reach = reach });
            if (c.Model != bm || c.Location != a.Location || c.Rotation != a.Rotation || c.PrePivot != a.PrePivot)
            {
                c.Model = bm; c.Location = a.Location; c.Rotation = a.Rotation; c.PrePivot = a.PrePivot;
                c.Valid = false;
                if (!_hullBounds.TryGetValue((bm, reach), out var lb))
                {
                    BrushHullBounds.Vector3d lmn, lmx;
                    bool bounded = reach == 0 ? BrushHullBounds.TryLocalSolidBox(bm, out lmn, out lmx) : BrushHullBounds.TryLocalBox(bm, reach, out lmn, out lmx);
                    lb = bounded ? new[] { lmn.X, lmn.Y, lmn.Z, lmx.X, lmx.Y, lmx.Z } : null;
                    _hullBounds[(bm, reach)] = lb;
                }
                if (lb != null)
                {
                    var xf = br.ToWorld();
                    double mnx = double.MaxValue, mny = double.MaxValue, mnz = double.MaxValue, mxx = double.MinValue, mxy = double.MinValue, mxz = double.MinValue;
                    for (int i = 0; i < 8; i++)
                    {
                        var p = CoordsOps.TransformPointBy(new Vector((float)((i & 1) == 0 ? lb[0] : lb[3]), (float)((i & 2) == 0 ? lb[1] : lb[4]), (float)((i & 4) == 0 ? lb[2] : lb[5])), xf);
                        mnx = Math.Min(mnx, p.X); mny = Math.Min(mny, p.Y); mnz = Math.Min(mnz, p.Z);
                        mxx = Math.Max(mxx, p.X); mxy = Math.Max(mxy, p.Y); mxz = Math.Max(mxz, p.Z);
                    }
                    const double M = 2.0;
                    c.MinX = mnx - M; c.MinY = mny - M; c.MinZ = mnz - M; c.MaxX = mxx + M; c.MaxY = mxy + M; c.MaxZ = mxz + M;
                    c.Valid = !(double.IsNaN(c.MinX) || double.IsNaN(c.MaxX) || double.IsNaN(c.MinY) || double.IsNaN(c.MaxY) || double.IsNaN(c.MinZ) || double.IsNaN(c.MaxZ));
                }
            }
            return c.Valid ? c : null;
        }

        /// <summary>The line comes within <paramref name="rad"/> of the point (closest point of the segment).</summary>
        static bool SegmentNear(in LineSeg l, double cx, double cy, double cz, double rad)
        {
            double dx = l.DX, dy = l.DY, dz = l.DZ;
            double px = cx - l.SX, py = cy - l.SY, pz = cz - l.SZ;
            double len2 = l.Len2;
            double t = len2 > 0 ? (px * dx + py * dy + pz * dz) / len2 : 0;
            if (t < 0) t = 0; else if (t > 1) t = 1;
            double qx = px - t * dx, qy = py - t * dy, qz = pz - t * dz;
            return qx * qx + qy * qy + qz * qz <= rad * rad;
        }

        /// <summary>
        /// The broad-phase bounding sphere of a collider's primitive (centre and radius²); false = unbounded (always check).
        /// Shared by <see cref="LineMayHit"/> and the collider grid (ColliderGrid.cs).
        /// </summary>
        bool BoundSphere(Actor a, out double cx, out double cy, out double cz, out double r2)
        {
            cx = a.Location.X; cy = a.Location.Y; cz = a.Location.Z;
            StaticMeshCollision sm;
            if (IsUE2 && !a.bUseCylinderCollision && (sm = StaticMeshPrimitive(a)) != null)
            {
                // H3.1b: the mesh's bounding sphere through LocalToWorld (radius × the largest |scale|).
                var xf = a.LocalToWorldUe2();
                var c = xf.ToWorld(sm.BoundCenter);
                cx = c.X; cy = c.Y; cz = c.Z;
                double rr = (double)sm.BoundRadius * xf.MaxScale;
                r2 = rr * rr;
            }
            else if (a.BrushModel != null)
            {
                double br = BrushBoundRadius(a);
                if (br < 0) { r2 = 0; return false; }
                r2 = br * br;
            }
            else if (a.CollideType == ECollideType.CT_Box)
            {
                var ce = a.GetCylinderExtent();
                r2 = (double)ce.X * ce.X + (double)ce.Y * ce.Y + (double)ce.Z * ce.Z;
            }
            else if (IsKwPrimitive(a))
            {
                // Oriented cylinders keep the KW vertical offset inside their frame: allow for it in the sphere.
                double off = IsOval(a) ? 0.0 : Math.Abs(a.CollisionWidth);
                r2 = KwBoundRadius2(a) + off * off + 2.0 * off * Math.Sqrt(KwBoundRadius2(a));
            }
            else if (a.CollideType == ECollideType.CT_Shape && !a.Mesh.IsNone && Anims is IMeshCollisionData md
                     && a.CachedMeshCollisionBox(md, out var bmin, out var bmax))
            {
                double mx = Math.Max(Math.Abs(bmin.X), Math.Abs(bmax.X)), my = Math.Max(Math.Abs(bmin.Y), Math.Abs(bmax.Y)), mz = Math.Max(Math.Abs(bmin.Z), Math.Abs(bmax.Z));
                r2 = mx * mx + my * my + mz * mz;
            }
            else
            {
                var ce = a.GetCylinderExtent();
                cz += a.KwCylinderZOffset;   // KW cylinder centre (CylinderLineCheck; 0 in UE2)
                r2 = (double)ce.X * ce.X + (double)ce.Y * ce.Y + (double)ce.Z * ce.Z;
            }
            return true;
        }

        // PERF round 3: keyed by reference explicitly (Actor has no Equals/GetHashCode of its own, so the same lookups; IL2CPP
        // went through EqualityComparer<Actor>.Default with a memory barrier per lookup).
        readonly Dictionary<Actor, (BspModel Model, Vector PrePivot, FScale Main, FScale Post, double R)> _brushBounds = new Dictionary<Actor, (BspModel, Vector, FScale, FScale, double)>(RefEq.Instance);

        /// <summary>
        /// Radius around Location that holds a brush primitive (−1: unknown, always check): the farthest model point from
        /// PrePivot times the largest scale factor of MainScale and PostScale (taken both ways, s and 1/s, so the bound
        /// holds whichever way FCoords applies them); rotation keeps lengths. Sheared brushes are not bounded.
        /// </summary>
        double BrushBoundRadius(Actor a)
        {
            if (!(a is Brush b)) return -1;
            var m = a.BrushModel;
            if (_brushBounds.TryGetValue(a, out var c) && c.Model == m && c.PrePivot == a.PrePivot && Same(c.Main, b.MainScale) && Same(c.Post, b.PostScale)) return c.R;
            double r = -1;
            if (m.Points != null && m.Points.Length > 0 && Unsheared(b.MainScale) && Unsheared(b.PostScale))
            {
                double far = 0;
                foreach (var p in m.Points)
                {
                    double dx = (double)p.X - a.PrePivot.X, dy = (double)p.Y - a.PrePivot.Y, dz = (double)p.Z - a.PrePivot.Z;
                    far = Math.Max(far, dx * dx + dy * dy + dz * dz);
                }
                double sm = MaxFactor(b.MainScale), sp = MaxFactor(b.PostScale);
                if (!double.IsInfinity(sm) && !double.IsInfinity(sp)) r = Math.Sqrt(far) * sm * sp;
            }
            _brushBounds[a] = (m, a.PrePivot, b.MainScale, b.PostScale, r);
            return r;
        }

        static bool Unsheared(in FScale s) => s.SheerAxis == 0 || s.SheerRate == 0f;
        static bool Same(in FScale x, in FScale y) => x.Scale == y.Scale && x.SheerRate == y.SheerRate && x.SheerAxis == y.SheerAxis;
        static double MaxFactor(in FScale s)
        {
            double f = 1;
            foreach (var v in new[] { s.Scale.X, s.Scale.Y, s.Scale.Z })
            {
                double av = Math.Abs((double)v);
                if (av == 0) return double.PositiveInfinity;
                f = Math.Max(f, Math.Max(av, 1.0 / av));
            }
            return f;
        }

        /// <summary>Primitive line check of one actor (AActor::GetPrimitive: brush model for movers/CT_Shape brushes, else the cylinder).</summary>
        public bool ActorLineCheck(Actor a, ref CheckResult r, Vector end, Vector start, Vector extent, uint flags)
        {
            if (a.BrushModel != null)
            {
                bool free = a.BrushModel.LineCheck(ref r, a, end, start, extent, flags, a.BrushToWorld());
                if (!free) r.Actor = a;
                return free;
            }
            // H3.1b, UE2: a static mesh primitive (UStaticMesh::LineCheck; bUseCylinderCollision → UPrimitive's cylinder).
            if (IsUE2 && !a.bUseCylinderCollision && StaticMeshPrimitive(a) is StaticMeshCollision sm)
                return sm.LineCheck(ref r, a, a.LocalToWorldUe2(), end, start, extent);
            if (a.CollideType == ECollideType.CT_Box) return BoxLineCheck(a, ref r, end, start, extent);
            if (IsKwPrimitive(a)) return KwLineCheck(a, ref r, end, start, extent);   // H2.1: HP2 oval/oriented cylinders
            // CT_Shape with a mesh: the mesh primitive, whose LineCheck is UBox::LineCheck (USkeletalMesh/ULodMesh/UMesh
            // vtables, Engine.dll vftable slot +0x5c = !0x3e2c → !0xfe300) on the mesh's local collision box
            // (GetCollisionBoundingBox(Owner, false)). Without mesh data: the cylinder (UPrimitive) as before.
            if (a.CollideType == ECollideType.CT_Shape && !a.Mesh.IsNone && Anims is IMeshCollisionData md
                && a.CachedMeshCollisionBox(md, out var bmin, out var bmax))
                return BoxLineCheck(a, ref r, end, start, extent, bmin, bmax);
            return CylinderLineCheck(a, ref r, end, start, extent);
        }

        /// <summary>
        /// UBox::LineCheck (Engine.dll!0xfe300 → !0xfc660), KW oriented box (CT_Box: half sizes CollisionRadius,
        /// CollisionWidth (or Radius), CollisionHeight, rotated by the actor's Rotation). The trace is moved into box
        /// space, the extent box becomes its local AABB (FBox::TransformBy), and a swept AABB test (slabs, 0.003 margin
        /// as in the point check !0xfbeb0) gives the entry time and face normal, transformed back to world.
        /// **uncertain**: slab sweep reconstructed; the 4.6 KB original was not ported line by line.
        /// </summary>
        public static bool BoxLineCheck(Actor owner, ref CheckResult r, Vector end, Vector start, Vector extent)
        {
            var ce = owner.GetCylinderExtent();
            return BoxLineCheck(owner, ref r, end, start, extent, new Vector(-ce.X, -ce.Y, -ce.Z), ce);
        }

        /// <summary>
        /// The box sweep of <see cref="BoxLineCheck(Actor, ref CheckResult, Vector, Vector, Vector)"/> on an arbitrary
        /// local box [<paramref name="boxMin"/>, <paramref name="boxMax"/>] in actor space (UBox::GetCollisionBoundingBox
        /// gives ±(R, W or R, H); a mesh primitive gives the mesh's asymmetric box).
        /// </summary>
        public static bool BoxLineCheck(Actor owner, ref CheckResult r, Vector end, Vector start, Vector extent, Vector boxMin, Vector boxMax)
        {
            var c = Coords.FromRotation(owner.Rotation);
            Vector ToLocal(Vector p) { var d = p - owner.Location; return new Vector(Vector.Dot(d, c.XAxis), Vector.Dot(d, c.YAxis), Vector.Dot(d, c.ZAxis)); }
            // Extent box in local space (AABB of the rotated world box).
            var ex = new Vector(
                Math.Abs(c.XAxis.X) * extent.X + Math.Abs(c.XAxis.Y) * extent.Y + Math.Abs(c.XAxis.Z) * extent.Z,
                Math.Abs(c.YAxis.X) * extent.X + Math.Abs(c.YAxis.Y) * extent.Y + Math.Abs(c.YAxis.Z) * extent.Z,
                Math.Abs(c.ZAxis.X) * extent.X + Math.Abs(c.ZAxis.Y) * extent.Y + Math.Abs(c.ZAxis.Z) * extent.Z);
            var s = ToLocal(start);
            var e = ToLocal(end);
            var min = new Vector(boxMin.X - ex.X, boxMin.Y - ex.Y, boxMin.Z - ex.Z);
            var max = new Vector(boxMax.X + ex.X, boxMax.Y + ex.Y, boxMax.Z + ex.Z);
            var d = e - s;
            float t0 = -1f, t1 = 1f;
            var n = Vector.Zero;
            bool inside = true;
            for (int axis = 0; axis < 3; axis++)
            {
                float so = axis == 0 ? s.X : axis == 1 ? s.Y : s.Z;
                float dd = axis == 0 ? d.X : axis == 1 ? d.Y : d.Z;
                float lo = (axis == 0 ? min.X : axis == 1 ? min.Y : min.Z) + 0.003f;
                float hi = (axis == 0 ? max.X : axis == 1 ? max.Y : max.Z) - 0.003f;
                if (so <= lo || hi <= so) inside = false;
                if (dd == 0f) { if (so <= lo || hi <= so) return true; continue; }
                float ta = (lo - so) / dd, tb = (hi - so) / dd;
                float sign = -1f;
                if (ta > tb) { var tmp = ta; ta = tb; tb = tmp; sign = 1f; }
                if (ta > t0)
                {
                    t0 = ta;
                    n = axis == 0 ? new Vector(sign, 0, 0) : axis == 1 ? new Vector(0, sign, 0) : new Vector(0, 0, sign);
                }
                if (tb < t1) t1 = tb;
                if (t1 <= t0) return true;
            }
            if (inside) return true; // starting inside: let the actor leave
            if (t0 < 0f || t0 > 1f) return true;
            float t = UMath.Clamp(t0 - 0.001f, 0f, 1f);
            r.Time = t;
            r.Location = new Vector(start.X + (end.X - start.X) * t, start.Y + (end.Y - start.Y) * t, start.Z + (end.Z - start.Z) * t);
            r.Normal = c.XAxis * n.X + c.YAxis * n.Y + c.ZAxis * n.Z;
            r.Actor = owner;
            r.Primitive = null;
            return false;
        }

        /// <summary>
        /// UPrimitive::LineCheck (Engine.dll!0xfa440): swept box vs the actor's aligned cylinder. KW detail: the cylinder
        /// centre is Location.Z + CollisionWidth. Returns true when not hit.
        /// </summary>
        public static bool CylinderLineCheck(Actor owner, ref CheckResult r, Vector end, Vector start, Vector extent)
        {
            var ce = owner.GetCylinderExtent();
            float hz = extent.Z + ce.Z;
            float rad = extent.X + ce.X;
            float lx = owner.Location.X, ly = owner.Location.Y;
            if (rad + lx <= start.X && rad + lx <= end.X) return true;
            if (start.X <= lx - rad && end.X <= lx - rad) return true;
            float ty = extent.Y + ce.Y + ly;
            if (ty <= start.Y && ty <= end.Y) return true;
            float by = ly - (extent.Y + ce.Y);
            if (start.Y <= by && end.Y <= by) return true;
            float top = owner.KwCylinderZOffset + owner.Location.Z + hz;
            if (top <= start.Z && top <= end.Z) return true;
            float bot = (owner.KwCylinderZOffset + owner.Location.Z) - hz;
            if (!(bot < start.Z || bot < end.Z)) return true;

            float t0 = 0f, t1 = 1f;
            if (start.Z < top) { if (top < end.Z) t1 = (top - start.Z) / (end.Z - start.Z); }
            else if (end.Z < top) { t0 = (top - start.Z) / (end.Z - start.Z); r.Normal = new Vector(0f, 0f, 1f); }
            if (bot < start.Z) { if (end.Z < bot) t1 = (bot - start.Z) / (end.Z - start.Z); }
            else if (bot < end.Z) { t0 = (bot - start.Z) / (end.Z - start.Z); r.Normal = new Vector(0f, 0f, -1f); }

            float vx = start.X - lx, vy = start.Y - ly;
            float dx = end.X - start.X, dy = end.Y - start.Y;
            float A = dx * dx + dy * dy;
            float B = dx * vx + dy * vy; B = B + B;
            float C = (vx * vx + vy * vy) - rad * rad;
            float disc = B * B - C * A * 4f;
            if (1f <= C || start.Z <= bot || top <= start.Z)
            {
                if (disc < 0f) return true;
                bool hit;
                if (9.999999e-09f <= A)
                {
                    float sq = UMath.Sqrt(disc);
                    float t = (sq - B) * (0.5f / A);
                    if (t < t1) t1 = t;
                    float tin = -((sq + B) * (0.5f / A));
                    if (t0 <= tin)
                    {
                        float nx = (dx * tin + start.X) - lx;
                        float ny = (dy * tin + start.Y) - ly;
                        var n = new Vector(nx, ny, 0f);
                        float s = n.Z * n.Z + n.Y * n.Y + n.X * n.X;
                        if (1e-08f <= s) { float inv = 1f / UMath.Sqrt(s); n = new Vector(inv * n.X, inv * n.Y, inv * n.Z); }
                        r.Normal = n;
                        t0 = tin;
                    }
                    hit = t0 < t1;
                }
                else hit = C < 0f;
                if (!hit) return true;
                float tt = UMath.Clamp(t0 - 0.001f, 0f, 1f);
                r.Time = tt;
                r.Location = new Vector(dx * tt + start.X, (end.Y - start.Y) * tt + start.Y, tt * (end.Z - start.Z) + start.Z);
            }
            else
            {
                // Start inside the cylinder: blocked only when moving inwards.
                if (!((start.Z - owner.Location.Z) * 0f + dy * (start.Y - ly) + dx * (start.X - lx) < -0.1f)) return true;
                r.Time = 0f;
                r.Location = start;
                r.Normal = new Vector(start.X - lx, start.Y - ly, 0f).SafeNormal();
            }
            r.Actor = owner;
            r.Primitive = null;
            return false;
        }

        /// <summary>
        /// The point check of an actor's primitive (AActor::GetPrimitive, Engine.dll!0x7a840): a CT_Box actor and a CT_Shape
        /// actor with a mesh use UBox::PointCheck (<see cref="BoxPointCheck"/>; the mesh vtables put UBox::PointCheck in
        /// the PointCheck slot, as for line checks), everything else the cylinder. Brushes/movers are handled by callers.
        /// </summary>
        public bool ActorPointCheck(Actor a, ref CheckResult r, Vector p, Vector extent)
        {
            if (IsUE2 && !a.bUseCylinderCollision && StaticMeshPrimitive(a) is StaticMeshCollision sm)
                return sm.PointCheck(ref r, a, a.LocalToWorldUe2(), p, extent);   // H3.1b: UStaticMesh::PointCheck
            if (a.CollideType == ECollideType.CT_Box)
            {
                var ce = a.GetCylinderExtent();
                return BoxPointCheck(a, ref r, p, extent, new Vector(-ce.X, -ce.Y, -ce.Z), ce);
            }
            if (IsKwPrimitive(a)) return KwPointCheck(a, ref r, p, extent);   // H2.1: HP2 oval/oriented cylinders
            if (a.CollideType == ECollideType.CT_Shape && !a.Mesh.IsNone && Anims is IMeshCollisionData md
                && a.CachedMeshCollisionBox(md, out var bmin, out var bmax))
                return BoxPointCheck(a, ref r, p, extent, bmin, bmax);
            return CylinderPointCheck(a, ref r, p, extent);
        }

        /// <summary>
        /// UBox::PointCheck (Engine.dll!0x4665 → !0xfbeb0; M4.0 carry-over): the point and the extent box are moved into
        /// the owner's space (ToLocal coords: the point relative to Location on the rotated axes; the extent box's local
        /// AABB, FBox::TransformBy, half its size), then tested against the local box [<paramref name="boxMin"/>,
        /// <paramref name="boxMax"/>] (UBox::GetCollisionBoundingBox(Owner, false): ±(Radius, Width or Radius, Height) for
        /// CT_Box, the mesh box for meshes) shrunk by 0.003 on every face: free when separated on any axis. A hit: Location =
        /// the point clamped into the box, Normal = the face with the least penetration (tested +Z, −Z, +Y, −Y, +X, −X;
        /// ties keep the earlier face), both back in world space. Replaces the cylinder test for these actors (M3 open item:
        /// Lev_Tut1's class teleport into the oriented music triggers Trigger1/Trigger29).
        /// </summary>
        public static bool BoxPointCheck(Actor owner, ref CheckResult r, Vector p, Vector extent, Vector boxMin, Vector boxMax)
        {
            var c = Coords.FromRotation(owner.Rotation);
            Vector X = c.XAxis, Y = c.YAxis, Z = c.ZAxis;
            var d = p - owner.Location;
            var lp = new Vector(Vector.Dot(d, X), Vector.Dot(d, Y), Vector.Dot(d, Z));
            var le = new Vector(
                Math.Abs(X.X) * extent.X + Math.Abs(X.Y) * extent.Y + Math.Abs(X.Z) * extent.Z,
                Math.Abs(Y.X) * extent.X + Math.Abs(Y.Y) * extent.Y + Math.Abs(Y.Z) * extent.Z,
                Math.Abs(Z.X) * extent.X + Math.Abs(Z.Y) * extent.Y + Math.Abs(Z.Z) * extent.Z);
            const float m = 0.003f;
            float hx = lp.X + le.X, hy = lp.Y + le.Y, hz = lp.Z + le.Z;
            float lx = lp.X - le.X, ly = lp.Y - le.Y, lz = lp.Z - le.Z;
            if (hx <= boxMin.X + m || boxMax.X - m <= lx || hy <= boxMin.Y + m || boxMax.Y - m <= ly || hz <= boxMin.Z + m || boxMax.Z - m <= lz)
                return true;
            var loc = new Vector(Clamp(lp.X, boxMin.X, boxMax.X), Clamp(lp.Y, boxMin.Y, boxMax.Y), Clamp(lp.Z, boxMin.Z, boxMax.Z));
            Vector n = new Vector(0f, 0f, 1f);
            float depth = boxMax.Z - lz;
            if (hz - boxMin.Z < depth) { depth = hz - boxMin.Z; n = new Vector(0f, 0f, -1f); }
            if (boxMax.Y - ly < depth) { depth = boxMax.Y - ly; n = new Vector(0f, 1f, 0f); }
            if (hy - boxMin.Y < depth) { depth = hy - boxMin.Y; n = new Vector(0f, -1f, 0f); }
            if (boxMax.X - lx < depth) { depth = boxMax.X - lx; n = new Vector(1f, 0f, 0f); }
            if (hx - boxMin.X < depth) { depth = hx - boxMin.X; n = new Vector(-1f, 0f, 0f); }
            r.Actor = owner;
            r.Location = owner.Location + X * loc.X + Y * loc.Y + Z * loc.Z;
            r.Normal = X * n.X + Y * n.Y + Z * n.Z;
            return false;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v < hi ? v : hi);

        /// <summary>
        /// UPrimitive::PointCheck (Engine.dll!0xfa100) for an actor cylinder; true when free. The push-out location
        /// follows stock UE1 where the decompile is ambiguous (**uncertain**).
        /// </summary>
        public static bool CylinderPointCheck(Actor owner, ref CheckResult r, Vector p, Vector extent)
        {
            float dz = (owner.KwCylinderZOffset + owner.Location.Z) - p.Z;
            float hz = extent.Z + owner.CollisionHeight;
            if (hz * hz <= dz * dz) return true;
            float dx = owner.Location.X - p.X, dy = owner.Location.Y - p.Y;
            float rr = extent.X + owner.CollisionRadius;
            if (rr * rr <= dx * dx + dy * dy) return true;
            r.Actor = owner;
            r.Normal = new Vector(p.X - owner.Location.X, p.Y - owner.Location.Y, p.Z - owner.Location.Z).SafeNormal();
            if (r.Normal.Z < -0.5f) r.Location = new Vector(p.X, p.Y, owner.Location.Z - (owner.CollisionHeight + extent.Z));
            else if (r.Normal.Z > 0.5f) r.Location = new Vector(p.X, p.Y, owner.Location.Z + (owner.CollisionHeight + extent.Z));
            else
            {
                var n2 = new Vector(r.Normal.X, r.Normal.Y, 0f).SafeNormal();
                r.Location = new Vector(owner.Location.X - rr * n2.X, owner.Location.Y - rr * n2.Y, p.Z);
            }
            return false;
        }

        /// <summary>
        /// ULevel::SingleLineCheck (Engine.dll!0xabe60): first hit accepted by the trace flags; skips the source and its
        /// owner chain. Returns true when nothing was hit (Hit.Time = 1, Hit.Actor = null).
        /// </summary>
        public bool SingleLineCheck(out CheckResult hit, Actor source, Vector end, Vector start, uint traceFlags, Vector extent, uint extraNodeFlags = 0)
        {
            var level = (traceFlags & TraceFlags.Level) != 0 ? Level : null;
            var list = MultiLineCheck(RentChecks(), end, start, extent, (traceFlags & 0x17) != 0, level, extraNodeFlags);
            try
            {
                foreach (var h in list)
                {
                    bool skip = false;
                    // H3.3: at most 64 owners up (UE2 ownership can loop, e.g. a pawn and its fly-to delegate; the original
                    // tests IsOwnedBy, which ends on the cycle start — for acyclic chains this is the same walk).
                    int hops = 0;
                    for (var p = source; p != null && hops < 64; p = p.Owner, hops++) if (p == h.Actor) { skip = true; break; }
                    if (skip) continue;
                    var a = h.Actor;
                    if (source != null && Actor.CoopNoCollision(source, a)) continue;   // co-op (not the original)
                    bool accept;
                    if (a is LevelInfo) accept = (traceFlags & TraceFlags.Level) != 0;
                    else if (a is Mover) accept = (traceFlags & TraceFlags.Movers) != 0;
                    else if (IsUE2 && a.bWorldGeometry) accept = (traceFlags & TraceFlags.Level) != 0;   // H3.1b: level geometry
                    else if (a is ZoneInfo) accept = (traceFlags & TraceFlags.ZoneChanging) != 0;
                    else if (source != null && source.IsBlockedBy(a)) accept = (traceFlags & TraceFlags.Pawns) != 0;
                    else accept = (traceFlags & TraceFlags.Others) != 0;
                    if (accept) { hit = h; return false; }
                }
            }
            finally { ReturnChecks(list); }
            hit = CheckResult.NoHit;
            hit.Actor = null;
            return true;
        }

        /// <summary>ULevel::SinglePointCheck (Engine.dll!0xaba50): nearest of all point hits; true when free.</summary>
        public bool SinglePointCheck(out CheckResult hit, Vector location, Vector extent, uint extraNodeFlags, LevelInfo level, bool bActors)
        {
            var list = MultiPointCheck(RentChecks(), location, extent, extraNodeFlags, level, bActors);
            hit = CheckResult.NoHit;
            if (list.Count == 0) { ReturnChecks(list); return true; }
            hit = list[0];
            for (int i = 1; i < list.Count; i++)
            {
                var c = list[i];
                float a = (c.Location.X - location.X) * (c.Location.X - location.X) + (c.Location.Y - location.Y) * (c.Location.Y - location.Y) + (c.Location.Z - location.Z) * (c.Location.Z - location.Z);
                float b = (hit.Location.X - location.X) * (hit.Location.X - location.X) + (hit.Location.Y - location.Y) * (hit.Location.Y - location.Y) + (hit.Location.Z - location.Z) * (hit.Location.Z - location.Z);
                if (a < b) hit = c;
            }
            ReturnChecks(list);
            return false;
        }

        /// <summary>ULevel::MultiPointCheck: level BSP and actor primitives containing the box.</summary>
        public List<CheckResult> MultiPointCheck(Vector location, Vector extent, uint extraNodeFlags, LevelInfo level, bool bActors) =>
            MultiPointCheck(new List<CheckResult>(), location, extent, extraNodeFlags, level, bActors);

        List<CheckResult> MultiPointCheck(List<CheckResult> list, Vector location, Vector extent, uint extraNodeFlags, LevelInfo level, bool bActors)
        {
            list.Clear();
            if (level != null && Model != null)
            {
                var r = CheckResult.NoHit;
                if (!Model.PointCheck(ref r, null, location, extent, extraNodeFlags)) { r.Actor = level; list.Add(r); }
            }
            // H3.1b, UE2: terrain and world geometry belong to the level's point checks (TRACE_World).
            bool ue2Level = level != null && IsUE2;
            if (ue2Level)
                foreach (var t in _terrainActors)
                {
                    var tc = TerrainPrimitive(t);
                    var r = CheckResult.NoHit;
                    if (tc != null && !tc.PointCheck(ref r, t, location, extent)) { r.Actor = t; list.Add(r); }
                }
            if (bActors || ue2Level)
            {
                foreach (var a in Colliders())
                {
                    if (a == null || a.bDeleteMe || !a.bCollideActors) continue;
                    if (!bActors && !a.bWorldGeometry) continue;
                    var brush = a.BrushModel;
                    if (ue2Level && a.bWorldGeometry && brush?.HasBounds == true)
                    {
                        // UE2 world brushes are bounded. A distant leaf hull must not reject an otherwise valid spawn.
                        a.GetCollisionBoundingBox(out var min, out var max);
                        const float margin = 1f;
                        if (location.X + extent.X < min.X - margin || location.X - extent.X > max.X + margin ||
                            location.Y + extent.Y < min.Y - margin || location.Y - extent.Y > max.Y + margin ||
                            location.Z + extent.Z < min.Z - margin || location.Z - extent.Z > max.Z + margin) continue;
                    }
                    var r = CheckResult.NoHit;
                    bool free = brush != null ? brush.PointCheck(ref r, a, location, extent, extraNodeFlags, a.BrushToWorld())
                                                     : ActorPointCheck(a, ref r, location, extent);
                    if (!free) { r.Actor = a; list.Add(r); }
                }
            }
            return list;
        }

        // ------------------------------------------------------------------------------------------------
        // MoveActor (ULevel::MoveActor, Engine.dll!0xaa080)

        /// <summary>
        /// Moves an actor by Delta with collision: swept extent box from the collision bounding-box centre, extended by
        /// TestAdjust = 2 along the move; first blocking hit stops the move (Time corrected for TestAdjust, ≤ 0.0001 →
        /// no move at all); based actors are carried; Bump, Touch and UnTouch notifications; zone update.
        /// Returns false if the actor did not move (Hit.Time &lt;= 0).
        /// </summary>
        public bool MoveActor(Actor a, Vector Delta, Rotator NewRotation, out CheckResult Hit, bool bTest = false, bool bIgnorePawns = false, bool bIgnoreBases = false, bool bNoFail = false)
        {
            List<CheckResult> firstHit = null;   // PERF round 2: pooled, returned when the move is done
            try { return MoveActor(a, Delta, NewRotation, out Hit, bTest, bIgnorePawns, bIgnoreBases, bNoFail, ref firstHit); }
            finally { ReturnChecks(firstHit); }
        }

        bool MoveActor(Actor a, Vector Delta, Rotator NewRotation, out CheckResult Hit, bool bTest, bool bIgnorePawns, bool bIgnoreBases, bool bNoFail, ref List<CheckResult> firstHit)
        {
            Hit = CheckResult.NoHit;
            if (a.bStatic || !a.bMovable) return false;
            if (Math.Abs(Delta.X) < 0.0001f && Math.Abs(Delta.Y) < 0.0001f && Math.Abs(Delta.Z) < 0.0001f)
            {
                if (NewRotation == a.Rotation) return true;
                if (a.StandingCount == 0 && !a.IsMovingBrush()) { a.Rotation = NewRotation; return true; }
            }
            float deltaSize;
            Vector deltaDir;
            if (Math.Abs(Delta.X) < 0.0001f && Math.Abs(Delta.Y) < 0.0001f && Math.Abs(Delta.Z) < 0.0001f)
            {
                deltaSize = 0f;
                deltaDir = Delta;
            }
            else
            {
                deltaSize = UMath.Sqrt(Delta.X * Delta.X + Delta.Y * Delta.Y + Delta.Z * Delta.Z);
                float inv = 1f / deltaSize;
                deltaDir = new Vector(inv * Delta.X, Delta.Y * inv, Delta.Z * inv);
            }
            float testAdjust = a.IsMovingBrush() ? 0f : 2f;
            var testDelta = new Vector(deltaDir.X * testAdjust + Delta.X, Delta.Y + deltaDir.Y * testAdjust, Delta.Z + deltaDir.Z * testAdjust);
            bool maybeTouched = false;

            if ((a.bCollideActors || a.bCollideWorld) && (Delta.X != 0f || Delta.Y != 0f || Delta.Z != 0f))
            {
                a.GetCollisionBoundingBox(out var bmin, out var bmax);
                var center = new Vector((bmax.X + bmin.X) * 0.5f, (bmin.Y + bmax.Y) * 0.5f, (bmin.Z + bmax.Z) * 0.5f);
                var ext = new Vector((bmax.X - bmin.X) * 0.5f, (bmax.Y - bmin.Y) * 0.5f, (bmax.Z - bmin.Z) * 0.5f);
                if (a.IsMovingBrush()) ext = new Vector(ext.X - 0.51f, ext.Y - 0.51f, ext.Z - 0.51f);
                var end = new Vector(center.X + testDelta.X, center.Y + testDelta.Y, center.Z + testDelta.Z);
                // HP2 (KW) ULevel::MoveActor (Engine.dll!0x103b3e80): a Mover whose MoverEncroachType is one of the
                // "Really" kinds (ME_ReallyStopWhenEncroach … ME_ReallyIgnoreWhenEncroach, 4..7) does no sweep; only
                // CheckEncroachment judges it. HP1/HP3 movers never have those values.
                // H3.11, UE2 (HP3 ULevel::MoveActor Engine.dll!0x10309930 → !0x104313a6..): the sweep runs only for an
                // actor that is not an encroacher (AActor::IsEncroacher); a mover is judged by CheckEncroachment alone —
                // HP3's sliding doors went through the pawn beside them instead of stopping on it (DracoDoor, H3.11).
                firstHit = (a is Mover mv && (byte)mv.MoverEncroachType > 3) || (IsUE2 && a.IsEncroacherUe2())
                    ? RentChecks()
                    : MultiLineCheck(RentChecks(), end, center, ext, a.bCollideActors, a.bCollideWorld ? Level : null, 0);
                if (a.bCollideWorld || a.bBlockActors || a.bBlockPlayers)
                {
                    foreach (var test in firstHit)
                    {
                        var t = test.Actor;
                        if (bIgnorePawns && !t.bStatic && (t is Pawn || t is Decoration)) continue;
                        if ((bIgnoreBases && a.IsBasedOn(t)) || t.IsBasedOn(a)) continue;
                        maybeTouched = true;
                        if (a.IsBlockedBy(t)) { Hit = test; break; }
                    }
                }
            }

            var finalDelta = Delta;
            if (Hit.Time < 1f && !bNoFail)
            {
                float t = ((testAdjust + deltaSize) * Hit.Time - testAdjust) / deltaSize;
                Hit.Time = t;
                if (t <= 0.0001f) { Hit.Time = 0f; return false; }
                finalDelta = new Vector(t * Delta.X, Delta.Y * t, Delta.Z * t);
            }

            if (a.StandingCount != 0 && !bTest) MoveBasedActors(a, finalDelta, NewRotation);

            // UE2 (HP3 MoveActor, same function): only an encroacher is checked for encroachment.
            if (!bTest && !bNoFail && (IsUE2 ? a.IsEncroacherUe2() : !(a is Pawn)))
            {
                if (CheckEncroachment(a, a.Location + finalDelta, NewRotation, false)) return false;
            }

            a.Location = new Vector(finalDelta.X + a.Location.X, finalDelta.Y + a.Location.Y, finalDelta.Z + a.Location.Z);
            a.Rotation = NewRotation;
            NoteColliderMoved(a);   // L1 collider grid (not the original)

            if (!bTest)
            {
                if (Hit.Actor != null && Hit.Actor != Level && !a.IsBasedOn(Hit.Actor))
                {
                    if (IsUE2)
                    {
                        // H3.11, UE2 (HP3 ULevel::MoveActor → AActor::NotifyBump, APawn::NotifyBump): a pawn's
                        // controller hears the bump first (Controller.NotifyBump); only when it does not handle it does
                        // the pawn get Bump.
                        Ue2NotifyBump(Hit.Actor, a);
                        Ue2NotifyBump(a, Hit.Actor);
                    }
                    else
                    {
                        Hit.Actor.Bump(a);
                        a.Bump(Hit.Actor);
                    }
                }
                if (firstHit != null && (maybeTouched || !a.bBlockActors || !a.bBlockPlayers))
                {
                    foreach (var test in firstHit)
                    {
                        if (!(test.Time < Hit.Time)) break;
                        // H2.6: HP2's MoveActor (Engine.dll!0x103b3e80) touches only what the move itself reaches, not
                        // what lies in the TestAdjust extension: (TestAdjust + DeltaSize) * Time < DeltaSize. HP1's
                        // (!0xaa080) touches anything the extended trace hits.
                        if (IsKwV79 && !((testAdjust + deltaSize) * test.Time < deltaSize)) continue;
                        var t = test.Actor;
                        if (!t.IsBasedOn(a) && (!bIgnoreBases || !a.IsBasedOn(t)) && !a.IsBlockedBy(t)) a.BeginTouch(t);
                    }
                }
                for (int i = 0; i < 4; i++)
                {
                    var t = a.Touching[i];
                    if (t != null && !(IsKwV79 ? a.IsOverlappingKw(t, 0.1f) : a.IsOverlapping(t))) a.EndTouch(t, false);   // HP2: Extra 0.1
                }
            }
            SetActorZone(a, bTest, false);
            return Hit.Time > 0f;
        }

        /// <summary>UE2 AActor::NotifyBump: Bump; APawn::NotifyBump: the controller's NotifyBump first, Bump unless handled.</summary>
        static void Ue2NotifyBump(Actor self, Actor other)
        {
            if (self is Pawn p && p.Controller != null && !p.Controller.bDeleteMe && p.Controller.Ue2NotifyBump(other)) return;
            self.Bump(other);
        }

        void MoveBasedActors(Actor a, Vector finalDelta, Rotator newRotation)
        {
            int yawDelta = newRotation.Yaw - a.Rotation.Yaw;
            foreach (var other in Actors.ToArray())
            {
                if (other == null || other.bDeleteMe || other.Base != a) continue;
                var offset = Vector.Zero;
                if (newRotation != a.Rotation)
                {
                    // Carry by the yaw change (FCoords * FRotator(0, (Yaw & 0xfffc) delta, 0)). **uncertain** op order.
                    int dyaw = (newRotation.Yaw & 0xfffc) - (a.Rotation.Yaw & 0xfffc);
                    var rel = other.Location - a.Location;
                    float c = UMath.CosTab(dyaw), s = UMath.SinTab(dyaw);
                    var rot = new Vector(rel.X * c - rel.Y * s, rel.X * s + rel.Y * c, rel.Z);
                    offset = rot - rel;
                }
                var r = new Rotator(other.Rotation.Pitch, other.Rotation.Yaw + yawDelta, other.Rotation.Roll);
                // ULevel::MoveActor (Engine.dll!0xaab37) moves a based actor with bIgnoreBases = 1: it is not blocked by
                // its own base (a pawn standing on a rotating gate is carried round, Lev2_Fire2 Mover8, f2_exit).
                MoveActor(other, finalDelta + offset, r, out _, false, false, true, false);
                if (other is Pawn p) p.ViewRotation.Yaw += yawDelta;
            }
        }

        /// <summary>
        /// FCollisionHash::ActorEncroachmentCheck (Engine.dll!0x165870): every colliding actor except moving brushes and
        /// the actor itself whose cylinder the actor's primitive contains at the test placement (brush point check at
        /// that Location/Rotation, else the actor's cylinder). Results carry the primitive's push-out Location.
        /// </summary>
        /// <summary>
        /// hp3content5: the touch part of HP3's AActor::SetCollision (Engine.dll!0x103e5e00) when actor collision is turned
        /// on: the hash's overlap query at the actor's place (here the encroachment check's overlap test) → BeginTouch with
        /// every actor that is not this one, not joined to it (based on it either way: IsJoinedTo), not its Owner and not
        /// blocking it.
        /// </summary>
        internal void Ue2SetCollisionTouches(Actor a)
        {
            foreach (var h in ActorEncroachmentCheck(a, a.Location, a.Rotation))
            {
                var other = h.Actor;
                if (other == null || other == a || other == Level || other.bDeleteMe) continue;
                if (a.IsBasedOn(other) || other.IsBasedOn(a) || other == a.Owner || a.IsBlockedBy(other)) continue;
                a.BeginTouch(other);
            }
        }

        List<CheckResult> ActorEncroachmentCheck(Actor a, Vector testLocation, Rotator testRotation)
        {
            var list = new List<CheckResult>();
            var model = a.BrushModel;
            Coords? xf = a is Brush b ? b.ToWorldAt(testLocation, testRotation) : (Coords?)null;
            var saveLoc = a.Location;
            var saveRot = a.Rotation;
            a.Location = testLocation;
            a.Rotation = testRotation;
            try
            {
                var cells = HashCells(a);
                foreach (var other in Colliders())
                {
                    if (other == null || other.bDeleteMe || !other.bCollideActors || other == a) continue;
                    if (other.IsBrush() && !other.bStatic) continue; // moving brushes are never encroached
                    if (other.bWorldGeometry) continue;               // H3.1b, UE2: level geometry is not encroached
                    if (!cells.Overlaps(HashCells(other))) continue;
                    var r = CheckResult.NoHit;
                    var ext = other.GetCylinderExtent();
                    bool free;
                    // H3.3, UE2: a static-mesh actor (e.g. a static-mesh mover) is encroached through its mesh, the moving
                    // actor's cylinder against it (FCollisionHash: the other actor's primitive), not its cylinder.
                    if (model == null && IsUE2 && !other.bUseCylinderCollision && StaticMeshPrimitive(other) is StaticMeshCollision osm)
                        free = osm.PointCheck(ref r, other, other.LocalToWorldUe2(), testLocation, a.GetCylinderExtent());
                    else
                        free = model != null ? model.PointCheck(ref r, a, other.Location, ext, 0, xf)
                                             : ActorPointCheck(a, ref r, other.Location, ext);
                    if (free) continue;
                    r.Actor = other;
                    list.Add(r);
                }
            }
            finally { a.Location = saveLoc; a.Rotation = saveRot; }
            return list;
        }

        /// <summary>The collision-hash cell range of an actor (inclusive, per axis).</summary>
        public readonly struct CellRange
        {
            public readonly int X0, X1, Y0, Y1, Z0, Z1;
            public CellRange(int x0, int x1, int y0, int y1, int z0, int z1) { X0 = x0; X1 = x1; Y0 = y0; Y1 = y1; Z0 = z0; Z1 = z1; }
            public bool Overlaps(in CellRange o) => X0 <= o.X1 && o.X0 <= X1 && Y0 <= o.Y1 && o.Y0 <= Y1 && Z0 <= o.Z1 && o.Z0 <= Z1;
        }

        /// <summary>
        /// FCollisionHash::GetActorExtent (Engine.dll!0x3e18 → the primitive's GetCollisionBoundingBox(Owner, 1)): each
        /// box bound to a 256-unit cell, (v + 32768) / 256 rounded to nearest (x87 fistp, ties to even), clamped to
        /// 0..0x3fff. FCollisionHash::ActorEncroachmentCheck (!0x165870) only tests actors filed in one of the cells of
        /// the moving actor's range, so two actors whose boxes overlap can still miss each other when their rounded cell
        /// ranges do not meet (Lev3_Dungeon: a teleport 124 uu beside the thin CT_Box Trigger28 does not touch it, the
        /// cylinder point check alone would; dun_exit).
        /// </summary>
        public static CellRange HashCells(Actor a)
        {
            a.GetCollisionBoundingBox(out var mn, out var mx);
            static int C(float v)
            {
                int i = (int)Math.Round((double)((v + 32768f) * 0.00390625f), MidpointRounding.ToEven);
                return i < 0 ? 0 : i > 0x3ffe ? 0x3fff : i;
            }
            return new CellRange(C(mn.X), C(mx.X), C(mn.Y), C(mx.Y), C(mn.Z), C(mx.Z));
        }

        /// <summary>
        /// ULevel::CheckEncroachment (Engine.dll!0xab2d0, HP1 build): for an actor that collides (or a moving brush)
        /// moved to the test placement, every encroached actor that blocks it is handled: a moving brush first pushes it
        /// with moveSmooth(TestLocation − Location); if it still encroaches, the push is undone (moveSmooth back with the
        /// brush at the test placement) and EncroachingOn(Other) decides — true aborts the move (return true). Non-brush
        /// actors ask EncroachingOn directly. Then (bTouchNotify) touchers that no longer overlap get UnTouch, and every
        /// encroached actor gets EncroachedBy (blocking) or BeginTouch (bTouchNotify, non-blocking).
        /// </summary>
        public bool CheckEncroachment(Actor a, Vector testLocation, Rotator testRotation, bool bTouchNotify)
        {
            bool brush = a.IsBrush();
            if (!(a.bCollideActors || a.bBlockActors || a.bBlockPlayers))
            {
                if (!brush || a.bStatic) return false;
            }
            var list = ActorEncroachmentCheck(a, testLocation, testRotation);
            bool movingBrush = brush && !a.bStatic;
            foreach (var h in list)
            {
                var other = h.Actor;
                if (other == Level) continue;
                if (!EncroachBlocks(a, other)) continue;
                if (movingBrush && !(other.IsBrush() && !other.bStatic))
                {
                    var push = testLocation - a.Location;
                    other.moveSmooth(push);
                    bool still = false;
                    foreach (var h2 in ActorEncroachmentCheck(a, testLocation, testRotation))
                        if (h2.Actor == other) { still = true; break; }
                    if (!still) continue;
                    var save = a.Location;
                    a.Location = testLocation;
                    NoteColliderMoved(a);   // L1 collider grid (not the original): the brush is traced at its test place
                    other.moveSmooth(push * -1f);
                    a.Location = save;
                }
                if (a.EncroachingOn(other)) return true;
            }
            if (bTouchNotify)
                for (int i = 0; i < 4; i++)
                {
                    var t = a.Touching[i];
                    // HP2's CheckEncroachment (!0x103b55c0) asks AActor::IsOverlapping(t, 0.5) here. Not the original
                    // (**uncertain**): the HP1 cylinder test is kept, because with the KW box test a player placed by
                    // TravelPostAccept loses and re-gains the touch of a CT_Box level-change trigger whose cylinder
                    // encroachment test (FCollisionHash) touched it on spawn, and travels at once (Grounds_hub Trigger2):
                    // our spawn/placement order differs from the original's there (open item, H2.7.md).
                    if (t != null && !a.IsOverlapping(t)) a.EndTouch(t, false);
                }
            foreach (var h in list)
            {
                var other = h.Actor;
                if (other == a || other == Level || other.bDeleteMe) continue;
                if (a.IsBlockedBy(other)) other.EncroachedBy(a);
                else if (bTouchNotify) a.BeginTouch(other);
            }
            return false;
        }

        /// <summary>The blocking test inlined in CheckEncroachment (Engine.dll!0xab2d0): IsBlockedBy with the KW player rules.</summary>
        static bool EncroachBlocks(Actor a, Actor other)
        {
            if (other == a.Level) return a.bCollideWorld;
            if (Actor.CoopNoCollision(a, other)) return false;   // co-op (not the original), Actor.CoopIgnoresCollision
            if (other.bWorldGeometry) return a.bCollideWorld;   // H3.1b, UE2 IsBlockedBy (never set in HP1/HP2)
            if (other.IsBrush())
            {
                if (!a.bCollideWorld) return false;
                return a.IsPlayer() ? other.bBlockPlayers : other.bBlockActors;
            }
            if (a.IsBrush())
            {
                if (!other.bCollideWorld) return false;
                return other.IsPlayer() ? a.bBlockPlayers : a.bBlockActors;
            }
            bool mine = (a.IsPlayer() || a is Projectile) ? other.bBlockPlayers : other.bBlockActors;
            if (!mine) return false;
            return (other.IsPlayer() || other is Projectile) ? a.bBlockPlayers : a.bBlockActors;
        }

        /// <summary>
        /// ULevel::FarMoveActor (Engine.dll!0xa9ac0): static/immovable actors refuse; unless bNoCheck, a world-colliding
        /// actor must fit (FindSpot may nudge the destination) and must not encroach; then Location = OldLocation =
        /// dest, bJustTeleported, based actors unbased, zone update. No touch update (as in the HP1 build).
        /// </summary>
        public bool FarMoveActor(Actor a, Vector destLocation, bool bTest = false, bool bNoCheck = false)
        {
            if (a.bStatic || !a.bMovable) return false;
            if (!bNoCheck && (a.bCollideWorld || a.bCollideWhenPlacing))
            {
                if (!FindSpot(a.GetCylinderExtent(), ref destLocation)) return false;
            }
            if (!bTest && !bNoCheck && CheckEncroachment(a, destLocation, a.Rotation, true)) return false;
            if (!bTest)
            {
                // Actors standing on a teleported actor lose their base; the mover is flagged teleported.
                // H3.10 (UE2 only, owner feedback T11 "Harry's wand is invisible"): UE2's FarMoveActor takes the actors
                // based on the teleported one along (its attachedMove pass; the UE1 unbasing above dropped the heroes'
                // bone-attached wands whenever a cut scene or a teleport moved the hero, and the wand stayed behind).
                // **uncertain (labelled):** taken from UE2's ULevel::FarMoveActor, not traced in HP3's Engine.dll; pawns
                // standing on the teleported actor still lose their base (as before).
                if (a.StandingCount != 0)
                    foreach (var other in Actors.ToArray())
                        if (other != null && other.Base == a)
                        {
                            if (IsUE2 && !(other is Pawn)) FarMoveActor(other, other.Location + (destLocation - a.Location), false, true);
                            else other.SetBase(null, true);
                        }
                a.bJustTeleported = true;
            }
            a.Location = destLocation;
            a.OldLocation = destLocation;
            NoteColliderMoved(a);   // L1 collider grid (not the original)
            unchecked { a.TeleportCount++; }
            SetActorZone(a, bTest, false);
            return true;
        }

        /// <summary>
        /// ULevel::FindSpot (Engine.dll!0xa9370; FarMoveActor and SpawnActor pass bCheckActors = bAssumeFit = false):
        /// a zero extent only checks the point. Otherwise the spot is pushed out with <see cref="AdjustSpot"/> along
        /// −X, −Y, −Z then +X, +Y, +Z (each by that half-extent), checked; if it still does not fit, pushed along the
        /// eight corner directions (by |extent| + 2) and accepted only if it moved no more than √1.5·|extent| and fits.
        /// Location is written only on success.
        /// </summary>
        public bool FindSpot(Vector extent, ref Vector location, bool bCheckActors = false, bool bAssumeFit = false)
        {
            if (Model == null) return true;
            // hp3content7: UE2 worlds try HP3's own algorithm when HP1's fails (see FindSpotUe2: a fallback, not the original's
            // order — using it first moved the staged and routed placements of the existing HP3 tests).
            if (IsUE2 && !bCheckActors && !bAssumeFit)
            {
                var hp1 = location;
                if (FindSpotHp1(extent, ref hp1, false, false)) { location = hp1; return true; }
                return FindSpotUe2(extent, ref location);
            }
            return FindSpotHp1(extent, ref location, bCheckActors, bAssumeFit);
        }

        bool FindSpotHp1(Vector extent, ref Vector location, bool bCheckActors, bool bAssumeFit)
        {
            if (extent.X == 0f && extent.Y == 0f && extent.Z == 0f)
                return SinglePointCheck(out _, location, extent, 0, Level, bCheckActors);
            if (bAssumeFit && SinglePointCheck(out _, location, extent, 0, Level, bCheckActors)) return true;
            var loc = location;
            float maxRad = (float)Math.Sqrt(extent.X * extent.X + extent.Y * extent.Y + extent.Z * extent.Z) + 2f;
            for (int i = -1; i < 2; i += 2)
            {
                AdjustSpot(ref loc, new Vector(loc.X + i * extent.X, loc.Y, loc.Z), extent.X);
                AdjustSpot(ref loc, new Vector(loc.X, loc.Y + i * extent.Y, loc.Z), extent.Y);
                AdjustSpot(ref loc, new Vector(loc.X, loc.Y, loc.Z + i * extent.Z), extent.Z);
            }
            if (SinglePointCheck(out _, loc, extent, 0, Level, bCheckActors)) { location = loc; return true; }
            for (int i = -1; i < 2; i += 2)
                for (int j = -1; j < 2; j += 2)
                    for (int k = -1; k < 2; k += 2)
                        AdjustSpot(ref loc, new Vector(loc.X + i * extent.X, loc.Y + j * extent.Y, loc.Z + k * extent.Z), maxRad);
            var d = new Vector(loc.X - location.X, loc.Y - location.Y, loc.Z - location.Z);
            if (d.SizeSquared() <= extent.SizeSquared() * 1.5f && SinglePointCheck(out _, loc, extent, 0, Level, bCheckActors))
            {
                location = loc;
                return true;
            }
            return false;
        }

        /// <summary>
        /// ULevel::AdjustSpot (Engine.dll!0xa9250): a zero-extent trace (movers and level) from the spot towards
        /// <paramref name="traceDest"/>; on a hit the spot moves (1.05 − Time)·traceLen along the hit normal.
        /// </summary>
        /// <summary>
        /// hp3content7, UE2 worlds: HP3's ULevel::FindSpot (Engine.dll!0x10430860, decompiled; the UE2 algorithm): the spot
        /// fits → done; else CheckSlice (a 1-uu slice of the extent fits: pushed off the floor or down from the ceiling);
        /// else up to two of the four half-size slices at ±0.55 extent (X, Y) that fit pull the spot 1.1 × their offset
        /// (one only: mirrored about the start); a clear trace from the start and a fit → pulled back toward the start by
        /// an extent trace 0.2 beyond it. EncroachingWorldGeometry is the world point check (SinglePointCheck), the traces
        /// TRACE_World. Before, UE2 worlds used HP1's FindSpot (AdjustSpot pushes): HP3_Ch2DraconiforsB's pstarspawner
        /// could not teleport the star DLBS03 to its spot by the ring puzzle's plate.
        /// **Not the original (labelled):** used only after HP1's FindSpot failed (see FindSpot).
        /// **uncertain:** CheckSlice (!0x10430640-ish, vtable 0xc4) is taken from the UE2 source layout the decompile
        /// matches (FindSpot's own steps, constants 0.55 / 1.1 / 0.2 and the trace flags agree), not decompiled itself.
        /// </summary>
        bool FindSpotUe2(Vector extent, ref Vector location)
        {
            bool Fits(Vector at, Vector ext) => SinglePointCheck(out _, at, ext, 0, Level, false);
            if (Fits(location, extent)) return true;
            if (extent.X == 0f && extent.Y == 0f && extent.Z == 0f) return false;
            var start = location;
            if (CheckSliceUe2(ref location, extent, out bool keepTrying)) return true;
            if (!keepTrying) return false;
            location = start;
            var slice = new Vector(0.5f * extent.X, 0.5f * extent.Y, 1f);
            int numFit = 0;
            for (int i = -1; i < 2; i += 2)
                for (int j = -1; j < 2; j += 2)
                    if (numFit < 2)
                    {
                        var off = new Vector(0.55f * extent.X * i, 0.55f * extent.Y * j, 0f);
                        if (Fits(start + off, slice)) { numFit++; location = location + off * 1.1f; }
                    }
            if (numFit == 0) return false;
            if (numFit == 1) location = location * 2f - start;
            SingleLineCheck(out var hit, null, location, start, TraceFlags.World, Vector.Zero);
            if (hit.Time >= 1f && Fits(location, extent))
            {
                SingleLineCheck(out hit, null, start + (start - location) * 0.2f, location, TraceFlags.World, extent);
                if (hit.Time < 1f) location = hit.Location;
                return true;
            }
            return false;
        }

        /// <summary>UE2 ULevel::CheckSlice (see <see cref="FindSpotUe2"/>): a 1-uu-high slice of the extent fits → the floor
        /// below (2 × half-height) decides: no floor near (or past half way) → the ceiling was in the way: down by the
        /// half-height (to just over the floor), fits → back up against the ceiling; else the floor was: up off it.</summary>
        bool CheckSliceUe2(ref Vector location, Vector extent, out bool keepTrying)
        {
            var sliceExt = new Vector(extent.X, extent.Y, 1f);
            keepTrying = false;
            if (SinglePointCheck(out _, location, sliceExt, 0, Level, false))
            {
                var down = new Vector(0f, 0f, extent.Z);
                SingleLineCheck(out var hit, null, location - down * 2f, location, TraceFlags.World, sliceExt);
                if (hit.Time >= 1f || hit.Time > 0.5f)
                {
                    if (hit.Time >= 1f) location = location - down;
                    else location = location - down * (2f * hit.Time - 1f) + new Vector(0f, 0f, 1f);
                    if (SinglePointCheck(out _, location, extent, 0, Level, false))
                    {
                        SingleLineCheck(out hit, null, location + down, location, TraceFlags.World, extent);
                        if (hit.Time < 1f) location = hit.Location;
                        return true;
                    }
                    location = location + down;
                }
                else
                {
                    location = location + down * ((0.5f - hit.Time) * 2f) + new Vector(0f, 0f, 1f);
                    if (SinglePointCheck(out _, location, extent, 0, Level, false)) return true;
                    location = location - down * ((0.5f - hit.Time) * 2f) - new Vector(0f, 0f, 1f);
                }
            }
            keepTrying = true;
            return false;
        }

        void AdjustSpot(ref Vector location, Vector traceDest, float traceLen)
        {
            SingleLineCheck(out var hit, null, traceDest, location, TraceFlags.Movers | TraceFlags.Level, Vector.Zero);
            if (hit.Time < 1f)
            {
                float f = 1.05f - hit.Time;
                location = new Vector(f * hit.Normal.X * traceLen + location.X, f * hit.Normal.Y * traceLen + location.Y, f * hit.Normal.Z * traceLen + location.Z);
            }
        }

        // ------------------------------------------------------------------------------------------------
        // Zones (ULevel::SetActorZone, Engine.dll!0xacab0)

        /// <summary>
        /// Updates Region (and a pawn's FootRegion/HeadRegion) from the BSP; on a zone change sends ActorLeaving to the
        /// old zone, ZoneChange to the actor, ActorEntered to the new zone (unless bTest).
        /// </summary>
        public void SetActorZone(Actor a, bool bTest, bool bForceRefresh)
        {
            if (a.bDeleteMe) return;
            if (a == Level)
            {
                a.Region = new PointRegion { Zone = Level, iLeaf = -1, ZoneNumber = 0 };
                return;
            }
            var pawn = a as Pawn;
            if (bForceRefresh)
            {
                a.Region = new PointRegion { Zone = Level, iLeaf = -1 };
                if (pawn != null) { pawn.FootRegion = a.Region; pawn.HeadRegion = a.Region; }
            }
            var nr = Model != null ? Model.PointRegion(Level, a.Location) : new PointRegion { Zone = Level, iLeaf = -1 };
            if (nr.Zone == a.Region.Zone) a.Region = nr;
            else
            {
                var old = a.Region.Zone;
                if (!bTest && old != null) old.ActorLeaving(a);
                a.Region = nr;
                if (!bTest) { a.ZoneChange(nr.Zone); if (nr.Zone != null && a.Region.Zone == nr.Zone) nr.Zone.ActorEntered(a); }
            }
            // H3.1b, UE2 (AActor::SetZone !0x10434f60, APawn::SetZone !0x104351b0): physics volumes instead of the UE1
            // foot/head zones.
            if (IsUE2) { Ue2SetVolumes(a, bTest); return; }
            if (pawn != null && Model != null)
            {
                var foot = Model.PointRegion(Level, new Vector(a.Location.X, a.Location.Y, a.Location.Z - pawn.CollisionHeight));
                if (foot.Zone != pawn.FootRegion.Zone && !bTest) pawn.FootZoneChange(foot.Zone);
                pawn.FootRegion = foot;
                var head = Model.PointRegion(Level, new Vector(a.Location.X, a.Location.Y, a.Location.Z + pawn.EyeHeight));
                if (head.Zone != pawn.HeadRegion.Zone && !bTest) pawn.HeadZoneChange(head.Zone);
                pawn.HeadRegion = head;
            }
        }
    }
}
