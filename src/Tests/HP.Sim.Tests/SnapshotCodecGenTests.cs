using System.Reflection;
using System.Text;
using HP.Coverage;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// PERF round 4: the generated snapshot codecs (Snapshot.RegisterGeneratedCodec; SnapshotCodecs.g.cs in HP.Sim and
/// HP.Game.HP1). The generator lives here: it writes, per actor class of an assembly, a Write/Read pair for the fields
/// the class declares (base class first), in Snapshot.Layout order and with the compiled codec's encoding.
/// <para><c>HP_REGEN_SNAPSHOT_CODECS=1</c> rewrites the files; otherwise the test fails when they are out of date.
/// The other tests check that the generated codecs give the reflection codec's bytes on real worlds.</para>
/// </summary>
public class SnapshotCodecGenTests
{
    readonly ITestOutputHelper _o;
    public SnapshotCodecGenTests(ITestOutputHelper o) { _o = o; }

    static string SimFile => Path.Combine(TestData.RepoRoot, "src", "Lib", "HP.Sim", "Core", "SnapshotCodecs.g.cs");
    static string Hp1File => Path.Combine(TestData.RepoRoot, "src", "Lib", "HP.Game.HP1", "Codecs", "SnapshotCodecs.g.cs");

    [Fact]
    public void GeneratedCodecsAreUpToDate()
    {
        var sim = SnapshotCodecGenerator.Generate(typeof(Actor).Assembly, "HP.Sim", "SimSnapshotCodecs", out var s1);
        var hp1 = SnapshotCodecGenerator.Generate(typeof(HP.Game.HP1.Hp1Classes).Assembly, "HP.Game.HP1", "Hp1SnapshotCodecs", out var s2);
        _o.WriteLine($"HP.Sim: {s1}; HP.Game.HP1: {s2}");
        bool regen = Environment.GetEnvironmentVariable("HP_REGEN_SNAPSHOT_CODECS") == "1";
        foreach (var (path, text) in new[] { (SimFile, sim), (Hp1File, hp1) })
        {
            string old = File.Exists(path) ? File.ReadAllText(path).Replace("\r\n", "\n") : null;
            if (old == text) continue;
            if (regen) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text.Replace("\n", "\r\n")); continue; }
            Assert.Fail($"{path} is out of date: run this test with HP_REGEN_SNAPSHOT_CODECS=1");
        }
    }

    static byte[] SaveWith(World w, bool generated)
    {
        lock (CodecSwitch)
        {
            bool g = Snapshot.UseGeneratedCodecs, c = Snapshot.UseCompiledCodecs;
            try
            {
                Snapshot.UseGeneratedCodecs = generated;
                Snapshot.UseCompiledCodecs = false;   // the reflection codec is the reference (what IL2CPP ran before)
                return Snapshot.Save(w);
            }
            finally { Snapshot.UseGeneratedCodecs = g; Snapshot.UseCompiledCodecs = c; }
        }
    }

    static readonly object CodecSwitch = new object();

    static void AssertSameBytes(World w, World fresh, string what, ITestOutputHelper o)
    {
        var reflected = SaveWith(w, false);
        var generated = SaveWith(w, true);
        Assert.True(reflected.AsSpan().SequenceEqual(generated), what + ": generated codec bytes differ from the reflection codec");
        // Read side: restore with the generated codecs, save with reflection — the same bytes.
        lock (CodecSwitch)
        {
            bool g = Snapshot.UseGeneratedCodecs;
            try { Snapshot.UseGeneratedCodecs = true; Snapshot.Restore(fresh, generated); }
            finally { Snapshot.UseGeneratedCodecs = g; }
        }
        Assert.True(reflected.AsSpan().SequenceEqual(SaveWith(fresh, false)), what + ": restore through the generated codecs differs");
        // The per-field path (used for a class whose run-time field order differs from the generated one).
        lock (CodecSwitch)
        {
            try
            {
                Snapshot.ForceGeneratedPerField = true;
                Assert.True(reflected.AsSpan().SequenceEqual(SaveWith(w, true)), what + ": per-field generated codes differ");
                bool g = Snapshot.UseGeneratedCodecs;
                try { Snapshot.UseGeneratedCodecs = true; Snapshot.Restore(fresh, reflected); }
                finally { Snapshot.UseGeneratedCodecs = g; }
                Assert.True(reflected.AsSpan().SequenceEqual(SaveWith(fresh, false)), what + ": per-field restore differs");
            }
            finally { Snapshot.ForceGeneratedPerField = false; }
        }
        Assert.Empty(Snapshot.StaleGeneratedCodecs);
        int used = 0;
        foreach (var a in w.Actors) if (a != null && SnapshotCodecGenerator.HasGenerated(a.GetType())) used++;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 5; i++) SaveWith(w, false);
        double msReflect = sw.Elapsed.TotalMilliseconds / 5;
        sw.Restart();
        for (int i = 0; i < 5; i++) SaveWith(w, true);
        double msGen = sw.Elapsed.TotalMilliseconds / 5;
        o.WriteLine($"{what}: {reflected.Length / 1024} KB, {w.Actors.Count} actors, {used} with a generated codec; save {msReflect:F1} ms reflection, {msGen:F1} ms generated");
        Assert.True(used > 0, what + ": no generated codec used");
    }

    [SkippableFact]
    public void Hp1GeneratedCodecsGiveTheReflectionBytes()
    {
        HP.Game.HP1.Hp1SnapshotCodecs.Register();
        World Load(string map, int players, int ticks)
        {
            var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), map);
            w.BeginPlay();
            var host = MapSmoke.Host(w);
            for (int s = 0; s < players; s++) Assert.True(host.AddPlayer(s));
            for (int t = 0; t < ticks; t++)
            {
                var input = new DeviceInput { aForward = 1f, aTurn = t % 50 < 10 ? 1f : 0f };
                host.Step(host.Tick, new List<DeviceInput> { input, input });
            }
            return w;
        }
        foreach (var map in new[] { "Lev_Tut1", "Lev2_HogFront", "Lev_Tut3b" })
        {
            var w = Load(map, 2, 240);
            AssertSameBytes(w, Load(map, 2, 0), map, _o);
            // Prediction sets (Snapshot.SaveActorSet, the reused writer): generated = reflection bytes, and a restore
            // through the generated codecs re-encodes to the same bytes.
            var set = new List<Actor>();
            HP.Sim.Net.PredictedSet.Build(w, new[] { 1 }, set);
            Assert.NotEmpty(set);
            byte[] Set(World x, IReadOnlyList<Actor> s, bool gen)
            {
                lock (CodecSwitch)
                {
                    bool g = Snapshot.UseGeneratedCodecs, c = Snapshot.UseCompiledCodecs;
                    try { Snapshot.UseGeneratedCodecs = gen; Snapshot.UseCompiledCodecs = false; return Snapshot.SaveActorSet(x, s); }
                    finally { Snapshot.UseGeneratedCodecs = g; Snapshot.UseCompiledCodecs = c; }
                }
            }
            var refl = Set(w, set, false);
            Assert.Equal(refl, Set(w, set, true));
            Assert.Equal(refl, Set(w, set, true));   // the reused writer starts clean
            var mirror = Load(map, 2, 0);
            var restored = new List<Actor>();
            Snapshot.RestoreActorSet(mirror, refl, true, restored);
            Assert.Equal(refl, Set(mirror, restored, false));
            _o.WriteLine($"{map}: prediction set of {set.Count} actors, {refl.Length} B");
        }
    }

    [SkippableFact]
    public void Hp2AndHp3WorldsWithGeneratedEngineCodecs()
    {
        // HP2/HP3 classes have no generated codecs; their HP.Sim base classes' generated parts are not used for them,
        // but the HP.Sim classes they place (LevelInfo, brushes, ...) are.
        var r = H24TransitionTests.Leg("Grandstaircase_hub", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020" }, 0, 60, null, players: 2);
        var fresh = H24TransitionTests.Leg("Grandstaircase_hub", new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020" }, 0, 1, null, players: 2);
        AssertSameBytes(r.World, fresh.World, "Grandstaircase_hub", _o);
    }
}

/// <summary>The C# generator of SnapshotCodecs.g.cs (see SnapshotCodecGenTests).</summary>
public static class SnapshotCodecGenerator
{
    public static bool HasGenerated(Type t) => Snapshot.HasGeneratedCodec(t);

    /// <summary>One segment per actor class of <paramref name="asm"/> that declares serialised fields.</summary>
    public static string Generate(Assembly asm, string ns, string className, out string stats)
    {
        var types = asm.GetTypes()
            .Where(t => t.IsClass && !t.ContainsGenericParameters && typeof(Actor).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
        var sb = new StringBuilder();
        sb.Append("// <auto-generated>\n");
        sb.Append("//   PERF round 4: snapshot codecs generated by HP.Sim.Tests SnapshotCodecGenTests (HP_REGEN_SNAPSHOT_CODECS=1).\n");
        sb.Append("//   Do not edit. Per actor class: the fields it declares, in Snapshot.Layout order, with the compiled codec's encoding\n");
        sb.Append("//   (W_/R_), the same fields one by one (FW_/FR_) and their keys (K_); Snapshot.RegisterGeneratedSegment puts a class's\n");
        sb.Append("//   codec together from its run-time field list (see SnapshotGenerated.cs).\n");
        sb.Append("// </auto-generated>\n");
        sb.Append("#pragma warning disable CS0618, CS0612, CS0108\n");
        sb.Append("using System;\nusing System.Reflection;\nusing A = global::HP.Sim.Engine.Actor;\nusing SW = global::HP.Sim.Snapshot.SnapWriter;\nusing SR = global::HP.Sim.Snapshot.SnapReader;\n");
        sb.Append($"namespace {ns}\n{{\n");
        sb.Append($"    public static class {className}\n    {{\n");
        sb.Append("        const BindingFlags Own = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;\n");
        sb.Append("        static bool _registered;\n\n");
        var reg = new StringBuilder();
        int classes = 0, fieldsDirect = 0, fieldsGeneric = 0, fieldsReflect = 0, fi = 0;
        var names = new HashSet<string>();
        foreach (var t in types)
        {
            string? cs = CsName(t, asm);
            if (cs == null) continue;
            FieldInfo[] own;
            try { own = Snapshot.DeclaredLayoutFields(t); } catch (NotSupportedException) { continue; }
            if (own.Length == 0) continue;
            string id = Id(t);
            if (!names.Add(id)) throw new InvalidOperationException("duplicate codec name " + id);
            var w = new StringBuilder();
            var r = new StringBuilder();
            var fw = new StringBuilder();
            var fr = new StringBuilder();
            var keys = new StringBuilder();
            w.Append($"            var self = ({cs})a;\n");
            r.Append($"            var self = ({cs})a;\n");
            foreach (var f in own)
            {
                var ft = f.FieldType;
                string? ftn = CsName(ft, asm);
                bool access = (f.IsPublic || f.IsAssembly || f.IsFamilyOrAssembly) && ftn != null;
                var w1 = new StringBuilder();
                var r1 = new StringBuilder();
                if (!access)
                {
                    string fn = $"F{fi++}";
                    sb.Append($"        static readonly FieldInfo {fn} = typeof({cs}).GetField(\"{f.Name}\", Own);\n");
                    w1.Append($"            w.Value({fn}.FieldType, {fn}.GetValue(a));\n");
                    r1.Append($"            {fn}.SetValue(a, r.Value({fn}.FieldType));\n");
                    fieldsReflect++;
                }
                else if (EmitDirect(ft, ftn!, "self.@" + f.Name, asm, w1, r1)) fieldsDirect++;
                else
                {
                    w1.Append($"            w.Value(typeof({ftn}), self.@{f.Name});\n");
                    r1.Append($"            self.@{f.Name} = ({ftn})r.Value(typeof({ftn}));\n");
                    fieldsGeneric++;
                }
                w.Append(w1); r.Append(r1);
                fw.Append($"            (a, w) => {{ var self = ({cs})a;\n{w1}            }},\n");
                fr.Append($"            (a, r) => {{ var self = ({cs})a;\n{r1}            }},\n");
                keys.Append($"            \"{Snapshot.FieldKey(f)}\",\n");
            }
            sb.Append($"        // {t.FullName}: the fields it declares.\n");
            sb.Append($"        static void W_{id}(A a, SW w)\n        {{\n{w}        }}\n");
            sb.Append($"        static void R_{id}(A a, SR r)\n        {{\n{r}        }}\n");
            sb.Append($"        static readonly string[] K_{id} =\n        {{\n{keys}        }};\n");
            sb.Append($"        static readonly Action<A, SW>[] FW_{id} =\n        {{\n{fw}        }};\n");
            sb.Append($"        static readonly Action<A, SR>[] FR_{id} =\n        {{\n{fr}        }};\n\n");
            reg.Append($"            global::HP.Sim.Snapshot.RegisterGeneratedSegment(typeof({cs}), K_{id}, W_{id}, R_{id}, FW_{id}, FR_{id});\n");
            classes++;
        }
        sb.Append("        /// <summary>Registers the segments (idempotent).</summary>\n");
        sb.Append("        public static void Register()\n        {\n            if (_registered) return;\n            _registered = true;\n");
        sb.Append(reg);
        sb.Append("        }\n    }\n}\n");
        stats = $"{classes} classes with own fields, fields {fieldsDirect} direct, {fieldsGeneric} generic, {fieldsReflect} by reflection";
        return sb.ToString();
    }

    static readonly Dictionary<Type, (string w, string r)> Direct = new()
    {
        [typeof(float)] = ("F32", "F32"), [typeof(int)] = ("I32", "I32"), [typeof(bool)] = ("Bool", "Bool"), [typeof(byte)] = ("U8", "U8"),
        [typeof(Name)] = ("NameV", "NameV"), [typeof(ObjRef)] = ("ObjRefV", "ObjRefV"), [typeof(Vector)] = ("Vec", "Vec"),
        [typeof(Rotator)] = ("Rot", "Rot"), [typeof(string)] = ("Str", "Str"), [typeof(long)] = ("I64", "I64"),
        [typeof(double)] = ("F64", "F64"), [typeof(uint)] = ("U32", "U32"), [typeof(Type)] = ("TypeRef", "TypeRef"),
    };

    // Element types WriteValue/ReadValue code directly inside arrays (Snapshot.WriteValue's switch).
    static readonly Dictionary<Type, (string w, string r)> ArrayElem = new()
    {
        [typeof(float)] = ("F32", "F32"), [typeof(int)] = ("I32", "I32"), [typeof(byte)] = ("U8", "U8"), [typeof(bool)] = ("Bool", "Bool"),
        [typeof(Name)] = ("NameV", "NameV"), [typeof(ObjRef)] = ("ObjRefV", "ObjRefV"), [typeof(Vector)] = ("Vec", "Vec"),
        [typeof(Rotator)] = ("Rot", "Rot"), [typeof(string)] = ("Str", "Str"),
    };

    /// <summary>Mirror of Snapshot.Codec.Compile for a direct field; plus arrays/lists of direct elements written
    /// exactly as WriteValue/ReadValue do. False: the generic Value path.</summary>
    static bool EmitDirect(Type ft, string ftn, string e, Assembly asm, StringBuilder w, StringBuilder r, int depth = 0)
    {
        // Structs: WriteValue writes each Layout.StructFields field through WriteValue; ReadValue boxes a new T() and
        // sets each field. Inlined when every field can be inlined, else the generic path for the whole struct.
        if (ft.IsValueType && !ft.IsEnum && !ft.IsPrimitive && !Direct.ContainsKey(ft) && depth < 4)
        {
            var sw = new StringBuilder();
            var sr = new StringBuilder();
            string v = "s" + depth;
            foreach (var f in Snapshot.Layout.StructFields(ft))
            {
                string? fn = CsName(f.FieldType, asm);
                if (fn == null || !(f.IsPublic || ((f.IsAssembly || f.IsFamilyOrAssembly) && f.DeclaringType!.Assembly == asm))) return false;
                if (!EmitDirect(f.FieldType, fn, v + ".@" + f.Name, asm, sw, sr, depth + 1)) return false;
            }
            w.Append($"            {{ var {v} = {e};\n{sw}            }}\n");
            r.Append($"            {{ var {v} = new {ftn}();\n{sr}            {e} = {v}; }}\n");
            return true;
        }
        var enc = ft.IsEnum ? Enum.GetUnderlyingType(ft) : ft;
        if (typeof(Actor).IsAssignableFrom(enc))
        {
            w.Append($"            w.ActorRef({e});\n");
            r.Append(ft == typeof(Actor) ? $"            {e} = r.ActorRef();\n" : $"            {e} = ({ftn})r.ActorRef();\n");
            return true;
        }
        if (Direct.TryGetValue(enc, out var m) && (!ft.IsEnum || enc == typeof(byte) || enc == typeof(int)))
        {
            string encn = enc == typeof(byte) ? "byte" : "int";
            w.Append(ft.IsEnum ? $"            w.{m.w}(({encn}){e});\n" : $"            w.{m.w}({e});\n");
            r.Append(ft.IsEnum ? $"            {e} = ({ftn})r.{m.r}();\n" : $"            {e} = r.{m.r}();\n");
            return true;
        }
        // Arrays: WriteValue writes -1 for null, else the length and each element (Actor arrays by reference).
        if (ft.IsArray && ft.GetArrayRank() == 1 && !ft.GetElementType()!.IsEnum)
        {
            var et = ft.GetElementType()!;
            string? etn = CsName(et, asm);
            if (etn == null) return false;
            bool actorEl = typeof(Actor).IsAssignableFrom(et);
            if (!actorEl && !ArrayElem.ContainsKey(et)) return false;
            string wr = actorEl ? "ActorRef" : ArrayElem[et].w;
            string rd = actorEl ? (et == typeof(Actor) ? "r.ActorRef()" : $"({etn})r.ActorRef()") : $"r.{ArrayElem[et].r}()";
            w.Append($"            {{ var v = {e}; if (v == null) w.I32(-1); else {{ w.I32(v.Length); for (int i = 0; i < v.Length; i++) w.{wr}(v[i]); }} }}\n");
            r.Append($"            {{ int n = r.I32(); if (n < 0) {e} = null; else {{ var v = new {etn}[n]; for (int i = 0; i < n; i++) v[i] = {rd}; {e} = v; }} }}\n");
            return true;
        }
        // List<T>: -1 for null, else the count and each element through WriteValue (direct element types only here).
        if (ft.IsGenericType && ft.GetGenericTypeDefinition() == typeof(List<>))
        {
            var et = ft.GetGenericArguments()[0];
            string? etn = CsName(et, asm);
            if (etn == null || et.IsEnum) return false;
            bool actorEl = typeof(Actor).IsAssignableFrom(et);
            if (!actorEl && !Direct.ContainsKey(et)) return false;
            string wr = actorEl ? "ActorRef" : Direct[et].w;
            string rd = actorEl ? (et == typeof(Actor) ? "r.ActorRef()" : $"({etn})r.ActorRef()") : $"r.{Direct[et].r}()";
            w.Append($"            {{ var v = {e}; if (v == null) w.I32(-1); else {{ w.I32(v.Count); for (int i = 0; i < v.Count; i++) w.{wr}(v[i]); }} }}\n");
            r.Append($"            {{ int n = r.I32(); if (n < 0) {e} = null; else {{ var v = new {ftn}(); for (int i = 0; i < n; i++) v.Add({rd}); {e} = v; }} }}\n");
            return true;
        }
        return false;
    }

    static string Id(Type t) => t.FullName!.Replace('.', '_').Replace('+', '_').Replace('`', '_');

    static bool Nameable(Type t, Assembly from) => CsName(t, from) != null;

    /// <summary>C# name of <paramref name="t"/> usable from code in <paramref name="from"/>, or null.</summary>
    static string? CsName(Type t, Assembly from)
    {
        if (t.IsArray)
        {
            var en = CsName(t.GetElementType()!, from);
            return en == null ? null : en + "[" + new string(',', t.GetArrayRank() - 1) + "]";
        }
        if (t.IsPointer || t.IsByRef || t.IsGenericParameter) return null;
        // Accessibility of the type and its declaring chain from `from`.
        for (var c = t; c != null; c = c.IsNested ? c.DeclaringType : null)
        {
            bool vis = c.IsNested
                ? c.IsNestedPublic || ((c.IsNestedAssembly || c.IsNestedFamORAssem) && c.Assembly == from)
                : c.IsPublic || (c.IsNotPublic && c.Assembly == from);
            if (!vis) return null;
            if (c.IsNested && c.DeclaringType!.IsGenericType) return null;
        }
        string baseName = t.IsNested ? CsName(t.DeclaringType!, from) + "." + Strip(t.Name) : "global::" + (t.Namespace == null ? "" : t.Namespace + ".") + Strip(t.Name);
        if (t.IsNested && CsName(t.DeclaringType!, from) == null) return null;
        if (!t.IsGenericType) return baseName;
        var args = t.GetGenericArguments().Select(a => CsName(a, from)).ToArray();
        if (args.Any(a => a == null)) return null;
        return baseName + "<" + string.Join(", ", args) + ">";
    }

    static string Strip(string n) { int i = n.IndexOf('`'); return i < 0 ? n : n.Substring(0, i); }
}
