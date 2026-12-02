using System;

namespace Unreal.Formats.Levels.Lighting
{
    /// <summary>
    /// The texel grid of one surface lightmap (FLightMapIndex + the surface's facet coordinates). Texel (u, v) is the
    /// point whose facet coordinates are s = Pan.X + u·UScale, t = Pan.Y + v·VScale, n = 0, where
    /// s = (P - Base)·TextureU and t = (P - Base)·TextureV with the surface's unnormalised texture vectors
    /// (FacetCoords = (Points[pBase], Vectors[vTextureU], Vectors[vTextureV], Vectors[vNormal]), URender::DrawFrame
    /// Render.dll!0x251b0 → FLightManager::SetupForSurf Render.dll!0x77e0; texel position from the inverse facet
    /// coordinates in ComputeFromActor Render.dll!0x6910). On HP1 the polygons span texel coordinates exactly
    /// 0..UClamp-1 / 0..VClamp-1 (checked on all Lev_Tut1 surfaces).
    /// </summary>
    public sealed class SurfaceFacet
    {
        public int Surf, LightMapIndex;
        public int UClamp, VClamp, RowBytes;
        public Vec3 Base, TextureU, TextureV, Normal;
        public float PanX, PanY, UScale, VScale;
        /// <summary>World position of texel (0,0) and the world steps of one texel in u and v.</summary>
        public Vec3 TexelOrigin, UStep, VStep;

        public static SurfaceFacet From(Model m, int surf) => From(m, surf, m.Surfs[surf].iLightMap);

        /// <summary>The facet of <paramref name="surf"/> with lightmap <paramref name="lightMap"/> (a mover brush's surfaces
        /// carry iLightMap −1 and one FLightMapIndex each, in surface order: MoverLighting).</summary>
        public static SurfaceFacet From(Model m, int surf, int lightMap)
        {
            var s = m.Surfs[surf];
            return Make(m, surf, lightMap, m.Points[s.pBase], m.Vectors[s.vTextureU], m.Vectors[s.vTextureV], m.Vectors[s.vNormal]);
        }

        /// <summary>The facet of lightmap <paramref name="lightMap"/> in a mover brush polygon's own frame (FB1119 L63: a
        /// brush's lightmaps belong to its polygons; Content.BrushModel pairs them). Surf = the lightmap index.</summary>
        public static SurfaceFacet FromVectors(Model m, int lightMap, Vec3 basePoint, Vec3 textureU, Vec3 textureV, Vec3 normal)
            => Make(m, lightMap, lightMap, basePoint, textureU, textureV, normal);

        static SurfaceFacet Make(Model m, int surf, int lightMap, Vec3 basePoint, Vec3 textureU, Vec3 textureV, Vec3 normal)
        {
            var lm = m.LightMaps[lightMap];
            var f = new SurfaceFacet
            {
                Surf = surf,
                LightMapIndex = lightMap,
                UClamp = lm.UClamp,
                VClamp = lm.VClamp,
                RowBytes = (lm.UClamp + 7) >> 3,
                Base = basePoint,
                TextureU = textureU,
                TextureV = textureV,
                Normal = normal,
                PanX = lm.Pan.X,
                PanY = lm.Pan.Y,
                UScale = lm.UScale,
                VScale = lm.VScale,
            };
            // Inverse of the facet matrix M (rows TextureU, TextureV, Normal): columns M^-1 e_x and M^-1 e_y
            // (FCoords::Inverse, Engine; used in ComputeFromActor Render.dll!0x6910).
            Dv x = Dv.Of(f.TextureU), y = Dv.Of(f.TextureV), z = Dv.Of(f.Normal);
            double det = Dv.Dot(x, Dv.Cross(y, z));
            if (Math.Abs(det) < 1e-20) det = 1e-20;
            Dv cu = Dv.Cross(y, z) * (1.0 / det), cv = Dv.Cross(z, x) * (1.0 / det);
            Vec3 cuf = cu.F, cvf = cv.F;
            f.TexelOrigin = new Vec3(f.PanX * cuf.X + f.Base.X, f.PanX * cuf.Y + f.Base.Y, f.PanX * cuf.Z + f.Base.Z)
                            + new Vec3(f.PanY * cvf.X, f.PanY * cvf.Y, f.PanY * cvf.Z);
            f.UStep = cuf * f.UScale;
            f.VStep = cvf * f.VScale;
            return f;
        }

        /// <summary>Texel coordinates (u, v) of a world point on the surface, in the lightmap's sampling space
        /// (texel u's sample point is at coordinate u; the render device samples with texel centres at +0.5).</summary>
        public Vec2 TexelCoord(Vec3 p)
        {
            var d = p - Base;
            return new Vec2((Vec3.Dot(d, TextureU) - PanX) / UScale, (Vec3.Dot(d, TextureV) - PanY) / VScale);
        }

        /// <summary>World position of texel (u, v) (the point the light manager evaluates).</summary>
        public Vec3 TexelPosition(int u, int v) => TexelOrigin + UStep * u + VStep * v;

        internal struct Dv
        {
            public double X, Y, Z;
            public static Dv Of(Vec3 v) => new Dv { X = v.X, Y = v.Y, Z = v.Z };
            public static double Dot(Dv a, Dv b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
            public static Dv Cross(Dv a, Dv b) => new Dv { X = a.Y * b.Z - a.Z * b.Y, Y = a.Z * b.X - a.X * b.Z, Z = a.X * b.Y - a.Y * b.X };
            public static Dv operator *(Dv a, double s) => new Dv { X = a.X * s, Y = a.Y * s, Z = a.Z * s };
            public Vec3 F => new Vec3((float)X, (float)Y, (float)Z);
        }
    }

    /// <summary>
    /// The 1-bit shadow masks (LightBits) filtered to bytes, exactly as FLightManager's filter (Render.dll!0x2960):
    /// bit u of a row is bit (u &amp; 7) of byte u &gt;&gt; 3 (LSB first, 1 = lit); each output texel is
    /// Σ over the 3 rows of floor(255·S_row/320) with the 3x3 kernel 24/40/24, 40/64/40, 24/40/24; edges replicate
    /// the outermost bit/row (the right edge replicates bit 7 of the last byte, i.e. the padding bit when UClamp is
    /// not a multiple of 8); with VClamp = 1 the third row is lost (it is written past the buffer), so a single-row
    /// lightmap peaks at 184. A light without a mask (dynamic, Opt 2) gets 127 everywhere (appMemset 0x7f).
    /// Output stride = RowBytes·8, values 0..254.
    /// </summary>
    public static class ShadowFilter
    {
        public static byte[] Filter(byte[] bits, int offset, int rowBytes, int vclamp)
        {
            int w = rowBytes * 8;
            var outp = new byte[w * vclamp];
            if (bits == null)
            {
                for (int i = 0; i < outp.Length; i++) outp[i] = 0x7f;
                return outp;
            }
            for (int v = 0; v < vclamp; v++)
            {
                int vu = v > 0 ? v - 1 : 0, vd = v < vclamp - 1 ? v + 1 : vclamp - 1;
                bool single = vclamp == 1;
                int ro = offset + v * rowBytes, rup = offset + vu * rowBytes, rdn = offset + vd * rowBytes;
                for (int u = 0; u < w; u++)
                {
                    int sum = LightTables.FilterCenter[Pattern(bits, ro, u, w)] + LightTables.FilterOuter[Pattern(bits, rup, u, w)];
                    if (!single) sum += LightTables.FilterOuter[Pattern(bits, rdn, u, w)];
                    outp[v * w + u] = (byte)sum;
                }
            }
            return outp;
        }

        static int Bit(byte[] bits, int row, int u) => (bits[row + (u >> 3)] >> (u & 7)) & 1;

        static int Pattern(byte[] bits, int row, int u, int w)
        {
            int l = Bit(bits, row, u > 0 ? u - 1 : 0), c = Bit(bits, row, u), r = Bit(bits, row, u < w - 1 ? u + 1 : w - 1);
            return l | (c << 1) | (r << 2);
        }
    }

    /// <summary>Per light-and-surface setup of ComputeFromActor (Render.dll!0x6910) and the light's texel rectangle.</summary>
    public struct LightSurfaceSetup
    {
        public float Radius, InnerRadius, RRadius;
        /// <summary>Table the spatial function reads (f/d for point lights, f for LD_Plane/LD_Ambient) and its factor.</summary>
        public float[] Table;
        public float Factor;
        /// <summary>Texel rectangle touched by the light: [MinU, MaxU) × [MinV, MaxV).</summary>
        public int MinU, MaxU, MinV, MaxV;
        public bool IsEmpty => MaxU <= MinU || MaxV <= MinV;

        public static LightSurfaceSetup For(LightActor l, SurfaceFacet f)
        {
            var s = new LightSurfaceSetup();
            float r = l.WorldRadius;
            s.Radius = r;
            s.InnerRadius = (float)(l.RadiusInner * (double)r * 0.00390625);
            s.RRadius = 1f / (r <= 1f ? 1f : r);
            Vec3 n = f.Normal, o = f.Base, lp = l.Location;
            if (l.Source == LightSourceKind.Plane)
            {
                var dir = l.Direction;
                float d = -Vec3.Dot(dir, n);
                s.Factor = d < 0 ? 0 : d;
                s.Table = LightTables.Falloff;
            }
            else if (l.Source == LightSourceKind.Ambient)
            {
                s.Factor = 1f;
                s.Table = LightTables.Falloff;
            }
            else
            {
                float d = Vec3.Dot(lp - o, n);
                if (d < 0) d = -d;
                s.Table = LightTables.FalloffOverD;
                s.Factor = d * s.RRadius;
            }
            // Light extent on the lightmap (end of ComputeFromActor): radius·sqrt(1.05) around the light's
            // projection, mapped through the (unnormalised) texture axes.
            float pd = Vec3.Dot(lp - o, n);
            double r2 = (double)r * r * 1.05 - (double)pd * pd;
            float sq = LightTables.FastSqrt(r2 < 0 ? 0f : (float)r2);
            Vec3 proj = new Vec3(lp.X - pd * n.X, lp.Y - pd * n.Y, lp.Z - pd * n.Z) - o;
            float su = Vec3.Dot(proj, f.TextureU) - f.PanX;
            float sv = Vec3.Dot(proj, f.TextureV) - f.PanY;
            float ru = LightTables.FastSqrt(Vec3.Dot(f.TextureU, f.TextureU)) * sq;
            float rv = LightTables.FastSqrt(Vec3.Dot(f.TextureV, f.TextureV)) * sq;
            s.MinU = Math.Max(0, LightTables.Fistp((su - ru) / f.UScale));
            s.MinV = Math.Max(0, LightTables.Fistp((sv - rv) / f.VScale));
            s.MaxU = Math.Min(f.UClamp, LightTables.Fistp((su + ru) / f.UScale));
            s.MaxV = Math.Min(f.VClamp, LightTables.Fistp((sv + rv) / f.VScale));
            return s;
        }
    }

    /// <summary>
    /// The spatial light functions of the LightEffect table (Render.dll 0x38110): per texel of the light's rectangle,
    /// illumination byte = round(shadow · lighting term) (8-bit, the shadow value already carries the 0..254 scale).
    /// </summary>
    public static class SpatialEffects
    {
        /// <summary>Which spatial function an effect uses (Render.dll 0x38110 column 1).</summary>
        public enum Kind { None, NonIncidence, Spot, SlowWave, Interference, Cylinder, Unsupported }

        public static Kind KindOf(LightEffect e)
        {
            switch (e)
            {
                case LightEffect.None: case LightEffect.TorchWaver: case LightEffect.FireWaver: case LightEffect.WateryShimmer:
                case LightEffect.CloudCast: case LightEffect.Warp: case LightEffect.OmniBumpMap: case LightEffect.Unused:
                    return Kind.None; // Render.dll!0x37b0
                case LightEffect.NonIncidence: return Kind.NonIncidence;            // !0x5db0
                case LightEffect.Spotlight: case LightEffect.StaticSpot: return Kind.Spot; // !0x5700
                case LightEffect.SlowWave: return Kind.SlowWave;                    // !0x4350
                case LightEffect.Interference: return Kind.Interference;            // !0x5320
                case LightEffect.Cylinder: return Kind.Cylinder;                    // !0x5ad0
                default: return Kind.Unsupported; // Searchlight !0x3bb0, FastWave !0x46f0, Shock !0x4a90, Disco !0x4e90, Shell !0x6080, Rotor !0x3f70 (unused by HP1 maps)
            }
        }

        /// <summary>
        /// Fills <paramref name="illum"/> (stride UClamp) inside the light's rectangle. <paramref name="shadow"/> is the
        /// filtered mask (stride RowBytes·8). <paramref name="timeFactor"/> false evaluates SlowWave/Interference
        /// without their time-dependent modulation (factor 1), for animated layers modulated at run time.
        /// </summary>
        public static void Evaluate(LightActor l, in LightSurfaceSetup s, SurfaceFacet f, byte[] shadow, byte[] illum,
            double time, bool timeFactor = true)
        {
            if (s.IsEmpty) return;
            switch (KindOf(l.Effect))
            {
                case Kind.NonIncidence: NonIncidence(l, s, f, shadow, illum); break;
                case Kind.Spot: Spot(l, s, f, shadow, illum); break;
                case Kind.SlowWave: case Kind.Interference: Wave(l, s, f, shadow, illum, time, timeFactor); break;
                case Kind.Cylinder: Cylinder(l, s, f, shadow, illum); break;
                default:
                    if (s.InnerRadius == 0f) NoneQuadratic(l, s, f, shadow, illum);
                    else NoneInner(l, s, f, shadow, illum);
                    break;
            }
        }

        static byte RoundByte(double x) => (byte)(LightTables.Fistp(x) & 0xff); // (float)(x + 2^23) low byte

        static float K(in LightSurfaceSetup s) => (float)((double)s.Factor * s.Radius / (s.Radius - s.InnerRadius));

        /// <summary>
        /// spatial_None without inner radius (Render.dll!0x37b0): squared distance in fixed point
        /// D = |P - L|²·(4095/R)² evaluated by exact integer forward differences of rounded coefficients;
        /// D ≥ 2^24 (unsigned) → 0; value = shadow · Table[D &gt;&gt; 12] · Factor.
        /// </summary>
        static void NoneQuadratic(LightActor l, in LightSurfaceSetup s, SurfaceFacet f, byte[] shadow, byte[] illum)
        {
            float scale = (float)((double)s.RRadius * 4095.0 * s.RRadius * 4095.0);
            Vec3 p0 = (f.TexelOrigin - l.Location) + f.UStep * s.MinU + f.VStep * s.MinV;
            Vec3 us = f.UStep, vs = f.VStep;
            int a = LightTables.Fistp(Vec3.Dot(p0, p0) * (double)scale);
            int b = LightTables.Fistp(Vec3.Dot(p0, us) * (double)scale);
            int c = LightTables.Fistp(Vec3.Dot(p0, vs) * (double)scale);
            int e = LightTables.Fistp(Vec3.Dot(us, us) * (double)scale);
            int ff = LightTables.Fistp(Vec3.Dot(vs, vs) * (double)scale);
            int g = LightTables.Fistp(Vec3.Dot(us, vs) * (double)scale);
            float k = K(s);
            var table = s.Table;
            int sw = f.RowBytes * 8;
            unchecked
            {
                int rowAcc = a, rowStep = ff + c * 2, rowStep2 = ff * 2, colStepRow = e + b * 2;
                for (int v = s.MinV; v < s.MaxV; v++)
                {
                    int acc = rowAcc, step = colStepRow;
                    for (int u = s.MinU; u < s.MaxU; u++)
                    {
                        byte sh = shadow[v * sw + u];
                        if ((uint)acc < 0x1000000u && sh != 0)
                            illum[v * f.UClamp + u] = RoundByte(sh * (double)table[(uint)acc >> 12] * k);
                        else illum[v * f.UClamp + u] = 0;
                        acc += step;
                        step += e * 2;
                    }
                    rowAcc += rowStep;
                    rowStep += rowStep2;
                    colStepRow += g * 2;
                }
            }
        }

        /// <summary>
        /// spatial_None with LightRadiusInner (Render.dll!0xca60): same fixed-point distance, value =
        /// shadow · min(1, Table[D &gt;&gt; 12] · Factor · R/(R - Inner)).
        /// </summary>
        static void NoneInner(LightActor l, in LightSurfaceSetup s, SurfaceFacet f, byte[] shadow, byte[] illum)
        {
            float scale = (float)((double)s.RRadius * 4095.0 * s.RRadius * 4095.0);
            Vec3 p0 = (f.TexelOrigin - l.Location) + f.UStep * s.MinU + f.VStep * s.MinV;
            Vec3 us = f.UStep, vs = f.VStep;
            int a = LightTables.Fistp(Vec3.Dot(p0, p0) * (double)scale);
            int b = LightTables.Fistp(Vec3.Dot(p0, us) * (double)scale);
            int c = LightTables.Fistp(Vec3.Dot(p0, vs) * (double)scale);
            int e = LightTables.Fistp(Vec3.Dot(us, us) * (double)scale);
            int ff = LightTables.Fistp(Vec3.Dot(vs, vs) * (double)scale);
            int g = LightTables.Fistp(Vec3.Dot(us, vs) * (double)scale);
            float k = K(s);
            var table = s.Table;
            int sw = f.RowBytes * 8;
            unchecked
            {
                int rowAcc = a, rowStep = ff + c * 2, colStepRow = e + b * 2;
                for (int v = s.MinV; v < s.MaxV; v++)
                {
                    int acc = rowAcc, step = colStepRow;
                    for (int u = s.MinU; u < s.MaxU; u++)
                    {
                        byte sh = shadow[v * sw + u];
                        if ((uint)acc < 0x1000000u && sh != 0)
                        {
                            float t = k * table[(uint)acc >> 12];
                            if (t > 1f) t = 1f;
                            illum[v * f.UClamp + u] = RoundByte(sh * (double)t);
                        }
                        else illum[v * f.UClamp + u] = 0;
                        acc += step;
                        step += e * 2;
                    }
                    rowAcc += rowStep;
                    rowStep += ff * 2;
                    colStepRow += g * 2;
                }
            }
        }

        /// <summary>Texel-to-light vector at the start of row v (float accumulation as the original).</summary>
        static Vec3 RowStart(LightActor l, in LightSurfaceSetup s, SurfaceFacet f)
        {
            Vec3 p = f.VStep * s.MinV + f.TexelOrigin;
            p = f.UStep * s.MinU + p;
            return p - l.Location;
        }

        static int DistIndex(Vec3 d, float scale4093) =>
            LightTables.Fistp(((double)d.X * d.X + (double)d.Z * d.Z + (double)d.Y * d.Y) * scale4093);

        /// <summary>
        /// LE_NonIncidence (Render.dll!0x5db0): i = round(|D|²·4093/R²); i &lt; 4096 →
        /// value = shadow · min(1, Falloff[i] · R/(R - Inner)) (no incidence term).
        /// </summary>
        static void NonIncidence(LightActor l, in LightSurfaceSetup s, SurfaceFacet f, byte[] shadow, byte[] illum)
        {
            float k = (float)((double)s.Radius / (s.Radius - s.InnerRadius));
            float scale = (float)(4093.0 / ((double)s.Radius * s.Radius));
            int sw = f.RowBytes * 8;
            Vec3 row = RowStart(l, s, f);
            for (int v = s.MinV; v < s.MaxV; v++)
            {
                Vec3 d = row;
                for (int u = s.MinU; u < s.MaxU; u++)
                {
                    int i = DistIndex(d, scale);
                    byte sh = shadow[v * sw + u];
                    if (i < 0x1000 && sh != 0)
                    {
                        float t = k * LightTables.Falloff[i < 0 ? 0 : i];
                        if (t > 1f) t = 1f;
                        illum[v * f.UClamp + u] = RoundByte(sh * (double)t);
                    }
                    else illum[v * f.UClamp + u] = 0;
                    d = d + f.UStep;
                }
                row = row + f.VStep;
            }
        }

        /// <summary>
        /// LE_Spotlight / LE_StaticSpot (Render.dll!0x5700): c = 1 - LightCone/256; outside the cone
        /// ((D·dir) ≤ 0 or (D·dir)² ≤ |D|²c²) → 0; else value = shadow · min(1, Table[i]·Factor·R/(R-Inner)) ·
        /// ((cosθ - c)/(1 - c))², i = round(|D|²·4093/R²) (≤ 0xfff). dir = GetViewRotation().Vector().
        /// </summary>
        static void Spot(LightActor l, in LightSurfaceSetup s, SurfaceFacet f, byte[] shadow, byte[] illum)
        {
            float k = K(s);
            Vec3 dir = l.Direction;
            float c = 1f - l.Cone * 0.00390625f;
            float inv = 1f / (1f - c), cc = inv * c, c2 = c * c;
            float scale = (float)(4093.0 / ((double)s.Radius * s.Radius));
            int sw = f.RowBytes * 8;
            Vec3 row = RowStart(l, s, f);
            for (int v = s.MinV; v < s.MaxV; v++)
            {
                Vec3 d = row;
                for (int u = s.MinU; u < s.MaxU; u++)
                {
                    float d2 = Vec3.Dot(d, d), dd = Vec3.Dot(d, dir);
                    byte val = 0;
                    if (!(dd <= 0f) && !(dd * dd <= d2 * c2))
                    {
                        int i = DistIndex(d, scale);
                        byte sh = shadow[v * sw + u];
                        if (i <= 0xfff && sh != 0)
                        {
                            float t = k * s.Table[i < 0 ? 0 : i];
                            if (t > 1f) t = 1f;
                            float sp = (float)(1.0 / Math.Sqrt(d2)) * inv * dd - cc;
                            val = RoundByte(sh * (double)t * sp * sp);
                        }
                    }
                    illum[v * f.UClamp + u] = val;
                    d = d + f.UStep;
                }
                row = row + f.VStep;
            }
        }

        /// <summary>
        /// LE_SlowWave (Render.dll!0x4350) and LE_Interference (Render.dll!0x5320). T = trunc(TimeSeconds·2^20 /
        /// LightPeriod) (0 when LightPeriod = 0); base = min(1, Table[i]·Factor·R/(R-Inner)).
        /// SlowWave: w = round(|D|·1024); value = shadow·base·(0.7 + 0.3·SinTab[((w - (T + Phase·256)) &gt;&gt; 2) &amp; 0x3fff]).
        /// Interference: a = atan2(sqrt(Dx²+Dy²), Dz); w = round((11a + (T + Phase·256)·2π/65536)·65536/2π);
        /// value = shadow·base·(SinTab[((w + 0x4000) &gt;&gt; 2) &amp; 0x3fff] + 1)/2.
        /// </summary>
        static void Wave(LightActor l, in LightSurfaceSetup s, SurfaceFacet f, byte[] shadow, byte[] illum, double time, bool timeFactor)
        {
            float k = K(s);
            float scale = (float)(4093.0 / ((double)s.Radius * s.Radius));
            int tt = WaveTime(l, time);
            int ph = tt + l.Phase * 256;
            bool slow = l.Effect == LightEffect.SlowWave;
            int sw = f.RowBytes * 8;
            Vec3 row = RowStart(l, s, f);
            for (int v = s.MinV; v < s.MaxV; v++)
            {
                Vec3 d = row;
                for (int u = s.MinU; u < s.MaxU; u++)
                {
                    int i = DistIndex(d, scale);
                    byte sh = shadow[v * sw + u];
                    byte val = 0;
                    if (i < 0x1000 && sh != 0)
                    {
                        float t = k * s.Table[i < 0 ? 0 : i];
                        if (t > 1f) t = 1f;
                        double m = 1.0;
                        if (timeFactor) m = WaveFactor(slow, d, ph);
                        val = RoundByte(m * sh * t);
                    }
                    illum[v * f.UClamp + u] = val;
                    d = d + f.UStep;
                }
                row = row + f.VStep;
            }
        }

        /// <summary>T term of SlowWave/Interference: ftol(LevelInfo.TimeSeconds · 1048576 / LightPeriod), 0 if Period = 0.</summary>
        public static int WaveTime(LightActor l, double time)
        {
            if (l.Period == 0) return 0;
            double x = time * 1048576.0 / l.Period;
            return x >= int.MaxValue ? int.MinValue : (int)Math.Truncate(x);
        }

        /// <summary>The time-dependent multiplier of SlowWave/Interference for texel-to-light vector <paramref name="d"/>.</summary>
        public static double WaveFactor(bool slowWave, Vec3 d, int phaseTerm)
        {
            if (slowWave)
            {
                float dist = LightTables.FastSqrt(Vec3.Dot(d, d));
                int w = LightTables.Fistp(dist * 1024.0);
                return 0.7 + 0.3 * LightTables.SinIndex(((w - phaseTerm) >> 2) & 0x3fff);
            }
            double a = Math.Atan2(LightTables.FastSqrt(d.X * d.X + d.Y * d.Y), d.Z);
            int wi = LightTables.Fistp((float)((a * 11.0 + (float)phaseTerm * 9.58738e-05) * 65536.0 * 0.15915494));
            return (LightTables.SinIndex(((wi + 0x4000) >> 2) & 0x3fff) + 1.0) * 0.5;
        }

        /// <summary>
        /// LE_Cylinder (Render.dll!0x5ad0): inside the sphere (round(|D|²·4093/R²) &lt; 4096) value =
        /// shadow · max(0, 1 - (Dx² + Dy²)/R²) (horizontal distance; no incidence, no inner radius).
        /// </summary>
        static void Cylinder(LightActor l, in LightSurfaceSetup s, SurfaceFacet f, byte[] shadow, byte[] illum)
        {
            float rr2 = s.RRadius * s.RRadius;
            float scale = (float)(4093.0 / ((double)s.Radius * s.Radius));
            int sw = f.RowBytes * 8;
            Vec3 row = RowStart(l, s, f);
            for (int v = s.MinV; v < s.MaxV; v++)
            {
                Vec3 d = row;
                for (int u = s.MinU; u < s.MaxU; u++)
                {
                    byte sh = shadow[v * sw + u];
                    byte val = 0;
                    if (DistIndex(d, scale) < 0x1000 && sh != 0)
                    {
                        float t = 1f - (d.Y * d.Y + d.X * d.X) * rr2;
                        if (t <= 0f) t = 0f;
                        val = RoundByte(sh * (double)t);
                    }
                    illum[v * f.UClamp + u] = val;
                    d = d + f.UStep;
                }
                row = row + f.VStep;
            }
        }
    }
}
