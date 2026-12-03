using System;
using System.Linq;
using HP.Sim;
using HP.Sim.Engine;
using HP.Sim.Collision;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H3.12 probe (HP_PROBE=1): dumps every set field of the named actors of a map (PROBE_MAP, PROBE_ACTORS =
/// comma-separated object names or tags). Output: work\logs\sim\hp3_actors_{map}.txt.</summary>
public class Hp3ContentDiag
{
    readonly ITestOutputHelper _o;
    public Hp3ContentDiag(ITestOutputHelper o) { _o = o; }

    /// <summary>Ron placed at PROBE_AT = x,y,z after the intro; steps PROBE_TICKS and reports position, base, touching and
    /// the named movers' keys (PROBE_ACTORS).</summary>
    [SkippableFact]
    public void PlaceRon()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch1CarpeRetractumB";
        var at = (Environment.GetEnvironmentVariable("PROBE_AT") ?? "1650,6276,1760").Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var names = (Environment.GetEnvironmentVariable("PROBE_ACTORS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        int ticks = int.Parse(Environment.GetEnvironmentVariable("PROBE_TICKS") ?? "120");
        var w = Hp3CutSceneTests.Load(map, out var host);
        Hp3Ch1Tests.RunIntro(w, host);
        var ron = HP.Game.HP3.kwGame.Hp3Game.GetHeroController(w).Pawn;
        FireProbeEvents(w, host, ron);
        _o.WriteLine($"Ron r {ron.CollisionRadius} h {ron.CollisionHeight}; placed {HP.Game.HP3.kwGame.Hp3Game.FancySetLocation(ron, new Vector(at[0], at[1], at[2]))}");
        for (int i = 0; i < ticks; i++)
        {
            host.Step(host.Tick, null);
            if (i % 15 == 0 || i == ticks - 1)
                _o.WriteLine($"t{i} Ron {ron.Location} {ron.Physics} base {ron.Base} touching {string.Join(",", ron.Touching.Where(t => t != null).Select(t => t.ObjectName))} | " +
                    string.Join(" ", names.Select(n => w.FindActor(n)).Where(a => a != null).Select(a => a is Mover m ? $"{a.ObjectName} key {m.KeyNum} {m.Location}" : $"{a.ObjectName} {a.GetStateName()} {a.bDeleteMe}")));
        }
    }

    /// <summary>Floor heights (traces with Ron's extent from PROBE_ZTOP down 1000 UU) over PROBE_BOX = x0,y0,x1,y1,step;
    /// one char per cell: '#' blocked at the top, digits = floor depth below the top in 100s, '.' no floor.</summary>
    [SkippableFact]
    public void FloorMap()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch1CarpeRetractumB";
        var box = (Environment.GetEnvironmentVariable("PROBE_BOX") ?? "1200,5500,2500,6800,32").Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        float top = float.Parse(Environment.GetEnvironmentVariable("PROBE_ZTOP") ?? "1800");
        var w = Hp3CutSceneTests.Load(map, out var host);
        Hp3Ch1Tests.RunIntro(w, host);
        var ron = HP.Game.HP3.kwGame.Hp3Game.GetHeroController(w).Pawn;
        FireProbeEvents(w, host, ron);
        var ext = new Vector(ron.CollisionRadius, ron.CollisionRadius, ron.CollisionHeight);
        var lines = new System.Collections.Generic.List<string> { $"{map} box {string.Join(",", box)} top {top}; rows = y ascending, cols = x ascending" };
        for (float y = box[1]; y <= box[3]; y += box[4])
        {
            var sb = new System.Text.StringBuilder($"{y,6} ");
            for (float x = box[0]; x <= box[2]; x += box[4])
            {
                var start = new Vector(x, y, top);
                ron.XLevel.SingleLineCheck(out var hit, ron, new Vector(x, y, top - 1000), start, TraceFlags.World, ext);
                if (hit.Time <= 0.001f) sb.Append('#');
                else if (hit.Time >= 1f) sb.Append('.');
                else if (Environment.GetEnvironmentVariable("PROBE_RAW") != null) sb.Append($"{(int)hit.Location.Z,5}");
                else { int d = (int)((top - hit.Location.Z) / 100f); sb.Append(d > 9 ? '9' : (char)('0' + d)); }
            }
            lines.Add(sb.ToString());
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, $"hp3_floormap_{map}.txt"), lines);
    }

    /// <summary>Every actor within PROBE_R of PROBE_AT = x,y,z (class, name, tag, event, group, location, collision,
    /// mover keys). Output: work\logs\sim\hp3_near_{map}.txt.</summary>
    [SkippableFact]
    public void ListNear()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch1CarpeRetractum";
        var at = (Environment.GetEnvironmentVariable("PROBE_AT") ?? "-2560,5742,1298").Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        float r = float.Parse(Environment.GetEnvironmentVariable("PROBE_R") ?? "600");
        var c = new Vector(at[0], at[1], at[2]);
        var w = Hp3CutSceneTests.Load(map, out var host);
        var lines = new System.Collections.Generic.List<string>();
        foreach (var a in w.Actors.Where(a => a != null && (a.Location - c).Size() <= r).OrderBy(a => (a.Location - c).Size()))
        {
            string extra = a is Mover m ? $" keys [{string.Join("; ", Enumerable.Range(0, m.NumKeys).Select(k => (m.BasePos + m.KeyPos[k]).ToString()))}] state {m.GetStateName()}" : "";
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} group {a.Group} at {a.Location} rot {a.Rotation} r {a.CollisionRadius} h {a.CollisionHeight} coll {a.bCollideActors}/{a.bBlockActors}/{a.bBlockPlayers} ingame {a.bInCurrentGameState} mesh {a.StaticMesh}{extra}");
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, $"hp3_near_{map}.txt"), lines);
        _o.WriteLine($"{lines.Count} lines");
    }

    /// <summary>Walk reachability (no jumps): a flood fill over a PROBE_BOX grid from PROBE_AT (Ron's centre), each move a
    /// horizontal trace with Ron's extent raised by MaxStepHeight, then down to the floor (falls allowed). One char per
    /// cell: '.' not reached, else the reached centre height as (z - start z)/50 rounded, as a letter ('m' = same height,
    /// 'n' = +50, 'l' = −50 …); 'S' the start. Output: work\logs\sim\hp3_reach_{map}.txt.</summary>
    [SkippableFact]
    public void Reach()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch1CarpeRetractum";
        var box = (Environment.GetEnvironmentVariable("PROBE_BOX") ?? "-2800,5000,-1700,6000,16").Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var at = (Environment.GetEnvironmentVariable("PROBE_AT") ?? "-2263,5297,1224.5").Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var w = Hp3CutSceneTests.Load(map, out var host);
        Hp3Ch1Tests.RunIntro(w, host);
        var ron = HP.Game.HP3.kwGame.Hp3Game.GetHeroController(w).Pawn;
        FireProbeEvents(w, host, ron);
        ReachMap(ron, box, new Vector(at[0], at[1], at[2]), $"hp3_reach_{map}.txt");
    }

    /// <summary>The <see cref="Reach"/> flood fill from <paramref name="start"/> (or Ron's location) written to
    /// work\logs\sim\<paramref name="file"/>; usable from a route test while exploring.</summary>
    internal static void ReachMap(Pawn ron, float[] box, Vector? start = null, string file = "hp3_reach.txt", float up = 24f)
    {
        var s0 = start ?? ron.Location;
        var at = new[] { s0.X, s0.Y, s0.Z };
        string map = "";
        var ext = new Vector(ron.CollisionRadius, ron.CollisionRadius, ron.CollisionHeight);
        float step = box[4];
        int nx = (int)((box[2] - box[0]) / step) + 1, ny = (int)((box[3] - box[1]) / step) + 1;
        var best = new float?[nx, ny];
        var seen = new System.Collections.Generic.HashSet<(int, int, int)>();
        var q = new System.Collections.Generic.Queue<(int, int, float)>();
        int sx = (int)MathF.Round((at[0] - box[0]) / step), sy = (int)MathF.Round((at[1] - box[1]) / step);
        q.Enqueue((sx, sy, at[2])); seen.Add((sx, sy, (int)(at[2] / 20)));
        int[] dx = { 1, -1, 0, 0, 1, 1, -1, -1 }, dy = { 0, 0, 1, -1, 1, -1, 1, -1 };
        while (q.Count > 0 && seen.Count < 200000)
        {
            var (cx, cy, cz) = q.Dequeue();
            if (best[cx, cy] == null || cz > best[cx, cy]) best[cx, cy] = cz;
            for (int k = 0; k < 8; k++)
            {
                int ax = cx + dx[k], ay = cy + dy[k];
                if (ax < 0 || ay < 0 || ax >= nx || ay >= ny) continue;
                var from = new Vector(box[0] + cx * step, box[1] + cy * step, cz + up);
                var to = new Vector(box[0] + ax * step, box[1] + ay * step, cz + up);
                ron.XLevel.SingleLineCheck(out var hit, ron, to, from, TraceFlags.World, ext);
                if (hit.Time < 1f) continue;
                ron.XLevel.SingleLineCheck(out var down, ron, to - new Vector(0, 0, 1500f), to, TraceFlags.World, ext);
                if (down.Time >= 1f || down.Time <= 0.0001f) continue;
                float z = down.Location.Z;
                if (!seen.Add((ax, ay, (int)(z / 20)))) continue;
                q.Enqueue((ax, ay, z));
            }
        }
        var lines = new System.Collections.Generic.List<string> { $"{map} {seen.Count} states, reach from {string.Join(",", at)} box {string.Join(",", box)}; rows = y ascending; letter = (z - start)/50, m = same" };
        for (int y = 0; y < ny; y++)
        {
            var sb = new System.Text.StringBuilder($"{box[1] + y * step,6} ");
            for (int x = 0; x < nx; x++)
            {
                if (x == sx && y == sy) { sb.Append('S'); continue; }
                if (best[x, y] == null) { sb.Append('.'); continue; }
                int d = (int)MathF.Round((best[x, y].Value - at[2]) / 50f);
                sb.Append((char)('m' + Math.Clamp(d, -12, 13)));
            }
            lines.Add(sb.ToString());
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, file), lines);
    }

    /// <summary>PROBE_EVENTS =comma-separated events triggered (by Ron) before the probe, then 240 ticks.</summary>
    static void FireProbeEvents(World w, SimHost host, Pawn ron)
    {
        var evs = (Environment.GetEnvironmentVariable("PROBE_EVENTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (evs.Length == 0) return;
        foreach (var e in evs) ron.TriggerEvent(new Name(e), ron, ron);
        for (int i = 0; i < 240; i++) host.Step(host.Tick, null);
    }

    [SkippableFact]
    public void DumpActors()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch1CarpeRetractumB";
        var names = (Environment.GetEnvironmentVariable("PROBE_ACTORS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
        var w = Hp3CutSceneTests.Load(map, out var host);
        var lines = new System.Collections.Generic.List<string>();
        foreach (var a in w.Actors.Where(a => a != null && names.Any(n => string.Equals(a.ObjectName.ToString(), n, StringComparison.OrdinalIgnoreCase) ||
                     (!a.Tag.IsNone && string.Equals(a.Tag.Text, n, StringComparison.OrdinalIgnoreCase)) || string.Equals(a.GetType().Name, n, StringComparison.OrdinalIgnoreCase))))
        {
            lines.Add($"== {a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} state {a.GetStateName()} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight}");
            foreach (var f in a.GetType().GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                object v;
                try { v = f.GetValue(a); } catch { continue; }
                if (v == null || (v is string s && s == "") || (v is bool b && !b) || (v is float fl && fl == 0) || (v is int i && i == 0) || (v is byte by && by == 0)) continue;
                if (v is System.Collections.IEnumerable e && v is not string)
                {
                    var items = e.Cast<object>().Take(16).Select(x => x?.ToString()).ToArray();
                    if (items.Length == 0) continue;
                    v = "[" + string.Join("; ", items) + "]";
                }
                lines.Add($"   {f.Name} = {v}");
            }
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, $"hp3_actors_{map}.txt"), lines);
        _o.WriteLine($"{lines.Count} lines");
    }
}
