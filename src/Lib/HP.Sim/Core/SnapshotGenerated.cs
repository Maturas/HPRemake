using System;
using System.Collections.Generic;
using System.Reflection;
using HP.Sim.Engine;

namespace HP.Sim
{
    /// <summary>
    /// PERF round 4 (not the original; no effect on the bytes): snapshot codecs generated as C# source
    /// (<c>SnapshotCodecs.g.cs</c> in HP.Sim and HP.Game.HP1, written by HP.Sim.Tests' SnapshotCodecGenTests). Under
    /// IL2CPP there is no code generation at run time, so every snapshot (HP1 prediction sets, save games) went through
    /// the reflection codec (~1 ms per HP1 prediction set).
    /// <para>The generated code is per <i>declaring class</i> (a segment): the fields a class declares itself, with the
    /// compiled codec's encoding, plus the same fields one by one, and each field's key (name and type). A class's codec
    /// is put together at first use from its <see cref="Layout"/>, which is the run-time truth: per declaring class, if
    /// the run-time field keys equal the generated ones in the same order the segment's straight-line code is used;
    /// if only the order differs (a class whose fields sit in several partial files: Unity and dotnet may pass the
    /// files to the compiler in different orders, which changes the metadata order) the per-field codes are used in
    /// the run-time order; if a key is missing or added (fields changed without regenerating) or a declaring class has
    /// no segment (HP2/HP3 classes), the class keeps the compiled/reflection codec.</para>
    /// </summary>
    public static partial class Snapshot
    {
        /// <summary>Use registered generated codecs (default); false: compiled or reflection codecs only (tests compare).</summary>
        public static bool UseGeneratedCodecs = true;

        /// <summary>Tests: build every generated codec from the per-field codes (the path of a reordered class).</summary>
        public static bool ForceGeneratedPerField
        {
            get => _forcePerField;
            set { lock (Segments) { _forcePerField = value; GeneratedCodecs.Clear(); } }
        }
        static bool _forcePerField;

        sealed class Segment
        {
            public string[] Keys;
            public Action<Actor, SnapWriter> Write;
            public Action<Actor, SnapReader> Read;
            public Action<Actor, SnapWriter>[] FieldWrite;
            public Action<Actor, SnapReader>[] FieldRead;
        }

        static readonly Dictionary<Type, Segment> Segments = new Dictionary<Type, Segment>();
        static readonly Dictionary<Type, Codec> GeneratedCodecs = new Dictionary<Type, Codec>();
        static readonly List<Type> _staleGenerated = new List<Type>();
        static readonly HashSet<Type> _reorderedSegments = new HashSet<Type>();

        // HP.Sim's own classes register here; game assemblies register theirs (HP1: Hp1Classes).
        static Snapshot() => SimSnapshotCodecs.Register();

        /// <summary>Registers the generated codec of the fields <paramref name="declaringType"/> declares (generated code only).</summary>
        public static void RegisterGeneratedSegment(Type declaringType, string[] keys, Action<Actor, SnapWriter> write, Action<Actor, SnapReader> read,
            Action<Actor, SnapWriter>[] fieldWrite, Action<Actor, SnapReader>[] fieldRead)
        {
            lock (Segments)
            {
                Segments[declaringType] = new Segment { Keys = keys, Write = write, Read = read, FieldWrite = fieldWrite, FieldRead = fieldRead };
                GeneratedCodecs.Clear();
            }
        }

        /// <summary>Classes whose fields no longer match their generated segments (they use the compiled/reflection
        /// codec; tests, log).</summary>
        public static IReadOnlyList<Type> StaleGeneratedCodecs { get { lock (Segments) return _staleGenerated.ToArray(); } }

        /// <summary>Registered generated segments (tests, log).</summary>
        public static int GeneratedCodecCount { get { lock (Segments) return Segments.Count; } }

        /// <summary>Segments used through their per-field codes because the run-time field order differs (log).</summary>
        public static int ReorderedGeneratedSegments { get { lock (Segments) return _reorderedSegments.Count; } }

        /// <summary>True when <paramref name="t"/> is encoded by generated code (tests).</summary>
        public static bool HasGeneratedCodec(Type t) => GeneratedFor(t) != null;

        static Codec GeneratedFor(Type t)
        {
            lock (Segments)
            {
                if (Segments.Count == 0) return null;
                if (GeneratedCodecs.TryGetValue(t, out var c)) return c;
                c = BuildGenerated(t);
                GeneratedCodecs[t] = c;
                return c;
            }
        }

        static Codec BuildGenerated(Type t)
        {
            var fields = Layout.For(t).Fields;
            var writes = new List<Action<Actor, SnapWriter>>();
            var reads = new List<Action<Actor, SnapReader>>();
            bool stale = false;
            for (int i = 0; i < fields.Length;)
            {
                var dt = fields[i].DeclaringType;
                int j = i;
                while (j < fields.Length && fields[j].DeclaringType == dt) j++;
                if (!Segments.TryGetValue(dt, out var seg)) return null;   // a class without generated code (HP2/HP3)
                bool same = !ForceGeneratedPerField && seg.Keys.Length == j - i;
                for (int k = i; same && k < j; k++) same = seg.Keys[k - i] == FieldKey(fields[k]);
                if (same) { writes.Add(seg.Write); reads.Add(seg.Read); }
                else
                {
                    if (seg.Keys.Length != j - i) { stale = true; break; }
                    for (int k = i; k < j && !stale; k++)
                    {
                        int at = Array.IndexOf(seg.Keys, FieldKey(fields[k]));
                        if (at < 0) { stale = true; break; }
                        writes.Add(seg.FieldWrite[at]);
                        reads.Add(seg.FieldRead[at]);
                    }
                    if (!ForceGeneratedPerField) _reorderedSegments.Add(dt);
                }
                i = j;
            }
            if (stale) { _staleGenerated.Add(t); return null; }
            var w = writes.ToArray();
            var r = reads.ToArray();
            if (w.Length == 1) return new Codec { Write = w[0], Read = r[0] };
            return new Codec
            {
                Write = (a, wr) => { for (int k = 0; k < w.Length; k++) w[k](a, wr); },
                Read = (a, rd) => { for (int k = 0; k < r.Length; k++) r[k](a, rd); },
            };
        }

        /// <summary>A serialised field's key: name and type, without assembly names or versions (the same under .NET
        /// and IL2CPP). The generator stores the keys with each segment.</summary>
        public static string FieldKey(FieldInfo f) => f.Name + ":" + TypeKey(f.FieldType);

        static string TypeKey(Type t)
        {
            if (t.IsArray) return TypeKey(t.GetElementType()) + "[" + new string(',', t.GetArrayRank() - 1) + "]";
            string name = t.IsNested ? TypeKey(t.DeclaringType) + "+" + t.Name : (t.Namespace == null ? t.Name : t.Namespace + "." + t.Name);
            if (!t.IsGenericType) return name;
            var args = t.GetGenericArguments();
            var parts = new string[args.Length];
            for (int i = 0; i < args.Length; i++) parts[i] = TypeKey(args[i]);
            return name + "<" + string.Join(",", parts) + ">";
        }

        /// <summary>The serialised fields of an actor class (generator).</summary>
        public static FieldInfo[] LayoutFields(Type t) => Layout.For(t).Fields;

        /// <summary>The serialised fields an actor class declares itself (generator), in Layout order.</summary>
        public static FieldInfo[] DeclaredLayoutFields(Type t)
        {
            var all = Layout.For(t).Fields;
            var own = new List<FieldInfo>();
            foreach (var f in all) if (f.DeclaringType == t) own.Add(f);
            return own.ToArray();
        }
    }
}
