using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.13 follow-up (hp2story2): checks against the original for the story run's open points (docs/milestones/H2.13.md §6).
/// </summary>
public class H213bStoryTests
{
    readonly ITestOutputHelper _o;
    public H213bStoryTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Diagnostics (env H213B_MAP=Map@GSTATE@Prev): the map's layout for routes — Harry, navigation points, triggers,
    /// cut scenes, movers — written to work\hp2story2\layout_Map.txt.</summary>
    [SkippableFact]
    public void DiagLayout()
    {
        var spec = Environment.GetEnvironmentVariable("H213B_MAP");
        Skip.If(string.IsNullOrEmpty(spec), "H213B_MAP not set");
        var sb = new System.Text.StringBuilder();
        foreach (var one in spec.Split(','))
        {
            var p = one.Split('@');
            var r = H24TransitionTests.Leg(p[0], From(p[1], p[2]), 0, 2, null);
            var h = (harry)r.Host.PawnOf(0);
            sb.AppendLine($"== {one}: harry {h.Location} yaw {h.Rotation.Yaw} travel {r.Travel}");
            foreach (var a in r.World.Actors.Where(a => a != null && !a.bDeleteMe && (a is NavigationPoint || a is Triggers || a is CutScene || a is Mover || a is Pawn || a is Keypoint)))
                sb.AppendLine($"  {a.ObjectName,-28} {a.GetType().Name,-24} {a.Location} r {a.CollisionRadius:0} h {a.CollisionHeight:0} tag {a.Tag} ev {a.Event} cut '{a.CutName}' inGS {a.bInCurrentGameState} st {a.GetStateName()}{(a is CutScene cs ? $" file {cs.FileName} bump {cs.bBumpStarts} trig {cs.bTriggerStarts} load {cs.bLevelLoadStarts}" : "")}");
        }
        var dir = TestData.Work("hp2story2");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "layout.txt"), sb.ToString());
    }

    /// <summary>
    /// Persistent actors across the story's level changes (Hp2Persistence): Entryhall_hub in GState010 → (Ron's lead, the Fat
    /// Lady: TriggerChangeLevel14) → Transition → Entryhall_hub in GState020. A bPersistent actor's script property changed
    /// before leaving (DrawScale, a non-native Actor property) comes back on the next entry; the travel carries the store.
    /// </summary>
    [SkippableFact]
    public void PersistentActorsComeBackOnTheNextEntry()
    {
        var game = TestData.RequireHP2();
        var reg = H22FlowTests.Registry(game);
        string name = null;
        var a = H24TransitionTests.Leg("Entryhall_hub", From("GSTATE010", "Grounds_Night"), 0, 400, null, null, (run, f) =>
        {
            if (f != 300) return;
            var p = run.World.Actors.FirstOrDefault(x => x != null && !x.bDeleteMe && x.bPersistent && x is not PlayerPawn);
            Assert.NotNull(p);
            name = p.ObjectName.ToString();
            p.DrawScale = 1.37f;
            ((harry)run.Host.PawnOf(0)).LoadLevel("Transition.unr");
        });
        _o.WriteLine($"persistent: {string.Join(", ", a.World.Actors.Where(x => x != null && x.bPersistent).Select(x => x.ObjectName + ":" + x.GetType().Name))}; changed {name}; travel {a.Travel}");
        var t1 = Hp2LevelFlow.CaptureTravel((PlayerPawn)a.Host.PawnOf(0), reg);
        Assert.True(t1.ContainsKey(Hp2Persistence.TravelKey), "the travel carries the store");
        var b = H24TransitionTests.Leg("Transition", t1, 0, 3, null);
        var t2 = Hp2LevelFlow.CaptureTravel((PlayerPawn)b.Host.PawnOf(0), reg);
        t2["CurrentGameState"] = "GSTATE020";
        var c = H24TransitionTests.Leg("Entryhall_hub", t2, 0, 2, null);
        var back = c.World.FindActor(name);
        _o.WriteLine($"back: {back?.ObjectName} DrawScale {back?.DrawScale}");
        Assert.Equal(1.37f, back.DrawScale);
    }

    /// <summary>Diagnostics (env H213B_FLOOR=Map@GSTATE@Prev@x0,y0@x1,y1@step@zTop@zBottom): the floors under a line (all hits
    /// of downward traces, world and movers) — for the walking test player's routes.</summary>
    [SkippableFact]
    public void DiagFloor()
    {
        var spec = Environment.GetEnvironmentVariable("H213B_FLOOR");
        Skip.If(string.IsNullOrEmpty(spec), "H213B_FLOOR not set");
        var p = spec.Split('@');
        var r = H24TransitionTests.Leg(p[0], From(p[1], p[2]), 0, 2, null);
        if (p.Length > 8 && p[8] == "grid")
        {
            // a grid of first floor heights (/100, '.' none): x0,y0 .. x1,y1 every step; trace from zTop down to zBottom
            float[] g0 = p[3].Split(',').Select(float.Parse).ToArray(), g1 = p[4].Split(',').Select(float.Parse).ToArray();
            float gs = float.Parse(p[5]), gt = float.Parse(p[6]), gb = float.Parse(p[7]);
            var lv = r.World.Actors.First(x => x != null).XLevel;
            var gsb = new System.Text.StringBuilder();
            for (float y = g0[1]; y <= g1[1]; y += gs)
            {
                gsb.Append(FormattableString.Invariant($"{y,6:0}:"));
                for (float x = g0[0]; x <= g1[0]; x += gs)
                {
                    lv.SingleLineCheck(out var hit, null, new Vector(x, y, gb), new Vector(x, y, gt), HP.Sim.Collision.TraceFlags.Level | HP.Sim.Collision.TraceFlags.Movers, Vector.Zero);
                    if (p.Length > 9 && float.TryParse(p[9], out float unit))
                        // compact form ("grid@unit"): one character, (zTop − floor) / unit in base 36, '#' solid at zTop,
                        // ' ' no floor
                        gsb.Append(hit.Time >= 1f ? ' ' : hit.Time <= 0.0001f ? '#' : "0123456789abcdefghijklmnopqrstuvwxyz"[Math.Min(35, (int)((gt - hit.Location.Z) / unit))]);
                    else gsb.Append(hit.Time < 1f ? FormattableString.Invariant($"{-hit.Location.Z / 100f,4:0}") : "   .");
                }
                gsb.AppendLine();
            }
            File.WriteAllText(Path.Combine(TestData.Work("hp2story2"), "floor.txt"), gsb.ToString());
            return;
        }
        float[] a = p[3].Split(',').Select(float.Parse).ToArray(), b = p[4].Split(',').Select(float.Parse).ToArray();
        float step = float.Parse(p[5]), top = float.Parse(p[6]), bottom = float.Parse(p[7]);
        var lvl = r.World.Actors.First(x => x != null).XLevel;
        int n = (int)(MathF.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1])) / step);
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i <= n; i++)
        {
            float x = a[0] + (b[0] - a[0]) * i / n, y = a[1] + (b[1] - a[1]) * i / n;
            var hits = new List<string>();
            float z = top;
            for (int k = 0; k < 6 && z > bottom; k++)
            {
                lvl.SingleLineCheck(out var hit, null, new Vector(x, y, bottom), new Vector(x, y, z), HP.Sim.Collision.TraceFlags.AllColliding, Vector.Zero);
                if (hit.Time >= 1f) break;
                hits.Add($"{hit.Location.Z:0}{(hit.Actor != null && hit.Actor != r.World.Level ? ":" + hit.Actor.ObjectName : "")}");
                z = hit.Location.Z - 2f;
            }
            sb.AppendLine(FormattableString.Invariant($"({x:0},{y:0}): {string.Join(" ", hits)}"));
        }
        Directory.CreateDirectory(TestData.Work("hp2story2"));
        File.WriteAllText(Path.Combine(TestData.Work("hp2story2"), "floor.txt"), sb.ToString());
    }

    static Dictionary<string, object> From(string gs, string prev) => new(StringComparer.OrdinalIgnoreCase) { ["CurrentGameState"] = gs, ["PreviousLevelName"] = prev };

    /// <summary>Diagnostics (env H213B_PROBE=Map@GSTATE@Prev@x,y,z@actor1,actor2…[@touch]): Harry put at x,y,z (touching the
    /// last name first when "touch" is given), then every 20 ticks for 400 ticks his place and the named actors' place and
    /// state — for the walking test player's routes (movers that open a way).</summary>
    [SkippableFact]
    public void DiagProbe()
    {
        var spec = Environment.GetEnvironmentVariable("H213B_PROBE");
        Skip.If(string.IsNullOrEmpty(spec), "H213B_PROBE not set");
        var p = spec.Split('@');
        var at = p[3].Split(',').Select(float.Parse).ToArray();
        var names = p[4].Split(',');
        H24TransitionTests.Leg(p[0], From(p[1], p[2]), 0, 420, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (f == 10)
            {
                H23WillowTests.Teleport(h, at[0], at[1], at[2], h.Rotation.Yaw);
                if (p.Length > 5 && p[5] == "touch") run.World.FindActor(names[^1])?.Touch(h);
                foreach (var n in names)
                    if (run.World.FindActor(n) is Mover m)
                        _o.WriteLine($"  mover {n} base {m.BasePos} keys {string.Join(" ", Enumerable.Range(0, m.NumKeys).Select(k => m.KeyPos[k] + "/" + m.KeyRot[k]))} event {m.Event} tag {m.Tag}");
            }
            if (f < 10 || f % 20 != 0) return;
            _o.WriteLine($"{f} harry at {h.Location} {h.Physics} {h.GetStateName()} hp {h.GetHealthCount()} | " + string.Join(" | ", names.Select(n => run.World.FindActor(n) is Actor a ? $"{n} {a.Location} {a.GetStateName()} {a.Physics}" : n + " none")));
        });
    }

    /// <summary>
    /// Ch6WizardCard entered from Grandstaircase_hub. Golden hub_cardlock (h2_4, the original, GState020): level change at
    /// 1660, Harry arrives at (-1288.6, 2562.4, 776.6) beside TriggerChangeLevel0 (-1416.3, 2558.2, 720.5), CutScene0
    /// plays from 1674 (Harry stateMovingToLoc) and the run stays in Ch6WizardCard to its end (2000): Harry is not sent back.
    /// </summary>
    [SkippableTheory]
    [InlineData("GSTATE020")]
    [InlineData("GSTATE170")]
    public void Ch6ArrivalStaysInTheLevel(string gs)
    {
        Vector first = default;
        var r = H24TransitionTests.Leg("Ch6WizardCard", From(gs, "Grandstaircase_hub"), 0, 340, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (f == 1) first = h.Location;
            if (f == 1 || f % 40 == 0)
                _o.WriteLine($"{f} harry {h.GetStateName()} at {h.Location} cuts [{string.Join(",", run.World.AllActors<CutScene>().Where(c => c.bPlaying).Select(c => c.ObjectName))}]");
        });
        var tcl = r.World.FindActor("TriggerChangeLevel0");
        _o.WriteLine($"arrival {first}, TCL0 {tcl?.Location} r {tcl?.CollisionRadius} h {tcl?.CollisionHeight}, travel {r.Travel} at {r.Ticks}");
        var hh = (harry)r.Host.PawnOf(0);
        _o.WriteLine($"harry now {hh.Location} r {hh.CollisionRadius} h {hh.CollisionHeight} prev '{hh.PreviousLevelName}'");
        foreach (var sp in r.World.AllActors<PlayerStart>())
        {
            var l = sp.Location;
            bool fit = hh.XLevel.FindSpot(hh.GetCylinderExtent(), ref l);
            bool enc = hh.XLevel.CheckEncroachment(hh, l, hh.Rotation, false);
            _o.WriteLine($"  {sp.ObjectName} {sp.GetType().Name} prev '{(sp as SmartStart)?.PreviousLevelName}' at {sp.Location} rot {sp.Rotation} save {(sp as SmartStart)?.bDoLevelSave} | findspot {fit} → {l} encroach {enc} collideWorld {hh.bCollideWorld}");
        }
        foreach (var a in r.World.AllActors<Trigger>()) _o.WriteLine($"  trigger {a.ObjectName} {a.GetType().Name} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight} ev {a.Event}");
        Assert.Null(r.Travel);
        Assert.InRange(first.X, -1288.6f - 2f, -1288.6f + 2f);
        Assert.InRange(first.Y, 2562.4f - 2f, 2562.4f + 2f);
    }
}
