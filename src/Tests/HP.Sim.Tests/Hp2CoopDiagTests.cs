using System.Text;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// O2 (hp2net, diagnostic): the co-op party classification (docs/specs/coop-rules.md §3) applied to every touch volume of
/// every HP2 story map — which volume waits for the party (cut scene, level change, closing mover), which starts a
/// player-1 section (lesson, duel, potion mixing, Goyle pickup) and which stays per Harry. Writes the table to the temp
/// folder and prints the tally per effect and per class (docs/milestones/O2.md §1).
/// </summary>
public class Hp2CoopDiagTests
{
    readonly ITestOutputHelper _o;
    public Hp2CoopDiagTests(ITestOutputHelper o) { _o = o; }

    internal static readonly string[] StoryMaps =
    {
        "PrivetDr", "FlyingFordCutScene", "Adv1Willow", "Entryhall_hub", "Grandstaircase_hub", "Grounds_hub",
        "Ch1Rictusempra", "Ch2Skurge", "Ch3Diffindo", "Ch4Spongify", "Ch6WizardCard", "Ch7Gryffindor",
        "Adv3DungeonQuest", "Adv4Greenhouse", "Adv6Goyle", "Adv7SlythComRoom", "Adv8Forest", "Adv9Aragog",
        "Adv11aCorridor", "Adv11bSecrets", "Adv12Chamber", "Grounds_Night", "GreatHall_G", "Sepia_Hallway",
        "BeanRewardRoom", "Duel01", "Duel05", "Duel10",
    };

    static string Describe(World w, Actor a, int depth, HashSet<Actor> seen)
    {
        if (!seen.Add(a) || depth > 4) return "";
        var sb = new StringBuilder();
        var tags = new List<Name>();
        if (!a.Event.IsNone) tags.Add(a.Event);
        if (a is Dispatcher d) foreach (var n in d.OutEvents) if (!n.IsNone) tags.Add(n);
        foreach (var t in tags)
            foreach (var x in w.AllActors<Actor>(t))
            {
                sb.Append(' ').Append(x.GetType().Name);
                if (x is Mover m) sb.Append($"[{m.GetStateName()} {m.ObjectName}]");
                if (x is Dispatcher || x is Counter || x is Triggers) sb.Append('{').Append(Describe(w, x, depth + 1, seen)).Append('}');
            }
        return sb.ToString();
    }

    [SkippableFact]
    public void DumpTouchVolumes()
    {
        var game = TestData.RequireHP2();
        var reg = H22FlowTests.Registry(game);
        var sb = new StringBuilder();
        var tally = new Dictionary<CoopPartyKind, int>();
        var byClass = new SortedDictionary<string, Dictionary<CoopPartyKind, int>>();
        foreach (var map in StoryMaps)
        {
            World w;
            try { w = Hp2LevelFlow.LoadWithTravel(game, reg, map, null); new SimHost(w).AddPlayer(0); }
            catch (Exception e) { sb.AppendLine($"{map}: load failed {e.Message}"); continue; }
            foreach (var a in w.Actors)
            {
                if (a == null || a.bDeleteMe || !a.bCollideActors) continue;
                if (!(a is Triggers || a is CutScene || a is CauldronMixing || a is SavePoint || a is WizDuelKiosk)) continue;
                var kind = World.CoopPartyGateKind(a);
                string extra = a is CutScene c ? $" bump={c.bBumpStarts} trig={c.bTriggerStarts} once={c.bPlayOnce} state={c.bInCurrentGameState}"
                    : a is Trigger tr ? $" {tr.TriggerType} once={tr.bTriggerOnceOnly}" : "";
                sb.AppendLine($"{map} {a.ObjectName} {a.GetType().Name} {kind}{extra} ->{Describe(w, a, 0, new HashSet<Actor>())}");
                tally[kind] = tally.GetValueOrDefault(kind) + 1;
                var name = a.GetType().Name;
                if (!byClass.TryGetValue(name, out var k)) byClass[name] = k = new Dictionary<CoopPartyKind, int>();
                k[kind] = k.GetValueOrDefault(kind) + 1;
            }
        }
        _o.WriteLine("HP2 volumes by effect: " + string.Join(", ", tally.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
        foreach (var (cls, k) in byClass)
            _o.WriteLine($"  {cls}: " + string.Join(", ", k.OrderBy(x => x.Key).Select(x => $"{x.Key} {x.Value}")));
        var path = Path.Combine(Path.GetTempPath(), "hp2_coop_touch_volumes.txt");
        File.WriteAllText(path, sb.ToString());
        _o.WriteLine(path);
    }
}
