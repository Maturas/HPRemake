using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Scaffold
{
    /// <summary>
    /// ClassRegistry (original HP1 packages) → C# skeletons following docs/specs/sim-core.md. Emits, per class:
    /// consts, enums, structs, fields, a defaults constructor citing <c>Package.Class.default.Prop</c>, function stubs
    /// (state-dispatched where any state overrides them), and nested state classes. Only names, types, default values
    /// and citations are emitted — never UnrealScript statements or comments. Members already declared in
    /// hand-ported partial files (<see cref="PortedIndex"/>) are left out. Output is deterministic.
    /// See docs/specs/scaffold.md.
    /// </summary>
    public sealed class Generator
    {
        /// <summary>The 19 KnowWonder packages (docs/analysis/HP1.md §1).</summary>
        public static readonly string[] GamePackages =
        {
            "HPBase", "HarryPotter", "HPMenu", "HPDialog", "HPPuzzle", "HPModels", "HProps", "DProps", "HPParticle",
            "HPSounds", "Tut1", "Tut2", "Tut3", "Hog1", "Hog2", "Hub2", "Hub3", "Hub4", "Hub5",
        };

        /// <summary>HP2 game packages (docs/analysis/HP2.md §2: every class in these is KnowWonder's).</summary>
        public static readonly string[] Hp2GamePackages = { "hgame", "HPParticle", "HProps", "HPModels", "HPSounds" };

        /// <summary>HP3 game packages (docs/analysis/HP3.md §4.3: KnowWonder HGame/kwGame, plus the script packages its maps
        /// place classes from: Epic GamePlay, AmbientCreatures, Decorations). GUI/UWindow/UDebugMenu are stand-ins.</summary>
        public static readonly string[] Hp3GamePackages = { "HGame", "kwGame", "GamePlay", "AmbientCreatures", "Decorations" };

        /// <summary>Root namespace of the output ("HP.Game.HP1" / "HP.Game.HP2").</summary>
        public string RootNs { get; }
        readonly string _gameTag;   // "HP1" / "HP2"
        string Unported => "global::" + RootNs + ".Unported.Call";
        const string NonSnap = "[global::HP.Sim.NonSnapshot] ";


        static readonly HashSet<string> CsKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
            "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
            "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
            "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override",
            "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
            "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof",
            "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
        };

        static readonly HashSet<string> ObjectMembers = new HashSet<string>(StringComparer.Ordinal)
        { "ToString", "Equals", "GetHashCode", "GetType", "Finalize", "MemberwiseClone", "ReferenceEquals" };

        readonly ClassRegistry _reg;
        readonly PortedIndex _ported;
        readonly SimModel _sim;
        readonly HashSet<string> _gamePkgs;
        readonly Dictionary<ScriptClass, GenClass> _gen = new Dictionary<ScriptClass, GenClass>();
        readonly List<GenClass> _order = new List<GenClass>();
        readonly Dictionary<string, ScriptClass> _enumOwner = new Dictionary<string, ScriptClass>(StringComparer.OrdinalIgnoreCase);
        readonly SortedDictionary<string, ContainerTypes> _containers = new SortedDictionary<string, ContainerTypes>(StringComparer.Ordinal);

        public GeneratorStats Stats { get; } = new GeneratorStats();

        public Generator(ClassRegistry reg, PortedIndex ported, SimModel sim) : this(reg, ported, sim, GameId.HP1) { }

        /// <summary>Generator for HP1 (HP.Game.HP1, <see cref="GamePackages"/>) or HP2 (HP.Game.HP2, <see cref="Hp2GamePackages"/>).</summary>
        public Generator(ClassRegistry reg, PortedIndex ported, SimModel sim, GameId game)
        {
            _gameTag = game == GameId.HP3 ? "HP3" : game == GameId.HP2 ? "HP2" : "HP1";
            RootNs = "HP.Game." + _gameTag;
            _gamePkgs = new HashSet<string>(game == GameId.HP3 ? Hp3GamePackages : game == GameId.HP2 ? Hp2GamePackages : GamePackages, StringComparer.OrdinalIgnoreCase);
            _reg = reg;
            _ported = ported ?? PortedIndex.Empty;
            _sim = sim.ForGame(game);   // H2.1: HP1 does not see HP.Sim's [KwV79] members
            foreach (var c in reg.Classes)
                foreach (var e in c.Enums)
                    if (!_enumOwner.ContainsKey(e.Name)) _enumOwner[e.Name] = c;
        }

        // ============================================================================================
        // Model

        sealed class GenClass
        {
            public ScriptClass S;
            public string Pkg, CsName, Ns;
            public bool IsGame, IsActor;
            public GenClass Parent;            // generated parent, or null
            public Type SimBase;               // HP.Sim base type when Parent == null and IsActor
            public readonly List<GenClass> Children = new List<GenClass>();
            public List<UFunction> Functions = new List<UFunction>();
            public List<StateInfo> States = new List<StateInfo>();
            public List<UConst> Consts = new List<UConst>();
            public List<ScriptStruct> Structs = new List<ScriptStruct>();
            public List<UEnum> Enums = new List<UEnum>();
            public HashSet<string> StateMentions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> SubtreeStateMentions;
            // Resolved
            public readonly Dictionary<string, FnDecl> Roots = new Dictionary<string, FnDecl>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> MemberNames = new HashSet<string>(StringComparer.Ordinal);   // C# names declared here
            public readonly HashSet<string> NestedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> FieldCs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // script → C# field
            public readonly Dictionary<string, PropertyDecl> FieldDecl = new Dictionary<string, PropertyDecl>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, string> StateCs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string OwnStateBase;        // fq name of own [StateBase], or null
            public string Fq => "global::" + Ns + "." + CsName;
            public string Plain => Ns + "." + CsName;
        }

        sealed class StateInfo
        {
            public UState S;
            public string Name, ExtendsName, ExtendsPath;
            public bool Auto, HasCode;
            public List<UFunction> Defined = new List<UFunction>();
            public List<string> Ignored = new List<string>();     // function names ignored (non-Defined children + probe mask)
        }

        enum FnKind { Dispatched, Plain, Static }

        sealed class Param
        {
            public string Type, Name;
            public bool IsRef, Optional;
        }

        sealed class FnSig
        {
            public string Ret = "void";
            public List<Param> Params = new List<Param>();
            public bool IsVoid => Ret == "void";
        }

        sealed class FnDecl
        {
            public string ScriptName, CsName, GlobalName, StateSelf, StateBase, Citation;
            public FnKind Kind;
            public FnSig Sig;
            public bool FromSim;
            public bool StateDispatchable => Kind == FnKind.Dispatched;
        }

        sealed class ContainerTypes
        {
            public ScriptClass Owner;
            public string Ns, Name;
            public readonly SortedSet<string> Structs = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly SortedSet<string> Enums = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        // ============================================================================================
        // Class kinds

        bool IsSimClass(ScriptClass c) =>
            string.Equals(c.Package.Name, "Engine", StringComparison.OrdinalIgnoreCase) && _sim.EngineClass(c.Name) != null;

        static bool IsContent(ScriptClass c)
        {
            if (c.IsA("Actor")) return false;
            return c.IsA("Bitmap") || c.IsA("Palette") || c.IsA("Gesture") || c.IsA("SoundContainer");
        }

        bool IsGenerated(ScriptClass c) => !IsSimClass(c) && !IsContent(c);

        // ============================================================================================
        // Entry

        /// <summary>Generates every file. Key = path relative to the output folder ('/' separators).</summary>
        public SortedDictionary<string, string> Generate()
        {
            CollectClasses();
            foreach (var g in _order) BuildMembers(g);
            ComputeSubtrees();
            var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var g in _order) ResolveRoots(g);
            foreach (var g in _order) files[g.Pkg + "/" + g.CsName + ".g.cs"] = EmitClass(g);
            // Containers for enums/structs declared in HP.Sim-ported or content classes (closure: emitting registers more).
            var done = new HashSet<string>(StringComparer.Ordinal);
            while (true)
            {
                var pending = _containers.Values.Where(c => !done.Contains(c.Ns + "." + c.Name + ":" + c.Structs.Count + ":" + c.Enums.Count)).ToList();
                if (pending.Count == 0) break;
                foreach (var c in pending)
                {
                    // Key from the counts before emitting: emitting a struct may register more types in this container
                    // (HP3 Engine.Info.ServerResponseLine → KeyValuePair), which then need another pass.
                    string key = c.Ns + "." + c.Name + ":" + c.Structs.Count + ":" + c.Enums.Count;
                    string text = EmitContainer(c);
                    done.Add(key);
                    files[c.Ns.Substring(RootNs.Length + 1).Replace('.', '/') + "/" + c.Name + ".g.cs"] = text;
                }
            }
            Stats.Files = files.Count;
            return files;
        }

        void CollectClasses()
        {
            var want = new HashSet<ScriptClass>();
            var queue = new Queue<ScriptClass>();
            void Touch(ScriptClass c)
            {
                if (c == null || !IsGenerated(c) || want.Contains(c)) return;
                want.Add(c);
                queue.Enqueue(c);
            }
            foreach (var c in _reg.Classes)
                if (_gamePkgs.Contains(c.Package.Name)) Touch(c);
            while (queue.Count > 0)
            {
                var c = queue.Dequeue();
                Touch(c.Super);
                foreach (var p in c.Properties) TouchDecl(p, Touch, 0);
                foreach (var s in c.Structs.Values) foreach (var f in s.AllFields()) TouchDecl(f, Touch, 0);
                foreach (var f in ChildrenSafe(c.Object).OfType<UFunction>()) foreach (var p in Params(f)) TouchDecl(p, Touch, 0);
                foreach (var st in ChildrenSafe(c.Object).OfType<UState>().Where(x => !(x is UClass)))
                    foreach (var f in ChildrenSafe(st).OfType<UFunction>()) foreach (var p in Params(f)) TouchDecl(p, Touch, 0);
            }
            // Also touch the struct owners' needed classes via struct fields declared in Sim/content classes.
            foreach (var c in want.OrderBy(x => x.Package.Name, StringComparer.Ordinal).ThenBy(x => x.Name, StringComparer.Ordinal))
            {
                var g = new GenClass
                {
                    S = c, Pkg = c.Package.Name, IsGame = _gamePkgs.Contains(c.Package.Name), IsActor = c.IsA("Actor"),
                    CsName = SafeIdent(c.Name), Ns = RootNs + "." + SafeIdent(c.Package.Name),
                };
                _gen[c] = g;
            }
            foreach (var g in _gen.Values)
            {
                var sup = g.S.Super;
                if (sup != null && _gen.TryGetValue(sup, out var pg)) { g.Parent = pg; pg.Children.Add(g); }
                else if (g.IsActor)
                {
                    for (var c = sup; c != null; c = c.Super)
                        if (IsSimClass(c)) { g.SimBase = _sim.EngineClass(c.Name); break; }
                    g.SimBase ??= _sim.ActorType;
                }
            }
            // Topological order: depth first, then package, then name.
            int Depth(GenClass g) { int d = 0; for (var p = g.Parent; p != null; p = p.Parent) d++; return d; }
            _order.AddRange(_gen.Values.OrderBy(Depth).ThenBy(g => g.Pkg, StringComparer.Ordinal).ThenBy(g => g.S.Name, StringComparer.Ordinal));
            Stats.GameClasses = _order.Count(g => g.IsGame);
            Stats.StandIns = _order.Count(g => !g.IsGame);
        }

        void TouchDecl(PropertyDecl d, Action<ScriptClass> touch, int depth)
        {
            if (d == null || depth > 8) return;
            switch (d.Kind)
            {
                case PropertyKind.Object:
                    if (d.ClassName != null) touch(_reg.FindClass(d.ClassName));
                    break;
                case PropertyKind.Class:
                    break;
                case PropertyKind.Struct:
                    if (d.Struct != null) foreach (var f in d.Struct.AllFields()) TouchDecl(f, touch, depth + 1);
                    break;
                case PropertyKind.Array:
                case PropertyKind.FixedArray:
                    TouchDecl(d.Inner, touch, depth + 1);
                    break;
            }
        }

        IEnumerable<UField> ChildrenSafe(UStruct s, bool reverse = true)
        {
            var list = new List<UField>();
            try { foreach (var f in _reg.ChildrenOf(s)) list.Add(f); }
            catch (UFormatException) { }
            if (reverse) list.Reverse(); // UE1 links class/state children newest first: reverse to source order
            return list;
        }

        IEnumerable<PropertyDecl> Params(UFunction f)
        {
            foreach (var p in ChildrenSafe(f, false).OfType<UProperty>())
                if ((p.PropertyFlags & PropertyFlagBits.Parm) != 0) yield return Decl(p, f);
        }

        readonly Dictionary<UProperty, PropertyDecl> _paramDecls = new Dictionary<UProperty, PropertyDecl>();

        static readonly System.Reflection.MethodInfo RegistryDecl =
            typeof(ClassRegistry).GetMethod("Decl", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        /// <summary>
        /// Declaration view of a function parameter. ClassRegistry resolves class/struct members publicly; its private
        /// Decl() resolves any UProperty the same way (a public API is requested, docs/specs/scaffold.md).
        /// </summary>
        PropertyDecl Decl(UProperty p, UStruct owner)
        {
            if (_paramDecls.TryGetValue(p, out var d)) return d;
            d = (PropertyDecl)RegistryDecl.Invoke(_reg, new object[] { p, null, owner.Name });
            _paramDecls[p] = d;
            return d;
        }


        // ============================================================================================
        // Members per class

        void BuildMembers(GenClass g)
        {
            foreach (var f in ChildrenSafe(g.S.Object))
            {
                switch (f)
                {
                    case UFunction fn:
                        if (fn.IsOperator) continue;
                        g.Functions.Add(fn);
                        break;
                    case UClass _:
                        break;
                    case UState st:
                        g.States.Add(BuildState(g, st));
                        break;
                    case UConst k:
                        g.Consts.Add(k);
                        break;
                }
            }
            // Enums and structs by Outer (ClassRegistry), in export order: not every one is linked into Children.
            g.Enums.AddRange(g.S.Enums);
            g.Structs.AddRange(g.S.Structs.Values.OrderBy(s => s.Export.Index));
            foreach (var st in g.States)
            {
                foreach (var f in st.Defined) g.StateMentions.Add(f.Name);
                foreach (var n in st.Ignored) g.StateMentions.Add(n);
            }
        }

        StateInfo BuildState(GenClass g, UState st)
        {
            var si = new StateInfo { S = st, Name = st.Name, Auto = (st.StateFlags & StateFlagBits.Auto) != 0, HasCode = st.LabelTableOffset != 0xffff };
            if (st.SuperField != 0)
            {
                string sn = st.Package.ObjectName(st.SuperField);
                if (!string.Equals(sn, st.Name, StringComparison.OrdinalIgnoreCase))
                {
                    si.ExtendsName = sn;
                    si.ExtendsPath = st.Package.ObjectPath(st.SuperField);
                }
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in ChildrenSafe(st).OfType<UFunction>())
            {
                if (f.IsOperator) continue;
                seen.Add(f.Name);
                if ((f.FunctionFlags & FunctionFlagBits.Defined) != 0) si.Defined.Add(f);
                else si.Ignored.Add(f.Name);
            }
            var probes = global::Unreal.Formats.Script.ProbeNames.ForVersion(st.Package.Version);
            for (int bit = 0; bit < probes.Length; bit++)
            {
                if ((st.IgnoreMask & (1UL << bit)) != 0) continue;
                string n = probes[bit];
                if (n.StartsWith("Probe", StringComparison.Ordinal) || seen.Contains(n)) continue;
                seen.Add(n);
                si.Ignored.Add(n);
            }
            return si;
        }

        void ComputeSubtrees()
        {
            for (int i = _order.Count - 1; i >= 0; i--)
            {
                var g = _order[i];
                var set = new HashSet<string>(g.StateMentions, StringComparer.OrdinalIgnoreCase);
                foreach (var c in g.Children) set.UnionWith(c.SubtreeStateMentions);
                g.SubtreeStateMentions = set;
            }
        }

        // ============================================================================================
        // Function resolution

        FnDecl Lookup(GenClass g, string name)
        {
            for (var p = g.Parent; p != null; p = p.Parent)
                if (p.Roots.TryGetValue(name, out var d)) return d;
            var simT = SimRoot(g);
            return simT == null ? null : SimLookup(simT, name);
        }

        Type SimRoot(GenClass g)
        {
            var top = g;
            while (top.Parent != null) top = top.Parent;
            return top.SimBase;
        }

        readonly Dictionary<(Type, string), FnDecl> _simCache = new Dictionary<(Type, string), FnDecl>();

        /// <summary>A function HP.Sim declares for <paramref name="t"/>: Global_F (+ state-base F), plain virtual F, or a non-virtual member.</summary>
        FnDecl SimLookup(Type t, string name)
        {
            if (_simCache.TryGetValue((t, name), out var cached)) return cached;
            FnDecl d = null;
            var glob = _sim.FindMethod(t, "Global_" + name);
            if (glob != null && glob.IsVirtual && !glob.IsFinal)
            {
                d = new FnDecl { ScriptName = name, CsName = glob.Name.Substring(7), GlobalName = glob.Name, FromSim = true, Sig = SigOf(glob, 0) };
                var sb = _sim.StateBaseOf(t);
                var sm = sb == null ? null : _sim.FindMethod(sb, d.CsName, false);
                if (sm != null && sm.IsVirtual && sm.GetParameters().Length == d.Sig.Params.Count + 1)
                {
                    d.Kind = FnKind.Dispatched;
                    d.StateSelf = SimModel.CsName(sm.GetParameters()[0].ParameterType);
                    d.StateBase = SimModel.CsName(sm.DeclaringType);
                }
                else d.Kind = FnKind.Plain;
            }
            else
            {
                var m = _sim.FindMethod(t, name);
                if (m != null && m.IsVirtual && !m.IsFinal && !m.IsStatic)
                    d = new FnDecl { ScriptName = name, CsName = m.Name, GlobalName = m.Name, Kind = FnKind.Plain, FromSim = true, Sig = SigOf(m, 0) };
                else if (_sim.HasMember(t, name, true))
                    d = new FnDecl { ScriptName = name, CsName = null, FromSim = true, Kind = FnKind.Static }; // marker: non-virtual member, hide with 'new'
            }
            _simCache[(t, name)] = d;
            return d;
        }

        static FnSig SigOf(System.Reflection.MethodInfo m, int skip)
        {
            var s = new FnSig { Ret = SimModel.CsName(m.ReturnType) };
            foreach (var p in m.GetParameters().Skip(skip))
                s.Params.Add(new Param { Type = SimModel.CsName(p.ParameterType), Name = SafeIdent(p.Name), IsRef = p.ParameterType.IsByRef });
            return s;
        }

        FnSig ScriptSig(UFunction f, GenClass owner)
        {
            var s = new FnSig();
            foreach (var p in Params(f))
            {
                string t = CsType(p, out _);
                if (p.ArrayDim > 1) t += "[]";
                if ((p.Flags & PropertyFlagBits.ReturnParm) != 0) { s.Ret = t; continue; }
                string n = SafeIdent(p.Name);
                if (n == "self") n = "self_";
                s.Params.Add(new Param
                {
                    Type = t, Name = n, IsRef = (p.Flags & PropertyFlagBits.OutParm) != 0,
                    Optional = (p.Flags & PropertyFlagBits.OptionalParm) != 0,
                });
            }
            return s;
        }

        bool InheritedHas(GenClass g, string csName)
        {
            for (var p = g.Parent; p != null; p = p.Parent)
                if (p.MemberNames.Contains(csName) || p.NestedNames.Contains(csName)) return true;
            var t = SimRoot(g);
            return t != null && _sim.HasMember(t, csName);
        }

        void ResolveRoots(GenClass g)
        {
            // Reserve field names first (fields keep their script names: the level loader maps by name).
            g.MemberNames.Add(g.CsName);
            foreach (var p in g.S.Properties)
            {
                string n = SafeIdent(p.Name);
                if (n == g.CsName || ObjectMembers.Contains(n)) n += "_";
                g.FieldCs[p.Name] = n;
                g.FieldDecl[p.Name] = p;
                g.MemberNames.Add(n);
            }
            foreach (var k in g.Consts) g.MemberNames.Add(Unique(g, SafeIdent(k.Name)));

            // Every function name this class mentions (global, state, ignores).
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in g.Functions) if (seen.Add(f.Name)) names.Add(f.Name);
            foreach (var st in g.States)
            {
                foreach (var f in st.Defined) if (seen.Add(f.Name)) names.Add(f.Name);
                foreach (var n in st.Ignored) if (seen.Add(n)) names.Add(n);
            }
            foreach (var name in names)
            {
                var found = Lookup(g, name);
                if (found != null && found.CsName != null) continue; // overrides an existing declaration
                var src = g.Functions.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
                          ?? g.States.SelectMany(s => s.Defined).FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
                if (src == null)
                {
                    // Only ignored here: take the signature from the original declaration up the script chain
                    // (e.g. Engine.Pawn.Died, not ported to HP.Sim yet).
                    if (!g.IsActor) continue;
                    var orig = FindScriptFunction(g.S.Super, name, out var origCite);
                    var d0 = new FnDecl
                    {
                        ScriptName = name, Kind = FnKind.Dispatched, Sig = orig != null ? ScriptSig(orig, g) : new FnSig(),
                        Citation = origCite ?? "(probe " + name + ")",
                    };
                    NameRoot(g, d0, found != null);
                    continue;
                }
                bool isStatic = (src.FunctionFlags & FunctionFlagBits.Static) != 0;
                var d = new FnDecl
                {
                    ScriptName = name, Sig = ScriptSig(src, g),
                    Kind = isStatic ? FnKind.Static : (g.IsActor && g.SubtreeStateMentions.Contains(name) ? FnKind.Dispatched : FnKind.Plain),
                    Citation = g.Pkg + "." + g.S.Name + "." + name,
                };
                NameRoot(g, d, found != null);
            }
        }

        /// <summary>First declaration of a function up the script class chain (global, then in any state).</summary>
        UFunction FindScriptFunction(ScriptClass c, string name, out string cite)
        {
            cite = null;
            for (var x = c; x != null; x = x.Super)
            {
                foreach (var f in ChildrenSafe(x.Object))
                {
                    if (f is UFunction fn && string.Equals(fn.Name, name, StringComparison.OrdinalIgnoreCase))
                    { cite = x.Package.Name + "." + x.Name + "." + fn.Name; return fn; }
                }
                foreach (var st in ChildrenSafe(x.Object).OfType<UState>().Where(s => !(s is UClass)))
                    foreach (var fn in ChildrenSafe(st).OfType<UFunction>())
                        if (string.Equals(fn.Name, name, StringComparison.OrdinalIgnoreCase) && (fn.FunctionFlags & FunctionFlagBits.Defined) != 0)
                        { cite = x.Package.Name + "." + x.Name + "." + st.Name + "." + fn.Name; return fn; }
            }
            return null;
        }

        void NameRoot(GenClass g, FnDecl d, bool hidesSim)
        {
            string cs = SafeIdent(d.ScriptName);
            if (ObjectMembers.Contains(cs)) cs += "_";
            while (g.MemberNames.Contains(cs) || (d.Kind == FnKind.Dispatched && g.MemberNames.Contains("Global_" + cs))) cs += "_";
            d.CsName = cs;
            d.GlobalName = d.Kind == FnKind.Dispatched ? "Global_" + cs : cs;
            if (d.Kind == FnKind.Dispatched)
            {
                if (g.OwnStateBase == null)
                {
                    string sbName = Unique(g, g.CsName + "State");
                    g.NestedNames.Add(sbName);
                    g.OwnStateBase = g.Fq + "." + sbName;
                }
                d.StateBase = g.OwnStateBase;
                d.StateSelf = g.Fq;
            }
            g.MemberNames.Add(cs);
            if (d.Kind == FnKind.Dispatched) g.MemberNames.Add(d.GlobalName);
            g.Roots[d.ScriptName] = d;
            Stats.FunctionRoots++;
        }

        string Unique(GenClass g, string n)
        {
            while (g.MemberNames.Contains(n) || g.NestedNames.Contains(n)) n += "_";
            return n;
        }

        string StateBaseFor(GenClass g)
        {
            for (var p = g; p != null; p = p.Parent) if (p.OwnStateBase != null) return p.OwnStateBase;
            var t = SimRoot(g);
            var sb = t == null ? null : _sim.StateBaseOf(t);
            return sb == null ? null : SimModel.CsName(sb);
        }

        // ============================================================================================
        // Type mapping

        string ClassFq(ScriptClass c)
        {
            if (c == null) return "global::HP.Sim.ObjRef";
            if (IsSimClass(c)) return SimModel.CsName(_sim.EngineClass(c.Name));
            if (_gen.TryGetValue(c, out var g)) return g.Fq;
            return "global::HP.Sim.ObjRef";
        }

        /// <summary>C# type of a declaration (element type for static arrays). nonSnapshot: not storable in snapshots.</summary>
        string CsType(PropertyDecl d, out bool nonSnapshot)
        {
            nonSnapshot = false;
            switch (d.Kind)
            {
                case PropertyKind.Byte: return d.EnumName != null ? EnumFq(d.EnumName) : "byte";
                case PropertyKind.Int: return "int";
                case PropertyKind.Bool: return "bool";
                case PropertyKind.Float: return "float";
                case PropertyKind.Name: return "global::HP.Sim.Name";
                case PropertyKind.Str:
                case PropertyKind.String: return "string";
                case PropertyKind.Class: return "global::System.Type";
                case PropertyKind.Object:
                {
                    var c = d.ClassName == null ? null : _reg.FindClass(d.ClassName);
                    if (c == null || string.Equals(c.Name, "Object", StringComparison.OrdinalIgnoreCase) || IsContent(c)) return "global::HP.Sim.ObjRef";
                    if (c.IsA("Actor")) return ClassFq(c);
                    nonSnapshot = true;
                    return ClassFq(c);
                }
                case PropertyKind.Struct: return StructFq(d.Struct, d.StructName, ref nonSnapshot);
                case PropertyKind.Array:
                {
                    string inner = d.Inner == null ? "object" : CsType(d.Inner, out nonSnapshot);
                    if (d.Inner == null) nonSnapshot = true;
                    return "global::System.Collections.Generic.List<" + inner + ">";
                }
                case PropertyKind.FixedArray:
                {
                    string inner = d.Inner == null ? "object" : CsType(d.Inner, out nonSnapshot);
                    return inner + "[]";
                }
                default:
                    nonSnapshot = true;
                    return "object";
            }
        }

        string EnumFq(string enumName)
        {
            var st = _sim.TopType(enumName, true);
            if (st != null) return SimModel.CsName(st);
            if (!_enumOwner.TryGetValue(enumName, out var owner)) return "byte";
            return NestedTypeFq(owner, enumName, true);
        }

        string StructFq(ScriptStruct s, string name, ref bool nonSnapshot)
        {
            name = s?.Name ?? name;
            if (name == null) { nonSnapshot = true; return "object"; }
            var st = _sim.TopType(name, false);
            if (st != null) return SimModel.CsName(st);
            if (s?.Owner == null) { nonSnapshot = true; return "object"; }
            return NestedTypeFq(s.Owner, name, false);
        }

        string NestedTypeFq(ScriptClass owner, string typeName, bool isEnum)
        {
            if (_gen.TryGetValue(owner, out var g)) return g.Fq + "." + NestedTypeName(g, typeName, isEnum);
            // Declared in an HP.Sim-ported (or content) class: nested there in HP.Sim, else a generated container.
            if (IsSimClass(owner))
            {
                var n = _sim.FindNested(_sim.EngineClass(owner.Name), typeName);
                if (n != null) return SimModel.CsName(n);
            }
            string ns = RootNs + "." + SafeIdent(owner.Package.Name);
            string cname = SafeIdent(owner.Name) + "Types";
            string key = ns + "." + cname;
            if (!_containers.TryGetValue(key, out var c)) _containers[key] = c = new ContainerTypes { Owner = owner, Ns = ns, Name = cname };
            (isEnum ? c.Enums : c.Structs).Add(typeName);
            return "global::" + key + "." + SafeIdent(typeName);
        }

        readonly Dictionary<(GenClass, string), string> _nestedTypeNames = new Dictionary<(GenClass, string), string>();

        string NestedTypeName(GenClass g, string typeName, bool isEnum)
        {
            if (_nestedTypeNames.TryGetValue((g, typeName.ToLowerInvariant()), out var n)) return n;
            n = SafeIdent(typeName);
            if (g.MemberNames.Contains(n) || n == g.CsName) n += isEnum ? "_Enum" : "_Struct";
            _nestedTypeNames[(g, typeName.ToLowerInvariant())] = n;
            return n;
        }

        // ============================================================================================
        // Emission

        string Header(string what)
        {
            return "// <auto-generated>\n" +
                   "//   HP.Scaffold from the original " + _gameTag + " packages (ClassRegistry): " + what + ".\n" +
                   "//   Names, types, default values and citations only. Do not edit: hand ports go in\n" +
                   "//   src/Lib/" + RootNs + "/Ported/ as partial members (docs/specs/scaffold.md); regenerate with\n" +
                   "//   dotnet run --project src/Tools/HP.Scaffold" + (_gameTag == "HP1" ? "" : " -- --game " + _gameTag.ToLowerInvariant()) + "\n" +
                   "// </auto-generated>\n" +
                   "#pragma warning disable CS0108, CS0109, CS0114, CS0162, CS0169, CS0414, CS0649, CS0628\n";
        }

        string EmitClass(GenClass g)
        {
            var sb = new StringBuilder();
            sb.Append(Header(g.Pkg + "." + g.S.Name));
            sb.Append("namespace ").Append(g.Ns).Append("\n{\n");
            string super = g.Parent != null ? g.Parent.Fq : (g.IsActor ? SimModel.CsName(g.SimBase) : null);
            string superText = g.S.Super != null ? g.S.Super.FullName : "(none)";
            sb.Append("    /// <summary>").Append(g.Pkg).Append('.').Append(g.S.Name).Append(" extends ").Append(superText)
              .Append(g.IsGame ? "" : " (stand-in: Engine-side class not ported to HP.Sim)")
              .Append(". Source: work/" + _gameTag.ToLowerInvariant() + "/src/").Append(g.Pkg).Append('/').Append(g.S.Name).Append(".uc</summary>\n");
            sb.Append("    public partial class ").Append(g.CsName);
            if (super != null) sb.Append(" : ").Append(super);
            sb.Append("\n    {\n");
            string I = "        ";

            // Consts
            foreach (var k in g.Consts) EmitConst(sb, I, g, k);
            // Enums
            foreach (var e in g.Enums) EmitEnum(sb, I, NestedTypeName(g, e.Name, true), e, g.Pkg + "." + g.S.Name);
            // Structs
            foreach (var s in g.Structs) EmitStruct(sb, I, NestedTypeName(g, s.Name, false), s);
            // Fields
            foreach (var p in g.S.Properties) EmitField(sb, I, g, p);
            // Constructor with own defaults
            EmitDefaults(sb, I, g);

            // Function roots (state base, dispatchers, global bodies) and overrides
            EmitFunctions(sb, I, g);
            // States
            foreach (var st in g.States) EmitState(sb, I, g, st);
            sb.Append("    }\n}\n");
            Stats.Classes++;
            return sb.ToString();
        }

        void EmitConst(StringBuilder sb, string I, GenClass g, UConst k)
        {
            string n = SafeIdent(k.Name);
            string v = (k.Value ?? "").Trim();
            string cite = " // " + g.Pkg + "." + g.S.Name + "." + k.Name;
            if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^-?\d+$")) sb.Append(I).Append("public const int ").Append(n).Append(" = ").Append(v).Append(';');
            else if (System.Text.RegularExpressions.Regex.IsMatch(v, @"^-?(\d+\.\d*|\.\d+|\d+)([eE][-+]?\d+)?[fF]?$"))
                sb.Append(I).Append("public const float ").Append(n).Append(" = ").Append(FloatLit(float.Parse(v.TrimEnd('f', 'F'), CultureInfo.InvariantCulture))).Append(';');
            else if (v.Length >= 2 && v[0] == '"' && v[v.Length - 1] == '"') sb.Append(I).Append("public const string ").Append(n).Append(" = ").Append(StrLit(v.Substring(1, v.Length - 2))).Append(';');
            else if (v.Length >= 2 && v[0] == '\'' && v[v.Length - 1] == '\'') sb.Append(I).Append("public static readonly global::HP.Sim.Name ").Append(n).Append(" = ").Append(StrLit(v.Substring(1, v.Length - 2))).Append(';');
            else if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase))
                sb.Append(I).Append("public const bool ").Append(n).Append(" = ").Append(v.ToLowerInvariant()).Append(';');
            else { sb.Append(I).Append("// const ").Append(k.Name).Append(": value not a literal").Append(cite).Append('\n'); return; }
            sb.Append(cite).Append('\n');
        }

        static void EmitEnum(StringBuilder sb, string I, string csName, UEnum e, string owner)
        {
            sb.Append(I).Append("/// <summary>enum ").Append(owner).Append('.').Append(e.Name).Append("</summary>\n");
            sb.Append(I).Append("public enum ").Append(csName).Append(" : byte\n").Append(I).Append("{\n");
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var v in e.Names)
            {
                string n = SafeIdent(v);
                while (!used.Add(n)) n += "_";
                sb.Append(I).Append("    ").Append(n).Append(",\n");
            }
            sb.Append(I).Append("}\n");
        }

        void EmitStruct(StringBuilder sb, string I, string csName, ScriptStruct s)
        {
            sb.Append(I).Append("/// <summary>struct ").Append(s.FullName).Append(s.Super != null ? " extends " + s.Super.Name + " (flattened)" : "").Append("</summary>\n");
            sb.Append(I).Append("public struct ").Append(csName).Append("\n").Append(I).Append("{\n");
            var chain = new List<ScriptStruct>();
            for (var x = s; x != null && chain.Count < 16; x = x.Super) chain.Insert(0, x);
            var used = new HashSet<string>(StringComparer.Ordinal) { csName };
            foreach (var x in chain)
                foreach (var f in x.Fields)
                {
                    string t = CsType(f, out bool ns);
                    string n = SafeIdent(f.Name);
                    while (!used.Add(n)) n += "_";
                    string arr = f.ArrayDim > 1 ? "[]" : "";
                    sb.Append(I).Append("    ").Append(ns ? NonSnap : "").Append("public ").Append(t).Append(arr).Append(' ').Append(n).Append(';');
                    if (f.ArrayDim > 1) sb.Append(" // [").Append(f.ArrayDim).Append("] (allocate before use)");
                    sb.Append('\n');
                }
            sb.Append(I).Append("}\n");
            Stats.Structs++;
        }

        void EmitField(StringBuilder sb, string I, GenClass g, PropertyDecl p)
        {
            string n = g.FieldCs[p.Name];
            string t = CsType(p, out bool ns);
            string init = null;
            if (p.ArrayDim > 1) { init = "new " + ArrayNew(t, p.ArrayDim); t += "[]"; }
            else if (p.Kind == PropertyKind.FixedArray) init = "new " + ArrayNew(t.Substring(0, t.Length - 2), p.Count);
            else if (p.Kind == PropertyKind.Array) init = "new " + t + "()";
            sb.Append(I);
            if (ns) sb.Append(NonSnap);
            sb.Append("public ");
            if (InheritedHas(g, n)) sb.Append("new ");
            sb.Append(t).Append(' ').Append(n);
            if (init != null) sb.Append(" = ").Append(init);
            sb.Append(';');
            string ut = p.TypeText;
            if (t.StartsWith("global::HP.Sim.ObjRef", StringComparison.Ordinal) || ns) sb.Append(" // ").Append(ut);
            sb.Append('\n');
            Stats.Fields++;
        }

        static string ArrayNew(string elem, int n)
        {
            // "T[n]" — for jagged element types (T[]) put the size first: new T[n][]
            int i = elem.IndexOf("[]", StringComparison.Ordinal);
            return i < 0 ? elem + "[" + n + "]" : elem.Substring(0, i) + "[" + n + "]" + elem.Substring(i);
        }

        // ---- defaults ----

        void EmitDefaults(StringBuilder sb, string I, GenClass g)
        {
            var lines = new List<string>();
            TypedProperties own;
            try { own = _reg.GetDefaults(g.S).Own; }
            catch (Exception) { own = null; }
            if (own != null)
                foreach (var dp in own.Items)
                {
                    string cite = g.Pkg + "." + g.S.Name + ".default." + dp.Key;
                    if (dp.Value == null || dp.Error != null) { lines.Add("// " + cite + ": undecodable"); continue; }
                    string line = DefaultAssignment(g, dp);
                    lines.Add(line != null ? line + " // " + cite : "// " + cite + " = " + Sanitize(dp.Value.ToText()) + " (no C# field)");
                    Stats.Defaults++;
                }
            sb.Append(I).Append("public ").Append(g.CsName).Append("()\n").Append(I).Append("{\n");
            foreach (var l in lines) sb.Append(I).Append("    ").Append(l).Append('\n');
            sb.Append(I).Append("    OnConstructed();\n");
            sb.Append(I).Append("}\n");
            sb.Append(I).Append("partial void OnConstructed();\n");
        }

        static string Sanitize(string s) => s.Replace("\r", " ").Replace("\n", " ");

        /// <summary>"Field = value;" or "Field[i] = value;" for a default property, null when no C# field exists.</summary>
        string DefaultAssignment(GenClass g, DecodedProperty dp)
        {
            // Generated field in this class or a generated ancestor?
            for (var c = g; c != null; c = c.Parent)
                if (c.FieldCs.TryGetValue(dp.Name, out var n))
                {
                    var decl = c.FieldDecl[dp.Name];
                    string t = CsType(decl, out _);
                    bool isArray = decl.ArrayDim > 1 || decl.Kind == PropertyKind.FixedArray;
                    if (decl.Kind == PropertyKind.FixedArray) t = t.Substring(0, t.Length - 2);
                    var elemDecl = decl.Kind == PropertyKind.FixedArray ? decl.Inner : decl;
                    string v = ValueText(dp.Value, t, elemDecl);
                    if (v == null) return null;
                    if (isArray) return n + "[" + dp.ArrayIndex + "] = " + v + ";";
                    if (dp.ArrayIndex != 0) return null;
                    return n + " = " + v + ";";
                }
            var simT = SimRoot(g);
            if (simT == null) return null;
            // FB1126 (HP3): UE2's float Actor.SoundRadius / byte SoundOcclusion go to HP.Sim's [Ue2] Ue2SoundRadius /
            // Ue2SoundOcclusion, as LevelLoader.Apply does for placed actors (HP.Sim's SoundRadius is UE1's byte), so
            // spawned actors (baseSpell 80, …) carry their class's radius too.
            string simName = dp.Name;
            if (_gameTag == "HP3")
            {
                if (string.Equals(simName, "SoundRadius", StringComparison.OrdinalIgnoreCase)) simName = "Ue2SoundRadius";
                else if (string.Equals(simName, "SoundOcclusion", StringComparison.OrdinalIgnoreCase)) simName = "Ue2SoundOcclusion";
            }
            var f = _sim.FindField(simT, simName);
            if (f == null) return null;
            var ft = f.FieldType;
            if (ft.IsArray)
            {
                string v = ValueText(dp.Value, SimModel.CsName(ft.GetElementType()), null, ft.GetElementType());
                return v == null ? null : f.Name + "[" + dp.ArrayIndex + "] = " + v + ";";
            }
            if (dp.ArrayIndex != 0) return null;
            string sv = ValueText(dp.Value, SimModel.CsName(ft), null, ft);
            return sv == null ? null : f.Name + " = " + sv + ";";
        }

        /// <summary>C# literal for a decoded value assigned to a field of C# type <paramref name="t"/>; null if not expressible.</summary>
        string ValueText(PropertyValue v, string t, PropertyDecl decl, Type simType = null)
        {
            switch (v)
            {
                case FloatValue fv:
                    if (t == "float") return FloatLit(fv.Value);
                    if (t == "int") return ((int)fv.Value).ToString(CultureInfo.InvariantCulture);
                    return null;
                case IntValue iv:
                    if (t == "int") return iv.Value.ToString(CultureInfo.InvariantCulture);
                    if (t == "float") return FloatLit(iv.Value);
                    return null;
                case BoolValue bv:
                    return t == "bool" ? (bv.Value ? "true" : "false") : null;
                case ByteValue byv:
                    if (t == "byte") return byv.Value.ToString(CultureInfo.InvariantCulture);
                    if (t == "int") return byv.Value.ToString(CultureInfo.InvariantCulture);
                    if (t.StartsWith("global::", StringComparison.Ordinal))
                    {
                        if (simType != null && simType.IsEnum)
                            return byv.EnumName != null && Enum.GetNames(simType).Contains(byv.EnumName)
                                ? t + "." + byv.EnumName : "(" + t + ")" + byv.Value;
                        if (decl?.EnumName != null)
                        {
                            var sim = _sim.TopType(decl.EnumName, true);
                            if (sim != null)
                                return byv.EnumName != null && Enum.GetNames(sim).Contains(byv.EnumName) ? t + "." + byv.EnumName : "(" + t + ")" + byv.Value;
                        }
                        return "(" + t + ")" + byv.Value;
                    }
                    return null;
                case NameValue nv:
                    if (t == "global::HP.Sim.Name") return string.Equals(nv.Value, "None", StringComparison.OrdinalIgnoreCase) ? "default" : StrLit(nv.Value);
                    if (t == "string") return StrLit(nv.Value);
                    return null;
                case StrValue sv:
                    return t == "string" ? StrLit(sv.Value) : null;
                case ObjectValue ov:
                    if (t == "global::HP.Sim.ObjRef") return ov.IsNone ? "default" : StrLit(ov.Path);
                    if (t == "global::System.Type")
                    {
                        if (ov.IsNone) return "null";
                        string n = ov.Path; int dot = n.LastIndexOf('.');
                        var c = _reg.FindClass(dot >= 0 ? n.Substring(dot + 1) : n);
                        if (c == null) return null;
                        if (IsSimClass(c) || _gen.ContainsKey(c)) return "typeof(" + ClassFq(c) + ")";
                        return null;
                    }
                    return ov.IsNone ? "null" : null;
                case StructValue st:
                {
                    if (t == "global::HP.Sim.Vector")
                        return "new global::HP.Sim.Vector(" + FloatLit(Num(st.Get("X"))) + ", " + FloatLit(Num(st.Get("Y"))) + ", " + FloatLit(Num(st.Get("Z"))) + ")";
                    if (t == "global::HP.Sim.Rotator")
                        return "new global::HP.Sim.Rotator(" + (int)Num(st.Get("Pitch")) + ", " + (int)Num(st.Get("Yaw")) + ", " + (int)Num(st.Get("Roll")) + ")";
                    // Other struct: object initialiser by member name.
                    var parts = new List<string>();
                    var sdecl = decl?.Struct ?? _reg.FindStruct(st.StructName);
                    Type simStruct = simType ?? (t.StartsWith("global::HP.Sim.", StringComparison.Ordinal) ? _sim.Assembly.GetType(t.Substring(8)) : null);
                    foreach (var kv in st.Fields)
                    {
                        if (simStruct != null)
                        {
                            var sf = simStruct.GetField(kv.Key, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.IgnoreCase);
                            if (sf == null) continue;
                            string fvx = ValueText(kv.Value, SimModel.CsName(sf.FieldType), null, sf.FieldType);
                            if (fvx != null) parts.Add(sf.Name + " = " + fvx);
                            continue;
                        }
                        var fd = sdecl?.AllFields().FirstOrDefault(x => string.Equals(x.Name, kv.Key, StringComparison.OrdinalIgnoreCase));
                        if (fd == null || fd.ArrayDim > 1) continue;
                        string ft = CsType(fd, out _);
                        string fv2 = ValueText(kv.Value, ft, fd);
                        if (fv2 != null) parts.Add(SafeIdent(fd.Name) + " = " + fv2);
                    }
                    return "new " + t + " { " + string.Join(", ", parts) + " }";
                }
                case ArrayValue av:
                {
                    if (!t.StartsWith("global::System.Collections.Generic.List<", StringComparison.Ordinal)) return null;
                    string et = t.Substring("global::System.Collections.Generic.List<".Length, t.Length - "global::System.Collections.Generic.List<".Length - 1);
                    var items = new List<string>();
                    foreach (var it in av.Items)
                    {
                        string x = ValueText(it, et, decl?.Inner);
                        if (x == null) return null;
                        items.Add(x);
                    }
                    return "new " + t + " { " + string.Join(", ", items) + " }";
                }
            }
            return null;
        }

        static float Num(PropertyValue v) => v is FloatValue f ? f.Value : (v is IntValue i ? i.Value : (v is ByteValue b ? b.Value : 0f));

        public static string FloatLit(float f)
        {
            if (float.IsNaN(f)) return "float.NaN";
            if (float.IsPositiveInfinity(f)) return "float.PositiveInfinity";
            if (float.IsNegativeInfinity(f)) return "float.NegativeInfinity";
            string s = f.ToString("R", CultureInfo.InvariantCulture);
            return s + "f";
        }

        public static string StrLit(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\0': sb.Append("\\0"); break;
                    default:
                        if (c < 32 || c > 126) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        // ---- functions ----

        static string ParamList(FnSig s, bool withDefaults, string selfType = null)
        {
            var parts = new List<string>();
            if (selfType != null) parts.Add(selfType + " self");
            int lastRequired = -1;
            for (int i = 0; i < s.Params.Count; i++) if (!s.Params[i].Optional || s.Params[i].IsRef) lastRequired = i;
            for (int i = 0; i < s.Params.Count; i++)
            {
                var p = s.Params[i];
                string x = (p.IsRef ? "ref " : "") + p.Type + " " + p.Name;
                if (withDefaults && i > lastRequired && p.Optional && !p.IsRef) x += " = default";
                parts.Add(x);
            }
            return string.Join(", ", parts);
        }

        static string ArgList(FnSig s, bool withSelf, string self)
        {
            var parts = new List<string>();
            if (withSelf) parts.Add(self);
            foreach (var p in s.Params) parts.Add((p.IsRef ? "ref " : "") + p.Name);
            return string.Join(", ", parts);
        }

        string StubBody(FnSig s, string cite) =>
            "{ " + Unported + "(\"" + cite + "\");" + (s.IsVoid ? "" : " return default;") + " }";

        static string EmptyBody(FnSig s) => s.IsVoid ? "{ }" : "{ return default; }";

        void EmitFunctions(StringBuilder sb, string I, GenClass g)
        {
            string typeKey = g.Plain;
            // State base with this class's dispatched roots.
            var dispatched = g.Roots.Values.Where(d => d.Kind == FnKind.Dispatched).ToList();
            if (g.OwnStateBase != null)
            {
                string sbName = g.OwnStateBase.Substring(g.OwnStateBase.LastIndexOf('.') + 1);
                string parentSb = g.Parent != null ? StateBaseFor(g.Parent) : StateBaseFor(new GenClass { SimBase = g.SimBase });
                sb.Append(I).Append("/// <summary>State base of ").Append(g.Pkg).Append('.').Append(g.S.Name)
                  .Append(": one override point per state-dispatched function first declared here (docs/specs/sim-core.md §4).</summary>\n");
                sb.Append(I).Append("[global::HP.Sim.StateBase]\n");
                sb.Append(I).Append("public ").Append(InheritedHas(g, sbName) ? "new " : "").Append("partial class ").Append(sbName).Append(" : ").Append(parentSb).Append("\n").Append(I).Append("{\n");
                foreach (var d in dispatched)
                {
                    if (_ported.HasMember(typeKey + "." + sbName, d.CsName)) { Stats.PortedSkips++; continue; }
                    string args = ArgList(d.Sig, true, "self");
                    sb.Append(I).Append("    public virtual ").Append(d.Sig.Ret).Append(' ').Append(d.CsName).Append('(').Append(ParamList(d.Sig, false, g.Fq)).Append(")\n");
                    sb.Append(I).Append("    { if (Super is ").Append(sbName).Append(" s) ").Append(d.Sig.IsVoid ? "" : "return ").Append("s.").Append(d.CsName).Append('(').Append(args)
                      .Append("); else ").Append(d.Sig.IsVoid ? "" : "return ").Append("self.").Append(d.GlobalName).Append('(').Append(ArgList(d.Sig, false, null)).Append("); }\n");
                }
                sb.Append(I).Append("}\n");
                foreach (var d in dispatched)
                {
                    if (_ported.HasMember(typeKey, d.CsName)) { Stats.PortedSkips++; continue; }
                    sb.Append(I).Append("public ").Append(InheritedHas(g, d.CsName) ? "new " : "").Append(d.Sig.Ret).Append(' ').Append(d.CsName).Append('(').Append(ParamList(d.Sig, true))
                      .Append(") => ((").Append(sbName).Append(")StateNode).").Append(d.CsName).Append('(').Append(ArgList(d.Sig, true, "this")).Append(");\n");
                }
            }

            // Global bodies: roots declared here and overrides.
            var emittedGlobal = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in g.Functions)
            {
                if (!emittedGlobal.Add(f.Name)) continue;
                string cite = g.Pkg + "." + g.S.Name + "." + f.Name;
                string flags = FnFlagsText(f.FunctionFlags);
                if (g.Roots.TryGetValue(f.Name, out var root))
                {
                    if (_ported.HasMember(typeKey, root.GlobalName)) { Stats.PortedSkips++; continue; }
                    string mod = root.Kind == FnKind.Static ? "static " : "virtual ";
                    string hide = InheritedHas(g, root.GlobalName) ? "new " : "";
                    sb.Append(I).Append("/// <summary>").Append(cite).Append(flags).Append("</summary>\n");
                    sb.Append(I).Append("public ").Append(hide).Append(mod).Append(root.Sig.Ret).Append(' ').Append(root.GlobalName).Append('(')
                      .Append(ParamList(root.Sig, root.Kind != FnKind.Dispatched)).Append(") ").Append(StubBody(root.Sig, cite)).Append('\n');
                    Stats.Stubs++;
                    continue;
                }
                var d = Lookup(g, f.Name);
                if (d == null || d.CsName == null) continue;
                if (_ported.HasMember(typeKey, d.GlobalName)) { Stats.PortedSkips++; continue; }
                sb.Append(I).Append("/// <summary>").Append(cite).Append(flags).Append(" (overrides ").Append(d.FromSim ? "HP.Sim" : d.Citation).Append(")</summary>\n");
                if (d.Kind == FnKind.Static)
                    sb.Append(I).Append("public static new ").Append(d.Sig.Ret).Append(' ').Append(d.GlobalName).Append('(').Append(ParamList(d.Sig, true)).Append(") ").Append(StubBody(d.Sig, cite)).Append('\n');
                else
                    sb.Append(I).Append("public override ").Append(d.Sig.Ret).Append(' ').Append(d.GlobalName).Append('(').Append(ParamList(d.Sig, false)).Append(") ").Append(StubBody(d.Sig, cite)).Append('\n');
                Stats.Stubs++;
            }
            // Dispatched roots declared only inside states: empty global body.
            foreach (var d in dispatched)
            {
                if (emittedGlobal.Contains(d.ScriptName)) continue;
                if (_ported.HasMember(typeKey, d.GlobalName)) { Stats.PortedSkips++; continue; }
                sb.Append(I).Append("/// <summary>").Append(d.Citation ?? d.ScriptName).Append(": declared in states only, empty global body</summary>\n");
                sb.Append(I).Append("public ").Append(InheritedHas(g, d.GlobalName) ? "new " : "").Append("virtual ").Append(d.Sig.Ret).Append(' ').Append(d.GlobalName).Append('(')
                  .Append(ParamList(d.Sig, false)).Append(") ").Append(EmptyBody(d.Sig)).Append('\n');
            }
            // Plain roots declared only in states (non-actor classes): plain virtual with empty body.
            foreach (var d in g.Roots.Values.Where(x => x.Kind == FnKind.Plain && !emittedGlobal.Contains(x.ScriptName)))
            {
                if (_ported.HasMember(typeKey, d.GlobalName)) continue;
                sb.Append(I).Append("public ").Append(InheritedHas(g, d.GlobalName) ? "new " : "").Append("virtual ").Append(d.Sig.Ret).Append(' ').Append(d.GlobalName).Append('(')
                  .Append(ParamList(d.Sig, true)).Append(") ").Append(EmptyBody(d.Sig)).Append(" // ").Append(d.Citation ?? d.ScriptName).Append(" (states only)\n");
            }
        }

        static string FnFlagsText(uint f)
        {
            var parts = new List<string>();
            if ((f & FunctionFlagBits.Event) != 0) parts.Add("event");
            if ((f & FunctionFlagBits.Exec) != 0) parts.Add("exec");
            if ((f & FunctionFlagBits.Simulated) != 0) parts.Add("simulated");
            if ((f & FunctionFlagBits.Singular) != 0) parts.Add("singular");
            if ((f & FunctionFlagBits.Static) != 0) parts.Add("static");
            if ((f & FunctionFlagBits.Final) != 0) parts.Add("final");
            if ((f & FunctionFlagBits.Native) != 0) parts.Add("native, not ported");
            return parts.Count == 0 ? "" : " (" + string.Join(", ", parts) + ")";
        }

        void EmitState(StringBuilder sb, string I, GenClass g, StateInfo st)
        {
            string csName = SafeIdent(st.Name);
            if (g.MemberNames.Contains(csName) || csName == g.CsName) csName += "_State";
            g.StateCs[st.Name] = csName;
            string key = g.Plain + "." + csName;
            string cite = g.Pkg + "." + g.S.Name + "." + st.Name;
            Stats.States++;
            sb.Append(I).Append("/// <summary>state ").Append(cite);
            if (st.ExtendsName != null) sb.Append(" extends ").Append(st.ExtendsPath);
            if (st.HasCode) sb.Append(" (has state code: not generated)");
            sb.Append("</summary>\n");

            if (!g.IsActor)
            {
                // Non-actor classes have no HP.Sim state machinery: plain nested class with stubs taking self.
                sb.Append(I).Append("public ").Append(InheritedNested(g, csName) ? "new " : "").Append("partial class ").Append(csName).Append("\n").Append(I).Append("{\n");
                foreach (var f in st.Defined)
                {
                    if (_ported.HasMember(key, SafeIdent(f.Name))) continue;
                    var sig = ScriptSig(f, g);
                    sb.Append(I).Append("    public virtual ").Append(sig.Ret).Append(' ').Append(SafeIdent(f.Name)).Append('(').Append(ParamList(sig, false, g.Fq)).Append(") ")
                      .Append(StubBody(sig, cite + "." + f.Name)).Append('\n');
                    Stats.Stubs++;
                }
                sb.Append(I).Append("}\n");
                return;
            }

            string baseType = StateBaseFor(g);
            string extendsComment = null;
            if (st.ExtendsName != null)
            {
                var local = g.States.FirstOrDefault(x => string.Equals(x.Name, st.ExtendsName, StringComparison.OrdinalIgnoreCase));
                if (local != null && st.ExtendsPath.StartsWith(g.S.Package.Name + "." + g.S.Name + ".", StringComparison.OrdinalIgnoreCase))
                {
                    string ln = SafeIdent(local.Name);
                    if (g.MemberNames.Contains(ln) || ln == g.CsName) ln += "_State";
                    baseType = ln;
                }
                else
                {
                    extendsComment = "// Not modelled: extends " + st.ExtendsPath + " (a state of another class); unoverridden functions fall back to the global ones.";
                    Stats.CrossClassExtends++;
                }
            }
            var attr = new List<string>();
            if (csName != st.Name) attr.Add("Name = " + StrLit(st.Name));
            if (st.Auto) attr.Add("Auto = true");
            sb.Append(I).Append("[global::HP.Sim.State").Append(attr.Count > 0 ? "(" + string.Join(", ", attr) + ")" : "").Append("]\n");
            if (extendsComment != null) sb.Append(I).Append(extendsComment).Append('\n');
            sb.Append(I).Append("public ").Append(InheritedNested(g, csName) ? "new " : "").Append("partial class ").Append(csName).Append(" : ").Append(baseType).Append("\n").Append(I).Append("{\n");
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in st.Defined)
            {
                if (!done.Add(f.Name)) continue;
                EmitStateOverride(sb, I + "    ", g, key, f.Name, cite + "." + f.Name, false);
            }
            foreach (var n in st.Ignored)
            {
                if (!done.Add(n)) continue;
                EmitStateOverride(sb, I + "    ", g, key, n, cite + " ignores " + n, true);
            }
            sb.Append(I).Append("}\n");
        }

        void EmitStateOverride(StringBuilder sb, string I, GenClass g, string key, string fname, string cite, bool ignored)
        {
            FnDecl d = g.Roots.TryGetValue(fname, out var r) ? r : Lookup(g, fname);
            if (d == null || d.CsName == null)
            {
                if (!ignored) sb.Append(I).Append("// ").Append(cite).Append(": no declaration found\n");
                return;
            }
            if (d.Kind != FnKind.Dispatched || d.StateSelf == null)
            {
                sb.Append(I).Append("// ").Append(cite).Append(": not state-dispatched (HP.Sim declares ").Append(d.CsName).Append(" as a plain method)\n");
                Stats.Undispatchable++;
                return;
            }
            if (_ported.HasMember(key, d.CsName)) { Stats.PortedSkips++; return; }
            sb.Append(I).Append("public override ").Append(d.Sig.Ret).Append(' ').Append(d.CsName).Append('(').Append(ParamList(d.Sig, false, d.StateSelf)).Append(") ");
            if (ignored) sb.Append(EmptyBody(d.Sig)).Append(" // ").Append(cite).Append('\n');
            else { sb.Append(StubBody(d.Sig, cite)).Append('\n'); Stats.Stubs++; }
        }

        bool InheritedNested(GenClass g, string name)
        {
            for (var p = g.Parent; p != null; p = p.Parent)
                if (p.StateCs.Values.Any(v => string.Equals(v, name, StringComparison.Ordinal)) || p.NestedNames.Contains(name)) return true;
            var t = SimRoot(g);
            return t != null && _sim.FindNested(t, name) != null;
        }

        string EmitContainer(ContainerTypes c)
        {
            var sb = new StringBuilder();
            sb.Append(Header("enums and structs declared in " + c.Owner.FullName + " that HP.Sim does not define"));
            sb.Append("namespace ").Append(c.Ns).Append("\n{\n");
            sb.Append("    /// <summary>Types declared in ").Append(c.Owner.FullName).Append(" (the class itself is ported in HP.Sim or is content).</summary>\n");
            sb.Append("    public static partial class ").Append(c.Name).Append("\n    {\n");
            foreach (var en in c.Enums.ToList())
            {
                var e = c.Owner.Enums.FirstOrDefault(x => string.Equals(x.Name, en, StringComparison.OrdinalIgnoreCase)) ?? _reg.FindEnum(en);
                if (e != null) EmitEnum(sb, "        ", SafeIdent(e.Name), e, c.Owner.FullName);
            }
            foreach (var sn in c.Structs.ToList())
            {
                var s = _reg.FindStruct(sn, c.Owner);
                if (s != null) EmitStruct(sb, "        ", SafeIdent(s.Name), s);
            }
            sb.Append("    }\n}\n");
            return sb.ToString();
        }

        public static string SafeIdent(string n)
        {
            if (string.IsNullOrEmpty(n)) return "_";
            var sb = new StringBuilder();
            foreach (char c in n) sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
            string s = sb.ToString();
            if (char.IsDigit(s[0])) s = "_" + s;
            return CsKeywords.Contains(s) ? "@" + s : s;
        }
    }

    public sealed class GeneratorStats
    {
        public int GameClasses, StandIns, Classes, Files, Fields, Structs, States, Stubs, Defaults, FunctionRoots, PortedSkips, Undispatchable, CrossClassExtends;
        public override string ToString() =>
            $"game classes {GameClasses}, stand-ins {StandIns}, files {Files}, fields {Fields}, structs {Structs}, states {States}, " +
            $"function stubs {Stubs}, function roots {FunctionRoots}, defaults {Defaults}, hand-ported members skipped {PortedSkips}, " +
            $"state overrides not dispatchable {Undispatchable}, cross-class state extends {CrossClassExtends}";
    }
}
