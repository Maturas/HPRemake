using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// Class inheritance lookups across packages using only the export tables: a Class export's SuperRef
    /// (export table "super" field) is its parent class. Placed actors reference their class as an import
    /// (e.g. HarryPotter.Harry), which <see cref="PackageSet.Resolve(Package,int,out Package,out ExportEntry)"/>
    /// follows into the defining package. No script/bytecode parsing is needed.
    /// </summary>
    public sealed class ClassChains
    {
        readonly PackageSet _set;
        readonly Dictionary<string, string[]> _cache = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        public ClassChains(PackageSet set) { _set = set; }

        /// <summary>
        /// Class names from the class itself up to the root (e.g. Harry, baseHarry, PlayerPawn, Pawn, Actor, Object).
        /// Stops early (last entry = the unresolved name) if a package is missing.
        /// </summary>
        public string[] Chain(Package pkg, int classRef)
        {
            if (classRef == 0) return new[] { "Class" };
            string key = classRef < 0 ? pkg.ObjectPath(classRef) : pkg.Name + "." + pkg.ObjectPath(classRef);
            lock (_cache)
                if (_cache.TryGetValue(key, out var cached)) return cached;

            var chain = new List<string>();
            Package p = pkg;
            int r = classRef;
            for (int guard = 0; r != 0 && guard < 64; guard++)
            {
                string name = p.ObjectName(r);
                if (!_set.Resolve(p, r, out var defPkg, out var exp))
                {
                    chain.Add(name);
                    break;
                }
                chain.Add(exp.Name);
                p = defPkg;
                r = exp.SuperRef;
            }
            var arr = chain.ToArray();
            lock (_cache) _cache[key] = arr;
            return arr;
        }

        public bool IsA(Package pkg, int classRef, string className)
        {
            foreach (var c in Chain(pkg, classRef))
                if (string.Equals(c, className, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    /// <summary>
    /// Reads UEnum value names from a script package. UEnum export body: tagged properties (just "None",
    /// docs/analysis/HP1.md §3), UField SuperField(obj), Next(obj), then TArray&lt;FName&gt; Names.
    /// </summary>
    public static class EnumNames
    {
        /// <param name="path">Export path, e.g. "Actor.ELightType" in package Engine.</param>
        public static string[] Read(PackageSet set, string package, string path)
        {
            var pkg = set.Get(package);
            var e = pkg?.FindExport(path, "Enum");
            if (e == null) return null;
            ObjectReader.ReadObject(pkg, e, out var r);
            r.Index(); // SuperField
            r.Index(); // Next
            int n = r.Index();
            if (n < 0 || n > 256) throw new UFormatException($"{package}.{path}: bad enum count {n}");
            var names = new string[n];
            for (int i = 0; i < n; i++) names[i] = pkg.NameAt(r.Index());
            return names;
        }

        public static string Name(string[] names, int value) =>
            names != null && value >= 0 && value < names.Length ? names[value] : value.ToString();
    }
}
