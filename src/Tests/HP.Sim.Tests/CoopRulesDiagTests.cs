using System.Text;
using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Co-op fixes C3 (diagnostic): which touch volumes of every HP1 map lead to which effects.</summary>
public class CoopRulesDiagTests
{
    readonly ITestOutputHelper _o;
    public CoopRulesDiagTests(ITestOutputHelper o) { _o = o; }

    static IEnumerable<Actor> Targets(World w, Actor a)
    {
        var tags = new List<Name>();
        if (!a.Event.IsNone) tags.Add(a.Event);
        if (a is Dispatcher d) foreach (var n in d.OutEvents) if (!n.IsNone) tags.Add(n);
        foreach (var t in tags) foreach (var x in w.AllActors<Actor>(t)) yield return x;
    }

    static string Describe(World w, Actor a, int depth, HashSet<Actor> seen)
    {
        if (!seen.Add(a) || depth > 4) return "";
        var sb = new StringBuilder();
        foreach (var t in Targets(w, a))
        {
            sb.Append(' ').Append(t.GetType().Name);
            if (t is Mover m) sb.Append($"[{m.InitialState} key{m.KeyNum}/{m.NumKeys} {m.ObjectName}]");
            if (t is Dispatcher || t is Counter || t.GetType().Name.Contains("Trigger")) sb.Append('{').Append(Describe(w, t, depth + 1, seen)).Append('}');
        }
        return sb.ToString();
    }

    readonly Dictionary<CoopPartyKind, int> _tally = new();

    [SkippableFact]
    public void DumpTouchVolumes()
    {
        var game = TestData.RequireHP1();
        var sb = new StringBuilder();
        foreach (var map in M4GroundworkTests.AllMaps().Select(x => (string)x[0]))
        {
            World w;
            try { w = MapSmoke.Load(game, Tut1.Registry(), map); w.BeginPlay(); }
            catch (Exception e) { sb.AppendLine($"{map}: load failed {e.Message}"); continue; }
            foreach (var a in w.Actors)
            {
                if (a == null || !a.bCollideActors) continue;
                bool touchy = a is Triggers || a is CutScene;
                if (!touchy) continue;
                string extra = a is CutScene c ? $" touch={c.bTouchStarts} trig={c.bTriggerStarts} load={c.bLevelLoadStarts}" : a is Trigger tr ? $" {tr.TriggerType} once={tr.bTriggerOnceOnly} st={tr.InitialState}" : "";
                sb.AppendLine($"{map} {a.ObjectName} {a.GetType().Name} r{a.CollisionRadius:0} h{a.CollisionHeight:0}{extra} ->{Describe(w, a, 0, new HashSet<Actor>())}");
                var kind = World.CoopPartyGateKind(a);
                _tally[kind] = _tally.GetValueOrDefault(kind) + 1;
            }
        }
        _o.WriteLine("party volumes by effect: " + string.Join(", ", _tally.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
        var path = Path.Combine(Path.GetTempPath(), "coop_touch_volumes.txt");
        File.WriteAllText(path, sb.ToString());
        _o.WriteLine(path);
    }

    [SkippableFact]
    public void DumpHarryWalks()
    {
        var game = TestData.RequireHP1();
        var sb = new StringBuilder();
        foreach (var map in new[] { "Lev_Tut1", "Lev_Tut3", "Lev_Tut3b" })
        {
            var w = MapSmoke.Load(game, Tut1.Registry(), map);
            w.BeginPlay();
            foreach (var c in w.AllActors<CutScene>())
                for (int i = 0; i < 7; i++)
                {
                    if (!(c.Cast[i].actorName is baseHarry)) continue;
                    var lines = ((string[])c.GetType().GetField($"Cast{i}Script").GetValue(c)).Where(l => !string.IsNullOrEmpty(l)).ToList();
                    if (!lines.Any(l => l.StartsWith("MOVETO", StringComparison.OrdinalIgnoreCase))) continue;
                    sb.AppendLine($"{map} {c.ObjectName} touch={c.bTouchStarts} trig={c.bTriggerStarts} load={c.bLevelLoadStarts} r{c.CollisionRadius} at {c.Location}: {string.Join(" | ", lines)}");
                }
        }
        _o.WriteLine(sb.ToString());
    }
}
