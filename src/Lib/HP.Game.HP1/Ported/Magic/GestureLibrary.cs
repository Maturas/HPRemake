using System;
using System.Collections.Generic;
using HP.Fx.Gestures;
using HP.Sim;
using Unreal.Formats.Script;

namespace HP.Game.HP1
{
    /// <summary>
    /// The spell-gesture templates (Engine.Gesture objects, all six in HPBase.u) by object path, for the simulation's
    /// Gesture natives (HP.Fx GestureMatch) and the gesture particle shapes. Content, not state: load it once per process
    /// from the game's ClassRegistry (<see cref="Load"/>) before a level with a spell lesson runs. An unknown pattern is
    /// empty (CompareGesture then scores 0, as the native does with no points).
    /// </summary>
    public static class GestureLibrary
    {
        static readonly Dictionary<string, GesturePoint[]> _patterns = new Dictionary<string, GesturePoint[]>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Number of loaded patterns.</summary>
        public static int Count { get { lock (_patterns) return _patterns.Count; } }

        /// <summary>Loads every Gesture export of the registry's script packages (Unreal.Formats Gesture.LoadAll).</summary>
        public static void Load(ClassRegistry registry)
        {
            foreach (var g in Gesture.LoadAll(registry))
            {
                var pts = new GesturePoint[g.Points.Count];
                for (int i = 0; i < pts.Length; i++) pts[i] = new GesturePoint(g.Points[i].X, g.Points[i].Y, g.Points[i].Z);
                Register(g.Path, pts);
            }
        }

        /// <summary>Adds or replaces a pattern ("HPBase.FlipPattern").</summary>
        public static void Register(string path, GesturePoint[] points)
        {
            lock (_patterns) _patterns[path] = points;
        }

        /// <summary>The pattern's points (Gesture.Points), empty when unknown.</summary>
        public static GesturePoint[] Get(ObjRef gesture)
        {
            if (gesture.IsNone) return Array.Empty<GesturePoint>();
            lock (_patterns)
            {
                if (_patterns.TryGetValue(gesture.Path, out var p)) return p;
                // Object paths may be written without the package ("FlipPattern") or with it.
                int dot = gesture.Path.LastIndexOf('.');
                if (dot >= 0 && _patterns.TryGetValue("HPBase." + gesture.Path.Substring(dot + 1), out p)) return p;
                if (dot < 0 && _patterns.TryGetValue("HPBase." + gesture.Path, out p)) return p;
            }
            return Array.Empty<GesturePoint>();
        }

        /// <summary>int(Gesture.Points): the number of points.</summary>
        public static int NumPoints(ObjRef gesture) => Get(gesture).Length;

        /// <summary>Gesture.Points[i] as a vector (zero when out of range: accessed none / out of bounds in the original).</summary>
        public static Vector Point(ObjRef gesture, int i)
        {
            var p = Get(gesture);
            return i >= 0 && i < p.Length ? new Vector(p[i].X, p[i].Y, p[i].Z) : Vector.Zero;
        }

        /// <summary>Gesture.CompareGesture(DrawnPoints, Accuracy) (UGesture::execCompareGesture, Engine.dll!0xa3c40).</summary>
        public static float CompareGesture(ObjRef gesture, IReadOnlyList<Vector> drawn, float accuracy)
        {
            var d = new GesturePoint[drawn.Count];
            for (int i = 0; i < d.Length; i++) d[i] = new GesturePoint(drawn[i].X, drawn[i].Y, drawn[i].Z);
            return GestureMatch.CompareGesture(Get(gesture), d, accuracy);
        }

        /// <summary>Gesture.CompareGesturePoint(Point, Accuracy) (UGesture::execCompareGesturePoint, Engine.dll!0xa39a0).</summary>
        public static float CompareGesturePoint(ObjRef gesture, Vector point, float accuracy)
            => GestureMatch.CompareGesturePoint(Get(gesture), point.X, point.Y, accuracy);
    }
}
