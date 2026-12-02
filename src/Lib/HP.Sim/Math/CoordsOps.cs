namespace HP.Sim
{
    /// <summary>FScale (UnrealScript struct Core.Object.Scale): Scale, SheerRate, SheerAxis. Brushes' MainScale/PostScale.</summary>
    public struct FScale
    {
        public Vector Scale;
        public float SheerRate;
        /// <summary>Core.Object.ESheerAxis: 0 None, 1 XY, 2 XZ, 3 YX, 4 YZ, 5 ZX, 6 ZY.</summary>
        public byte SheerAxis;

        /// <summary>Identity scale (1,1,1), no sheer (the Brush defaults).</summary>
        public static FScale Identity => new FScale { Scale = new Vector(1f, 1f, 1f) };
        public bool IsIdentity => Scale.X == 1f && Scale.Y == 1f && Scale.Z == 1f && (SheerAxis == 0 || SheerRate == 0f);
    }

    /// <summary>
    /// FCoords algebra (UE1 UnMath.h / Core.dll FCoords operators) used by brush transforms (ABrush::ToWorld,
    /// Engine.dll!0x2a6f0) and FPlane::TransformPlaneByOrtho. "Coords * X" composes like UE1: translating subtracts
    /// from the origin, multiplying by coords re-expresses the origin and axes in the other system.
    /// </summary>
    public static class CoordsOps
    {
        /// <summary>GMath.UnitCoords.</summary>
        public static Coords Unit => new Coords
        {
            Origin = Vector.Zero,
            XAxis = new Vector(1f, 0f, 0f),
            YAxis = new Vector(0f, 1f, 0f),
            ZAxis = new Vector(0f, 0f, 1f),
        };

        /// <summary>FVector::TransformVectorBy(FCoords): (V|X, V|Y, V|Z).</summary>
        public static Vector TransformVectorBy(Vector v, in Coords c) =>
            new Vector(Vector.Dot(v, c.XAxis), Vector.Dot(v, c.YAxis), Vector.Dot(v, c.ZAxis));

        /// <summary>FVector::TransformPointBy(FCoords): ((V - Origin)|X, |Y, |Z).</summary>
        public static Vector TransformPointBy(Vector v, in Coords c)
        {
            var t = v - c.Origin;
            return new Vector(Vector.Dot(t, c.XAxis), Vector.Dot(t, c.YAxis), Vector.Dot(t, c.ZAxis));
        }

        /// <summary>FCoords::operator*=(FVector): Origin -= Point.</summary>
        public static Coords Translate(in Coords c, Vector point)
        {
            var r = c;
            r.Origin = c.Origin - point;
            return r;
        }

        /// <summary>FCoords::operator*=(FCoords): origin and axes re-expressed in <paramref name="t"/>.</summary>
        public static Coords Mul(in Coords c, in Coords t) => new Coords
        {
            Origin = TransformPointBy(c.Origin, t),
            XAxis = TransformVectorBy(c.XAxis, t),
            YAxis = TransformVectorBy(c.YAxis, t),
            ZAxis = TransformVectorBy(c.ZAxis, t),
        };

        /// <summary>FCoords::operator*=(FRotator): yaw, then pitch, then roll (table trig, Core.dll FGlobalMath).</summary>
        public static Coords Rotate(in Coords c, Rotator rot)
        {
            float sy = UMath.SinTab(rot.Yaw), cy = UMath.CosTab(rot.Yaw);
            var r = Mul(c, new Coords { XAxis = new Vector(cy, sy, 0f), YAxis = new Vector(-sy, cy, 0f), ZAxis = new Vector(0f, 0f, 1f) });
            float sp = UMath.SinTab(rot.Pitch), cp = UMath.CosTab(rot.Pitch);
            r = Mul(r, new Coords { XAxis = new Vector(cp, 0f, sp), YAxis = new Vector(0f, 1f, 0f), ZAxis = new Vector(-sp, 0f, cp) });
            float sr = UMath.SinTab(rot.Roll), cr = UMath.CosTab(rot.Roll);
            r = Mul(r, new Coords { XAxis = new Vector(1f, 0f, 0f), YAxis = new Vector(0f, cr, -sr), ZAxis = new Vector(0f, sr, cr) });
            return r;
        }

        /// <summary>FSheerSnap (as inlined in ABrush::ToWorld/ToLocal): snaps sheer rates to 0/±0.5 and shifts the rest.</summary>
        public static float SheerSnap(float s)
        {
            if (s < -0.65f) return s + 0.15f;
            if (s > 0.65f) return s - 0.15f;
            if (s < -0.55f) return -0.5f;
            if (s > 0.55f) return 0.5f;
            if (s < -0.05f) return s + 0.05f;
            if (s > 0.05f) return s - 0.05f;
            return 0f;
        }

        /// <summary>FCoords::operator*=(FScale): sheer coords, then axes *= Scale, Origin /= Scale.</summary>
        public static Coords MulScale(in Coords c, in FScale s)
        {
            var r = c;
            if (s.SheerAxis != 0)
            {
                float sh = SheerSnap(s.SheerRate);
                var t = Unit;
                switch (s.SheerAxis)
                {
                    case 1: /* SHEER_XY */ t.XAxis.Y = sh; break;
                    case 2: /* SHEER_XZ */ t.XAxis.Z = sh; break;
                    case 3: /* SHEER_YX */ t.YAxis.X = sh; break;
                    case 4: /* SHEER_YZ */ t.YAxis.Z = sh; break;
                    case 5: /* SHEER_ZX */ t.ZAxis.X = sh; break;
                    case 6: /* SHEER_ZY */ t.ZAxis.Y = sh; break;
                }
                r = Mul(r, t);
            }
            var k = s.Scale;
            r.XAxis = r.XAxis * k;
            r.YAxis = r.YAxis * k;
            r.ZAxis = r.ZAxis * k;
            r.Origin = new Vector(r.Origin.X / k.X, r.Origin.Y / k.Y, r.Origin.Z / k.Z);
            return r;
        }

        /// <summary>
        /// FPlane::TransformPlaneByOrtho(FCoords) (Core.dll!0x1c8e0): N' = (P|X, P|Y, P|Z), W' = W - (Origin.TransformVectorBy(C) | N').
        /// Exact only for orthonormal coords. Not the original (M4.1, **uncertain**): coords with scaled axes (brushes
        /// with a MainScale/PostScale, e.g. the Peeves doors of Lev_Tut3b, PostScale Z 2/3) take the exact plane of the
        /// transformed points instead (normal R^-T·N normalised, through the transformed point N·W): with the ortho
        /// formula the doors' bottom planes sat 270 uu too low and a student walking under the closing door was blocked,
        /// while in the original's trace she walks under it (tut3b_peeves 1527..1600). Orthonormal coords keep the
        /// original formula bit for bit.
        /// </summary>
        public static Plane TransformPlaneByOrtho(in Plane p, in Coords c)
        {
            if (!IsOrthonormal(c)) return TransformPlaneGeneral(p, c);
            var pn = new Vector(p.X, p.Y, p.Z);
            var n = new Vector(Vector.Dot(pn, c.XAxis), Vector.Dot(pn, c.YAxis), Vector.Dot(pn, c.ZAxis));
            float w = p.W - Vector.Dot(TransformVectorBy(c.Origin, c), n);
            return new Plane(n.X, n.Y, n.Z, w);
        }
    
        static bool IsOrthonormal(in Coords c)
        {
            static bool Unit(Vector v) => System.Math.Abs(v.X * v.X + v.Y * v.Y + v.Z * v.Z - 1f) < 1e-4f;
            return Unit(c.XAxis) && Unit(c.YAxis) && Unit(c.ZAxis);
        }

        /// <summary>The exact image of plane P under TransformPointBy(·, C) (see <see cref="TransformPlaneByOrtho"/>).</summary>
        static Plane TransformPlaneGeneral(in Plane p, in Coords c)
        {
            // TransformPointBy: q = R (x − O), R's rows = X, Y, Z. Plane N·x = W → (R^-T N)·q = W − N·O.
            double a = c.XAxis.X, b = c.XAxis.Y, cc = c.XAxis.Z, d = c.YAxis.X, e = c.YAxis.Y, f = c.YAxis.Z, g = c.ZAxis.X, h = c.ZAxis.Y, k = c.ZAxis.Z;
            double A = e * k - f * h, B = -(d * k - f * g), C = d * h - e * g;
            double D = -(b * k - cc * h), E = a * k - cc * g, F = -(a * h - b * g);
            double G = b * f - cc * e, H = -(a * f - cc * d), K = a * e - b * d;
            double det = a * A + b * B + cc * C;
            // R^-1 = adj/det with adj = cofactor^T; R^-T = cofactor/det: rows (A,B,C), (D,E,F), (G,H,K).
            double nx = (A * p.X + B * p.Y + C * p.Z) / det, ny = (D * p.X + E * p.Y + F * p.Z) / det, nz = (G * p.X + H * p.Y + K * p.Z) / det;
            double w = p.W - (p.X * (double)c.Origin.X + p.Y * (double)c.Origin.Y + p.Z * (double)c.Origin.Z);
            double len = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
            return new Plane((float)(nx / len), (float)(ny / len), (float)(nz / len), (float)(w / len));
        }
    }
}
