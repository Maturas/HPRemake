using HP.Sim;

namespace HP.Game.HP1
{
    /// <summary>
    /// Forwarders to <see cref="HP.Sim.UScript"/> (H2.2: the UnrealScript natives moved to HP.Sim so the HP2 port shares them;
    /// the HP1 hand ports keep their <c>using static HP.Game.HP1.UScript</c>).
    /// </summary>
    public static class UScript
    {
        public static Vector Normal(Vector a) => HP.Sim.UScript.Normal(a);
        public static Vector LocationOf(HP.Sim.Engine.Actor a) => HP.Sim.UScript.LocationOf(a);
        public static float VSize(Vector a) => HP.Sim.UScript.VSize(a);
        public static float VSize2D(Vector a) => HP.Sim.UScript.VSize2D(a);
        public static float Dot(Vector a, Vector b) => HP.Sim.UScript.Dot(a, b);
        public static Rotator ToRotator(Vector v) => HP.Sim.UScript.ToRotator(v);
        public static Vector ToVector(Rotator r) => HP.Sim.UScript.ToVector(r);
        public static Vector Rot(Vector a, Rotator r) => HP.Sim.UScript.Rot(a, r);
        public static Vector Unrot(Vector a, Rotator r) => HP.Sim.UScript.Unrot(a, r);
        public static void GetAxes(Rotator r, out Vector X, out Vector Y, out Vector Z) => HP.Sim.UScript.GetAxes(r, out X, out Y, out Z);
        public static int Int(float f) => HP.Sim.UScript.Int(f);
        public static float Abs(float f) => HP.Sim.UScript.Abs(f);
        public static Vector MirrorVectorByNormal(Vector v, Vector n) => HP.Sim.UScript.MirrorVectorByNormal(v, n);
        public static Vector Vec(float x, float y, float z) => HP.Sim.UScript.Vec(x, y, z);
    }
}
