using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.14 §5 route planning (test tool, not the original): which floor cells the walking player can reach from where Harry
/// stands, as a map. Planning aid for the spell challenges' multi-storey rooms, where the course player's path finder
/// (<see cref="H214WizardCardTests.FindPath"/>) is given one leg at a time.
/// </summary>
[Collection(nameof(H213StoryAlone))]
public class H214ReachDiag
{
    readonly ITestOutputHelper _o;
    public H214ReachDiag(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Diagnostics (env H214_REACH=x0,y0@x1,y1@step[@drop]; H214_MAPSPEC=Map@GSTATE@Prev; H214_SPELLS; optional H214_ROUTE
    /// played first without damage for H214_FRAMES ticks, H214_START=x,y,z,yaw a teleport at tick 60): a flood fill over
    /// 16-uu floor cells from Harry's place at the end, with FindPath's rules (a cell is walkable when its centre and four
    /// points 18 uu round it have floors within 40 uu; up to 34 uu up) and drops up to `drop` uu (default 60). The window
    /// is printed with the reached floor's height /10 on a `step` grid ('.' not reached), then the reached heights and
    /// their cell counts; to H214_OUT (reach.txt) under work\hp2extras.
    /// </summary>
    [SkippableFact]
    public void DiagReach()
    {
        var spec = Environment.GetEnvironmentVariable("H214_REACH");
        Skip.If(string.IsNullOrEmpty(spec), "H214_REACH not set");
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        var p = spec.Split('@');
        float[] w0 = p[0].Split(',').Select(s => float.Parse(s, ci)).ToArray(), w1 = p[1].Split(',').Select(s => float.Parse(s, ci)).ToArray();
        float step = float.Parse(p[2], ci), drop = p.Length > 3 ? float.Parse(p[3], ci) : 60f;
        var ms = (Environment.GetEnvironmentVariable("H214_MAPSPEC") ?? "Ch2Skurge@GSTATE060@Grandstaircase_hub").Split('@');
        var spellEnv = Environment.GetEnvironmentVariable("H214_SPELLS");
        var spells = spellEnv == null ? H214Ch2Tests.Ch2Spells : spellEnv.Split(',').Select(n => typeof(harry).Assembly.GetTypes().First(t => t.Name == n)).ToArray();
        var route = Environment.GetEnvironmentVariable("H214_ROUTE");
        int frames = int.Parse(Environment.GetEnvironmentVariable("H214_FRAMES") ?? "60");
        var start = Environment.GetEnvironmentVariable("H214_START");
        var pilot = string.IsNullOrEmpty(route) ? null : new CoursePlayer(route);
        var din = new DeviceInput();
        var r = H24TransitionTests.Leg(ms[0], H214WizardCardTests.From(ms[1], ms[2]), 0, frames, null, null, null, f => new List<DeviceInput> { din }, (run, f) =>
        {
            din = new DeviceInput();
            var h = (harry)run.Host.PawnOf(0);
            if (f == 1) { h.bFraserMode = true; foreach (var sp in spells) h.AddToSpellBook(sp); }
            if (start != null && f == 60)
            {
                var s = start.Split(',').Select(x => float.Parse(x, ci)).ToArray();
                H23WillowTests.Teleport(h, s[0], s[1], s[2], (int)s[3]);
            }
            if (h.CutNotifyActor != null && f % 8 == 0) { din.Buttons = DeviceButtons.SkipCutScene; din.Pressed = DeviceButtons.SkipCutScene; }
            pilot?.Think(run.World, h, f, ref din);
        });
        var harry = (harry)r.Host.PawnOf(0);
        var parents = new Dictionary<(int, int, int), (int, int, int)>();
        var reached = Reach(r.World, harry.Location, drop, parents: parents);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(FormattableString.Invariant($"from ({harry.Location.X:0},{harry.Location.Y:0},{harry.Location.Z:0}) drop {drop}: {reached.Count} cells"));
        // H214_REACHTO=x,y,z: the flood's path to the reached cell nearest that point, as waypoints (a turn or 160 uu)
        if (Environment.GetEnvironmentVariable("H214_REACHTO") is string to && to.Length > 0)
        {
            var t = to.Split(',').Select(s => float.Parse(s, ci)).ToArray();
            var goal = parents.Keys.Concat(new[] { parents.Values.FirstOrDefault() }).OrderBy(k => MathF.Pow(k.Item1 * 16 - t[0], 2) + MathF.Pow(k.Item2 * 16 - t[1], 2) + MathF.Pow(k.Item3 * 8 - t[2], 2)).First();
            var path = new List<(int, int, int)> { goal };
            while (parents.TryGetValue(path[^1], out var pr) && path.Count < 5000) path.Add(pr);
            path.Reverse();
            var wps = new List<string>();
            (int, int)? dir = null; int run = 0;
            for (int k = 1; k < path.Count; k++)
            {
                var d = (path[k].Item1 - path[k - 1].Item1, path[k].Item2 - path[k - 1].Item2);
                if ((dir != null && d != dir) || ++run >= 10 || k == path.Count - 1)
                {
                    wps.Add(FormattableString.Invariant($"{path[k - 1].Item1 * 16},{path[k - 1].Item2 * 16} r=10"));
                    run = 0;
                }
                dir = d;
            }
            wps.Add(FormattableString.Invariant($"{path[^1].Item1 * 16},{path[^1].Item2 * 16} r=8"));
            sb.AppendLine("path to " + to + FormattableString.Invariant($" (z {path[^1].Item3 * 8}): ") + string.Join(";", wps));
        }
        sb.Append("      ");
        for (float x = w0[0]; x <= w1[0]; x += step) sb.Append(FormattableString.Invariant($"{x / 10,5:0}"));
        sb.AppendLine();
        for (float y = w1[1]; y >= w0[1]; y -= step)
        {
            sb.Append(FormattableString.Invariant($"{y,6:0}"));
            for (float x = w0[0]; x <= w1[0]; x += step)
            {
                // the highest reached floor among the 16-uu cells in this display cell
                float best = float.NaN;
                for (float cx = x - step / 2 + 8; cx < x + step / 2; cx += 16)
                    for (float cy = y - step / 2 + 8; cy < y + step / 2; cy += 16)
                        foreach (var z in reached.TryGetValue(((int)MathF.Round(cx / 16f), (int)MathF.Round(cy / 16f)), out var zs) ? zs : new List<float>())
                            if (float.IsNaN(best) || z > best) best = z;
                sb.Append(float.IsNaN(best) ? "    ." : FormattableString.Invariant($"{best / 10f,5:0}"));
            }
            sb.AppendLine();
        }
        foreach (var g in reached.Values.SelectMany(v => v).GroupBy(z => (int)MathF.Round(z / 10f) * 10).OrderBy(g => g.Key))
            sb.AppendLine($"z {g.Key}: {g.Count()} cells");
        File.WriteAllText(Path.Combine(TestData.Work("hp2extras"), Environment.GetEnvironmentVariable("H214_OUT") ?? "reach.txt"), sb.ToString());
    }

    /// <summary>Flood fill from <paramref name="from"/>: (cell x, cell y) → the reached floor heights there.</summary>
    internal static Dictionary<(int, int), List<float>> Reach(World w, Vector from, float drop, float cell = 16f, int maxNodes = 400000, Dictionary<(int, int, int), (int, int, int)> parents = null)
    {
        var lv = w.Actors.First(x => x != null).XLevel;
        var cache = new Dictionary<(int, int, int), float>();
        float Floor(float x, float y, float zRef, float below)
        {
            var key = ((int)MathF.Round(x), (int)MathF.Round(y), (int)MathF.Floor(zRef / 8f) * 4096 + (int)below);
            if (cache.TryGetValue(key, out var z)) return z;
            lv.SingleLineCheck(out var hit, null, new Vector(x, y, zRef - below), new Vector(x, y, zRef + 70f), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, new Vector(6f, 6f, 2f));
            z = hit.Time < 1f && hit.Time > 0.001f && hit.Normal.Z > 0.7f ? hit.Location.Z : float.NaN;
            cache[key] = z;
            return z;
        }
        float Walk(float x, float y, float zRef, float below)
        {
            float c = Floor(x, y, zRef, below);
            if (float.IsNaN(c)) return float.NaN;
            foreach (var (dx, dy) in new[] { (18f, 0f), (-18f, 0f), (0f, 18f), (0f, -18f) })
            {
                float o = Floor(x + dx, y + dy, c, 200f);
                if (float.IsNaN(o) || MathF.Abs(o - c) > 40f) return float.NaN;
            }
            return c;
        }
        int Ix(float v) => (int)MathF.Round(v / cell);
        float startZ = Floor(from.X, from.Y, from.Z - 30f, 200f);
        var result = new Dictionary<(int, int), List<float>>();
        if (float.IsNaN(startZ)) return result;
        var seen = new HashSet<(int, int, int)>();
        var queue = new Queue<(int x, int y, float z)>();
        queue.Enqueue((Ix(from.X), Ix(from.Y), startZ));
        seen.Add((Ix(from.X), Ix(from.Y), (int)MathF.Round(startZ / 8f)));
        var dirs = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        int n = 0;
        while (queue.Count > 0 && n++ < maxNodes)
        {
            var (cx, cy, cz) = queue.Dequeue();
            if (!result.TryGetValue((cx, cy), out var zs)) result[(cx, cy)] = zs = new List<float>();
            zs.Add(cz);
            foreach (var (dx, dy) in dirs)
            {
                float nz = Walk((cx + dx) * cell, (cy + dy) * cell, cz, drop + 10f);
                if (float.IsNaN(nz) || nz - cz > 34f || cz - nz > drop) continue;
                // a thin wall between the cells (thinner than a cell): a Harry-wide box moved across at knee height
                float hz = MathF.Max(cz, nz) + 55f;
                lv.SingleLineCheck(out var wall, null, new Vector((cx + dx) * cell, (cy + dy) * cell, hz), new Vector(cx * cell, cy * cell, hz), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, new Vector(12f, 12f, 20f));
                if (wall.Time < 1f) continue;
                var key = (cx + dx, cy + dy, (int)MathF.Round(nz / 8f));
                if (!seen.Add(key)) continue;
                if (parents != null) parents[key] = (cx, cy, (int)MathF.Round(cz / 8f));
                queue.Enqueue((cx + dx, cy + dy, nz));
            }
        }
        return result;
    }
}
