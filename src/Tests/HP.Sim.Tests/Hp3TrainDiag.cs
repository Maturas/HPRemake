using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.11 probe (HP_PROBE=1): the Hogwarts Express layout for the by-input route - triggers, cut-scene triggers, movers,
/// mount volumes, pickups, spell targets with place, size and event. Output work\hp3train\layout.txt.
/// </summary>
public class Hp3TrainDiag
{
    readonly ITestOutputHelper _o;
    public Hp3TrainDiag(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Layout()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var sb = new System.Text.StringBuilder();
        string F(Vector v) => FormattableString.Invariant($"({v.X:0},{v.Y:0},{v.Z:0})");
        foreach (var a in w.Actors.Where(a => a != null && !a.bDeleteMe).OrderBy(a => a.Location.X))
        {
            var t = a.GetType().Name;
            bool want = a is Trigger || a is Mover || t.Contains("Volume") || t.Contains("Trigger")
                || t.Contains("Spawner") || t.Contains("Book") || t.Contains("Dementor") || t.Contains("Scabbers") || a is Pawn || t.Contains("PlayerStart")
                || t.Contains("KeyPoint") || t.Contains("Corral") || t.Contains("Gargoyle", StringComparison.OrdinalIgnoreCase) || t.Contains("Save") || a is KWDecoration || a.GetType().Name.Contains("Light") || t.Contains("Emitter");
            if (!want) continue;
            sb.AppendLine(FormattableString.Invariant($"{a.ObjectName,-28} {t,-28} {F(a.Location)} r {a.CollisionRadius:0} h {a.CollisionHeight:0} yaw {a.Rotation.Yaw & 65535} tag {a.Tag} ev {a.Event} st {a.GetStateName()} col {a.bCollideActors}/{a.bBlockActors} hid {a.bHidden}{(a is KWDecoration d ? $" anims {d.AnimInfos.Count} {string.Join("/", d.AnimInfos.Select(i => i.AnimationName))} mesh {d.Mesh}{d.StaticMesh}" : "")}"));
        }
        var dir = TestData.Work("hp3train");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "layout.txt"), sb.ToString());
        _o.WriteLine(sb.ToString());
    }

    /// <summary>
    /// A top-down height map (env HP3_MAP "x0,x1,y0,y1,step,ztop"): per cell a downward trace (radius 8) from ztop through
    /// blocking geometry/actors; '.' floor near −95, digits = 16-UU steps above it, '#' solid at ztop, ' ' nothing,
    /// lower case = below the floor. Rows are +Y at the top. Output work\hp3train\map.txt.
    /// </summary>
    [SkippableFact]
    public void Map()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var h = w.Level.PlayerHeroActor;
        var f = (Environment.GetEnvironmentVariable("HP3_MAP") ?? "-2300,5700,-320,400,16,60").Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        float x0 = f[0], x1 = f[1], y0 = f[2], y1 = f[3], st = f[4], zt = f[5];
        float floor = f.Length > 6 ? f[6] : -95f;
        var ext = new Vector(8, 8, 1);
        var sb = new System.Text.StringBuilder();
        for (float xs = x0; xs < x1; xs += 64 * st)
        {
            sb.AppendLine(FormattableString.Invariant($"x {xs:0} .. {Math.Min(x1, xs + 64 * st):0} (column = {st} UU)"));
            for (float y = y1; y >= y0; y -= st)
            {
                var line = new System.Text.StringBuilder(FormattableString.Invariant($"{y,6:0} "));
                for (float x = xs; x < Math.Min(x1, xs + 64 * st); x += st)
                {
                    var top = new Vector(x, y, zt);
                    float? hz = null; bool solid = false;
                    foreach (var r in h.TraceActors(new Vector(x, y, floor - 300), top, ext))
                    {
                        var a = r.Actor;
                        if (a is not LevelInfo && !(a.bBlockActors || a.bBlockPlayers)) continue;
                        if (r.Location.Z >= zt - 0.5f) solid = true; else hz = r.Location.Z - 1;
                        break;
                    }
                    char c;
                    if (solid) c = '#';
                    else if (hz == null) c = ' ';
                    else
                    {
                        int k = (int)MathF.Round((hz.Value - floor) / 16f);
                        c = k == 0 ? '.' : k > 0 ? (k > 9 ? '+' : (char)('0' + k)) : (k < -9 ? '_' : (char)('a' - k - 1));
                    }
                    line.Append(c);
                }
                sb.AppendLine(line.ToString());
            }
        }
        File.WriteAllText(Path.Combine(TestData.Work("hp3train"), "map.txt"), sb.ToString());
    }

    /// <summary>Actors the presentation would draw as sprites (not hidden, DT_Sprite) after 2 s: work\hp3train\sprites.txt.</summary>
    [SkippableFact]
    public void Sprites()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        for (int i = 0; i < 120; i++) host.Step(host.Tick, null);
        var sb = new System.Text.StringBuilder();
        foreach (var g in w.Actors.Where(a => a != null && !a.bDeleteMe && !a.bHidden && a.DrawType == EDrawType.DT_Sprite).GroupBy(a => a.GetType().Name))
            sb.AppendLine($"{g.Key} x{g.Count()}: {string.Join(" ", g.Take(6).Select(a => a.ObjectName + "(" + a.Texture + ")"))}");
        File.WriteAllText(Path.Combine(TestData.Work("hp3train"), "sprites.txt"), sb.ToString());
    }

    /// <summary>Bump-line localisation lookups and the heroes' bump settings: work\hp3train\bump.txt.</summary>
    [SkippableFact]
    public void Bump()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("count " + w.Localize("RON_AloTutBumps", "Count", "BumpSet") + " line0 " + w.Localize("RON_AloTutBumps", "line0", "BumpSet")
                      + " text " + w.Localize("all", "pc_ron_bumpline_28", "BumpDialog"));
        foreach (var k in w.AllActors<KWPawn>().Where(p => p is HPHeroPawn))
            sb.AppendLine($"{k.ObjectName} prefix '{k.BumpLineSetPrefix}' set '{k.BumpLineSet}' alt '{k.AlternateBumpLineSet}' use {k.bUseBumpLine} random {k.bDoRandomBumpLine}");
        foreach (var k in w.AllActors<KWPawn>().Where(p => p.bCanBePickedUp)) sb.AppendLine($"pickable {k.ObjectName} {k.GetType().Name}");
        foreach (var k in w.AllActors<HP.Game.HP3.HGame.HPCharacter>()) sb.AppendLine($"oomw {k.ObjectName} prio {k.GetOutOfMyWayPriority} t {k.GetOutOfMyWayMoveTime}");
        foreach (var c in w.AllActors<CompanionCorral>()) sb.AppendLine($"{c.ObjectName} set '{c.BumpLineSet}' timeout {c.IdleHintTimeout} {c.IdleHintTimeoutMin}..{c.IdleHintTimeoutMax}");
        File.WriteAllText(Path.Combine(TestData.Work("hp3train"), "bump.txt"), sb.ToString());
    }

    /// <summary>Zone actors and their fog fields (reflection): work\hp3train\zones.txt.</summary>
    [SkippableFact]
    public void Zones()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut(Environment.GetEnvironmentVariable("HP3_MAPNAME") ?? "HP3_Adv1Express", out var host);
        var sb = new System.Text.StringBuilder();
        foreach (var z in w.Actors.Where(a => a != null && a.GetType().Name.Contains("Zone")))
        {
            sb.Append($"{z.ObjectName} {z.GetType().Name} at {z.Location}:");
            foreach (var f in z.GetType().GetFields().Where(f => f.Name.Contains("Fog") || f.Name.Contains("Ambient") || f.Name == "ZoneTag"))
                sb.Append($" {f.Name}={f.GetValue(z)}");
            sb.AppendLine();
        }
        var h = w.Level.PlayerHeroActor;
        sb.AppendLine($"hero zone {h.Region.Zone?.ObjectName}");
        File.WriteAllText(Path.Combine(TestData.Work("hp3train"), "zones.txt"), sb.ToString());
    }

    /// <summary>Traces along +X (or the env HP3_RAYS "x0,x1,y,z;..." list) with the hero's extent and logs what blocks.</summary>
    [SkippableFact]
    public void Rays()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var h = w.Level.PlayerHeroActor;
        var sb = new System.Text.StringBuilder();
        var ext = new Vector(h.CollisionRadius, h.CollisionRadius, h.CollisionHeight);
        foreach (var spec in (Environment.GetEnvironmentVariable("HP3_RAYS") ?? "1300,1700,0,-57").Split(';'))
        {
            var f = spec.Split(',').Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var a = new Vector(f[0], f[1], f[2]); var b = new Vector(f[3], f[4], f[5]);
            var hit = h.Trace(out var hl, out var hn, b, a, true, ext);
            sb.AppendLine(FormattableString.Invariant($"{a} → {b}: hit {hit?.ObjectName} ({hit?.GetType().Name}) at {hl} n {hn}"));
            var hit0 = h.Trace(out hl, out hn, b, a, true, default);
            sb.AppendLine(FormattableString.Invariant($"   point: hit {hit0?.ObjectName} ({hit0?.GetType().Name}) at {hl} n {hn}"));
        }
        File.WriteAllText(Path.Combine(TestData.Work("hp3train"), "rays.txt"), sb.ToString());
        _o.WriteLine(sb.ToString());
    }
}
