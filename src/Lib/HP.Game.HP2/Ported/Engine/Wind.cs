using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.UScript;

namespace HP.Game.HP2.Engine
{
    /// <summary>
    /// Hand port of HP2's Engine.Wind (work/hp2/src/Engine/Wind.uc; natives from the Engine.dll decompile
    /// work/hp2/decomp/Engine, H2.13 hp2story: the last scaffold-only placed class — Quidditch Wind0/Wind1, WindSpeed 300,
    /// WindRadius 255, WindFluctuation 51). A wind source: directional (WindSource 1, along its rotation), radial
    /// (WindSource 0) or none, felt within WindRadius² uu, fading from the inner radius outwards, plus a fluctuation
    /// that wanders every tick. **The fluctuation draws three appFrand per tick (more on a rejected sample): the
    /// world's random stream** — which is why the Wind matters for parity in the Quidditch maps even though no script
    /// asks for the wind.
    /// </summary>
    public partial class Wind : Actor
    {
        /// <summary>Engine.Wind variables (offsets in AWind: 0x2ac WindSpeed, 0x2b0 radius, 0x2b1 inner, 0x2b2 fluctuation,
        /// 0x2b3 period, 0x2b4 source, 0x2b8 bPermeating, 0x2bc Fluc, 0x2c8 FlucVel).</summary>
        public float WindSpeed;
        public byte WindRadius;
        public byte WindRadiusInner;
        public byte WindFluctuation;
        public byte WindFlucPeriod;
        /// <summary>ELightSource: 0 LD_Point (radial), 1 LD_Plane (directional), others: no direction.</summary>
        public byte WindSource;
        public bool bPermeating;
        [NonSnapshot] public Vector Fluc;
        [NonSnapshot] public Vector FlucVel;

        /// <summary>Engine.Wind defaultproperties.</summary>
        public Wind()
        {
            WindSpeed = 256f;
            WindRadius = 32;
            WindFlucPeriod = 32;
            WindSource = 1;   // LD_Plane
            bHidden = true;
            bDirectional = true;
            Texture = "Engine.S_Flag";
        }

        /// <summary>
        /// AWind::Tick (Engine.dll!0x1043f... RVA 0x35d5): AActor::Tick, then with a fluctuation: t = dt / (period/64)
        /// (period 0 → 1); a random unit vector (rejection sampling in the unit ball, three appFrand per try); FlucVel =
        /// e^(−k·t)·FlucVel + (1 − e^(−k·t))·(fluctuation/255)·v (k = the float at !0x104e10c8, 1.0); Fluc = e^(−t)·Fluc +
        /// dt·FlucVel. **uncertain**: HP.Sim calls this as the script Tick inside the actor's tick, the original after
        /// AActor::Tick — the draw order against other actors' draws in the same tick is the actor list order in both.
        /// </summary>
        public override void Global_Tick(float DeltaTime)
        {
            base.Global_Tick(DeltaTime);
            if (WindFluctuation == 0) return;
            int period = WindFlucPeriod == 0 ? 1 : WindFlucPeriod;
            float t = DeltaTime / (period * 0.015625f);
            float a = (float)System.Math.Exp(-(1.0f * t));
            Vector v;
            do
            {
                float x = FRand(); x = x + x - 1f;
                float y = FRand(); y = y + y - 1f;
                float z = FRand(); z = z + z - 1f;
                v = new Vector(x, y, z);
            } while (1f < v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            v = v.UnsafeNormal();
            float s = (1f - a) * WindFluctuation * 0.003921569f;
            FlucVel = new Vector(a * FlucVel.X + v.X * s, a * FlucVel.Y + v.Y * s, a * FlucVel.Z + v.Z * s);
            float b = (float)System.Math.Exp(-t);
            Fluc = new Vector(b * Fluc.X + DeltaTime * FlucVel.X, b * Fluc.Y + DeltaTime * FlucVel.Y, b * Fluc.Z + DeltaTime * FlucVel.Z);
        }

        /// <summary>
        /// Engine.Wind.GetWind (native 425, AWind::GetWind RVA 0x1fe1): zero without speed, beyond WindRadius² uu, or (not
        /// bPermeating) without a clear BSP line to <paramref name="Loc"/>; else the direction (radial: away from the wind;
        /// directional, or radial at the wind itself: its rotation's X axis; other sources: none) plus Fluc, scaled by
        /// WindSpeed · min(1, (1 − dist/R²) / (1 − inner/256)). Not the original: the fluctuation's noise term (a Perlin-style
        /// FUN_1043f9a0 whose permutation table is shuffled with appRand on first use) is left out — nothing in the
        /// simulation asks for the wind, and the first call would draw from the random stream.
        /// </summary>
        public virtual Vector GetWind(Vector Loc)
        {
            var d = Loc - Location;
            float dist2 = d.X * d.X + d.Y * d.Y + d.Z * d.Z;
            float r2 = WindRadius * WindRadius;
            if (WindSpeed == 0f || r2 * r2 < dist2) return Vector.Zero;
            if (!bPermeating && !FastTrace(Loc, Location)) return Vector.Zero;
            float dist = (float)System.Math.Sqrt(dist2);
            Vector dir;
            if (WindSource == 0 && dist > 0f) dir = d * (1f / dist);
            else if (WindSource == 0 || WindSource == 1) dir = Rotation.Vector();
            else dir = Vector.Zero;
            dir = dir + Fluc;
            float f = (1f - dist / r2) / (1f - WindRadiusInner * 0.00390625f);
            if (f > 1f) f = 1f;
            f *= WindSpeed;
            return dir * f;
        }
    }
}
