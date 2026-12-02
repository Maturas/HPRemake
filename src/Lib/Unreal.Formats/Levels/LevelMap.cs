using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Levels
{
    /// <summary>One placed actor: its export, class name and tagged properties (instance deltas only).</summary>
    public sealed class PlacedActor
    {
        public Package Package { get; internal set; }
        public ExportEntry Export { get; internal set; }
        public string ClassName => Export.ClassName;
        public string Name => Export.Name;
        /// <summary>Index in ULevel.Actors (-1 if the export is not referenced by the level's actor list).</summary>
        public int LevelIndex { get; internal set; } = -1;
        /// <summary>Instance properties, or null if the tag stream failed to parse (see <see cref="Error"/>).</summary>
        public PropertyList Properties { get; internal set; }
        /// <summary>Bytes after the property terminator within the export (0 for every HP1 actor).</summary>
        public int TrailingBytes { get; internal set; }
        public string Error { get; internal set; }

        public override string ToString() => $"{ClassName} {Name}";
    }

    /// <summary>
    /// A map package (.unr): the ULevel, its actors, the LevelInfo/LevelSummary, the main BSP model and the
    /// brush models. Actors are the distinct non-null entries of ULevel.Actors; for HP1 they are exactly the
    /// exports with RF_HasStack except Model/Polys (checked by the levels command and LevelTests).
    /// </summary>
    public sealed class LevelMap
    {
        public string Name => Package.Name;
        public Package Package { get; }
        public Level Level { get; }
        public List<PlacedActor> Actors { get; } = new List<PlacedActor>();
        /// <summary>Properties of the LevelSummary export (Title, Author, IdealPlayerCount, ...), may be null.</summary>
        public PropertyList Summary { get; }
        public PlacedActor LevelInfo { get; }
        /// <summary>ULevel.Actors entries that repeat an earlier entry (skipped in <see cref="Actors"/>).</summary>
        public int DuplicateActorSlots { get; }

        Model _mainModel;

        LevelMap(Package pkg)
        {
            Package = pkg;
            var levelExport = pkg.FindExport("MyLevel", "Level");
            if (levelExport == null)
                foreach (var e in pkg.ExportsOfClass("Level")) { levelExport = e; break; }
            if (levelExport == null) throw new UFormatException($"{pkg.Name}: no Level export");
            Level = Level.Read(pkg, levelExport);

            var seen = new HashSet<int>();
            for (int i = 0; i < Level.ActorRefs.Length; i++)
            {
                int r = Level.ActorRefs[i];
                if (r <= 0) continue; // deleted slot (actors are always exports of the map)
                // HP1 quirk: some maps list an actor twice in ULevel.Actors (Lev3_Troll: 3154 slots, 50 empty,
                // 133 repeats of 2971 actors). Each actor is exposed once, at its first slot.
                if (!seen.Add(r)) { DuplicateActorSlots++; continue; }
                var a = ReadActor(pkg, pkg.Exports[r - 1]);
                a.LevelIndex = i;
                Actors.Add(a);
                if (LevelInfo == null && string.Equals(a.ClassName, "LevelInfo", StringComparison.OrdinalIgnoreCase)) LevelInfo = a;
            }

            foreach (var e in pkg.ExportsOfClass("LevelSummary"))
            {
                Summary = ObjectReader.ReadObject(pkg, e, out _);
                break;
            }
        }

        public static LevelMap Load(Package pkg) => new LevelMap(pkg);

        public static LevelMap Load(PackageSet set, string mapName)
        {
            var pkg = set.Get(mapName) ?? throw new UFormatException($"map {mapName} not found");
            return new LevelMap(pkg);
        }

        static PlacedActor ReadActor(Package pkg, ExportEntry e)
        {
            var a = new PlacedActor { Package = pkg, Export = e };
            try
            {
                a.Properties = ObjectReader.ReadObject(pkg, e, out var rest);
                a.TrailingBytes = rest.Remaining;
            }
            catch (Exception ex) when (ex is UFormatException || ex is ArgumentException || ex is IndexOutOfRangeException)
            {
                a.Error = ex.Message;
            }
            return a;
        }

        /// <summary>The level's BSP (ULevel.Model). Brush actors' "Brush" models are separate.</summary>
        public Model MainModel
        {
            get
            {
                if (_mainModel == null && Level.ModelRef > 0)
                    _mainModel = Model.Read(Package, Package.Exports[Level.ModelRef - 1]);
                return _mainModel;
            }
        }

        public IEnumerable<PlacedActor> ActorsOfClass(string className)
        {
            foreach (var a in Actors)
                if (string.Equals(a.ClassName, className, StringComparison.OrdinalIgnoreCase)) yield return a;
        }

        /// <summary>
        /// Which actor owns each Model export: the level (main BSP) or a brush actor's "Brush" property
        /// (CSG brushes, movers, zone/volume brushes). Models referenced by nothing are reported with a null owner.
        /// </summary>
        public List<ModelOwner> ModelOwners()
        {
            var byRef = new Dictionary<int, ModelOwner>();
            foreach (var e in Package.ExportsOfClass("Model"))
                byRef[e.Ref] = new ModelOwner { Export = e, Kind = ModelKind.Unreferenced };
            if (byRef.TryGetValue(Level.ModelRef, out var main)) main.Kind = ModelKind.LevelBsp;
            foreach (var a in Actors)
            {
                if (a.Properties == null) continue;
                int brush = a.Properties.GetObject("Brush");
                if (brush > 0 && byRef.TryGetValue(brush, out var o) && o.Kind != ModelKind.LevelBsp)
                {
                    o.Owner = a;
                    o.Kind = string.Equals(a.ClassName, "Brush", StringComparison.OrdinalIgnoreCase) ? ModelKind.CsgBrush : ModelKind.ActorBrush;
                }
            }
            return new List<ModelOwner>(byRef.Values);
        }

        /// <summary>Full object path for a reference of this map: imports as "Pkg.Group.Name", exports as "Map.Name".</summary>
        public string RefPath(int objRef) => RefPathOf(Package, objRef);

        public static string RefPathOf(Package pkg, int objRef)
        {
            if (objRef == 0) return null;
            if (objRef < 0) return pkg.ObjectPath(objRef);
            return pkg.Name + "." + pkg.ObjectPath(objRef);
        }
    }

    public enum ModelKind
    {
        /// <summary>ULevel.Model: the BSP built by CSG from all brushes; this is what is rendered.</summary>
        LevelBsp,
        /// <summary>Brush of a plain Brush actor (CSG add/subtract or the builder brush); editor input, not rendered.</summary>
        CsgBrush,
        /// <summary>Brush of a Mover/ZoneInfo-like brush actor: movers render their own model at the actor's transform.</summary>
        ActorBrush,
        Unreferenced,
    }

    public sealed class ModelOwner
    {
        public ExportEntry Export;
        public PlacedActor Owner;
        public ModelKind Kind;
    }
}
