using System;
using System.Collections.Generic;
using System.Linq;
using HP.Scaffold;
using Unreal.Formats.Core;
using Unreal.Formats.Script;

namespace HP.Coverage
{
    /// <summary>Porting state of a script class as placed in a map (docs/reports/hp1-coverage.md).</summary>
    public enum CoverageKind
    {
        /// <summary>Every script function, state function and state code it runs (own and inherited from game classes) is hand-ported.</summary>
        Ported,
        /// <summary>Some of them are hand-ported, some are still generated stubs.</summary>
        Partly,
        /// <summary>An Engine class HP.Sim ports natively (Mover, Trigger, ZoneInfo, …).</summary>
        Engine,
        /// <summary>No script behaviour of its own or from game/stand-in ancestors: only data on top of an HP.Sim class.</summary>
        DataOnly,
        /// <summary>Has script behaviour and none of it is hand-ported yet (generated stubs only).</summary>
        ScaffoldOnly,
    }

    /// <summary>One class's coverage: the behaviour items it runs and which of them are hand-ported.</summary>
    public sealed class ClassCoverage
    {
        public string Name;
        public string Package;
        public CoverageKind Kind;
        /// <summary>Behaviour items: "Func", "State.Func", "State.&lt;code&gt;" (most-derived declaration wins).</summary>
        public int Items;
        public int PortedItems;
        /// <summary>Unported items as "DeclaringClass.Item".</summary>
        public List<string> Missing = new List<string>();
        public string FullName => Package + "." + Name;
    }

    /// <summary>
    /// Classifies script classes by what is hand-ported. A behaviour item is a function the class (or a game/stand-in
    /// ancestor below the HP.Sim class it extends) defines with a body or as a native, a function defined inside one of its
    /// states, or a state's code; the most-derived declaration of each (state, name) wins, as UnrealScript dispatch does.
    /// An item is ported when the hand-port folder (src/Lib/HP.Game.HP1/Ported, read by HP.Scaffold's PortedIndex) declares
    /// the member on the declaring class's C# type (F or Global_F) or on its nested state type (F, Code for state code).
    /// The chain stops at the first Engine/Core class that HP.Sim ports (SimModel); its behaviour counts as engine.
    /// </summary>
    public sealed class CoverageModel
    {
        readonly ClassRegistry _reg;
        readonly SimModel _sim;
        readonly Dictionary<string, HashSet<string>> _ported = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, ClassCoverage> _cache = new Dictionary<string, ClassCoverage>(StringComparer.OrdinalIgnoreCase);

        public const string Namespace = "HP.Game.HP1";
        readonly string _ns;

        /// <param name="rootNamespace">Root namespace of the hand ports: "HP.Game.HP1" (default) or "HP.Game.HP2" (H2.0).</param>
        public CoverageModel(ClassRegistry reg, PortedIndex ported, SimModel sim, string rootNamespace = Namespace)
        {
            _ns = rootNamespace;
            _reg = reg;
            _sim = sim;
            foreach (var t in ported.Types)
            {
                if (!_ported.TryGetValue(t, out var set)) _ported[t] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var m in ported.MembersOf(t)) set.Add(m);
            }
        }

        bool IsSimClass(ScriptClass c) =>
            (string.Equals(c.Package.Name, "Engine", StringComparison.OrdinalIgnoreCase) || string.Equals(c.Package.Name, "Core", StringComparison.OrdinalIgnoreCase))
            && _sim.EngineClass(c.Name) != null;

        bool HasPorted(string type, params string[] members)
        {
            if (!_ported.TryGetValue(type, out var set)) return false;
            foreach (var m in members) if (set.Contains(m)) return true;
            return false;
        }

        IEnumerable<UField> Children(UStruct s)
        {
            var list = new List<UField>();
            try { foreach (var f in _reg.ChildrenOf(s)) list.Add(f); }
            catch (UFormatException) { }
            list.Reverse();
            return list;
        }

        /// <summary>Coverage of a class by script name (null when the registry does not know it).</summary>
        public ClassCoverage Of(string className)
        {
            if (_cache.TryGetValue(className, out var cached)) return cached;
            var sc = _reg.FindClass(className);
            if (sc == null) return _cache[className] = null;
            var cov = new ClassCoverage { Name = sc.Name, Package = sc.Package.Name };
            if (IsSimClass(sc)) { cov.Kind = CoverageKind.Engine; return _cache[className] = cov; }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in sc.Chain())
            {
                if (IsSimClass(c)) break;
                if (c.Object == null) continue;
                string type = _ns + "." + c.Package.Name + "." + c.Name;
                foreach (var f in Children(c.Object))
                {
                    if (f is UFunction fn)
                    {
                        if ((fn.FunctionFlags & (FunctionFlagBits.Defined | FunctionFlagBits.Native)) == 0 || fn.IsOperator) continue;
                        if (!seen.Add(fn.Name)) continue;
                        Count(cov, c, fn.Name, HasPorted(type, fn.Name, "Global_" + fn.Name));
                    }
                    else if (f is UState st && !(f is UClass))
                    {
                        string stype = type + "." + st.Name;
                        foreach (var sf in Children(st).OfType<UFunction>())
                        {
                            if ((sf.FunctionFlags & FunctionFlagBits.Defined) == 0) continue;
                            if (!seen.Add(st.Name + "." + sf.Name)) continue;
                            Count(cov, c, st.Name + "." + sf.Name, HasPorted(stype, sf.Name));
                        }
                        if (st.LabelTableOffset != 0xffff && seen.Add(st.Name + ".<code>"))
                            Count(cov, c, st.Name + ".<code>", HasPorted(stype, "Code"));
                    }
                }
            }
            cov.Kind = cov.Items == 0 ? CoverageKind.DataOnly
                : cov.PortedItems == cov.Items ? CoverageKind.Ported
                : cov.PortedItems > 0 ? CoverageKind.Partly
                : CoverageKind.ScaffoldOnly;
            return _cache[className] = cov;
        }

        static void Count(ClassCoverage cov, ScriptClass declaring, string item, bool ported)
        {
            cov.Items++;
            if (ported) cov.PortedItems++;
            else cov.Missing.Add(declaring.Name + "." + item);
        }
    }
}
