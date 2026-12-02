using System;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// A UE2 actor's LocalToWorld (AActor::LocalToWorld: translate by −PrePivot, scale by DrawScale·DrawScale3D, rotate,
    /// translate by Location) and its inverse, as the static-mesh collision uses them (H3.1b). Axes are the rotator's
    /// world-space axes (<see cref="Coords.FromRotation"/>); the inverse is exact for these (rotation × scale) frames.
    /// </summary>
    [Ue2]
    public readonly struct Ue2Transform
    {
        public readonly Vector Origin, X, Y, Z, Scale, PrePivot;

        public Ue2Transform(Vector location, Rotator rotation, Vector scale, Vector prePivot)
        {
            var c = Coords.FromRotation(rotation);
            Origin = location; X = c.XAxis; Y = c.YAxis; Z = c.ZAxis; Scale = scale; PrePivot = prePivot;
        }

        /// <summary>LocalToWorld.TransformFVector.</summary>
        public Vector ToWorld(Vector p)
        {
            float lx = (p.X - PrePivot.X) * Scale.X, ly = (p.Y - PrePivot.Y) * Scale.Y, lz = (p.Z - PrePivot.Z) * Scale.Z;
            return new Vector(Origin.X + X.X * lx + Y.X * ly + Z.X * lz, Origin.Y + X.Y * lx + Y.Y * ly + Z.Y * lz, Origin.Z + X.Z * lx + Y.Z * ly + Z.Z * lz);
        }

        /// <summary>WorldToLocal.TransformFVector.</summary>
        public Vector ToLocal(Vector p)
        {
            var d = p - Origin;
            return new Vector(Vector.Dot(d, X) / Scale.X + PrePivot.X, Vector.Dot(d, Y) / Scale.Y + PrePivot.Y, Vector.Dot(d, Z) / Scale.Z + PrePivot.Z);
        }

        /// <summary>LocalToWorld.TransformNormal (the linear part, as the kDOP hit normal uses it; normalised by the caller).</summary>
        public Vector NormalToWorld(Vector n)
        {
            float lx = n.X * Scale.X, ly = n.Y * Scale.Y, lz = n.Z * Scale.Z;
            return new Vector(X.X * lx + Y.X * ly + Z.X * lz, X.Y * lx + Y.Y * ly + Z.Y * lz, X.Z * lx + Y.Z * ly + Z.Z * lz);
        }

        /// <summary>FBox(−E, E).TransformBy(WorldToLocal).GetExtent(): the local half-size of a world extent box.</summary>
        public Vector LocalExtent(Vector e) => new Vector(
            (Math.Abs(X.X) * e.X + Math.Abs(X.Y) * e.Y + Math.Abs(X.Z) * e.Z) / Math.Abs(Scale.X),
            (Math.Abs(Y.X) * e.X + Math.Abs(Y.Y) * e.Y + Math.Abs(Y.Z) * e.Z) / Math.Abs(Scale.Y),
            (Math.Abs(Z.X) * e.X + Math.Abs(Z.Y) * e.Y + Math.Abs(Z.Z) * e.Z) / Math.Abs(Scale.Z));

        /// <summary>LocalToWorld.Determinant() sign (rotation keeps it, so the scale product's).</summary>
        public float Determinant => Scale.X * Scale.Y * Scale.Z;

        /// <summary>The largest |scale| (bounding-sphere radius factor).</summary>
        public float MaxScale => Math.Max(Math.Abs(Scale.X), Math.Max(Math.Abs(Scale.Y), Math.Abs(Scale.Z)));
    }
}

namespace HP.Sim.Collision
{
    /// <summary>
    /// UE2 UStaticMesh collision (H3.1b), ported from HP3 Engine.dll: UStaticMesh::LineCheck (!0x10515c20),
    /// UStaticMesh::PointCheck (!0x10516110) and the collision tree walkers they call. HP3's "kDOP" tree is a BSP over
    /// the collision triangles: every node holds one triangle (<see cref="Node.Tri"/>), a list of coplanar nodes
    /// (<see cref="Node.Coplanar"/>), a back and a front child (0xffff = none) and a compressed bound (six i16 × the mesh's
    /// CollisionScale). Walkers: zero-extent line FUN_10511f60 (front-to-back, first triangle crossed),
    /// box sweep FUN_10515400 with the separating-axis triangle test FUN_10513e70 (world space, the triangle's box faces,
    /// its plane both ways, edge × axis planes; FUN_10510c60 per plane), point FUN_10514da0 with the separating-axis
    /// point test FUN_10512f40 (**uncertain**: reconstructed as the minimum-penetration axis of the same axis set, the
    /// 3 KB original not ported line by line). The node/triangle layouts are verified on the data by the tests (every
    /// triangle reached once, node bounds hold their triangle).
    /// </summary>
    public sealed class StaticMeshCollision
    {
        public struct Node
        {
            public int Tri, Coplanar, Back, Front;
            public Vector Min, Max;
        }

        public readonly string Path;
        public readonly Vector[] Positions;
        public readonly int[] TriV;          // 3 per triangle
        /// <summary>H3.8: FStaticMeshCollisionTriangle.MaterialIndex per collision triangle (the line walker reports the
        /// triangle in CheckResult.Item) and StaticMesh.Materials[].Material paths (set by the level loader).</summary>
        public readonly int[] TriMaterial;
        public ObjRef[] Materials = new ObjRef[0];

        /// <summary>The material of a collision triangle hit by a line check (None when unknown).</summary>
        public ObjRef MaterialOfTriangle(int tri)
        {
            if (tri < 0 || tri >= TriMaterial.Length) return ObjRef.None;
            int m = TriMaterial[tri];
            return m >= 0 && m < Materials.Length ? Materials[m] : ObjRef.None;
        }
        public readonly Node[] Nodes;
        public readonly Vector BoundCenter;
        public readonly float BoundRadius;
        /// <summary>The mesh's serialised UPrimitive BoundingBox (local space): UStaticMesh::GetCollisionBoundingBox
        /// transforms it by the owner's LocalToWorld (N7: static-mesh movers swept their 2·CollisionRadius cylinder box).</summary>
        public readonly Vector BoxMin, BoxMax;
        public readonly bool HasBox;
        /// <summary>The mesh's simple collision UModel (FStaticMesh.CollisionModel), used when UseSimpleLineCollision
        /// (zero extent) / UseSimpleBoxCollision (box) say so; null when the mesh has none.</summary>
        public readonly BspModel CollisionModel;
        public readonly bool UseSimpleLineCollision, UseSimpleBoxCollision;

        public StaticMeshCollision(string path, Unreal.Formats.Levels.StaticMesh m, BspModel collisionModel, bool simpleLine, bool simpleBox)
        {
            Path = path;
            Positions = new Vector[m.Positions.Length];
            for (int i = 0; i < Positions.Length; i++) Positions[i] = new Vector(m.Positions[i].X, m.Positions[i].Y, m.Positions[i].Z);
            TriV = new int[m.CollisionTriangles.Length * 3];
            TriMaterial = new int[m.CollisionTriangles.Length];
            for (int i = 0; i < m.CollisionTriangles.Length; i++)
            {
                TriMaterial[i] = m.CollisionTriangles[i].MaterialIndex;
                TriV[i * 3] = m.CollisionTriangles[i].V0;
                TriV[i * 3 + 1] = m.CollisionTriangles[i].V1;
                TriV[i * 3 + 2] = m.CollisionTriangles[i].V2;
            }
            var s = m.CollisionScale;
            Nodes = new Node[m.CollisionNodes.Length];
            for (int i = 0; i < Nodes.Length; i++)
            {
                var n = m.CollisionNodes[i];
                Nodes[i] = new Node
                {
                    Tri = n.A, Coplanar = n.B, Back = n.C, Front = n.D,
                    Min = new Vector(n.MinX * s.X, n.MinY * s.Y, n.MinZ * s.Z),
                    Max = new Vector(n.MaxX * s.X, n.MaxY * s.Y, n.MaxZ * s.Z),
                };
            }
            BoundCenter = new Vector(m.BoundingSphere.Center.X, m.BoundingSphere.Center.Y, m.BoundingSphere.Center.Z);
            BoundRadius = m.BoundingSphere.W;
            BoxMin = new Vector(m.BoundingBox.Min.X, m.BoundingBox.Min.Y, m.BoundingBox.Min.Z);
            BoxMax = new Vector(m.BoundingBox.Max.X, m.BoundingBox.Max.Y, m.BoundingBox.Max.Z);
            HasBox = m.BoundingBox.IsValid != 0 && BoxMax.X >= BoxMin.X && BoxMax.Y >= BoxMin.Y && BoxMax.Z >= BoxMin.Z;
            CollisionModel = collisionModel;
            UseSimpleLineCollision = simpleLine;
            UseSimpleBoxCollision = simpleBox;
        }

        public int TriangleCount => TriV.Length / 3;

        void Tri(int t, out Vector v0, out Vector v1, out Vector v2)
        {
            v0 = Positions[TriV[t * 3]]; v1 = Positions[TriV[t * 3 + 1]]; v2 = Positions[TriV[t * 3 + 2]];
        }

        /// <summary>Unnormalised plane normal the walkers use: (v1 − v2) × (v0 − v2).</summary>
        static Vector RawNormal(Vector v0, Vector v1, Vector v2)
        {
            float ax = v1.X - v2.X, ay = v1.Y - v2.Y, az = v1.Z - v2.Z;
            float bx = v0.X - v2.X, by = v0.Y - v2.Y, bz = v0.Z - v2.Z;
            return new Vector(ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);
        }

        // ------------------------------------------------------------------------------------------------
        // UStaticMesh::LineCheck

        /// <summary>
        /// UStaticMesh::LineCheck (!0x10515c20); true when free. bUseCylinderCollision → the cylinder (caller); a simple
        /// collision model for the trace kind → that model; else the tree: zero extent = the line walker in mesh space,
        /// else the box walker. A hit: Actor = owner, Time pulled back by Clamp(0.1, 0.1/|Δ|, 1/|Δ|) and clamped to [0,1],
        /// Location = Start + Δ·Time, Normal normalised.
        /// </summary>
        public bool LineCheck(ref CheckResult r, Actor owner, in Ue2Transform xf, Vector end, Vector start, Vector extent)
        {
            bool zero = extent.X == 0f && extent.Y == 0f && extent.Z == 0f;
            if (CollisionModel != null && ((UseSimpleLineCollision && zero) || (UseSimpleBoxCollision && !zero)))
                return ModelLineCheck(ref r, owner, xf, end, start, extent);
            if (Nodes.Length == 0) return true;
            r.Time = 1f;
            bool hit;
            if (zero) hit = new LineWalk(this, xf, start, end, ref r).Run(ref r);
            else hit = new BoxWalk(this, xf, start, end, extent).Run(ref r);
            if (!hit) return true;
            r.Actor = owner;
            var d = end - start;
            float len = d.Size();
            float pull = Clamp(0.1f, 0.1f / len, 1f / len);
            r.Time = Clamp(r.Time - pull, 0f, 1f);
            r.Location = start + d * r.Time;
            r.Normal = r.Normal.SafeNormal();
            return false;
        }

        static float Clamp(float v, float lo, float hi) => v < lo ? lo : (v < hi ? v : hi);

        bool ModelLineCheck(ref CheckResult r, Actor owner, in Ue2Transform xf, Vector end, Vector start, Vector extent)
        {
            // UModel::LineCheck through the owner's frame: the line in mesh space, the extent unchanged (as UE brushes).
            var h = CheckResult.NoHit;
            if (CollisionModel.LineCheck(ref h, owner, xf.ToLocal(end), xf.ToLocal(start), extent, 0)) return true;
            r = h;
            r.Actor = owner;
            r.Location = start + (end - start) * h.Time;
            r.Normal = xf.NormalToWorld(h.Normal).SafeNormal();
            r.Primitive = null;
            return false;
        }

        /// <summary>FUN_105116c0: segment (start, direction, 1/direction) against a box, ±0.1 tolerance on the entry point.</summary>
        static bool LineBox(Vector bmin, Vector bmax, Vector s, Vector dir, Vector inv)
        {
            bool inside = true;
            float tx = 0f, ty = 0f, tz;
            if (s.X < bmin.X) { if (dir.X <= 0f) return false; inside = false; tx = (bmin.X - s.X) * inv.X; }
            else if (bmax.X < s.X) { if (0f <= dir.X) return false; inside = false; tx = (bmax.X - s.X) * inv.X; }
            if (s.Y < bmin.Y) { if (dir.Y <= 0f) return false; inside = false; ty = (bmin.Y - s.Y) * inv.Y; }
            else if (bmax.Y < s.Y) { if (0f <= dir.Y) return false; inside = false; ty = (bmax.Y - s.Y) * inv.Y; }
            if (s.Z < bmin.Z) { if (dir.Z <= 0f) return false; tz = (bmin.Z - s.Z) * inv.Z; }
            else if (bmax.Z < s.Z) { if (0f <= dir.Z) return false; tz = (bmax.Z - s.Z) * inv.Z; }
            else
            {
                if (inside) return true;
                tz = 0f;
            }
            float t = tz;
            if (t <= ty) t = ty;
            if (t <= tx) t = tx;
            if (0f <= t && t <= 1f)
            {
                float hx = t * dir.X + s.X, hy = t * dir.Y + s.Y, hz = t * dir.Z + s.Z;
                if (bmin.X - 0.1f < hx && hx < bmax.X + 0.1f && bmin.Y - 0.1f < hy && hy < bmax.Y + 0.1f && bmin.Z - 0.1f < hz && hz < bmax.Z + 0.1f)
                    return true;
            }
            return false;
        }

        /// <summary>The zero-extent walker (FUN_1050ff40 setup, FUN_10511f60 recursion) in mesh space.</summary>
        struct LineWalk
        {
            readonly StaticMeshCollision M;
            readonly Ue2Transform Xf;
            readonly Vector S, E, D, Inv;

            public LineWalk(StaticMeshCollision m, in Ue2Transform xf, Vector start, Vector end, ref CheckResult r)
            {
                M = m; Xf = xf;
                S = xf.ToLocal(start); E = xf.ToLocal(end);
                D = E - S;
                Inv = new Vector(1f / D.X, 1f / D.Y, 1f / D.Z);
            }

            public bool Run(ref CheckResult r) => Walk(0, ref r);

            bool Walk(int node, ref CheckResult r)
            {
                while (node != 0xffff)
                {
                    var n = M.Nodes[node];
                    if (!LineBox(n.Min, n.Max, S, D, Inv)) return false;
                    M.Tri(n.Tri, out var v0, out var v1, out var v2);
                    var raw = RawNormal(v0, v1, v2);
                    var N = raw.SafeNormal();
                    float w = v0.X * N.X + v0.Z * N.Z + v0.Y * N.Y;
                    float d1 = (N.X * S.X + N.Z * S.Z + N.Y * S.Y) - w;
                    float d2 = (N.X * E.X + N.Z * E.Z + N.Y * E.Y) - w;
                    if (d1 <= -0.001f || d2 <= -0.001f)
                    {
                        if (0.001f <= d1 || 0.001f <= d2)
                        {
                            int side = -0.001f < d1 ? 1 : 0;
                            if (Walk(side == 1 ? n.Front : n.Back, ref r) || Walk(n.Coplanar, ref r)) return true;
                            float t = (-1f / (d2 - d1)) * d1;
                            var P = new Vector(t * D.X + S.X, t * D.Y + S.Y, t * D.Z + S.Z);
                            if (InsideEdges(v0, v1, v2, raw, P))
                            {
                                r.Normal = Xf.NormalToWorld(N);
                                r.Time = t;
                                r.Item = n.Tri;
                                return true;
                            }
                            node = side == 1 ? n.Back : n.Front;
                        }
                        else node = n.Back;
                    }
                    else node = n.Front;
                }
                return false;
            }

            /// <summary>Edge planes (edge × unnormalised normal) of the walker: inside when P is strictly behind all three.</summary>
            static bool InsideEdges(Vector v0, Vector v1, Vector v2, Vector N, Vector P)
            {
                return Behind(v0, v1, N, P) && Behind(v1, v2, N, P) && Behind(v2, v0, N, P);
            }

            static bool Behind(Vector a, Vector b, Vector N, Vector P)
            {
                float ex = b.X - a.X, ey = b.Y - a.Y, ez = b.Z - a.Z;
                float cz = ey * N.X - N.Y * ex;
                float cy = N.Z * ex - ez * N.X;
                float cx = N.Y * ez - N.Z * ey;
                return (cz * P.Z + cy * P.Y + cx * P.X) - (cz * a.Z + cx * a.X + cy * a.Y) < 0f;
            }
        }

        /// <summary>The swept-box walker (FUN_10510df0 setup, FUN_10515400 recursion, FUN_10513e70 per triangle).</summary>
        struct BoxWalk
        {
            readonly StaticMeshCollision M;
            readonly Ue2Transform Xf;
            readonly Vector S, E, D, Inv, LocalExt, WS, WE, WExt;
            readonly bool Flip;

            public BoxWalk(StaticMeshCollision m, in Ue2Transform xf, Vector start, Vector end, Vector extent)
            {
                M = m; Xf = xf;
                S = xf.ToLocal(start); E = xf.ToLocal(end);
                D = E - S;
                Inv = new Vector(1f / D.X, 1f / D.Y, 1f / D.Z);
                LocalExt = xf.LocalExtent(extent);
                WS = start; WE = end; WExt = extent;
                Flip = xf.Determinant < 0f;
            }

            public bool Run(ref CheckResult r) => Walk(0, ref r);

            bool Walk(int node, ref CheckResult r)
            {
                bool hit = false;
                while (node != 0xffff)
                {
                    var n = M.Nodes[node];
                    if (!LineBox(n.Min - LocalExt, n.Max + LocalExt, S, D, Inv)) return hit;
                    M.Tri(n.Tri, out var v0, out var v1, out var v2);
                    var N = RawNormal(v0, v1, v2).SafeNormal();
                    float w = v0.X * N.X + v0.Z * N.Z + v0.Y * N.Y;
                    float d1 = (N.X * S.X + N.Z * S.Z + N.Y * S.Y) - w;
                    float d2 = (N.X * E.X + N.Z * E.Z + N.Y * E.Y) - w;
                    float push = Math.Abs(N.Z * LocalExt.Z) + Math.Abs(N.Y * LocalExt.Y) + Math.Abs(N.X * LocalExt.X);
                    if (!(d1 > -push || d2 > -push)) { node = n.Back; continue; }
                    if (!(d1 < push || d2 < push)) { node = n.Front; continue; }
                    int side = d2 <= d1 ? 1 : 0;
                    if (Walk(side == 1 ? n.Front : n.Back, ref r))
                    {
                        hit = true;
                        float dh = DistAt(N, w, r.Time);
                        if (side == 0 ? dh < -push : push < dh) return true;
                    }
                    if (Walk(n.Coplanar, ref r)) hit = true;
                    if (TriangleSweep(n.Tri, ref r)) hit = true;
                    // Far side: moving from back to front, a hit with start and hit point wholly behind the plane ends the
                    // walk (the original's second flag for the other direction is not recovered: that side always
                    // continues, which can only add later-or-equal hits, the per-triangle test clips to the best time).
                    if (hit && side == 0)
                    {
                        float dh = DistAt(N, w, r.Time);
                        if (!(-push <= d1 || -push <= dh)) return true;
                    }
                    node = side == 1 ? n.Back : n.Front;
                }
                return hit;
            }

            float DistAt(Vector N, float w, float t) =>
                ((t * D.X + S.X) * N.X + (t * D.Z + S.Z) * N.Z + (t * D.Y + S.Y) * N.Y) - w;

            /// <summary>
            /// FUN_10513e70: the triangle in world space (LocalToWorld; order reversed when the determinant is negative)
            /// against the world extent box swept from WS to WE, clipped to the current best time: the triangle's
            /// box faces (FUN_105113d0), its plane and the flipped plane, then per edge the planes along edge × X, Y, Z
            /// (normalised, facing away from the triangle: same side as plane-normal × edge). Each plane:
            /// <see cref="TestPlane"/>. A hit replaces Time/Normal/Item.
            /// </summary>
            bool TriangleSweep(int t, ref CheckResult r)
            {
                M.Tri(t, out var l0, out var l1, out var l2);
                var p0 = Xf.ToWorld(l0); var p1 = Xf.ToWorld(l1); var p2 = Xf.ToWorld(l2);
                var N = RawNormal(p0, p1, p2).SafeNormal();
                float W = Vector.Dot(p2, N);
                if (Flip) { N = -N; W = -W; }
                Vector a = p0, b = p1, c = p2;
                if (Flip) { a = p2; c = p0; }
                var s = new Sweep { MinTime = -1f, MaxTime = r.Time };
                var bmin = new Vector(Math.Min(a.X, Math.Min(b.X, c.X)), Math.Min(a.Y, Math.Min(b.Y, c.Y)), Math.Min(a.Z, Math.Min(b.Z, c.Z)));
                var bmax = new Vector(Math.Max(a.X, Math.Max(b.X, c.X)), Math.Max(a.Y, Math.Max(b.Y, c.Y)), Math.Max(a.Z, Math.Max(b.Z, c.Z)));
                if (!TestPlane(new Vector(-1f, 0f, 0f), -bmin.X, ref s) || !TestPlane(new Vector(1f, 0f, 0f), bmax.X, ref s)
                    || !TestPlane(new Vector(0f, -1f, 0f), -bmin.Y, ref s) || !TestPlane(new Vector(0f, 1f, 0f), bmax.Y, ref s)
                    || !TestPlane(new Vector(0f, 0f, -1f), -bmin.Z, ref s) || !TestPlane(new Vector(0f, 0f, 1f), bmax.Z, ref s))
                    return false;
                if (!TestPlane(N, W, ref s) || !TestPlane(-N, -W, ref s)) return false;
                var vs = new[] { a, b, c };
                for (int i = 0; i < 3; i++)
                {
                    var v = vs[i];
                    var e = vs[(i + 1) % 3] - v;
                    var en = new Vector(N.Y * e.Z - N.Z * e.Y, N.Z * e.X - N.X * e.Z, N.X * e.Y - N.Y * e.X);
                    if ((e.Y != 0f || e.Z != 0f) && !EdgePlane(v, e, en, new Vector(1f, 0f, 0f), ref s)) return false;
                    if ((e.X != 0f || e.Z != 0f) && !EdgePlane(v, e, en, new Vector(0f, 1f, 0f), ref s)) return false;
                    if ((e.X != 0f || e.Y != 0f) && !EdgePlane(v, e, en, new Vector(0f, 0f, 1f), ref s)) return false;
                }
                if (!s.Hit) return false;
                r.Time = s.MinTime;
                r.Normal = s.Normal;
                r.Item = t;
                return true;
            }

            struct Sweep { public float MinTime, MaxTime; public Vector Normal; public bool Hit; }

            /// <summary>FUN_10511580: plane through V with normal (Axis × Edge) normalised, flipped to face EdgeNormal's side.</summary>
            bool EdgePlane(Vector v, Vector e, Vector edgeNormal, Vector axis, ref Sweep s)
            {
                var n = new Vector(axis.Y * e.Z - axis.Z * e.Y, axis.Z * e.X - axis.X * e.Z, axis.X * e.Y - axis.Y * e.X);
                float len = n.Size();
                n = n * (1f / len);
                if (Vector.Dot(n, edgeNormal) < 0f) n = -n;
                return TestPlane(n, Vector.Dot(v, n), ref s);
            }

            /// <summary>
            /// FUN_10510c60: the swept box against one half-space (n, w) pushed out by |n|·Extent. Entering (start in
            /// front, moving back) raises MinTime (and sets the normal), leaving lowers MaxTime, parallel and in front
            /// separates. Overlap = MinTime &lt; MaxTime and MaxTime &gt; 0.
            /// </summary>
            bool TestPlane(Vector n, float w, ref Sweep s)
            {
                float push = Math.Abs(WExt.Z * n.Z) + Math.Abs(WExt.Y * n.Y) + Math.Abs(n.X * WExt.X);
                float ds = (n.X * WS.X + WS.Z * n.Z + WS.Y * n.Y) - w;
                float de = (n.X * WE.X + WE.Z * n.Z + WE.Y * n.Y) - w;
                if (ds - de <= 1e-05f)
                {
                    if (-1e-05f <= ds - de)
                    {
                        if (push < ds && push < de) return false;
                    }
                    else
                    {
                        float t = (push - ds) / (de - ds);
                        if (t < s.MaxTime) s.MaxTime = t;
                    }
                }
                else
                {
                    float t = (push - ds) / (de - ds);
                    if (s.MinTime < t) { s.MinTime = t; s.Normal = n; s.Hit = true; }
                }
                return s.MinTime < s.MaxTime && 0f < s.MaxTime;
            }
        }

        // ------------------------------------------------------------------------------------------------
        // UStaticMesh::PointCheck

        /// <summary>
        /// UStaticMesh::PointCheck (!0x10516110); true when free. A simple collision model with UseSimpleBoxCollision →
        /// that model; else the point walker (FUN_10510860 setup: the point and the extent's local AABB in mesh space;
        /// best depth starts at 100000; FUN_10514da0 recursion) with the separating-axis point test per triangle in
        /// world space. A hit: Actor = owner, Location = point + Normal·depth (pushed out), Normal = the least-penetration
        /// axis.
        /// </summary>
        public bool PointCheck(ref CheckResult r, Actor owner, in Ue2Transform xf, Vector point, Vector extent)
        {
            if (CollisionModel != null && UseSimpleBoxCollision)
            {
                var h = CheckResult.NoHit;
                if (CollisionModel.PointCheck(ref h, owner, xf.ToLocal(point), extent, 0)) return true;
                r = h;
                r.Actor = owner;
                r.Normal = xf.NormalToWorld(h.Normal).SafeNormal();
                r.Location = xf.ToWorld(h.Location);
                r.Primitive = null;
                return false;
            }
            if (Nodes.Length == 0) return true;
            var w = new PointWalk(this, xf, point, extent);
            if (!w.Walk(0, ref r)) return true;
            r.Actor = owner;
            r.Normal = r.Normal.SafeNormal();
            return false;
        }

        struct PointWalk
        {
            readonly StaticMeshCollision M;
            readonly Ue2Transform Xf;
            readonly Vector P, LocalExt, WP, WExt;
            float Best;

            public PointWalk(StaticMeshCollision m, in Ue2Transform xf, Vector point, Vector extent)
            {
                M = m; Xf = xf; P = xf.ToLocal(point); LocalExt = xf.LocalExtent(extent); WP = point; WExt = extent;
                Best = 100000f;
            }

            public bool Walk(int node, ref CheckResult r)
            {
                bool hit = false;
                while (node != 0xffff)
                {
                    var n = M.Nodes[node];
                    var bmin = n.Min - LocalExt; var bmax = n.Max + LocalExt;
                    if (P.X < bmin.X || bmax.X <= P.X || P.Y < bmin.Y || bmax.Y <= P.Y || P.Z < bmin.Z || bmax.Z <= P.Z) return hit;
                    M.Tri(n.Tri, out var v0, out var v1, out var v2);
                    var N = RawNormal(v0, v1, v2);
                    float d = (N.X * P.X + N.Y * P.Y + N.Z * P.Z) - (N.X * v0.X + N.Z * v0.Z + N.Y * v0.Y);
                    float push = Math.Abs(N.Z * LocalExt.Z) + Math.Abs(N.Y * LocalExt.Y) + Math.Abs(N.X * LocalExt.X);
                    if (!(-push < d)) { node = n.Back; continue; }
                    if (!(d < push)) { node = n.Front; continue; }
                    bool front = 0f < d;
                    if (Walk(front ? n.Front : n.Back, ref r) || Walk(n.Coplanar, ref r)) hit = true;
                    if (TrianglePoint(n.Tri, out var normal, out var depth))
                    {
                        r.Location = WP + normal * depth;
                        r.Normal = normal;
                        r.Item = n.Tri;
                        Best = depth;
                        hit = true;
                    }
                    node = front ? n.Back : n.Front;
                }
                return hit;
            }

            /// <summary>
            /// FUN_10512f40 (reconstructed, **uncertain**): the world triangle against the world box at WP: for each axis
            /// (triangle normal, box X/Y/Z, edge × X/Y/Z) the projected box interval must overlap the triangle's; the
            /// smallest penetration (normalised) better than the best so far gives the push-out normal and depth.
            /// </summary>
            bool TrianglePoint(int t, out Vector normal, out float depth)
            {
                M.Tri(t, out var l0, out var l1, out var l2);
                var a = Xf.ToWorld(l0); var b = Xf.ToWorld(l1); var c = Xf.ToWorld(l2);
                normal = Vector.Zero; depth = Best;
                bool found = false;
                var tn = RawNormal(a, b, c);
                if (!Axis(tn, a, b, c, ref normal, ref depth, ref found)) return false;
                if (!Axis(new Vector(1f, 0f, 0f), a, b, c, ref normal, ref depth, ref found)) return false;
                if (!Axis(new Vector(0f, 1f, 0f), a, b, c, ref normal, ref depth, ref found)) return false;
                if (!Axis(new Vector(0f, 0f, 1f), a, b, c, ref normal, ref depth, ref found)) return false;
                var vs = new[] { a, b, c };
                for (int i = 0; i < 3; i++)
                {
                    var e = vs[(i + 1) % 3] - vs[i];
                    if (!Axis(new Vector(0f, e.Z, -e.Y), a, b, c, ref normal, ref depth, ref found)) return false;
                    if (!Axis(new Vector(-e.Z, 0f, e.X), a, b, c, ref normal, ref depth, ref found)) return false;
                    if (!Axis(new Vector(e.Y, -e.X, 0f), a, b, c, ref normal, ref depth, ref found)) return false;
                }
                return found;
            }

            bool Axis(Vector ax, Vector a, Vector b, Vector c, ref Vector normal, ref float depth, ref bool found)
            {
                float len2 = ax.X * ax.X + ax.Y * ax.Y + ax.Z * ax.Z;
                if (len2 < 1e-12f) return true;
                float pp = Vector.Dot(ax, WP);
                float pe = Math.Abs(ax.X * WExt.X) + Math.Abs(ax.Y * WExt.Y) + Math.Abs(ax.Z * WExt.Z);
                float pa = Vector.Dot(ax, a), pb = Vector.Dot(ax, b), pc = Vector.Dot(ax, c);
                float tmin = Math.Min(pa, Math.Min(pb, pc)) - pe, tmax = Math.Max(pa, Math.Max(pb, pc)) + pe;
                if (pp < tmin || tmax < pp) return false;
                float inv = 1f / (float)Math.Sqrt(len2);
                float dmin = (pp - tmin) * inv, dmax = (tmax - pp) * inv;
                if (dmin < depth) { depth = dmin; normal = ax * -inv; found = true; }
                if (dmax < depth) { depth = dmax; normal = ax * inv; found = true; }
                return true;
            }
        }
    }
}
