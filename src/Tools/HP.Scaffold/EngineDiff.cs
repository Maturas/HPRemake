using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Unreal.Formats.Script;

namespace HP.Scaffold
{
    /// <summary>
    /// Names-and-counts comparison of two script packages of the same name (HP1 vs HP2 Engine.u / Core.u), used to write
    /// docs/specs/hp2-engine-diff.md (H2.0). Prints class, property, function, state and native-index differences.
    ///   dotnet run --project src/Tools/HP.Scaffold -- --engine-diff [Engine]
    /// </summary>
    public static class EngineDiff
    {
        public static string Compare(ClassRegistry a, ClassRegistry b, string package) => Compare(a, b, package, "HP1", "HP2");

        public static string Compare(ClassRegistry a, ClassRegistry b, string package, string labelA, string labelB)
        {
            var sb = new StringBuilder();
            Dictionary<string, ScriptClass> Classes(ClassRegistry r) =>
                r.Classes.Where(c => string.Equals(c.Package.Name, package, StringComparison.OrdinalIgnoreCase))
                 .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var ca = Classes(a);
            var cb = Classes(b);
            sb.AppendLine($"# {package}: {labelA} {ca.Count} classes, {labelB} {cb.Count} classes");
            sb.AppendLine($"only {labelA}: " + string.Join(", ", ca.Keys.Where(k => !cb.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal)));
            sb.AppendLine($"only {labelB}: " + string.Join(", ", cb.Keys.Where(k => !ca.ContainsKey(k)).OrderBy(k => k, StringComparer.Ordinal)));
            int changed = 0;
            foreach (var name in ca.Keys.Where(cb.ContainsKey).OrderBy(k => k, StringComparer.Ordinal))
            {
                var x = ca[name];
                var y = cb[name];
                var lines = new List<string>();
                Diff(lines, "vars", x.Properties.Select(p => p.Name), y.Properties.Select(p => p.Name));
                Diff(lines, "functions", Fields<UFunction>(a, x).Select(f => f.Name), Fields<UFunction>(b, y).Select(f => f.Name));
                Diff(lines, "states", Fields<UState>(a, x).Where(s => !(s is UFunction)).Select(f => f.Name),
                     Fields<UState>(b, y).Where(s => !(s is UFunction)).Select(f => f.Name));
                Diff(lines, "natives", Fields<UFunction>(a, x).Where(f => f.NativeIndex != 0).Select(f => f.Name + "#" + f.NativeIndex),
                     Fields<UFunction>(b, y).Where(f => f.NativeIndex != 0).Select(f => f.Name + "#" + f.NativeIndex));
                if (!string.Equals(x.SuperName, y.SuperName, StringComparison.OrdinalIgnoreCase))
                    lines.Add($"  super {x.SuperName} -> {y.SuperName}");
                if (lines.Count == 0) continue;
                changed++;
                sb.AppendLine($"## {name}");
                foreach (var l in lines) sb.AppendLine(l);
            }
            sb.AppendLine($"changed common classes: {changed}");
            return sb.ToString();
        }

        static IEnumerable<T> Fields<T>(ClassRegistry r, ScriptClass c) where T : UField
        {
            var list = new List<T>();
            try { foreach (var f in r.ChildrenOf(c.Object)) if (f is T t && !(f is UClass)) list.Add(t); }
            catch (Unreal.Formats.Core.UFormatException) { }
            return list;
        }

        static void Diff(List<string> lines, string what, IEnumerable<string> a, IEnumerable<string> b)
        {
            var sa = new HashSet<string>(a, StringComparer.OrdinalIgnoreCase);
            var sb = new HashSet<string>(b, StringComparer.OrdinalIgnoreCase);
            var add = sb.Where(n => !sa.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var rem = sa.Where(n => !sb.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (add.Count > 0) lines.Add($"  +{what} ({add.Count}): " + string.Join(", ", add));
            if (rem.Count > 0) lines.Add($"  -{what} ({rem.Count}): " + string.Join(", ", rem));
        }
    }
}
