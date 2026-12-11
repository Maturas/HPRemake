using System;
using HP.Sim.Engine;
using UModel = Unreal.Formats.Levels.Model;

namespace HP.Sim.Collision
{
    /// <summary>
    /// Collision view of a UE1 UModel (level BSP or a brush): nodes, collision hulls, zones. Line and point checks
    /// are ports of HP1 Engine.dll UModel::LineCheck (!0x129930 → !0x129170 zero extent, !0x12a130 box),
    /// UModel::PointCheck (!0x126e80 → !0x1272e0 box), UModel::PointRegion (!0x12bf50). Float operation order follows
    /// the decompile; see docs/specs/ue1-physics.md §3. Only identity transforms (level BSP, movers by translation).
    /// </summary>
    public sealed class BspModel
    {
        public struct Node
        {
            public Plane Plane;
            public int iBack, iFront, iCollisionBound, iSurf, iPlane, iVertPool;
            public int iLeaf0, iLeaf1;
            public byte iZone0, iZone1, NumVertices, NodeFlags;
        }

        public readonly Node[] Nodes;
        /// <summary>Surface PolyFlags per FBspSurf.</summary>
        public readonly uint[] SurfFlags;
        /// <summary>Texture object path per FBspSurf (None when the surface has no texture).</summary>
        public readonly ObjRef[] SurfTextures;
        /// <summary>FVert.pVertex per vertex-pool entry (polygon corners of the nodes; Points index).</summary>
        public readonly int[] VertPool;
        /// <summary>Model.Points.</summary>
        public readonly Vector[] Points;
        /// <summary>LeafHulls: -1 terminated node lists (bit 30 = flip) followed by 6 floats (bounding box bits).</summary>
        public readonly int[] LeafHulls;
        public readonly int NumZones;
        /// <summary>ZoneInfo actor per zone number (resolved by the level loader; null → the LevelInfo).</summary>
        public readonly ZoneInfo[] ZoneActors;
        /// <summary>Object references of the zone actors in the map package (for the loader).</summary>
        public readonly int[] ZoneActorRefs;
        /// <summary>FZoneProperties.Connectivity per zone (H3.8: UE2 audio zone distances, ULevel::ZoneDist). Empty for
        /// test models.</summary>
        public readonly ulong[] ZoneConnectivity = new ulong[0];
        public readonly bool RootOutside;
        public string Name;
        /// <summary>UPrimitive.BoundingBox of the model (+0x28; local space). HasBounds = IsValid.</summary>
        public Vector BoundsMin, BoundsMax;
        public bool HasBounds;

        public BspModel(UModel m)
        {
            Name = m.Export?.Path ?? "Model";
            Nodes = new Node[m.Nodes.Length];
            for (int i = 0; i < Nodes.Length; i++)
            {
                var n = m.Nodes[i];
                Nodes[i] = new Node
                {
                    Plane = new Plane(n.Plane.X, n.Plane.Y, n.Plane.Z, n.Plane.W),
                    iBack = n.iBack, iFront = n.iFront, iCollisionBound = n.iCollisionBound, iSurf = n.iSurf,
                    iPlane = n.iPlane, iVertPool = n.iVertPool,
                    iLeaf0 = n.iLeaf0, iLeaf1 = n.iLeaf1, iZone0 = n.iZone0, iZone1 = n.iZone1,
                    NumVertices = n.NumVertices, NodeFlags = n.NodeFlags,
                };
            }
            SurfFlags = new uint[m.Surfs.Length];
            for (int i = 0; i < SurfFlags.Length; i++) SurfFlags[i] = m.Surfs[i].PolyFlags;
            VertPool = new int[m.Verts?.Length ?? 0];
            for (int i = 0; i < VertPool.Length; i++) VertPool[i] = m.Verts[i].pVertex;
            Points = new Vector[m.Points?.Length ?? 0];
            for (int i = 0; i < Points.Length; i++) Points[i] = new Vector(m.Points[i].X, m.Points[i].Y, m.Points[i].Z);
            SurfTextures = new ObjRef[m.Surfs.Length];
            for (int i = 0; i < SurfTextures.Length; i++)
            {
                string path = m.Package != null ? Unreal.Formats.Levels.LevelMap.RefPathOf(m.Package, m.Surfs[i].Texture) : null;
                SurfTextures[i] = path == null ? ObjRef.None : new ObjRef(path);
            }
            LeafHulls = (int[])m.LeafHulls.Clone();
            NumZones = m.Zones.Length;
            ZoneActors = new ZoneInfo[Math.Max(1, NumZones)];
            ZoneActorRefs = new int[NumZones];
            for (int i = 0; i < NumZones; i++) ZoneActorRefs[i] = m.Zones[i].ZoneActor;
            ZoneConnectivity = new ulong[NumZones];
            for (int i = 0; i < NumZones; i++) ZoneConnectivity[i] = m.Zones[i].Connectivity;
            RootOutside = m.RootOutside != 0;
            BoundsMin = new Vector(m.BoundingBox.Min.X, m.BoundingBox.Min.Y, m.BoundingBox.Min.Z);
            BoundsMax = new Vector(m.BoundingBox.Max.X, m.BoundingBox.Max.Y, m.BoundingBox.Max.Z);
            HasBounds = m.BoundingBox.IsValid != 0;
        }

        /// <summary>Test constructor.</summary>
        public BspModel(Node[] nodes, int[] leafHulls, bool rootOutside, int numZones = 0)
        {
            Nodes = nodes; LeafHulls = leafHulls ?? Array.Empty<int>(); RootOutside = rootOutside; NumZones = numZones;
            SurfFlags = Array.Empty<uint>();
            SurfTextures = Array.Empty<ObjRef>();
            VertPool = Array.Empty<int>();
            Points = Array.Empty<Vector>();
            ZoneActors = new ZoneInfo[Math.Max(1, numZones)];
            ZoneActorRefs = new int[numZones];
        }

        /// <summary>
        /// The BSP surface of a hit node (Engine.dll!0xfee90: Model.Surfs[Node.iSurf] of the node <see cref="HitNode"/>
        /// returns): its index, or -1 when there is none.
        /// </summary>
        public int SurfOfNode(int iNode)
        {
            if (iNode < 0 || iNode >= Nodes.Length) return -1;
            int s = Nodes[iNode].iSurf;
            return s >= 0 && s < SurfFlags.Length ? s : -1;
        }

        /// <summary>
        /// The polygon node actually hit (Engine.dll!0xfe8b0, called by FCheckResult's surface lookup with tolerance 0):
        /// the line check reports the splitting node (Item); the polygon lies in that node's coplanar chain (iPlane). Walk
        /// the chain from Item; for each node with polygon vertices whose plane normal · hit normal ≥ 0.99, test the hit
        /// location against every edge plane (normal = node normal × edge, normalised; the side is fixed by the first
        /// edge, so either winding works); the first node containing it is returned. When none contains it, the last
        /// facing node examined is returned (tolerance 0 path), or -1 when no node faces the hit. Edge distances are
        /// evaluated in extended precision (x87) — modelled in double. World-space (level) hits only.
        /// </summary>
        /// <param name="tolerance">!0xfe8b0's argument: a hit up to this far outside an edge still counts as inside; with a
        /// non-zero tolerance a miss returns -1 (no "last facing node" fallback). APawn::Mount passes the largest component
        /// of the pawn's cylinder extent (Engine.dll!0xebc90, computed just before the call); TraceTexture passes 0.</param>
        public int HitNode(int item, Vector hitLocation, Vector hitNormal, float tolerance = 0f)
        {
            int last = -1;
            for (int iNode = item; iNode >= 0 && iNode < Nodes.Length; iNode = Nodes[iNode].iPlane)
            {
                ref readonly Node n = ref Nodes[iNode];
                if (n.NumVertices != 0 && 0.99f <= hitNormal.Y * n.Plane.Y + hitNormal.Z * n.Plane.Z + hitNormal.X * n.Plane.X)
                {
                    last = iNode;
                    float sign = 1f;
                    int k = 0;
                    var prev = Points[VertPool[n.iVertPool + n.NumVertices - 1]];
                    for (; k < n.NumVertices; k++)
                    {
                        var cur = Points[VertPool[n.iVertPool + k]];
                        float dz = cur.Z - prev.Z, dy = cur.Y - prev.Y, dx = cur.X - prev.X;
                        float ez = dy * n.Plane.X - dx * n.Plane.Y;
                        float ey = dx * n.Plane.Z - dz * n.Plane.X;
                        float ex = dz * n.Plane.Y - dy * n.Plane.Z;
                        float len2 = ez * ez + ey * ey + ex * ex;
                        double nx = ex, ny = ey, nz = ez;
                        if (!(len2 < 1e-08f))
                        {
                            double inv = 1.0 / Math.Sqrt(len2);
                            nx = (float)(ex * inv); ny = (float)(ey * inv); nz = ez * inv;
                        }
                        double d = (hitLocation.X * nx + hitLocation.Y * ny + hitLocation.Z * nz) - (cur.X * nx + cur.Y * ny + cur.Z * nz);
                        if (d * sign < -(double)tolerance)
                        {
                            if (k != 0) break;
                            sign = -1f;
                        }
                        prev = cur;
                    }
                    if (k == n.NumVertices) return iNode;
                }
                if (n.iPlane == iNode) break;
            }
            return tolerance == 0f ? last : -1;
        }

        public string DescribeChain(int item, Vector p, Vector hn)
        {
            var sb = new System.Text.StringBuilder();
            for (int iNode = item; iNode >= 0 && iNode < Nodes.Length; iNode = Nodes[iNode].iPlane)
            {
                ref readonly Node n = ref Nodes[iNode];
                float facing = hn.X * n.Plane.X + hn.Y * n.Plane.Y + hn.Z * n.Plane.Z;
                double worst = 0;
                if (n.NumVertices > 0)
                {
                    // Outside distance with either winding: min over edges of signed distance, both signs.
                    double minPos = double.MaxValue, minNeg = double.MaxValue;
                    var prev = Points[VertPool[n.iVertPool + n.NumVertices - 1]];
                    float zmin = float.MaxValue, zmax = float.MinValue;
                    for (int k = 0; k < n.NumVertices; k++)
                    {
                        var cur = Points[VertPool[n.iVertPool + k]];
                        zmin = Math.Min(zmin, cur.Z); zmax = Math.Max(zmax, cur.Z);
                        var e = cur - prev;
                        var en = new Vector(e.Y * n.Plane.Z - e.Z * n.Plane.Y, e.Z * n.Plane.X - e.X * n.Plane.Z, e.X * n.Plane.Y - e.Y * n.Plane.X);
                        double len = Math.Sqrt(en.X * en.X + en.Y * en.Y + en.Z * en.Z);
                        double d = len > 0 ? ((p.X - cur.X) * en.X + (p.Y - cur.Y) * en.Y + (p.Z - cur.Z) * en.Z) / len : 0;
                        minPos = Math.Min(minPos, d); minNeg = Math.Min(minNeg, -d);
                        prev = cur;
                    }
                    worst = Math.Max(minPos, minNeg);
                    int s = n.iSurf;
                    sb.Append($"[{iNode} s{s} f{((s >= 0 && s < SurfFlags.Length && (SurfFlags[s] & 0x1000u) != 0) ? 1 : 0)} face{facing:0.00} in{worst:0.0} z{zmin:0}-{zmax:0}] ");
                }
                else sb.Append($"[{iNode} nov] ");
                if (n.iPlane == iNode) break;
            }
            return sb.ToString();
        }

        // FBspNode::IsCsg(ExtraFlags): NumVertices > 0 && !(NodeFlags & (NF_IsNew | NF_NotCsg | ExtraFlags)).
        static bool IsCsg(in Node n, uint extra) => n.NumVertices != 0 && ((extra | 0x21u) & n.NodeFlags) == 0;
        // Inline variant in the zero-extent line check masks bit 4 of the extra flags (Engine.dll!0x129170).
        static bool IsCsgInline(in Node n, uint extra) => n.NumVertices != 0 && (((extra & 0xEFu) | 0x21u) & n.NodeFlags) == 0;

        // ===============================================================================================
        // Line check

        /// <summary>
        /// UModel::LineCheck (Engine.dll!0x129930). Returns true when nothing was hit (UE1 convention: 1 = no hit).
        /// On a hit fills Time (clamped Time − 0.5/Dist), Location, Normal (facing against the trace for zero extent),
        /// Item, Primitive. <paramref name="toWorld"/> = the owner's ABrush::ToWorld coords (movers, CT_Shape brushes):
        /// node and hull planes are transformed into the world with FPlane::TransformPlaneByOrtho during the
        /// traversal (as the original does, thunks !0x129170/!0x12a130); the trace itself stays in world space.
        /// </summary>
        public bool LineCheck(ref CheckResult result, Actor owner, Vector end, Vector start, Vector extent, uint extraNodeFlags, Coords? toWorld = null)
        {
            if (Nodes.Length == 0)
            {
                result.Time = 0f;
                result.Normal = new Vector(0f, 0f, 1f);
                result.Location = start;
                return false;
            }
            bool xf = toWorld.HasValue;
            var C = xf ? toWorld.Value : default;

            if (extent.X == 0f && extent.Y == 0f && extent.Z == 0f)
            {
                bool everOutside = false;
                bool noHit = LineCheckZero(ref result, ref everOutside, 0, 0, end, start, RootOutside, extraNodeFlags, xf, C);
                if (noHit) return true;
                // The hit node's plane normal is stored untransformed; the owner's coords turn it into the world.
                if (xf) result.Normal = CoordsOps.TransformVectorBy(result.Normal, C);
                float dz = end.Z - start.Z, dy = end.Y - start.Y, dx = end.X - start.X;
                float ly = result.Location.Y - start.Y, lx = result.Location.X - start.X;
                float dd = dz * dz + dy * dy + dx * dx;
                float t = ((result.Location.Z - start.Z) * dz + ly * dy + lx * dx) / dd;
                float dist = UMath.Sqrt(dd);
                t = UMath.Clamp(t - 0.5f / dist, 0f, 1f);
                result.Time = t;
                result.Actor = owner;
                result.Location = new Vector(start.X + t * dx, start.Y + t * dy, start.Z + t * dz);
                float inv = 1f / dist;
                var negDir = new Vector(-(inv * dx), -(inv * dy), -(inv * dz));
                if (negDir.X * result.Normal.X + negDir.Y * result.Normal.Y + negDir.Z * result.Normal.Z < 0f)
                    result.Normal = new Vector(-result.Normal.X, -result.Normal.Y, -result.Normal.Z);
                return false;
            }
            else
            {
                var box = BoxCheck.Rent(this, owner, extent, extraNodeFlags, xf, C);
                box.End = end; box.Start = start;
                result.Time = 2f;
                box.Result = result;
                box.LineRecurse(0, 0, RootOutside);
                result = box.Result;
                bool boxHit = box.Hit;
                BoxCheck.Return(box);
                if (boxHit)
                {
                    float dist = (start - end).Size();
                    float t = UMath.Clamp(result.Time - 0.5f / dist, 0f, 1f);
                    result.Time = t;
                    var d = new Vector(end.X - start.X, end.Y - start.Y, end.Z - start.Z);
                    var dt = new Vector(d.X * t, d.Y * t, d.Z * t);
                    result.Location = new Vector(dt.X + start.X, dt.Y + start.Y, dt.Z + start.Z);
                    if (t != 1f) return false;
                }
                return true;
            }
        }

        /// <summary>Zero-extent recursive line check (Engine.dll!0x129170). Returns non-zero (true) when not blocked.</summary>
        bool LineCheckZero(ref CheckResult r, ref bool everOutside, int iHit, int iNode, Vector end, Vector start, bool outside, uint flags, bool xf, in Coords C)
        {
            while (iNode != -1)
            {
                ref readonly Node n = ref Nodes[iNode];
                var p = xf ? CoordsOps.TransformPlaneByOrtho(n.Plane, C) : n.Plane;
                float c0 = (start.Y * p.Y + start.X * p.X + start.Z * p.Z) - p.W;
                float c4 = (end.Y * p.Y + end.X * p.X + end.Z * p.Z) - p.W;
                if (c0 <= -0.001f || c4 <= -0.001f)
                {
                    if (0.001f <= c0 || 0.001f <= c4)
                    {
                        float f = c0 / (c4 - c0);
                        var mid = new Vector((start.X - end.X) * f + start.X, (start.Y - end.Y) * f + start.Y, (start.Z - end.Z) * f + start.Z);
                        int front = c0 <= 0f ? 0 : 1;
                        bool outFirst = front == 0 ? (outside && !IsCsg(n, flags)) : (outside || IsCsg(n, flags));
                        if (!LineCheckZero(ref r, ref everOutside, iHit, front == 1 ? n.iFront : n.iBack, mid, start, outFirst, flags, xf, C)) return false;
                        outside = front == 1 ? (outside && !IsCsg(n, flags)) : (outside || IsCsg(n, flags));
                        iHit = iNode;
                        iNode = front == 1 ? n.iBack : n.iFront;
                        start = mid;
                    }
                    else
                    {
                        outside = outside && !IsCsgInline(n, flags);
                        iNode = n.iBack;
                    }
                }
                else
                {
                    outside = outside || IsCsgInline(n, flags);
                    iNode = n.iFront;
                }
            }
            if (outside) { everOutside = true; return true; }
            if (!everOutside && (flags & 0x10) != 0) return true;
            r.Location = start;
            var hp = Nodes[iHit].Plane;
            r.Normal = new Vector(hp.X, hp.Y, hp.Z);
            r.Primitive = this;
            r.Item = iHit;
            return false;
        }

        // ===============================================================================================
        // Point check

        /// <summary>
        /// UModel::PointCheck (Engine.dll!0x126e80). Returns true when the point/box is free. On a hit with extent,
        /// Location is pushed out of the nearest hull plane by 1.02 × penetration.
        /// </summary>
        public bool PointCheck(ref CheckResult result, Actor owner, Vector point, Vector extent, uint extraNodeFlags, Coords? toWorld = null)
        {
            bool xf = toWorld.HasValue;
            var C = xf ? toWorld.Value : default;
            result.Primitive = this;
            result.Time = 0f;
            result.Normal = Vector.Zero;
            result.Location = point;
            result.Actor = owner;
            if (Nodes.Length == 0) return true;
            if (extent.X == 0f && extent.Y == 0f && extent.Z == 0f)
            {
                bool outside = RootOutside;
                int iNode = 0, iParent = 0, side = 0;
                while (iNode != -1)
                {
                    ref readonly Node n = ref Nodes[iNode];
                    iParent = iNode;
                    var p = xf ? CoordsOps.TransformPlaneByOrtho(n.Plane, C) : n.Plane;
                    if ((point.X * p.X + point.Y * p.Y + point.Z * p.Z) - p.W <= 0f)
                    {
                        side = 0;
                        outside = outside && !(n.NumVertices != 0 && (n.NodeFlags & 0x21) == 0);
                        iNode = n.iBack;
                    }
                    else
                    {
                        side = 1;
                        outside = outside || (n.NumVertices != 0 && (n.NodeFlags & 0x21) == 0);
                        iNode = n.iFront;
                    }
                }
                result.Item = side + iParent * 2;
                return outside;
            }
            var box = BoxCheck.Rent(this, owner, extent, extraNodeFlags, xf, C);
            box.Point = point; box.BestDist = 100000f;
            box.Result = result;
            bool free = box.PointRecurse(0, 0, RootOutside);
            result = box.Result;
            BoxCheck.Return(box);
            return free;
        }

        // ===============================================================================================
        // Zones

        /// <summary>UModel::PointRegion (Engine.dll!0x12bf50): leaf and zone of a point; zone actor or the default.</summary>
        public PointRegion PointRegion(ZoneInfo defaultZone, Vector loc)
        {
            var res = new PointRegion { Zone = defaultZone, iLeaf = -1, ZoneNumber = 0 };
            if (Nodes.Length == 0) return res;
            int iNode = 0, iParent = 0, front = 0;
            do
            {
                iParent = iNode;
                var p = Nodes[iNode].Plane;
                front = (loc.X * p.X + loc.Y * p.Y + loc.Z * p.Z) - p.W >= 0f ? 1 : 0;
                iNode = front == 1 ? Nodes[iNode].iFront : Nodes[iNode].iBack;
            } while (iNode != -1);
            ref readonly Node n = ref Nodes[iParent];
            res.iLeaf = front == 1 ? n.iLeaf1 : n.iLeaf0;
            res.ZoneNumber = NumZones != 0 ? (front == 1 ? n.iZone1 : n.iZone0) : (byte)0;
            var z = res.ZoneNumber < ZoneActors.Length ? ZoneActors[res.ZoneNumber] : null;
            res.Zone = z ?? defaultZone;
            return res;
        }

        /// <summary>
        /// UModel::BoxLeaves (UE2; called by AActor::UpdateRenderData, HP3 Engine.dll thunk !0x10304971, with the actor's
        /// render bounding box → AActor.Leaves): the BSP leaves (non-solid: iLeaf ≠ −1) the box touches. The renderer
        /// draws an actor only in its visible leaves, so an actor whose box lies wholly in solid space has none and is
        /// never drawn. A box straddling a node's plane goes down both sides. Returns true as soon as one leaf is found
        /// when <paramref name="anyOnly"/>.
        /// </summary>
        public bool BoxLeaves(Vector min, Vector max, System.Collections.Generic.List<int> leaves = null, bool anyOnly = false)
        {
            if (Nodes.Length == 0) return false;
            var stack = new System.Collections.Generic.Stack<int>();
            stack.Push(0);
            bool found = false;
            Vector c = (min + max) * 0.5f, e = (max - min) * 0.5f;
            while (stack.Count > 0)
            {
                int iNode = stack.Pop();
                ref readonly Node n = ref Nodes[iNode];
                var p = n.Plane;
                float dist = c.X * p.X + c.Y * p.Y + c.Z * p.Z - p.W;
                float push = Math.Abs(e.X * p.X) + Math.Abs(e.Y * p.Y) + Math.Abs(e.Z * p.Z);
                if (dist > -push)
                {
                    if (n.iFront != -1) stack.Push(n.iFront);
                    else if (n.iLeaf1 != -1) { found = true; if (anyOnly) return true; if (leaves != null && !leaves.Contains(n.iLeaf1)) leaves.Add(n.iLeaf1); }
                }
                if (dist < push)
                {
                    if (n.iBack != -1) stack.Push(n.iBack);
                    else if (n.iLeaf0 != -1) { found = true; if (anyOnly) return true; if (leaves != null && !leaves.Contains(n.iLeaf0)) leaves.Add(n.iLeaf0); }
                }
            }
            return found;
        }

        // ===============================================================================================
        // Box (extent) checks: FBoxCheckInfo (ctor Engine.dll!0x127210)

        sealed class BoxCheck
        {
            BspModel M;
            Actor Owner;
            Vector Ext;
            uint ExtraFlags;
            public CheckResult Result;
            public Vector End, Start, Point;
            public float BestDist;
            public bool Hit;

            readonly Plane[] Hulls = new Plane[64];
            readonly int[] HullFlags = new int[64];
            readonly int[] HullItems = new int[64];
            int NumHulls;
            Vector BoxMin, BoxMax;
            float T0, T1;
            Vector HitNormal;
            int HitItem;

            /// <summary>Owner coords (FBoxCheckInfo.Coords = Owner->ToWorld(), ctor !0x127210); planes are transformed when set.</summary>
            bool Xf;
            Coords C;

            public BoxCheck(BspModel m, Actor owner, Vector ext, uint flags, bool xf, in Coords c) { M = m; Owner = owner; Ext = ext; ExtraFlags = flags; Xf = xf; C = c; }

            // PERF (backlog1, not the original's structure — FBoxCheckInfo lives on the native stack): one check object per
            // thread, reset for every extent check, instead of a new object with three 64-entry hull arrays per check (HP2
            // Grandstaircase_hub: ~2 MB of garbage per tick from its falling beans; IL2CPP's non-generational GC paid for
            // it in frame hitches). The hull arrays are always filled by SetupHull before they are read.
            [ThreadStatic] static BoxCheck _pooled;

            /// <summary>The thread's check object, in the state a new <see cref="BoxCheck"/> would be in.</summary>
            public static BoxCheck Rent(BspModel m, Actor owner, Vector ext, uint flags, bool xf, in Coords c)
            {
                var b = _pooled;
                if (b == null) return new BoxCheck(m, owner, ext, flags, xf, c);
                _pooled = null;   // re-entrant use on one thread gets a fresh object
                b.M = m; b.Owner = owner; b.Ext = ext; b.ExtraFlags = flags; b.Xf = xf; b.C = c;
                b.Result = default; b.End = default; b.Start = default; b.Point = default; b.BestDist = 0f; b.Hit = false;
                b.NumHulls = 0; b.BoxMin = default; b.BoxMax = default; b.T0 = 0f; b.T1 = 0f; b.HitNormal = default; b.HitItem = 0;
                return b;
            }

            /// <summary>Gives the object back (no references kept to the model or actor).</summary>
            public static void Return(BoxCheck b)
            {
                b.M = null; b.Owner = null;
                _pooled = b;
            }

            Plane NodePlane(int i) => Xf ? CoordsOps.TransformPlaneByOrtho(M.Nodes[i].Plane, C) : M.Nodes[i].Plane;

            static bool ChildCsg(in Node n) => n.NumVertices != 0 && (n.NodeFlags & 0x21) == 0;

            /// <summary>Collects the leaf hull of a node (iCollisionBound) with direction flags; false if none.</summary>
            bool SetupHull(int iNode)
            {
                int ib = M.Nodes[iNode].iCollisionBound;
                if (ib == -1) return false;
                NumHulls = 0;
                var lh = M.LeafHulls;
                while (lh[ib + NumHulls] != -1 && NumHulls < 64)
                {
                    int raw = lh[ib + NumHulls];
                    var p = NodePlane(raw & 0x3fffffff);
                    if ((raw & 0x40000000) != 0) p = p.Flip();
                    Hulls[NumHulls] = p;
                    HullItems[NumHulls] = raw & unchecked((int)0xbfffffff);
                    int fx = 0.0f <= p.X ? 2 : 1;
                    int fy = 0.0f <= p.Y ? 8 : 4;
                    int fz = 0.0f <= p.Z ? (p.Z <= 0f ? 0 : 0x20) : 0x10;
                    HullFlags[NumHulls] = fz | fy | fx;
                    NumHulls++;
                }
                int b = ib + NumHulls + 1;
                BoxMin = new Vector(BitConverter.Int32BitsToSingle(lh[b]), BitConverter.Int32BitsToSingle(lh[b + 1]), BitConverter.Int32BitsToSingle(lh[b + 2]));
                BoxMax = new Vector(BitConverter.Int32BitsToSingle(lh[b + 3]), BitConverter.Int32BitsToSingle(lh[b + 4]), BitConverter.Int32BitsToSingle(lh[b + 5]));
                return true;
            }

            /// <summary>
            /// hp3content8, UE2 worlds only: a brush actor's leaf hull is also clipped by its bounding box (the six slabs as
            /// HP1's world-model path, in the brush's local space, carried to the world by the owner coords).
            /// **H3.27: verified against HP3's Engine.dll** — the box line recursion (thunk_FUN_10541d00) and point recursion
            /// (thunk_FUN_10540ad0) read the hull's box after its planes (thunk_FUN_1053f2d0, untransformed) and, with owner
            /// coords, clip by the same six slabs (−Z 0.1 − Min.Z, +Z Max.Z + 0.1, −X 0.1 − Min.X, +X Max.X − 0.1,
            /// −Y 0.1 − Min.Y, +Y Max.Y − 0.1, in this order) each FPlane::TransformByUsingAdjointT by the owner's matrix;
            /// without owner coords, the untransformed slabs (as HP1). (The adjoint transform equals the ortho one used here
            /// for the brushes' rotation + translation coords.) HP1's Engine.dll applies the box only without owner coords; with
            /// HP1's rule a non-box brush's slanted face, pushed by the extent and lacking its axial cap, reaches ~100 uu past
            /// the brush (HP3_Adv2ExpPatronum's BlockingVolume10, a 5-sided wedge behind the secret bookcase, sealed the
            /// practice room's only exit). HP1/HP2 worlds keep HP1's rule.
            /// </summary>
            bool Ue2BrushBox => Owner?.XLevel != null && Owner.XLevel.IsUE2;

            Plane LocalBoxPlane(int k) => k switch
            {
                0 => new Plane(0f, 0f, -1f, 0.1f - BoxMin.Z),
                1 => new Plane(0f, 0f, 1f, BoxMax.Z + 0.1f),
                2 => new Plane(-1f, 0f, 0f, 0.1f - BoxMin.X),
                3 => new Plane(1f, 0f, 0f, BoxMax.X - 0.1f),
                4 => new Plane(0f, -1f, 0f, 0.1f - BoxMin.Y),
                _ => new Plane(0f, 1f, 0f, BoxMax.Y - 0.1f),
            };

            float Push(Plane p)
            {
                float x = Ext.X * p.X; if (x < 0f) x = -x;
                float y = Ext.Y * p.Y; if (y < 0f) y = -y;
                float z = Ext.Z * p.Z; if (z < 0f) z = -z;
                return z + y + x;
            }

            float Push11(Plane p)
            {
                float x = Ext.X * 1.1f * p.X; if (x < 0f) x = -x;
                float y = Ext.Y * 1.1f * p.Y; if (y < 0f) y = -y;
                float z = Ext.Z * 1.1f * p.Z; if (z < 0f) z = -z;
                return z + y + x;
            }

            static float PlaneDot(Plane p, Vector v) => (p.X * v.X + p.Y * v.Y + p.Z * v.Z) - p.W;

            // ---- line ----------------------------------------------------------------------------------

            /// <summary>Box line traversal (Engine.dll!0x12a130).</summary>
            public void LineRecurse(int iParent, int iNode, bool outside)
            {
                while (iNode != -1)
                {
                    ref readonly Node n = ref M.Nodes[iNode];
                    var p = Xf ? CoordsOps.TransformPlaneByOrtho(n.Plane, C) : n.Plane;
                    float dS = (p.Z * Start.Z + p.Y * Start.Y + p.X * Start.X) - p.W;
                    float dE = (p.Z * End.Z + p.Y * End.Y + p.X * End.X) - p.W;
                    float push = Push11(p);
                    bool back = dS <= push || dE <= push;
                    bool front = -push <= dS || -push <= dE;
                    int first = dE <= dS ? 1 : 0;
                    if (first == 0 ? back : front)
                    {
                        bool o = first == 0 ? (outside && !ChildCsg(n)) : (outside || ChildCsg(n));
                        LineRecurse(iNode, first == 1 ? n.iFront : n.iBack, o);
                    }
                    if (!(first == 0 ? front : back)) return;
                    iParent = iNode;
                    iNode = first == 1 ? n.iBack : n.iFront;
                    outside = first == 1 ? (outside && !ChildCsg(n)) : (outside || ChildCsg(n));
                }
                if (outside) return;
                if (!SetupHull(iParent)) return;
                T0 = -1f;
                T1 = Result.Time;
                HitNormal = Vector.Zero;
                HitItem = iParent;
                for (int i = 0; i < NumHulls; i++)
                    if (!ClipLine(Hulls[i], HullItems[i])) return;
                // Bounding box slabs, only without owner coords (Engine.dll!0x12a130: `if (Coords owner == NULL)`).
                // Note the asymmetric 0.1 margins (+X/+Y shrink, +Z grows), as decompiled.
                if (!Xf)
                {
                    if (!ClipLine(new Plane(0f, 0f, -1f, 0.1f - BoxMin.Z), -1)) return;
                    if (!ClipLine(new Plane(0f, 0f, 1f, BoxMax.Z + 0.1f), -1)) return;
                    if (!ClipLine(new Plane(-1f, 0f, 0f, 0.1f - BoxMin.X), -1)) return;
                    if (!ClipLine(new Plane(1f, 0f, 0f, BoxMax.X - 0.1f), -1)) return;
                    if (!ClipLine(new Plane(0f, -1f, 0f, 0.1f - BoxMin.Y), -1)) return;
                    if (!ClipLine(new Plane(0f, 1f, 0f, BoxMax.Y - 0.1f), -1)) return;
                }
                else if (Ue2BrushBox)
                    for (int k = 0; k < 6; k++)
                        if (!ClipLine(CoordsOps.TransformPlaneByOrtho(LocalBoxPlane(k), C), -1)) return;
                if (!Bevels(true)) return;
                if (-1f < T0 && T0 < T1 && 0f < T1)
                {
                    Result.Time = T0;
                    Result.Normal = HitNormal;
                    Result.Actor = Owner;
                    Result.Primitive = M;
                    Result.Item = HitItem;
                    Hit = true;
                }
            }

            /// <summary>ClipTo for the swept box (Engine.dll!0x12bd00 and the inline copies). False = no hit possible.</summary>
            bool ClipLine(Plane p, int item)
            {
                float push = Push(p);
                float dS = PlaneDot(p, Start);
                float dE = PlaneDot(p, End);
                float t = dS - push;
                if (dE < dS && -push <= t && t < 0f) t = 0f;
                float denom = dS - dE;
                t = t / denom;
                if (-1e-05f <= denom)
                {
                    if (denom <= 1e-05f)
                    {
                        if (push < dS && push < dE) return false;
                    }
                    else if (T0 < t)
                    {
                        T0 = t;
                        HitNormal = new Vector(p.X, p.Y, p.Z);
                        if (item > -1) HitItem = item;
                    }
                }
                else if (t < T1) T1 = t;
                return !(T1 <= T0);
            }

            // ---- point ---------------------------------------------------------------------------------

            /// <summary>Box point traversal (Engine.dll!0x1272e0). Returns true when free.</summary>
            public bool PointRecurse(int iParent, int iNode, bool outside)
            {
                bool result = true;
                while (iNode != -1)
                {
                    iParent = iNode;
                    ref readonly Node n = ref M.Nodes[iNode];
                    var p = Xf ? CoordsOps.TransformPlaneByOrtho(n.Plane, C) : n.Plane;
                    float ex = Ext.X * 1.1f, ey = Ext.Y * 1.1f, ez = Ext.Z * 1.1f;
                    float x = p.X * ex; if (x < 0f) x = -x;
                    float y = p.Y * ey; if (y < 0f) y = -y;
                    float z = ez * p.Z; if (z < 0f) z = -z;
                    float push = z + y + x;
                    float d = (p.X * Point.X + p.Z * Point.Z + p.Y * Point.Y) - p.W;
                    bool csg = n.NumVertices != 0 && (((ExtraFlags & 0xff) | 0x21) & n.NodeFlags) == 0;
                    if (-push < d)
                    {
                        if (!PointRecurse(iNode, n.iFront, outside || csg)) result = false;
                    }
                    outside = outside && !csg;
                    if (push < d) return result;
                    iNode = n.iBack;
                }
                if (outside) return result;
                if (!SetupHull(iParent)) return result;
                for (int i = 0; i < NumHulls; i++)
                    if (!ClipPoint(Hulls[i], HullItems[i])) return result;
                if (!Xf)
                {
                    if (!ClipPoint(new Plane(0f, 0f, -1f, 0.1f - BoxMin.Z), -1)) return result;
                    if (!ClipPoint(new Plane(0f, 0f, 1f, BoxMax.Z + 0.1f), -1)) return result;
                    if (!ClipPoint(new Plane(-1f, 0f, 0f, 0.1f - BoxMin.X), -1)) return result;
                    if (!ClipPoint(new Plane(1f, 0f, 0f, BoxMax.X - 0.1f), -1)) return result;
                    if (!ClipPoint(new Plane(0f, -1f, 0f, 0.1f - BoxMin.Y), -1)) return result;
                    if (!ClipPoint(new Plane(0f, 1f, 0f, BoxMax.Y - 0.1f), -1)) return result;
                }
                else if (Ue2BrushBox)
                    for (int k = 0; k < 6; k++)
                        if (!ClipPoint(CoordsOps.TransformPlaneByOrtho(LocalBoxPlane(k), C), -1)) return result;
                if (!Bevels(false)) return result;
                return false;
            }

            /// <summary>Point-vs-hull plane (Engine.dll!0x128c60 and inline copies). False = outside this plane (free).</summary>
            bool ClipPoint(Plane p, int item)
            {
                float push = Push(p);
                float d = PlaneDot(p, Point);
                if (0f < d && d < BestDist)
                {
                    if (push <= d) return false;
                    BestDist = d;
                    float k = push - d;
                    Result.Location = new Vector(p.X * 1.02f * k + Point.X, p.Y * 1.02f * k + Point.Y, p.Z * 1.02f * k + Point.Z);
                    Result.Normal = new Vector(p.X, p.Y, p.Z);
                    Result.Actor = Owner;
                    Result.Primitive = M;
                    Result.Item = item;
                    Result.Time = 0f;
                }
                return !(push <= d);
            }

            // ---- bevels --------------------------------------------------------------------------------

            /// <summary>Edge bevel planes between hull plane pairs facing opposite ways along an axis.</summary>
            bool Bevels(bool line)
            {
                for (int i = 0; i < NumHulls; i++)
                {
                    for (int j = 0; j < i; j++)
                    {
                        int f = HullFlags[i] | HullFlags[j];
                        var hi = Hulls[i];
                        var hj = Hulls[j];
                        if ((f & 3) == 3)
                        {
                            var a = new Vector(0f, 0f - hi.Z, hi.Y - 0f);
                            var b = new Vector(0f, 0f - hj.Z, hj.Y - 0f);
                            if (0.001f < Vector.Dot(a, b) && !Bevel(hi, hj, new Vector(1f, 0f, 0f), line)) return false;
                        }
                        if ((f & 0xc) == 0xc)
                        {
                            var a = Vector.Cross(new Vector(0f, 1f, 0f), hi.Normal);
                            var b = Vector.Cross(new Vector(0f, 1f, 0f), hj.Normal);
                            if (0.001f < Vector.Dot(a, b) && !Bevel(hi, hj, new Vector(0f, 1f, 0f), line)) return false;
                        }
                        if ((f & 0x30) == 0x30)
                        {
                            var a = Vector.Cross(new Vector(0f, 0f, 1f), hi.Normal);
                            var b = Vector.Cross(new Vector(0f, 0f, 1f), hj.Normal);
                            if (0.001f < Vector.Dot(a, b) && !Bevel(hi, hj, new Vector(0f, 0f, 1f), line)) return false;
                        }
                    }
                }
                return true;
            }

            bool Bevel(Plane hi, Plane hj, Vector axis, bool line)
            {
                IntersectPlanes2(out var basePt, out var dir, hi, hj);
                var nrm = Vector.Cross(axis, dir).UnsafeNormal();
                if (Vector.Dot(hi.Normal, nrm) < 0f) nrm = nrm * -1f;
                var plane = new Plane(basePt, nrm);
                return line ? ClipLine(plane, -1) : ClipPoint(plane, -1);
            }

            /// <summary>FIntersectPlanes2 (Engine.dll!0x12c7a0): line of intersection of two planes.</summary>
            static bool IntersectPlanes2(out Vector I, out Vector D, Plane p1, Plane p2)
            {
                float dz = p1.X * p2.Y - p1.Y * p2.X;
                float dy = p1.Z * p2.X - p2.Z * p1.X;
                float dx = p1.Y * p2.Z - p1.Z * p2.Y;
                D = new Vector(dx, dy, dz);
                float dd = D.Z * D.Z + D.Y * D.Y + D.X * D.X;
                if (dd < 1.0000001e-06f) { I = Vector.Zero; D = Vector.Zero; return false; }
                float w2 = p2.W, w1 = p1.W;
                float ly = (p1.X * D.Z - D.X * p1.Z) * w2;
                float lx = (p1.Z * D.Y - p1.Y * D.Z) * w2;
                float inv = 1f / dd;
                I = new Vector(((D.Z * p2.Y - p2.Z * D.Y) * w1 + lx) * inv,
                               ((D.X * p2.Z - p2.X * D.Z) * w1 + ly) * inv,
                               ((p2.X * D.Y - D.X * p2.Y) * w1 + (p1.Y * D.X - p1.X * D.Y) * w2) * inv);
                D.Normalize();
                return true;
            }
        }
    }
}
