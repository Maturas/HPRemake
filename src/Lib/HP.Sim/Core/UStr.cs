using System.Globalization;

namespace HP.Sim
{
    /// <summary>
    /// UnrealScript string natives (Core.Object) with UE1 semantics, shared by the HP1 and HP2 hand ports (moved from
    /// HP.Game.HP1 in H2.2; HP.Game.HP1.UStr forwards here) (cut-scene scripts, dialog).
    /// Out-of-range arguments are clamped like the natives (FString::Mid/Left/Right never throw).
    /// </summary>
    public static class UStr
    {
        /// <summary>Core.Object.Caps (FString::Caps → appToUpper per character; ASCII/Latin-1 only in practice).</summary>
        public static string Caps(string s) => (s ?? "").ToUpperInvariant();

        /// <summary>Core.Object.Len.</summary>
        public static int Len(string s) => (s ?? "").Length;

        /// <summary>Core.Object.InStr(S, t): first index or -1 (case-sensitive).</summary>
        public static int InStr(string s, string t)
        {
            s ??= ""; t ??= "";
            return s.IndexOf(t, System.StringComparison.Ordinal);
        }

        /// <summary>Core.Object.Mid(S, i, j) (FString::Mid: start clamped to [0, len], count clamped). j &lt; 0 = to the end.</summary>
        public static string Mid(string s, int i, int j = int.MaxValue)
        {
            s ??= "";
            if (i < 0) { if (j != int.MaxValue) j += i; i = 0; }
            if (i > s.Length) i = s.Length;
            if (j < 0) j = 0;
            if (j > s.Length - i) j = s.Length - i;
            return s.Substring(i, j);
        }

        /// <summary>Core.Object.Left(S, i).</summary>
        public static string Left(string s, int i) => Mid(s, 0, i < 0 ? 0 : i);

        /// <summary>Core.Object.Right(S, i).</summary>
        public static string Right(string s, int i)
        {
            s ??= "";
            if (i < 0) i = 0;
            if (i > s.Length) i = s.Length;
            return s.Substring(s.Length - i);
        }

        /// <summary>Core.Object.Asc(S): first character code, 0 for an empty string.</summary>
        public static int Asc(string s) => string.IsNullOrEmpty(s) ? 0 : s[0];

        /// <summary>string ~= string (case-insensitive equality, appStricmp).</summary>
        public static bool EqI(string a, string b) => string.Equals(a ?? "", b ?? "", System.StringComparison.OrdinalIgnoreCase);

        /// <summary>int(string) (EX_StringToInt → appAtoi = atoi: optional sign and leading digits, else 0).</summary>
        public static int ToInt(string s)
        {
            s ??= "";
            int i = 0;
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++;
            bool neg = false;
            if (i < s.Length && (s[i] == '+' || s[i] == '-')) { neg = s[i] == '-'; i++; }
            long v = 0;
            while (i < s.Length && s[i] >= '0' && s[i] <= '9') { v = v * 10 + (s[i] - '0'); if (v > int.MaxValue) break; i++; }
            return (int)(neg ? -v : v);
        }

        /// <summary>
        /// float(string) (EX_StringToFloat → appAtof = atof): the longest leading decimal number ("0." = 0, "1.3" = 1.3,
        /// "abc" = 0), parsed as a double and stored as float.
        /// </summary>
        public static float ToFloat(string s)
        {
            s ??= "";
            int i = 0;
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++;
            int start = i;
            if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
            bool digits = false;
            while (i < s.Length && char.IsDigit(s[i])) { i++; digits = true; }
            if (i < s.Length && s[i] == '.') { i++; while (i < s.Length && char.IsDigit(s[i])) { i++; digits = true; } }
            if (!digits) return 0f;
            int mant = i;
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                int j = i + 1;
                if (j < s.Length && (s[j] == '+' || s[j] == '-')) j++;
                int k = j;
                while (k < s.Length && char.IsDigit(s[k])) k++;
                if (k > j) mant = k;
            }
            string num = s.Substring(start, mant - start);
            if (num.EndsWith(".")) num += "0";
            return double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (float)d : 0f;
        }

        /// <summary>name(string) (EX_StringToName): FName lookup/creation; "" and "None" give None.</summary>
        public static Name ToName(string s) => string.IsNullOrEmpty(s) ? Name.None : (Name)s;
    }
}
