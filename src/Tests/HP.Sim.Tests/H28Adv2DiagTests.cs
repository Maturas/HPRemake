using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H2.8 part 5 diagnostics (hp2adv2: Adv7 spawners/ending, Adv3 rooms; no assertions).</summary>
public class H28Adv2DiagTests
{
    readonly ITestOutputHelper _o;
    public H28Adv2DiagTests(ITestOutputHelper o) { _o = o; }

    static string Env(string k, string d) => Environment.GetEnvironmentVariable(k) ?? d;

    /// <summary>Teleports Harry into the chasm doorway's EctoplasmaBIG1/3 (adv3_rooms 1300) and prints the encroachment.</summary>
    [SkippableFact]
    public void EctoTouch()
    {
        H24TransitionTests.Leg("Adv3DungeonQuest", H28AdventureTests.Adv3Travel, 40, 102, null, null, (run, f) =>
        {
            if (f != 100) return;
            var h = (harry)run.Host.PawnOf(0);
            var lvl = h.XLevel;
            var m = lvl.GetType().GetMethod("ActorEncroachmentCheck", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            var dest = new Vector(-5360, -3831, -1090);
            var list = (System.Collections.IList)m.Invoke(lvl, new object[] { h, dest, h.Rotation });
            foreach (var r in list) _o.WriteLine("encroach " + ((HP.Sim.Collision.CheckResult)r).Actor?.ObjectName);
            var e = run.World.FindActor("EctoplasmaBIG1");
            _o.WriteLine($"cells h {World.HashCells(h)} e {World.HashCells(e)} grid? ");
            H23WillowTests.Teleport(h, dest.X, dest.Y, dest.Z, 32768);
            _o.WriteLine($"after {h.Location} touching {string.Join("/", h.Touching.Where(x => x != null).Select(x => x.ObjectName))}");
        });
    }

    /// <summary>
    /// Replays H28_SCRIPT in H28_MAP and prints, for the actors (names or classes) in H28_WATCH, their state, location,
    /// mover key, trigger activity and touching list on change, plus Harry's location/state/health every 25 frames.
    /// </summary>
    [SkippableFact]
    public void Watch()
    {
        string name = Env("H28_SCRIPT", "adv7_x2"), map = Env("H28_MAP", "Adv7SlythComRoom");
        int to = int.Parse(Env("H28_TO", "700")), from = int.Parse(Env("H28_FROM", "40"));
        var watch = Env("H28_WATCH", "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var travel = new Dictionary<string, object> { ["CurrentGameState"] = Env("H28_GSTATE", "GSTATE120"), ["PreviousLevelName"] = Env("H28_PREV", "Entryhall_hub") };
        var sc = LauncherScript.Load(name);
        var st = new Dictionary<Actor, string>();
        var leg = H24TransitionTests.Leg(map, travel, 40, to, null, null, (run, f) =>
        {
            if (f < from) return;
            var h = (harry)run.Host.PawnOf(0);
            if (f % 25 == 0) _o.WriteLine(FormattableString.Invariant($"{f} harry ({h.Location.X:F1},{h.Location.Y:F1},{h.Location.Z:F1}) {h.GetStateName()} {h.Physics} hp={h.GetHealthCount()} base={h.Base?.ObjectName}"));
            foreach (var a in run.World.Actors)
            {
                if (a == null) continue;
                if (!watch.Contains(a.ObjectName.ToString()) && !watch.Contains(a.GetType().Name)) continue;
                string v = a.bDeleteMe ? "deleted" : a.GetStateName().ToString()
                    + (a is Mover m ? $" key={m.KeyNum}" : "")
                    + (a is Trigger t ? $" active={t.bInitiallyActive} touching={string.Join("/", t.Touching.Where(x => x != null).Select(x => x.ObjectName))}" : "")
                    + (Env("H28_LOC", "0") == "1" ? FormattableString.Invariant($" ({a.Location.X:F0},{a.Location.Y:F0},{a.Location.Z:F0})") : "");
                if (Env("H28_COL", "0") == "1") v += FormattableString.Invariant($" col r={a.CollisionRadius} w={a.CollisionWidth} h={a.CollisionHeight} type={a.CollideType} act={a.bCollideActors} scale={a.DrawScale} rot={a.Rotation} touching={string.Join("/", a.Touching.Where(x => x != null).Select(x => x.ObjectName))}");
                if (!st.TryGetValue(a, out var o) || o != v) _o.WriteLine($"{f}   {a.ObjectName} {v}");
                st[a] = v;
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        _o.WriteLine($"travel {leg.Travel} at {leg.Ticks}");
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        foreach (var kv in Unported.Calls().Where(k => !k.Key.StartsWith("Engine.ActorShadow") && !k.Key.StartsWith("Engine.Decal")).Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }
}
