using System;

namespace HP.Sim
{
    /// <summary>
    /// Reference to a content object (mesh, texture, sound, music, brush model) by its UE1 object path
    /// ("HarryPotter.Harry", "Lev_Tut1.Model12"). Content is presentation data; the simulation only compares and stores
    /// the path (docs/specs/sim-core.md §3). Default = None.
    /// </summary>
    public readonly struct ObjRef : IEquatable<ObjRef>
    {
        public readonly string Path;
        public ObjRef(string path) { Path = string.IsNullOrEmpty(path) || path == "None" ? null : path; }
        public static readonly ObjRef None = default;
        public bool IsNone => Path == null;
        public static implicit operator ObjRef(string s) => new ObjRef(s);
        public static bool operator ==(ObjRef a, ObjRef b) => string.Equals(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
        public static bool operator !=(ObjRef a, ObjRef b) => !(a == b);
        public bool Equals(ObjRef o) => this == o;
        public override bool Equals(object obj) => obj is ObjRef o && this == o;
        public override int GetHashCode() => Path == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Path);
        public override string ToString() => Path ?? "None";
    }
}
