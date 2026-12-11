using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.Automation;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Collision;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content8 test tool (not game code): plans a walking route for a test pilot over the level geometry where the
/// navigation network does not connect — a breadth-first search on a grid (<c>step</c> UU) whose cells are the floor
/// heights the pawn's collision box lands on (traced down from the neighbour's floor + MaxStepHeight + 4); a step is
/// allowed when the box fits and the floor rises at most MaxStepHeight and falls at most <c>maxDrop</c>. The route is
/// thinned to waypoints where the direction changes. Static geometry only (movers where they are at planning time).
/// </summary>
internal static class Hp3GridRoute
{
    /// <summary>Why the last search failed (the explored area).</summary>
    internal static string LastFailure;

    internal static List<Vector> Find(Pawn p, Vector from, Vector to, float step = 16f, float maxDrop = 40f, int maxCells = 400000)
    {
        var w = p.XLevel;
        var ext = new Vector(p.CollisionRadius, p.CollisionRadius, p.CollisionHeight);
        float climb = p.MaxStepHeight + 4f;
        var floor = new Dictionary<(int, int), float>();
        var prev = new Dictionary<(int, int), (int, int)>();
        (int, int) Cell(Vector v) => ((int)MathF.Round(v.X / step), (int)MathF.Round(v.Y / step));
        var start = Cell(from);
        var goal = Cell(to);
        floor[start] = from.Z;
        prev[start] = start;
        var q = new Queue<(int, int)>();
        q.Enqueue(start);
        var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1) };
        bool found = false;
        while (q.Count > 0 && prev.Count < maxCells)
        {
            var c = q.Dequeue();
            if (Math.Abs(c.Item1 - goal.Item1) <= 1 && Math.Abs(c.Item2 - goal.Item2) <= 1) { goal = c; found = true; break; }
            float z = floor[c];
            foreach (var d in dirs)
            {
                var n = (c.Item1 + d.Item1, c.Item2 + d.Item2);
                if (prev.ContainsKey(n)) continue;
                var top = new Vector(n.Item1 * step, n.Item2 * step, z + climb);
                // the box must fit at the top of the step, and sideways from here
                w.SingleLineCheck(out var side, p, top, new Vector(c.Item1 * step, c.Item2 * step, z + climb), TraceFlags.AllBlocking, ext);
                if (side.Time < 1f) continue;
                w.SingleLineCheck(out var down, p, top - new Vector(0f, 0f, climb + maxDrop), top, TraceFlags.AllBlocking, ext);
                if (down.Time <= 0.0001f || down.Time >= 1f) continue;
                prev[n] = c;
                floor[n] = down.Location.Z;
                q.Enqueue(n);
            }
        }
        if (!found)
        {
            LastFailure = $"explored {prev.Count} cells, x {prev.Keys.Min(k => k.Item1) * step}..{prev.Keys.Max(k => k.Item1) * step}, y {prev.Keys.Min(k => k.Item2) * step}..{prev.Keys.Max(k => k.Item2) * step}";
            return null;
        }
        var cells = new List<(int, int)>();
        for (var c = goal; ; c = prev[c]) { cells.Add(c); if (c.Equals(start)) break; }
        cells.Reverse();
        var pts = new List<Vector>();
        (int, int) lastDir = (0, 0);
        for (int i = 1; i < cells.Count; i++)
        {
            var d = (cells[i].Item1 - cells[i - 1].Item1, cells[i].Item2 - cells[i - 1].Item2);
            if (!d.Equals(lastDir) && i > 1) pts.Add(new Vector(cells[i - 1].Item1 * step, cells[i - 1].Item2 * step, floor[cells[i - 1]]));
            lastDir = d;
        }
        pts.Add(to);
        // drop points closer than 48 UU to the previous one (zig-zags of the 8-neighbour grid)
        var thin = new List<Vector>();
        foreach (var v in pts) if (thin.Count == 0 || (v - thin[^1]).Size2D() >= 48f || v == to) thin.Add(v);
        return thin;
    }

    /// <summary>The route as autopilot waypoints (radius <paramref name="radius"/>, the last one tighter).</summary>
    internal static Hp3Autopilot.Waypoint[] Waypoints(List<Vector> route, float radius = 24f)
        => route.Select((v, i) => Hp3Autopilot.P(v.X, v.Y, i == route.Count - 1 ? 16f : radius)).ToArray();
}
