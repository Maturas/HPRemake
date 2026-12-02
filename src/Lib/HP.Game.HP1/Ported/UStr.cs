using HP.Sim;

namespace HP.Game.HP1
{
    /// <summary>
    /// Forwarders to <see cref="HP.Sim.UStr"/> (H2.2: the UnrealScript natives moved to HP.Sim so the HP2 port shares them;
    /// the HP1 hand ports keep their <c>using static HP.Game.HP1.UStr</c>).
    /// </summary>
    public static class UStr
    {
        public static string Caps(string s) => HP.Sim.UStr.Caps(s);
        public static int Len(string s) => HP.Sim.UStr.Len(s);
        public static int InStr(string s, string t) => HP.Sim.UStr.InStr(s, t);
        public static string Mid(string s, int i, int j = int.MaxValue) => HP.Sim.UStr.Mid(s, i, j);
        public static string Left(string s, int i) => HP.Sim.UStr.Left(s, i);
        public static string Right(string s, int i) => HP.Sim.UStr.Right(s, i);
        public static int Asc(string s) => HP.Sim.UStr.Asc(s);
        public static bool EqI(string a, string b) => HP.Sim.UStr.EqI(a, b);
        public static int ToInt(string s) => HP.Sim.UStr.ToInt(s);
        public static float ToFloat(string s) => HP.Sim.UStr.ToFloat(s);
        public static Name ToName(string s) => HP.Sim.UStr.ToName(s);
    }
}
