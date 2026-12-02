using System;

namespace HP.Sim
{
    /// <summary>
    /// UnrealScript <c>name</c>: case-insensitive, <c>None</c> = default (null). Converts implicitly from string so
    /// ported code can write <c>AnimSequence == "run"</c> or <c>GotoState("PlayerWalking")</c>.
    /// </summary>
    public readonly struct Name : IEquatable<Name>
    {
        readonly string _s;
        public Name(string s) { _s = string.IsNullOrEmpty(s) || string.Equals(s, "None", StringComparison.OrdinalIgnoreCase) ? null : s; }

        public static readonly Name None = default;
        public bool IsNone => _s == null;
        public string Text => _s ?? "None";

        public static implicit operator Name(string s) => new Name(s);
        public static bool operator ==(Name a, Name b) => string.Equals(a._s, b._s, StringComparison.OrdinalIgnoreCase);
        public static bool operator !=(Name a, Name b) => !(a == b);
        public bool Equals(Name o) => this == o;
        public override bool Equals(object obj) => obj is Name n && this == n;
        public override int GetHashCode() => _s == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(_s);
        public override string ToString() => Text;
    }
}
