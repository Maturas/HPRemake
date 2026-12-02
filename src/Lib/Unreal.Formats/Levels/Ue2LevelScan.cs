using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>
    /// H3.1: reads every UE2 level-data object of a map with the native readers (Model, Polys, StaticMesh,
    /// StaticMeshInstance, TerrainSector, TerrainInfo tail) and resolves each StaticMeshActor's StaticMesh (map
    /// export or an import from a .usx package). Counts per class, failures with their first message. Used by the
    /// HP3 coverage report and the load-every-map test.
    /// </summary>
    public sealed class Ue2LevelScan
    {
        public sealed class ClassCount
        {
            public int Ok, Failed;
            public string FirstError;
        }

        public string Map;
        public readonly SortedDictionary<string, ClassCount> ByClass = new SortedDictionary<string, ClassCount>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Level BSP (ULevel.Model) sizes.</summary>
        public int BspNodes, BspSurfs, BspSections, BspZones, BspLightMaps;
        /// <summary>Placed StaticMeshActor actors (exact class), those without a StaticMesh instance property.</summary>
        public int StaticMeshActors, StaticMeshActorsWithoutMesh;
        /// <summary>Actors of any class with a StaticMesh instance property, and how many resolve to a StaticMesh export.</summary>
        public int StaticMeshUsers, StaticMeshUsersResolved;
        /// <summary>Distinct StaticMesh objects the actors use, and how many of them read.</summary>
        public int MeshesUsed, MeshesUsedRead;
        public int TerrainInfos;

        public int Failed { get { int n = 0; foreach (var c in ByClass.Values) n += c.Failed; return n; } }

        public static readonly string[] Classes = { "Model", "Polys", "StaticMesh", "StaticMeshInstance", "TerrainSector", "TerrainInfo" };

        void Count(string cls, Func<int> read)
        {
            if (!ByClass.TryGetValue(cls, out var c)) ByClass[cls] = c = new ClassCount();
            try
            {
                int left = read();
                if (left != 0) throw new UFormatException($"{left} bytes left at the export end");
                c.Ok++;
            }
            catch (Exception e) when (e is UFormatException || e is IndexOutOfRangeException || e is ArgumentException)
            {
                c.Failed++;
                c.FirstError ??= e.Message;
            }
        }

        public static Ue2LevelScan Run(PackageSet set, LevelMap map)
        {
            var s = new Ue2LevelScan { Map = map.Name };
            var pkg = map.Package;
            foreach (var cls in Classes) s.ByClass[cls] = new ClassCount();
            foreach (var e in pkg.Exports)
            {
                switch (e.ClassName)
                {
                    case "Model": s.Count("Model", () => Model.Read(pkg, e).Leftover); break;
                    case "Polys": s.Count("Polys", () => Polys.Read(pkg, e).Leftover); break;
                    case "StaticMesh": s.Count("StaticMesh", () => StaticMesh.Read(pkg, e).Leftover); break;
                    case "StaticMeshInstance": s.Count("StaticMeshInstance", () => StaticMeshInstance.Read(pkg, e).Leftover); break;
                    case "TerrainSector": s.Count("TerrainSector", () => TerrainSector.Read(pkg, e).Leftover); break;
                    case "TerrainInfo": s.TerrainInfos++; s.Count("TerrainInfo", () => TerrainInfoData.Read(pkg, e).Leftover); break;
                }
            }

            var main = map.MainModel;
            if (main != null)
            {
                s.BspNodes = main.Nodes.Length;
                s.BspSurfs = main.Surfs.Length;
                s.BspSections = main.Sections.Length;
                s.BspZones = main.Zones.Length;
                s.BspLightMaps = main.Ue2LightMaps.Length;
            }

            var used = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in map.Actors)
            {
                if (a.Properties == null) continue;
                bool sma = string.Equals(a.ClassName, "StaticMeshActor", StringComparison.OrdinalIgnoreCase);
                if (sma) s.StaticMeshActors++;
                int mref = a.Properties.GetObject("StaticMesh");
                if (mref == 0) { if (sma) s.StaticMeshActorsWithoutMesh++; continue; }
                s.StaticMeshUsers++;
                if (!set.Resolve(pkg, mref, out var mp, out var me) || me.ClassName != "StaticMesh") continue;
                s.StaticMeshUsersResolved++;
                string key = mp.Name + "." + me.Path;
                if (used.ContainsKey(key)) continue;
                bool ok;
                try { ok = StaticMesh.Read(mp, me).Leftover == 0; }
                catch (UFormatException) { ok = false; }
                used[key] = ok;
            }
            s.MeshesUsed = used.Count;
            foreach (var v in used.Values) if (v) s.MeshesUsedRead++;
            return s;
        }
    }
}
