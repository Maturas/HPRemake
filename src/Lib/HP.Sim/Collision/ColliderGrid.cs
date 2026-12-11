using System;
using System.Collections.Generic;
using HP.Sim.Engine;

namespace HP.Sim
{
    // Owner feedback L1 (H2.md, 2026-11-13: "Grand Staircase level has terrible performance"): Grandstaircase_hub has 886
    // colliding actors (116 movers, 57 bouncing beans, candles, books, chests, triggers) and ~380 line checks per tick;
    // the per-collider bounding-sphere test of MultiLineCheck cost 11.6 of the tick's 13.7 ms (Release, measured
    // 2026-11-13, docs/milestones/H2.md "L fixes"). This uniform grid only narrows WHICH colliders that same test sees.
    //
    // Not the original (performance; the original's FCollisionHash did this job): exact with respect to the linear scan
    // it replaces. Every collider whose bounding sphere (the one LineMayHit tests) could reach the swept line is a
    // candidate: the grid holds each collider's sphere box at build time, colliders whose sphere may have changed since
    // (moved by MoveActor/FarMoveActor, resized by SetCollisionSize, a moving brush placed at a test location) are
    // always candidates, as are unbounded ones (sheared/unknown brushes). Candidates are visited in collider-list order
    // with the unchanged per-actor code, so hits and their order are the same. The grid is rebuilt with the collider list
    // (each tick, spawn/destroy, SetCollision, restore). As before, sphere inputs written directly by script (DrawScale,
    // Mesh, CollisionRadius) take effect at the next rebuild, as membership changes did already (and as FCollisionHash,
    // which re-hashes on the same natives only).
    // N11 (owner 2026-11-14: "performance is very bad" on the Hogwarts Express): UE2 worlds (HP3) use the grid too. A
    // static-mesh sphere's centre turns with the actor (LocalToWorld), so the grid files UE2 static meshes under a
    // rotation-invariant superset sphere: centre Location, radius MaxScale·(|BoundCenter − PrePivot| + BoundRadius). The
    // per-actor test (LineMayHit and the primitive's LineCheck) is unchanged, so hits and their order stay the same.
    public sealed partial class World
    {
        /// <summary>Use the collider grid in <see cref="MultiLineCheck"/> (false: the plain list scan; tests compare both).
        /// H3.29: per thread (the thread that ticks the world), no longer process-wide — tests that switch it off ran in
        /// parallel with other tests' worlds and changed them mid-run (Hp3Express and T28 failed together once).</summary>
        public static bool ColliderGridEnabled { get => !_gridOff; set => _gridOff = !value; }
        /// <summary>Use it in UE2 (HP3) worlds as well (N11; false: the linear scan as before). Per thread (H3.29).</summary>
        public static bool ColliderGridUe2 { get => !_gridUe2Off; set => _gridUe2Off = !value; }
        [ThreadStatic] static bool _gridOff, _gridUe2Off;   // thread statics cannot have initialisers: false = on

        /// <summary>The sphere a collider is filed under: <see cref="BoundSphere"/>, or for a UE2 static-mesh primitive the
        /// rotation-invariant superset (see the remarks above).</summary>
        bool GridSphere(Actor a, out double cx, out double cy, out double cz, out double r2)
        {
            if (IsUE2 && !a.bUseCylinderCollision && StaticMeshPrimitive(a) is Collision.StaticMeshCollision sm)
            {
                var xf = a.LocalToWorldUe2();
                cx = a.Location.X; cy = a.Location.Y; cz = a.Location.Z;
                double ox = sm.BoundCenter.X - xf.PrePivot.X, oy = sm.BoundCenter.Y - xf.PrePivot.Y, oz = sm.BoundCenter.Z - xf.PrePivot.Z;
                double rr = xf.MaxScale * (Math.Sqrt(ox * ox + oy * oy + oz * oz) + sm.BoundRadius) + 1.0;
                r2 = rr * rr;
                return true;
            }
            return BoundSphere(a, out cx, out cy, out cz, out r2);
        }

        const double GridCell = 256.0;
        /// <summary>A collider whose sphere box spans more cells than this is always a candidate.</summary>
        const int GridMaxCellsPerActor = 64;
        /// <summary>A query whose box spans more cells than this scans the whole list.</summary>
        const int GridMaxCellsPerQuery = 96;
        /// <summary>Spheres and lines beyond this many UU from the origin are not gridded (always candidates / full scan).</summary>
        const double GridMaxCoord = 1.0e8;

        Actor[] _gridFor;
        int[] _gridMark = Array.Empty<int>();
        int[] _gridCandidates = Array.Empty<int>();
        int _gridStamp;
        readonly Dictionary<long, int> _gridHead = new Dictionary<long, int>();
        int[] _gridNext = new int[256], _gridIdx = new int[256];
        int _gridEntries;
        readonly List<int> _gridAlways = new List<int>();
        readonly List<int> _gridMoved = new List<int>();
        bool[] _gridIsMoved = Array.Empty<bool>();
        readonly Dictionary<Actor, int> _gridIndexOf = new Dictionary<Actor, int>(RefEq.Instance);

        /// <summary>Grid builds and grid-narrowed queries since load (tests, profiling).</summary>
        public int ColliderGridBuilds { get; private set; }
        public long ColliderGridQueries { get; private set; }

        sealed class RefEq : IEqualityComparer<Actor>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(Actor x, Actor y) => ReferenceEquals(x, y);
            public int GetHashCode(Actor a) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(a);
        }

        static long CellKey(long x, long y, long z) => ((x & 0x1FFFFF) << 42) | ((y & 0x1FFFFF) << 21) | (z & 0x1FFFFF);
        static long CellOf(double v) => (long)Math.Floor(v / GridCell);

        /// <summary>
        /// A collider's position, size or shape may have changed since the grid was built: it is added to the cells of its
        /// new sphere (its old entries stay: a superset), or, when it moved many times since the build or is unbounded
        /// now, made a candidate of every query until the next rebuild. Called by MoveActor, FarMoveActor,
        /// SetCollisionSize and the encroachment push.
        /// </summary>
        public void NoteColliderMoved(Actor a)
        {
            if (_gridFor == null || a == null || !_gridIndexOf.TryGetValue(a, out int i) || _gridIsMoved[i]) return;
            if (++_gridReinserts[i] <= 8 && InsertCells(i, a)) return;
            _gridIsMoved[i] = true;
            _gridMoved.Add(i);
        }

        void BuildColliderGrid(Actor[] cols)
        {
            _gridFor = cols;
            ColliderGridBuilds++;
            _gridHead.Clear();
            _gridEntries = 0;
            _gridAlways.Clear();
            _gridMoved.Clear();
            _gridIndexOf.Clear();
            if (_gridMark.Length < cols.Length)
            {
                _gridMark = new int[Math.Max(cols.Length, _gridMark.Length * 2)];
                _gridCandidates = new int[_gridMark.Length];
                _gridStamp = 0;
            }
            if (_gridIsMoved.Length < _gridMark.Length) { _gridIsMoved = new bool[_gridMark.Length]; _gridReinserts = new byte[_gridMark.Length]; }
            else { Array.Clear(_gridIsMoved, 0, _gridIsMoved.Length); Array.Clear(_gridReinserts, 0, _gridReinserts.Length); }
            for (int i = 0; i < cols.Length; i++)
            {
                var a = cols[i];
                if (a == null || a.bDeleteMe) continue;
                _gridIndexOf[a] = i;
                if (!InsertCells(i, a)) _gridAlways.Add(i);
            }
        }

        byte[] _gridReinserts = Array.Empty<byte>();

        /// <summary>Adds collider <paramref name="i"/> to every cell its bounding-sphere box touches; false when unbounded or too large.</summary>
        bool InsertCells(int i, Actor a)
        {
            if (!GridSphere(a, out double cx, out double cy, out double cz, out double r2)) return false;
            double r = Math.Sqrt(r2) + 1.0;
            if (!(r < GridMaxCoord && Math.Abs(cx) < GridMaxCoord && Math.Abs(cy) < GridMaxCoord && Math.Abs(cz) < GridMaxCoord)) return false;
            long x0 = CellOf(cx - r), x1 = CellOf(cx + r), y0 = CellOf(cy - r), y1 = CellOf(cy + r), z0 = CellOf(cz - r), z1 = CellOf(cz + r);
            if ((x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > GridMaxCellsPerActor) return false;
            for (long x = x0; x <= x1; x++)
                for (long y = y0; y <= y1; y++)
                    for (long z = z0; z <= z1; z++)
                    {
                        if (_gridEntries == _gridIdx.Length)
                        {
                            Array.Resize(ref _gridIdx, _gridIdx.Length * 2);
                            Array.Resize(ref _gridNext, _gridNext.Length * 2);
                        }
                        long key = CellKey(x, y, z);
                        _gridIdx[_gridEntries] = i;
                        _gridNext[_gridEntries] = _gridHead.TryGetValue(key, out int head) ? head : -1;
                        _gridHead[key] = _gridEntries++;
                    }
            return true;
        }

        /// <summary>
        /// Marks (with the returned stamp in <see cref="_gridMark"/>) every collider of <paramref name="cols"/> that the line
        /// <paramref name="seg"/> may reach; −1 when the grid is not used (UE2, disabled, or a long line): scan everything.
        /// </summary>
        int ColliderGridCandidates(Actor[] cols, in LineSeg seg)
        {
            if (!ColliderGridEnabled || (IsUE2 && !ColliderGridUe2) || cols.Length < 32) return -1;
            double m = seg.ExtRad + 3.0;
            double ex = seg.SX + seg.DX, ey = seg.SY + seg.DY, ez = seg.SZ + seg.DZ;
            if (!(m < GridMaxCoord && Math.Abs(seg.SX) < GridMaxCoord && Math.Abs(seg.SY) < GridMaxCoord && Math.Abs(seg.SZ) < GridMaxCoord
                  && Math.Abs(ex) < GridMaxCoord && Math.Abs(ey) < GridMaxCoord && Math.Abs(ez) < GridMaxCoord)) return -1;
            long x0 = CellOf(Math.Min(seg.SX, ex) - m), x1 = CellOf(Math.Max(seg.SX, ex) + m);
            long y0 = CellOf(Math.Min(seg.SY, ey) - m), y1 = CellOf(Math.Max(seg.SY, ey) + m);
            long z0 = CellOf(Math.Min(seg.SZ, ez) - m), z1 = CellOf(Math.Max(seg.SZ, ez) + m);
            if (x1 - x0 >= GridMaxCellsPerQuery || y1 - y0 >= GridMaxCellsPerQuery || z1 - z0 >= GridMaxCellsPerQuery
                || (x1 - x0 + 1) * (y1 - y0 + 1) * (z1 - z0 + 1) > GridMaxCellsPerQuery) return -1;
            if (!ReferenceEquals(_gridFor, cols)) BuildColliderGrid(cols);
            ColliderGridQueries++;
            if (++_gridStamp == int.MaxValue) { Array.Clear(_gridMark, 0, _gridMark.Length); _gridStamp = 1; }
            int stamp = _gridStamp;
            int count = 0;
            for (int k = 0; k < _gridAlways.Count; k++) AddGridCandidate(_gridAlways[k], stamp, ref count);
            for (int k = 0; k < _gridMoved.Count; k++) AddGridCandidate(_gridMoved[k], stamp, ref count);
            for (long x = x0; x <= x1; x++)
                for (long y = y0; y <= y1; y++)
                    for (long z = z0; z <= z1; z++)
                        if (_gridHead.TryGetValue(CellKey(x, y, z), out int e))
                            for (; e >= 0; e = _gridNext[e]) AddGridCandidate(_gridIdx[e], stamp, ref count);
            // The hit cap and equal-time ties depend on collider-list order.
            SortCandidates(count, cols.Length, stamp);
            return count;
        }

        /// <summary>
        /// PERF round 3: the candidates in ascending list order, as Array.Sort put them (they are distinct, so the order is
        /// the same) — without it: IL2CPP's generic sort went through Comparer&lt;int&gt;.Default with an allocation per call
        /// (~4 % of the player's main thread in Grandstaircase_hub). Few candidates: insertion sort; many: one pass over
        /// the marks of this query in list order.
        /// </summary>
        void SortCandidates(int count, int listLength, int stamp)
        {
            if (count <= 1) return;
            var c = _gridCandidates;
            if ((long)count * count > 4L * listLength)
            {
                int k = 0;
                for (int i = 0; i < listLength && k < count; i++) if (_gridMark[i] == stamp) c[k++] = i;
                return;
            }
            for (int i = 1; i < count; i++)
            {
                int x = c[i], j = i - 1;
                while (j >= 0 && c[j] > x) { c[j + 1] = c[j]; j--; }
                c[j + 1] = x;
            }
        }

        void AddGridCandidate(int index, int stamp, ref int count)
        {
            if (_gridMark[index] == stamp) return;
            _gridMark[index] = stamp;
            _gridCandidates[count++] = index;
        }
    }
}

namespace HP.Sim.Engine
{
    public partial class Actor
    {
        /// <summary>Not the original (L1 collider grid): tells the world this collider's sphere may have changed.</summary>
        internal void NoteColliderMoved() => XLevel?.NoteColliderMoved(this);
    }
}
