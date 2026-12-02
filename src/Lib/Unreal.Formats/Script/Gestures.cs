using System;
using System.Collections.Generic;
using Unreal.Formats.Core;

namespace Unreal.Formats.Script
{
    /// <summary>
    /// A spell-gesture template (Engine.Gesture object): normalised 2D stroke points and segment data, compared
    /// against the player's mouse stroke by the native Gesture.CompareGesture (Engine.dll) in the spell-learning
    /// minigame (SpellLearnTrigger). HP1 has 6, all in HPBase.u (docs/analysis/HP1.md §3; tools/hp1/gestures.py).
    /// </summary>
    public sealed class Gesture
    {
        /// <summary>"Package.Path", e.g. "HPBase.FlipPattern".</summary>
        public string Path;
        public List<(float X, float Y, float Z)> Points = new List<(float, float, float)>();
        public List<int> Segments = new List<int>();
        /// <summary>All decoded properties (Points, Segments, anything else).</summary>
        public TypedProperties Properties;

        /// <summary>Decodes every Gesture export of the registry's script packages.</summary>
        public static List<Gesture> LoadAll(ClassRegistry registry)
        {
            var list = new List<Gesture>();
            foreach (var pkg in registry.ScriptPackages)
                foreach (var e in pkg.Exports)
                    if (string.Equals(e.ClassName, "Gesture", StringComparison.OrdinalIgnoreCase))
                        list.Add(Read(registry, pkg, e));
            return list;
        }

        public static Gesture Read(ClassRegistry registry, Package pkg, ExportEntry e)
        {
            var props = registry.DecodeObject(pkg, e);
            if (props.ErrorCount > 0)
                throw new UFormatException($"{pkg.Name}.{e.Path}: {props.ErrorCount} property decode errors");
            var g = new Gesture { Path = pkg.Name + "." + e.Path, Properties = props };
            foreach (var p in props.Items)
            {
                if (string.Equals(p.Name, "Points", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var item in Elements(p.Value))
                        g.Points.Add(((float)item["X"].AsNumber(), (float)item["Y"].AsNumber(), (float)item["Z"].AsNumber()));
                }
                else if (string.Equals(p.Name, "Segments", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var item in Elements(p.Value)) g.Segments.Add((int)item.AsNumber());
                }
            }
            return g;
        }

        // A dynamic array tag yields all items; a static-array tag yields one element per tag.
        static IEnumerable<PropertyValue> Elements(PropertyValue v)
        {
            if (v is ArrayValue a) { foreach (var x in a.Items) yield return x; }
            else yield return v;
        }
    }
}
