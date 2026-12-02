using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H2.8 diagnostics (exploration for the adventure goldens; no assertions).</summary>
public class H28DiagTests
{
    readonly ITestOutputHelper _o;
    public H28DiagTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Floor heights (traces straight down from H28_Z0) on a grid H28_GRID = x0,x1,y0,y1,step in H28_MAP.</summary>
    [SkippableFact]
    public void ProbeFloor()
    {
        var g = (Environment.GetEnvironmentVariable("H28_GRID") ?? "-1500,-600,-4700,-3700,100").Split(',').Select(s => float.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        float z0 = float.Parse(Environment.GetEnvironmentVariable("H28_Z0") ?? "600", CultureInfo.InvariantCulture);
        string map = Environment.GetEnvironmentVariable("H28_MAP") ?? "Adv3DungeonQuest";
        H24TransitionTests.Leg(map, H28AdventureTests.Adv3Travel, 40, 42, null, null, (run, f) =>
        {
            if (f != 42) return;
            var h = (harry)run.Host.PawnOf(0);
            for (float y = g[2]; y <= g[3]; y += g[4])
            {
                var sb = new System.Text.StringBuilder(FormattableString.Invariant($"y={y,6}:"));
                for (float x = g[0]; x <= g[1]; x += g[4])
                {
                    var hit = h.Trace(out var hl, out _, new Vector(x, y, z0 - 2000), new Vector(x, y, z0), true);
                    sb.Append(hit != null ? FormattableString.Invariant($" {hl.Z,6:F0}") : "      -");
                }
                _o.WriteLine(sb.ToString());
            }
        });
    }

    /// <summary>
    /// Replays a launcher script (env H28_SCRIPT, scripts h2/ or h2x/) in Adv3DungeonQuest (entered at 40 as adv3_arrival)
    /// and prints Harry, the spell cursor, and the state changes of the actors named in H28_WATCH (comma list of object
    /// names or class names), from H28_FROM to H28_TO.
    /// </summary>
    [SkippableFact]
    public void ExploreAdv()
    {
        string name = Environment.GetEnvironmentVariable("H28_SCRIPT") ?? "adv3_x1";
        int to = int.Parse(Environment.GetEnvironmentVariable("H28_TO") ?? "600");
        int from = int.Parse(Environment.GetEnvironmentVariable("H28_FROM") ?? "40");
        string map = Environment.GetEnvironmentVariable("H28_MAP") ?? "Adv3DungeonQuest";
        var watch = (Environment.GetEnvironmentVariable("H28_WATCH") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var sc0 = LauncherScript.Load(name);
        string last = null;
        var st = new Dictionary<Actor, string>();
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = Environment.GetEnvironmentVariable("H28_GSTATE") ?? "GSTATE060", ["PreviousLevelName"] = Environment.GetEnvironmentVariable("H28_PREV") ?? "Entryhall_hub" };
        H24TransitionTests.Leg(map, travel, 40, to, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (f < from) return;
            var sc = h.SpellCursor;
            string s = FormattableString.Invariant($"h=({h.Location.X:F1},{h.Location.Y:F1},{h.Location.Z:F1}) cam={h.Cam.rCurrRotation.Pitch & 0xffff}/{h.Cam.rCurrRotation.Yaw & 0xffff} hy={h.Rotation.Yaw & 0xffff} {sc?.GetStateName()} poss={sc?.aPossibleTarget?.ObjectName} cur={sc?.aCurrentTarget?.ObjectName} last={(h.Weapon as baseWand)?.LastCastedSpell?.ObjectName} hs={h.GetStateName()} ph={h.Physics} lumos={h.bLumosOn} hp={h.GetHealthCount()} goyle={h.bIsGoyle}/{h.Mesh}/{h.DrawScale} capt={h.bIsCaptured} lvl={run.World.Level?.ObjectName}");
            if (Environment.GetEnvironmentVariable("H28_AIM") == "1" && sc != null)
                s += FormattableString.Invariant($" camL=({h.Cam.Location.X:F0},{h.Cam.Location.Y:F0},{h.Cam.Location.Z:F0}) los=({sc.vLOS_End.X:F0},{sc.vLOS_End.Y:F0},{sc.vLOS_End.Z:F0}) hit={sc.bHitSomething}");
            string key = s.Substring(s.IndexOf(" hy=") + 1);
            key = key.Substring(key.IndexOf(' ') + 1);
            if (key != last || f % 50 == 0) _o.WriteLine($"{f} {s}");
            last = key;
            var tr = Environment.GetEnvironmentVariable("H28_TRACE");
            if (tr != null && run.World.FindActor(tr) is Actor ta)
                _o.WriteLine(FormattableString.Invariant($"{f}     {tr} ({ta.Location.X:F3},{ta.Location.Y:F3}) yaw={ta.Rotation.Yaw & 0xffff} v=({ta.Velocity.X:F3},{ta.Velocity.Y:F3}) {ta.GetStateName()} {(ta as Pawn)?.GroundSpeed} run={(ta as Pawn)?.GroundRunSpeed} diff={((harry)run.Host.PawnOf(0)).Difficulty}"));
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                if (!watch.Contains(a.ObjectName.ToString()) && !watch.Contains(a.GetType().Name)) continue;
                string v = a.GetStateName().ToString() + (a is Mover m ? $" key={m.KeyNum}" : "") + (a is HP.Game.HP2.hgame.CutScript cs ? $" pos={cs.curScriptPosition} last={cs.lastCommand}" : "");
                if (!st.TryGetValue(a, out var o) || o != v)
                    _o.WriteLine(FormattableString.Invariant($"{f}   {a.ObjectName} {v} ({a.Location.X:F1},{a.Location.Y:F1},{a.Location.Z:F1})"));
                st[a] = v;
            }
        }, f => new List<DeviceInput> { sc0.Input(f) }, (run, f) => sc0.Before(run, f));
        foreach (var s in sc0.Skipped) _o.WriteLine("skipped " + s);
        foreach (var kv in Unported.Calls().Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }

    /// <summary>Harry's death in adv4_greenhouse: state, anim, location, velocity every 10 frames after 1585.</summary>
    [SkippableFact]
    public void DeathDiag()
    {
        var sc = LauncherScript.Load("adv4_greenhouse");
        var leg = H24TransitionTests.Leg("Adv4Greenhouse", H28AdventureTests.Adv4Travel, 40, 1960, null, null, (run, f) =>
        {
            if (f < 1585 || (f % 10 != 0 && (f < 1630 || f > 1650))) return;
            var h = (harry)run.Host.PawnOf(0);
            if (f == 1590 && run.World.Anims.TryGetSequence(h.Mesh, "faint", out var fs))
                _o.WriteLine($"faint frames {fs.NumFrames} rate {fs.Rate} notifys {string.Join(", ", (fs.Notifys ?? new AnimNotifyInfo[0]).Select(n => n.Time + ":" + n.Function))}");
            var sp = run.World.FindActor("SpiderLarge0");
            _o.WriteLine($"   spider {sp?.GetStateName()} {sp?.AnimSequence} phys {h.Physics} base {h.Base?.ObjectName} latent {h.LatentAction}");
            _o.WriteLine($"{f} {h.GetStateName()} {h.AnimSequence} {h.AnimFrame:F3} rate {h.AnimRate:F3} {h.Location} v {h.Velocity} dest {h.Destination} sleep {h.LatentFloat:F3} next {run.World.Level.NextURL}");
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        _o.WriteLine($"travel {leg.Travel} at {leg.Ticks}");
        foreach (var kv in Unported.Calls().Take(20)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }
}
