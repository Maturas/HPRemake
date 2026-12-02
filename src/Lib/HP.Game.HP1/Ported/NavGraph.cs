using System;
using System.Collections.Generic;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Levels;

namespace HP.Game.HP1
{
    /// <summary>
    /// The level's navigation network as the KW path natives read it (content, not state): every NavigationPoint's
    /// Paths[16] (indices into ULevel.ReachSpecs, -1 = end) and each FReachSpec's Start/End actors, by object name.
    /// HP.Sim does not model navigation data (EngineClasses NavigationPoint), so the HP1 layer reads it from the map
    /// (Hp1Classes.LoadLevel attaches it per world, <see cref="Hp1Content.NavOf"/>).
    /// </summary>
    public sealed class NavGraph
    {
        public struct Spec { public string Start, End; }

        readonly Dictionary<string, int[]> _paths = new Dictionary<string, int[]>(StringComparer.OrdinalIgnoreCase);
        readonly List<Spec> _specs = new List<Spec>();

        public int SpecCount => _specs.Count;

        /// <summary>Reads Paths (NavigationPoint, default -1) of every placed actor and the ReachSpecs of the map.</summary>
        public static NavGraph FromMap(LevelMap map)
        {
            var g = new NavGraph();
            var pkg = map.Package;
            foreach (var rs in map.Level.ReachSpecs ?? Array.Empty<ReachSpec>())
                g._specs.Add(new Spec { Start = NameOf(pkg, rs.Start), End = NameOf(pkg, rs.End) });
            foreach (var pa in map.Actors)
            {
                var props = pa.Properties;
                if (props == null || !props.Has("Paths")) continue;
                var p = new int[16];
                for (int i = 0; i < 16; i++) p[i] = props.Find("Paths", i) != null ? props.GetInt("Paths", -1, i) : -1;
                g._paths[pa.Name] = p;
            }
            return g;
        }

        static string NameOf(Unreal.Formats.Core.Package pkg, int objRef) =>
            objRef > 0 && objRef <= pkg.Exports.Count ? pkg.Exports[objRef - 1].Name : null;

        /// <summary>NavigationPoint.Paths[i] of the named point (-1 when it has none).</summary>
        public int PathOf(string point, int i) =>
            point != null && _paths.TryGetValue(point, out var p) && i >= 0 && i < p.Length ? p[i] : -1;

        public Spec SpecAt(int i) => i >= 0 && i < _specs.Count ? _specs[i] : default;

        /// <summary>
        /// APawn::findPath (native 553 FindPath, Engine.dll!0x102220): a depth-first walk over the reach specs from
        /// <paramref name="start"/>, through points of the start's class only, until a point whose object name is
        /// <paramref name="destName"/>; returns the first step from the start (the destination itself when adjacent),
        /// None when not found. Kept as the native does it: each spec contributes its Start if not yet visited, else its
        /// End if not yet visited; visited points never repeat (100 max); a point whose list is exhausted is scanned once
        /// more before it is popped (a global toggle, not per depth), and popping restarts the parent's scan.
        /// </summary>
        public NavigationPoint FindPath(World w, Actor start, Name destName)
        {
            if (start == null) return null;
            Type startClass = start.GetType();
            var stack = new Actor[100];
            var index = new int[100];
            var visited = new List<Actor>(100) { start };
            for (int i = 0; i < 100; i++) index[i] = -1;
            stack[0] = start;
            int depth = 0;
            bool toggle = false;
            int guard = 0;
            while (depth >= 0 && guard++ < 100000)
            {
                int k = ++index[depth];
                int specIdx = PathOf(stack[depth].ObjectName.Text, k);
                if (specIdx >= 0)
                {
                    var spec = SpecAt(specIdx);
                    var s = Find(w, spec.Start);
                    var e = Find(w, spec.End);
                    Actor node = null;
                    if (!visited.Contains(s)) node = s;
                    else if (!visited.Contains(e)) node = e;
                    if (node != null)
                    {
                        if (visited.Count < 100) visited.Add(node);
                        if (node.ObjectName == destName)
                            return (stack[1] ?? node) as NavigationPoint;
                        if (node.GetType() == startClass && depth < 99)
                        {
                            depth++;
                            stack[depth] = node;
                        }
                    }
                    continue;
                }
                toggle = !toggle;
                if (toggle) index[depth] = -1;
                else
                {
                    stack[depth] = null;
                    index[depth] = -1;
                    if (depth > 0) index[depth - 1] = -1;
                    depth--;
                }
            }
            return null;
        }

        static Actor Find(World w, string name) => name == null ? null : w.FindActor(name);
    }
}
