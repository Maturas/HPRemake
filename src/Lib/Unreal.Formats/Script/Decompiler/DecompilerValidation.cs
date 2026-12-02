using System;
using System.Collections.Generic;
using System.Linq;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script.Decompiler
{
    /// <summary>Statement-level comparison of one decompiled body with its original source body.</summary>
    public sealed class BodyComparison
    {
        public string Path;
        public int SourceItems, DecompiledItems, Matched, Fallbacks;
        public List<string> Missing = new List<string>();
        public List<string> Extra = new List<string>();
        public bool Exact => Matched == SourceItems && Matched == DecompiledItems;
    }

    /// <summary>Totals of a validation run (see <see cref="DecompilerValidation"/>).</summary>
    public sealed class ValidationResult
    {
        public List<BodyComparison> Bodies = new List<BodyComparison>();
        /// <summary>Bytecode bodies whose source body was not found by the splitter (not compared).</summary>
        public List<string> NoSource = new List<string>();
        public DecompileStats Stats;

        public int SourceItems => Bodies.Sum(b => b.SourceItems);
        public int DecompiledItems => Bodies.Sum(b => b.DecompiledItems);
        public int Matched => Bodies.Sum(b => b.Matched);
        public int Exact => Bodies.Count(b => b.Exact);
        /// <summary>Statement-level equivalence: matched items / source items.</summary>
        public double Recall => SourceItems == 0 ? 0 : (double)Matched / SourceItems;
        /// <summary>Matched items / decompiled items.</summary>
        public double Precision => DecompiledItems == 0 ? 0 : (double)Matched / DecompiledItems;
        public double ExactRate => Bodies.Count == 0 ? 0 : (double)Exact / Bodies.Count;

        public override string ToString() =>
            $"{Bodies.Count} bodies compared ({NoSource.Count} without a source body): statements {Matched}/{SourceItems} " +
            $"= {Recall:P2} recall, {Precision:P2} precision; exact bodies {Exact}/{Bodies.Count} = {ExactRate:P2}";
    }

    /// <summary>
    /// Validates the decompiler on a game that ships its source (HP1, and HP2/HP3 Engine.u): every function and state
    /// code body of every class with source is decompiled and compared statement by statement with the original
    /// body (<see cref="SourceStatements"/>; bag match per body, so statement order is not judged).
    /// </summary>
    public static class DecompilerValidation
    {
        public static ValidationResult Run(ClassRegistry reg, IEnumerable<ScriptClass> classes)
        {
            var withSource = new List<(ScriptClass Cls, string Src)>();
            foreach (var cls in classes)
            {
                string src;
                try { src = ScriptSource.ClassSource(cls.Object); }
                catch (UFormatException) { continue; }
                if (src != null) withSource.Add((cls, src));
            }
            // Visible consts/enums: the packages with source and the packages they import (UE2 game packages reuse
            // enum value names with other values, e.g. HP3 kwGame's ePatrolPhysics.PHYS_Flying).
            var scope = new HashSet<Package>();
            foreach (var (c, _) in withSource)
            {
                scope.Add(c.Package);
                foreach (var imp in c.Package.Imports)
                    if (imp.Outer == 0 && imp.ClassName == "Package")
                        foreach (var p in reg.ScriptPackages)
                            if (string.Equals(p.Name, imp.Name, StringComparison.OrdinalIgnoreCase)) scope.Add(p);
            }
            var ss = SourceStatements.FromRegistry(reg, scope);
            var cd = new ClassDecompiler(reg);
            var result = new ValidationResult { Stats = cd.Stats };
            foreach (var (cls, src) in withSource)
            {
                var bodies = SourceStatements.Bodies(src);
                ss.ScopeConsts = SourceStatements.ClassConsts(reg, cls);
                foreach (var (key, s) in BytecodeBodies(reg, cls))
                {
                    if (!bodies.TryGetValue(key, out var srcBody)) { result.NoSource.Add(s.FullPath); continue; }
                    int before = cd.Stats.Fallbacks;
                    string text = cd.BodyText(cls, s, 0);
                    var decomp = ss.Items(SourceStatements.Lex(text));
                    var orig = ss.Items(srcBody);
                    result.Bodies.Add(Compare(s.FullPath, orig, decomp, cd.Stats.Fallbacks - before));
                }
            }
            return result;
        }

        /// <summary>Function and state-code bodies of a class with bytecode, keyed like <see cref="SourceStatements.Bodies"/>.</summary>
        public static IEnumerable<(string Key, UStruct Body)> BytecodeBodies(ClassRegistry reg, ScriptClass cls)
        {
            var pkg = cls.Package;
            int classRef = cls.Export.Ref;
            var states = new Dictionary<int, string>();
            foreach (var e in pkg.Exports)
                if (e.ClassName == "State" && e.Outer == classRef) states[e.Ref] = e.Name;
            foreach (var e in pkg.Exports)
            {
                string key;
                if (e.ClassName == "Function")
                {
                    if (e.Outer == classRef) key = e.Name;
                    else if (states.TryGetValue(e.Outer, out var sn)) key = sn + "." + e.Name;
                    else continue;
                }
                else if (e.ClassName == "State" && e.Outer == classRef) key = e.Name + ".<code>";
                else continue;
                UStruct s;
                try { s = (UStruct)reg.Field(pkg, e); }
                catch (UFormatException) { continue; }
                if (s.ScriptSize == 0) continue;
                if (s is UFunction f && (f.FunctionFlags & FunctionFlagBits.Defined) == 0) continue;
                // A state without labels has no state code (its script is only the closing bytes).
                if (s is UState st && !(s is UClass) && st.LabelTableOffset == 0xFFFF) continue;
                yield return (key, s);
            }
        }

        public static BodyComparison Compare(string path, List<string> orig, List<string> decomp, int fallbacks)
        {
            var c = new BodyComparison { Path = path, SourceItems = orig.Count, DecompiledItems = decomp.Count, Fallbacks = fallbacks };
            var bag = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var d in decomp) bag[d] = bag.TryGetValue(d, out int n) ? n + 1 : 1;
            foreach (var o in orig)
            {
                if (bag.TryGetValue(o, out int n) && n > 0) { bag[o] = n - 1; c.Matched++; }
                else c.Missing.Add(o);
            }
            foreach (var kv in bag)
                for (int i = 0; i < kv.Value; i++) c.Extra.Add(kv.Key);
            return c;
        }
    }
}
