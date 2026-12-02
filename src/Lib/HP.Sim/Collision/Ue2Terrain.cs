using System;
using HP.Sim.Engine;

namespace HP.Sim.Collision
{
    /// <summary>
    /// UE2 terrain collision (H3.1b), ported from HP3 Engine.dll ATerrainInfo::LineCheck (!0x10529fb0),
    /// ATerrainInfo::LineCheckWithQuad (!0x10528ff0) and ATerrainInfo::PointCheck (!0x1052a9a0). The heightmap is the
    /// serialized world-space vertex grid (TerrainInfo.Vertices, HeightmapX × HeightmapY); quad (x, y) has the corners
    /// v00 = (x, y), v10 = (x+1, y), v11 = (x+1, y+1), v01 = (x, y+1) and splits along v00–v11 unless its
    /// EdgeTurnBitmap bit is set (then v10–v01); quads whose QuadVisibilityBitmap bit is clear do not collide.
    /// <para>A box is handled as a point against the surface raised by Extent.Z (lowered for Inverted terrain), each
    /// triangle's edges widened by Extent.X (the edge test compares the unnormalised edge-plane distance, as the
    /// original); only surfaces the line enters from the front (N·Δ &lt; −0.0001) count. The quads tested are those the
    /// swept box can touch in heightmap space (ToHeightmap); the original walks them along the line's major axis and
    /// stops one band after the first hit — here all of them are tested and the nearest hit kept (same result except
    /// for exact ties). The hit Time is pulled back by 0.5/|Δ| and clamped to [0, 1].</para>
    /// </summary>
    public sealed class TerrainCollision
    {
        /// <summary>Object name of the TerrainInfo actor this data belongs to.</summary>
        public readonly string Owner;
        public readonly Vector[] Vertices;
        public readonly int HX, HY;
        public readonly Coords ToHeightmap;
        public readonly int[] QuadVisibility, EdgeTurn;
        public readonly bool Inverted;
        public readonly Vector BoxMin, BoxMax;

        public TerrainCollision(string owner, Unreal.Formats.Levels.TerrainInfoData t, int[] quadVisibility, int[] edgeTurn, bool inverted)
        {
            Owner = owner;
            HX = t.HeightmapX; HY = t.HeightmapY;
            Vertices = new Vector[t.Vertices.Length];
            var mn = new Vector(float.MaxValue, float.MaxValue, float.MaxValue);
            var mx = new Vector(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < Vertices.Length; i++)
            {
                var v = new Vector(t.Vertices[i].X, t.Vertices[i].Y, t.Vertices[i].Z);
                Vertices[i] = v;
                mn = new Vector(Math.Min(mn.X, v.X), Math.Min(mn.Y, v.Y), Math.Min(mn.Z, v.Z));
                mx = new Vector(Math.Max(mx.X, v.X), Math.Max(mx.Y, v.Y), Math.Max(mx.Z, v.Z));
            }
            BoxMin = mn; BoxMax = mx;
            var h = t.ToHeightmap;
            ToHeightmap = new Coords
            {
                Origin = new Vector(h[0], h[1], h[2]),
                XAxis = new Vector(h[3], h[4], h[5]),
                YAxis = new Vector(h[6], h[7], h[8]),
                ZAxis = new Vector(h[9], h[10], h[11]),
            };
            QuadVisibility = quadVisibility ?? Array.Empty<int>();
            EdgeTurn = edgeTurn ?? Array.Empty<int>();
            Inverted = inverted;
        }

        public bool IsValid => HX >= 2 && HY >= 2 && Vertices.Length >= HX * HY;

        static bool Bit(int[] bits, int i) => (i >> 5) < bits.Length && (bits[i >> 5] & (1 << (i & 31))) != 0;

        /// <summary>The quad collides: its visibility bit is set (an absent bitmap = all visible, **uncertain**).</summary>
        public bool QuadVisible(int x, int y) => QuadVisibility.Length == 0 || Bit(QuadVisibility, x + y * HX);

        /// <summary>ATerrainInfo::LineCheck (!0x10529fb0); true when free.</summary>
        public bool LineCheck(ref CheckResult r, Actor owner, Vector end, Vector start, Vector extent)
        {
            if (!IsValid) return true;
            // World bounds of the swept box (cheap reject; not in the original, which walks the heightmap range).
            float ex = extent.X, ey = extent.Y, ez = extent.Z;
            if (Math.Max(start.X, end.X) + ex < BoxMin.X || Math.Min(start.X, end.X) - ex > BoxMax.X
                || Math.Max(start.Y, end.Y) + ey < BoxMin.Y || Math.Min(start.Y, end.Y) - ey > BoxMax.Y
                || Math.Max(start.Z, end.Z) + ez < BoxMin.Z - ez || Math.Min(start.Z, end.Z) - ez > BoxMax.Z + ez)
                return true;
            var hs = CoordsOps.TransformPointBy(start, ToHeightmap);
            var he = CoordsOps.TransformPointBy(end, ToHeightmap);
            var hExt = CoordsOps.TransformVectorBy(extent, ToHeightmap);
            float rad = Math.Abs(hExt.X);
            int x0 = ClampQ((int)Math.Floor(Math.Min(hs.X, he.X) - rad), HX - 2), x1 = ClampQ((int)Math.Floor(Math.Max(hs.X, he.X) + rad), HX - 2);
            int y0 = ClampQ((int)Math.Floor(Math.Min(hs.Y, he.Y) - rad), HY - 2), y1 = ClampQ((int)Math.Floor(Math.Max(hs.Y, he.Y) + rad), HY - 2);
            if (Math.Max(hs.X, he.X) + rad < 0f || Math.Min(hs.X, he.X) - rad > HX - 1 || Math.Max(hs.Y, he.Y) + rad < 0f || Math.Min(hs.Y, he.Y) - rad > HY - 1)
                return true;
            r.Actor = null;
            bool hit = false;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    if (LineCheckWithQuad(x, y, ref r, owner, end, start, extent)) hit = true;
            return !hit;
        }

        static int ClampQ(int v, int max) => v < 0 ? 0 : (v > max ? max : v);

        /// <summary>ATerrainInfo::LineCheckWithQuad (!0x10528ff0): both triangles of the quad; keeps the nearer hit.</summary>
        bool LineCheckWithQuad(int x, int y, ref CheckResult r, Actor owner, Vector end, Vector start, Vector extent)
        {
            if (!QuadVisible(x, y)) return false;
            float sign = Inverted ? -1f : 1f;
            float raise = sign * extent.Z;
            int i00 = x + y * HX, i11 = (y + 1) * HX + 1 + x;
            var v00 = Raise(Vertices[i00], raise);
            var v10 = Raise(Vertices[i00 + 1], raise);
            var v11 = Raise(Vertices[i11], raise);
            var v01 = Raise(Vertices[i11 - 1], raise);
            bool turned = Bit(EdgeTurn, i00);
            bool hit = false;
            // Triangle 1: v00, v10, (turned ? v01 : v11); triangle 2: turned ? (v01, v10, v11) : (v00, v11, v01).
            if (Triangle(v00, v10, turned ? v01 : v11, sign, ref r, owner, end, start, extent)) hit = true;
            if (turned ? Triangle(v01, v10, v11, sign, ref r, owner, end, start, extent)
                       : Triangle(v00, v11, v01, sign, ref r, owner, end, start, extent)) hit = true;
            return hit;
        }

        static Vector Raise(Vector v, float dz) => new Vector(v.X, v.Y, v.Z + dz);

        bool Triangle(Vector a, Vector b, Vector c, float sign, ref CheckResult r, Actor owner, Vector end, Vector start, Vector extent)
        {
            // FUN_10523ae0: SafeNormal((b − a) × (c − a)) (upward for this corner order).
            var N = Vector.Cross(b - a, c - a).SafeNormal();
            var d = end - start;
            if (!(N.Z * d.Z + N.Y * d.Y + d.X * N.X < -0.0001f)) return false;
            // FLinePlaneIntersection (FUN_1040beb0) with the plane through a.
            float w = N.Z * a.Z + a.X * N.X + a.Y * N.Y;
            float k = (w - (N.Y * start.Y + N.Z * start.Z + start.X * N.X)) / (d.X * N.X + d.Y * N.Y + d.Z * N.Z);
            var hitP = new Vector(d.X * k + start.X, d.Y * k + start.Y, k * d.Z + start.Z);
            if (r.Actor != null && (r.Location - start).SizeSquared() <= (hitP - start).SizeSquared()) return false;
            float t = ((hitP.Z - start.Z) * d.Z + (hitP.Y - start.Y) * d.Y + (hitP.X - start.X) * d.X) / (d.Z * d.Z + d.Y * d.Y + d.X * d.X);
            if (!(0f <= t && t < 1f)) return false;
            var sn = N * sign;
            if (!(EdgeDist(a, b, sn, hitP) <= extent.X)) return false;
            if (!(EdgeDist(b, c, sn, hitP) <= extent.X)) return false;
            if (!(EdgeDist(c, a, sn, hitP) <= extent.X)) return false;
            float len = d.Size();
            t = Clamp01(t - 0.5f / len);
            r.Time = t;
            r.Location = start + d * t;
            r.Normal = N;
            r.Actor = owner;
            r.Item = -1;
            return true;
        }

        /// <summary>(e × N)·P − (e × N)·a for e = b − a (unnormalised, as the original).</summary>
        static float EdgeDist(Vector a, Vector b, Vector N, Vector P)
        {
            float ex = b.X - a.X, ey = b.Y - a.Y, ez = b.Z - a.Z;
            float cz = N.Y * ex - ey * N.X;
            float cy = ez * N.X - ex * N.Z;
            float cx = ey * N.Z - ez * N.Y;
            return (cx * P.X + P.Z * cz + P.Y * cy) - (cx * a.X + cz * a.Z + a.Y * cy);
        }

        static float Clamp01(float v) => v < 0f ? 0f : (v < 1f ? v : 1f);

        /// <summary>
        /// ATerrainInfo::PointCheck (!0x1052a9a0); true when free: a line check down from Z + Extent.Z to Z − Extent.Z
        /// with the extent's X/Y (Z = 0); a hit is pushed up by Extent.Z.
        /// </summary>
        public bool PointCheck(ref CheckResult r, Actor owner, Vector point, Vector extent)
        {
            var h = CheckResult.NoHit;
            if (LineCheck(ref h, owner, new Vector(point.X, point.Y, point.Z - extent.Z), new Vector(point.X, point.Y, point.Z + extent.Z), new Vector(extent.X, extent.Y, 0f)))
                return true;
            r = h;
            r.Location = new Vector(h.Location.X, h.Location.Y, h.Location.Z + extent.Z);
            return false;
        }
    }
}
