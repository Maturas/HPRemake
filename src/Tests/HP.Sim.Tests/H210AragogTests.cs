using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.10 (hp2boss): the Adv9Aragog boss fight. Golden adv9_aragog (work\ref\hp2\traces\h2_10, script
/// tools/reflauncher2/scripts/h2/adv9_aragog.txt: Adv9Aragog loaded directly, the lair scene fast-forwarded, the eight web
/// anchors cut by console, the fall scene, phase two, BeatBoss, the rescue scene → Grandstaircase_hub) and sim tests for
/// the parts the golden leaves to chance (attendant spiders, web balls, sticky webs, Rictusempra hits).
/// docs/milestones/H2.10.md.
/// </summary>
public class H210AragogTests
{
    readonly ITestOutputHelper _o;
    public H210AragogTests(ITestOutputHelper o) { _o = o; }

    static string Env(string k, string d) => Environment.GetEnvironmentVariable(k) ?? d;

    static string Value(Actor a, string key) => key switch
    {
        "@State" => a.GetStateName().ToString(),
        "Health" => a is Aragog ag ? ag.Health.ToString() : null,
        "cutSceneCounter" => a is Aragog ac ? ac.cutSceneCounter.ToString() : null,
        "numAnchorsAttached" => a is Aragog an ? an.numAnchorsAttached.ToString() : null,
        "bPhaseOneOver" => a is Aragog ap ? (ap.bPhaseOneOver ? "True" : "False") : null,
        "bLockedOnTarget" => a is harry h ? (h.bLockedOnTarget ? "True" : "False") : null,
        "nCount" => a is StatusItem si ? si.nCount.ToString() : null,
        _ => null,
    };

    internal List<(string m, int g, int s)> Milestones(string map, string name, int to, (string actor, string key)[] keys, int players = 1)
    {
        var want = keys.ToHashSet();
        var gold = new Dictionary<string, int>();
        foreach (var e in H23WillowTests.Events("h2_10", name))
        {
            string actor = e.cls == "harry" ? "Harry0" : e.cls == "StatusItemHealth" ? "StatusItemHealth" : e.actor;
            if (e.f > 1 && e.f <= to && want.Contains((actor, e.key))) gold.TryAdd($"{actor}.{e.key}={e.v}", e.f);
        }
        foreach (var e in H23WillowTests.Events("h2_10", name, "level"))
            if (e.f > 1 && e.f <= to) { gold.TryAdd("travel", e.f); break; }
        var sim = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        var sc = LauncherScript.Load(name);
        var leg = H24TransitionTests.Leg(map, null, 0, to, null, null, (run, f) =>
        {
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                // co-op runs (O2): only player 1's Harry and health are the golden's; the partners' are left out
                if (a is harry ph && ph.PlayerIndex >= 1 || a is StatusItemHealth ps && ps.sgParent?.smParent?.PlayerHarry is harry pp && pp.PlayerIndex >= 1) continue;
                string an = a is harry ? "Harry0" : a is StatusItemHealth ? "StatusItemHealth" : a.ObjectName.ToString();
                foreach (var (actor, key) in keys)
                {
                    if (actor != an) continue;
                    var v = Value(a, key);
                    if (v == null) continue;
                    string k = $"{actor}.{key}";
                    if (!last.TryGetValue(k, out var o) && f <= 2) { last[k] = v; continue; }
                    if (o == v) continue;
                    last[k] = v;
                    sim.TryAdd($"{k}={v}", f);
                }
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => Hp2CoopRound2Tests.WithParty(run, () => sc.Before(run, f)), players);
        if (leg.Travel != null) sim["travel"] = leg.Ticks;
        var r = new List<(string, int, int)>();
        foreach (var kv in gold.OrderBy(k => k.Value))
        {
            int s = sim.TryGetValue(kv.Key, out var sf) ? sf : -1;
            r.Add((kv.Key, kv.Value, s));
            _o.WriteLine($"{kv.Key,-56} golden {kv.Value,5}  sim {s,5}  {(s < 0 ? "MISSING" : (s - kv.Value).ToString("+0;-0;0"))}");
        }
        foreach (var kv in sim.Where(k => !gold.ContainsKey(k.Key)).OrderBy(k => k.Value)) _o.WriteLine($"{kv.Key,-56} extra in sim {kv.Value,5}");
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        foreach (var kv in Unported.Calls().Where(k => !k.Key.StartsWith("Engine.")).Take(30)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        return r;
    }

    internal static readonly (string, string)[] FightKeys =
    {
        ("Aragog0", "@State"), ("Aragog0", "Health"), ("Aragog0", "cutSceneCounter"), ("Aragog0", "numAnchorsAttached"), ("Aragog0", "bPhaseOneOver"),
        ("CutScene0", "@State"), ("CutScene1", "@State"), ("CutScene2", "@State"), ("Harry0", "@State"), ("Harry0", "bLockedOnTarget"),
        ("AragogWebAnchor0", "@State"), ("AragogWebAnchor7", "@State"), ("BossEncounterTrigger0", "@State"),
    };

    /// <summary>
    /// Golden adv9_aragog (see the script and docs/milestones/H2.10.md), exact everywhere except phase two's attack
    /// sequence: the lair scene (14–105: CutIdle, cutSceneCounter 1, PhaseOne 95), the eight anchors 600–1230 (one less
    /// each), stateFalling 1230 → the fall scene 1236–1312 (cutSceneCounter 2), stateHarryHunting and the boss encounter
    /// (Harry locked on 1309), the first spit 1606/1698; then the beating (Health 1 at 2500, stateBeatAragog 2510), the
    /// rescue scene 2893 (cutSceneCounter 3, encounter off) and the level change 2987. In between, the spit's kind is
    /// Rand(3) (golden: direct, so the charge comes at 2007; the sim's random stream differs from the original's since
    /// the attendant spiders' first random draws — H2.5 open item), so the attacks and what the 2200 hit lands on (golden:
    /// the rear-up after the bite, 85 and stateHitByRictusempra) are listed, not compared.
    /// </summary>
    [SkippableFact]
    public void Adv9AragogFight()
    {
        var r = Milestones("Adv9Aragog", "adv9_aragog", 3700, FightKeys);
        bool Random((string m, int g, int s) x) => x.g > 1698 && x.g < 2500;
        foreach (var x in r.Where(x => !Random(x)))
        {
            Assert.True(x.s >= 0, x.m + " missing in the sim");
            Assert.True(x.s == x.g, $"{x.m}: golden {x.g}, sim {x.s}");
        }
        Assert.Equal(39, r.Count(x => !Random(x)));
        Assert.Contains(r, x => x.m == "travel" && x.s == 2987);
    }

    /// <summary>Diagnostics (no assertions): replays H210_SCRIPT on H210_MAP and prints the state changes of the actors
    /// (names or classes) in H210_WATCH, Harry every 100 frames, the unported functions reached.</summary>
    [SkippableFact]
    public void Diag()
    {
        string name = Env("H210_SCRIPT", "adv9_aragog"), map = Env("H210_MAP", "Adv9Aragog");
        int to = int.Parse(Env("H210_TO", "4000"));
        var watch = Env("H210_WATCH", "Aragog0,CutScene0,CutScene1,CutScene2,BossEncounterTrigger0,ElevatorMover0,SpiderAttendent,AragogStickyWeb,AragogSpellAttack").Split(',').ToHashSet();
        var sc = LauncherScript.Load(name);
        var st = new Dictionary<Actor, string>();
        var leg = H24TransitionTests.Leg(map, null, 0, to, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (f % 100 == 0) _o.WriteLine(FormattableString.Invariant($"{f} harry ({h.Location.X:F0},{h.Location.Y:F0},{h.Location.Z:F0}) {h.GetStateName()} hp={h.GetHealthCount()} dil={h.Level.TimeDilation}"));
            foreach (var a in run.World.Actors)
            {
                if (a == null) continue;
                if (!watch.Contains(a.ObjectName.ToString()) && !watch.Contains(a.GetType().Name)) continue;
                string v = a.bDeleteMe ? "deleted" : a.GetStateName() + " " + a.AnimSequence
                    + (a is Aragog ag ? $" hp={ag.Health} cnt={ag.cutSceneCounter} anchors={ag.numAnchorsAttached}" + FormattableString.Invariant($" ({a.Location.X:F0},{a.Location.Y:F0},{a.Location.Z:F0})") : "");
                if (!st.TryGetValue(a, out var o) || o != v) _o.WriteLine($"{f}   {a.ObjectName} {v}");
                st[a] = v;
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        _o.WriteLine($"travel {leg.Travel} at {leg.Ticks}");
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        foreach (var kv in Unported.Calls().Where(k => !k.Key.StartsWith("Engine.ActorShadow") && !k.Key.StartsWith("Engine.Decal")).Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
    }
}
