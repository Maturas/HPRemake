using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.UScript;

namespace HP.Sim.Tests;

/// <summary>
/// H2.9 potion mixing (agent hp2potion; docs/milestones/H2.9.md): CauldronMixing, harry statePotionMixing*, the
/// ingredient/potion counters, drinking a Wiggenweld. Golden h2_9 hub_potion (tools/reflauncher2/scripts/h2/hub_potion.txt):
/// Grandstaircase_hub entered at frame 40 in GSTATE050, HPConsole AddFMucus/AddWBark, a walk into CauldronMixing4.
/// </summary>
public class H29PotionTests
{
    readonly ITestOutputHelper _o;
    public H29PotionTests(ITestOutputHelper o) { _o = o; }

    internal static readonly Dictionary<string, object> PotionTravel = new() { ["CurrentGameState"] = "GSTATE050", ["PreviousLevelName"] = "Entryhall_hub" };

    static string Count(harry h, Type g, Type i) => h.managerStatus.GetStatusItem(g, i).nCount.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Replays launcher script `name` on the sim from the Grandstaircase_hub arrival and returns the first frame of each
    /// change of Harry's state, CauldronMixing4's state and the three counters (bark, mucus, potions), as
    /// "key=value" → frame.
    /// </summary>
    Dictionary<string, int> SimRun(string name, int to, string map = "Grandstaircase_hub", string cauldron = "CauldronMixing4", Dictionary<string, object> travel = null)
    {
        var sc = LauncherScript.Load(name);
        var first = new Dictionary<string, int>();
        var last = new Dictionary<string, string>();
        H24TransitionTests.Leg(map, travel ?? PotionTravel, 40, to, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var c = run.World.Actors.OfType<CauldronMixing>().FirstOrDefault(a => a.ObjectName.ToString() == cauldron);
            var vals = new List<(string k, string v)>
            {
                ("Harry0.@State", h.GetStateName().ToString()),
                ("Harry0.Health", h.GetHealthCount().ToString(CultureInfo.InvariantCulture)),
                ("StatusItemWiggenBark.nCount", Count(h, typeof(StatusGroupPotionIngr), typeof(StatusItemWiggenBark))),
                ("StatusItemFlobberMucus.nCount", Count(h, typeof(StatusGroupPotionIngr), typeof(StatusItemFlobberMucus))),
                ("StatusItemWiggenwell.nCount", Count(h, typeof(StatusGroupPotions), typeof(StatusItemWiggenwell))),
            };
            if (h.HarryAnimChannel != null) vals.Add(("cHarryAnimChannel.@State", h.HarryAnimChannel.GetStateName().ToString()));
            if (c != null) vals.Add(($"{cauldron}.@State", c.GetStateName().ToString()));
            if (Environment.GetEnvironmentVariable("H29_POS") != null && f % 20 == 0)
                _o.WriteLine(FormattableString.Invariant($"{f,5} harry {h.Location} rot {h.Rotation.Yaw} state {h.GetStateName()} phys {h.Physics}") +
                    (c != null ? FormattableString.Invariant($" | cauldron {c.Location} coll {c.bCollideActors}/{c.bBlockActors}/{c.bBlockPlayers} R {c.CollisionRadius} H {c.CollisionHeight}") : ""));
            foreach (var (k, v) in vals)
            {
                if (last.TryGetValue(k, out var o) && o == v) continue;
                bool init = !last.ContainsKey(k);
                last[k] = v;
                if (!init) first.TryAdd($"{k}={v}", f);
                if (!init) _o.WriteLine($"{f,5} {k} = {v}");
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        return first;
    }

    /// <summary>
    /// The golden's first frame of each change (after `from`) of the keys SimRun observes: harry → Harry0, the status items
    /// by class, the anim channel by class, CauldronMixing4's state. Health is the StatusItemHealth count.
    /// </summary>
    static Dictionary<string, int> GoldenRun(string name, int from, int to, string cauldron = "CauldronMixing4")
    {
        var gold = new Dictionary<string, int>();
        foreach (var e in H23WillowTests.Events("h2_9", name))
        {
            if (e.f <= from || e.f > to) continue;
            string k = e.cls switch
            {
                "harry" when e.key == "@State" => "Harry0.@State",
                "StatusItemHealth" when e.key == "nCount" => "Harry0.Health",
                "StatusItemWiggenBark" or "StatusItemFlobberMucus" or "StatusItemWiggenwell" when e.key == "nCount" => $"{e.cls}.nCount",
                "cHarryAnimChannel" when e.key == "@State" => "cHarryAnimChannel.@State",
                "CauldronMixing" when e.key == "@State" && e.actor == cauldron => $"{cauldron}.@State",
                _ => null,
            };
            if (k != null) gold.TryAdd($"{k}={e.v}", e.f);
        }
        return gold;
    }

    /// <summary>
    /// Golden hub_potion: the bump into CauldronMixing4 starts Mixing and Harry's statePotionMixingBegin in the same tick;
    /// mucus/bark leave the counters 0.1 s apart, Harry stirs, two Wiggenweld potions arrive, Harry walks again, the
    /// cauldron idles 4.5 s later; the drink key takes one potion and gives +100 health. Every recorded milestone after the
    /// teleport is compared with the sim (frames printed); within 2 frames.
    /// </summary>
    [SkippableFact]
    public void HubPotionMixes()
    {
        const int from = 300, to = 1500;
        var gold = GoldenRun("hub_potion", from, to);
        var sim = SimRun("hub_potion", to);
        int matched = 0;
        foreach (var kv in gold.OrderBy(k => k.Value))
        {
            int s = sim.TryGetValue(kv.Key, out var sf) ? sf : -1;
            if (s >= 0 && Math.Abs(s - kv.Value) <= 2) matched++;
            _o.WriteLine($"{kv.Key,-48} golden {kv.Value,5}  sim {s,5}  {(s < 0 ? "MISSING" : (s - kv.Value).ToString("+0;-0;0"))}");
        }
        foreach (var kv in sim.Where(k => k.Value > from && !gold.ContainsKey(k.Key)).OrderBy(k => k.Value)) _o.WriteLine($"{kv.Key,-48} extra in sim {kv.Value,5}");
        _o.WriteLine($"{matched}/{gold.Count} within 2 frames");
        Assert.True(gold.ContainsKey("CauldronMixing4.@State=Mixing"), "golden: no mixing");
        foreach (var kv in gold)
        {
            Assert.True(sim.TryGetValue(kv.Key, out var s), kv.Key + " missing in the sim");
            Assert.True(Math.Abs(s - kv.Value) <= 2, $"{kv.Key}: golden {kv.Value}, sim {s}");
        }
    }

    /// <summary>
    /// H2.9 step 2 ports (no golden: the shipped scripts reach them through touches/cut scenes): a PopupTrigger's hint
    /// becomes player 1's subtitle (bDoNothingIfHarryCaptured honoured); a toggling BlockPlayer flips its player
    /// blocking; ParticleFX EnableEmission/DisableEmission cut commands; ActorShadow/Decal no longer reach stubs.
    /// </summary>
    [SkippableFact]
    public void StoryMapSmallPorts()
    {
        var game = TestData.RequireHP2();
        HP.Game.HP2.Unported.Reset();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), "Adv1Willow", null);
        var host = new SimHost(w);
        host.AddPlayer(0);
        for (int i = 0; i < 5; i++) host.Step(host.Tick, null);
        var h = (harry)host.PawnOf(0);
        var pt = w.Actors.OfType<PopupTrigger>().First(p => p.ObjectName.ToString() == "PopupTrigger15");
        var hud = (HPHud)h.myHUD;
        h.bIsCaptured = true;
        pt.Global_Trigger(h, h);
        Assert.Equal("", hud.managerCutScene.strText ?? "");
        h.bIsCaptured = false;
        pt.Global_Trigger(h, h);
        _o.WriteLine("popup: " + hud.managerCutScene.strText);
        Assert.False(string.IsNullOrEmpty(hud.managerCutScene.strText));

        // the placed BlockPlayers now load as the ported class (Adv1Willow has some); toggling as Adv9Aragog's pit wall
        var bp = w.Actors.OfType<HP.Game.HP2.Engine.BlockPlayer>().First();
        Assert.False(bp.bTriggerToggles);
        bp.Global_Trigger(h, h);
        Assert.True(bp.bBlockPlayers);
        bp.bTriggerToggles = true;
        Assert.True(bp.bBlockPlayers);
        bp.Global_Trigger(h, h);
        Assert.False(bp.bBlockPlayers);
        bp.Global_Trigger(h, h);
        Assert.True(bp.bBlockPlayers);

        var fx = h.Spawn<HP.Game.HP2.HPParticle.Cauldron_Neutral>();
        Assert.True(fx.Global_CutCommand("DisableEmission", "", false));
        Assert.False(fx.bEmit);
        Assert.True(fx.Global_CutCommand("EnableEmission", "", false));
        Assert.True(fx.bEmit);

        var calls = HP.Game.HP2.Unported.Calls().Select(k => k.Key).ToList();
        foreach (var c in calls) _o.WriteLine("unported " + c);
        Assert.DoesNotContain(calls, c => c.StartsWith("Engine.Decal.") || c.StartsWith("Engine.ActorShadow.") || c.StartsWith("hgame.PopupTrigger.")
            || c.StartsWith("hgame.GestureSprite.") || c.StartsWith("hgame.HPHud.PostBeginPlay"));
    }

    /// <summary>
    /// The large fire crab (no golden: Ch4Spongify's crabs need a walked approach; sim only): with Harry 250 uu from
    /// firecrabLarge1 (placed at 1500; it attacks once the arrival scene releases it) it attacks (AttackHarry → throwing), sprays small fireballs, lobs its grenade (spellFireLarge) that
    /// bursts (FireballLarge → small fireballs in StateExplosion, the burning centre); Harry is hurt; back to patrolling.
    /// None of the large crab's functions reach a stub.
    /// </summary>
    [SkippableFact]
    public void LargeCrabAttacks()
    {
        HP.Game.HP2.Unported.Reset();
        var seen = new HashSet<string>();
        int health0 = -1, health1 = -1;
        H24TransitionTests.Leg("Ch4Spongify", H27DiffindoTests.Ch4Travel, 40, 4200, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [1500] = run =>
            {
                var h = (harry)run.Host.PawnOf(0);
                var crab = run.World.Actors.OfType<firecrabLarge>().First(c => c.ObjectName.ToString() == "firecrabLarge1");
                var at = crab.Location + crab.Rotation.Vector() * 250f;
                H23WillowTests.Teleport(h, at.X, at.Y, at.Z, h.Rotation.Yaw);
                health0 = h.GetHealthCount();
            },
        }, (run, f) =>
        {
            if (f < 1500) return;
            var crab = run.World.Actors.OfType<firecrabLarge>().First(c => c.ObjectName.ToString() == "firecrabLarge1");
            if (seen.Add("crab." + crab.GetStateName())) _o.WriteLine($"{f,5} firecrabLarge1 {crab.GetStateName()}");
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                string k = a is spellFireSmall s ? "spellFireSmall." + s.GetStateName() : a is spellFireLarge l ? "spellFireLarge." + l.GetStateName()
                    : a is FireballLarge ? "FireballLarge" : a is FireballGrenadeCenter ? "FireballGrenadeCenter" : null;
                if (k != null && seen.Add(k)) _o.WriteLine($"{f,5} {k}");
            }
            health1 = ((harry)run.Host.PawnOf(0)).GetHealthCount();
        });
        _o.WriteLine($"health {health0} -> {health1}");
        var calls = HP.Game.HP2.Unported.Calls().Select(k => k.Key).ToList();
        foreach (var c in calls) _o.WriteLine("unported " + c);
        Assert.Contains("crab.AttackHarry", seen);
        Assert.Contains("crab.throwing", seen);
        Assert.Contains("spellFireLarge.StateFlying", seen);
        Assert.Contains("FireballLarge", seen);
        Assert.Contains("spellFireSmall.StateExplosion", seen);
        Assert.True(health1 < health0, "Harry is hurt");
        Assert.DoesNotContain(calls, c => c.StartsWith("hgame.firecrabLarge.") || c.StartsWith("hgame.spellFireLarge.") || c.StartsWith("hgame.FireballLarge.")
            || c.StartsWith("hgame.FireballGrenadeCenter.") || c.StartsWith("hgame.spellFireSmall."));
    }

    /// <summary>Diagnostic: the floor around a cauldron (H29_MAP, H29_X/Y, H29_Z0) and the sim run of H29_SCRIPT.</summary>
    [SkippableFact]
    public void ExplorePotion()
    {
        string map = Environment.GetEnvironmentVariable("H29_MAP") ?? "Grandstaircase_hub";
        float cx = float.Parse(Environment.GetEnvironmentVariable("H29_X") ?? "76.6", CultureInfo.InvariantCulture);
        float cy = float.Parse(Environment.GetEnvironmentVariable("H29_Y") ?? "-2518", CultureInfo.InvariantCulture);
        float z0 = float.Parse(Environment.GetEnvironmentVariable("H29_Z0") ?? "1500", CultureInfo.InvariantCulture);
        H24TransitionTests.Leg(map, PotionTravel, 40, 42, null, null, (run, f) =>
        {
            if (f != 42) return;
            var h = (harry)run.Host.PawnOf(0);
            _o.WriteLine(FormattableString.Invariant($"harry at {h.Location} CH {h.CollisionHeight} CR {h.CollisionRadius}"));
            for (float y = cy - 200; y <= cy + 200; y += 50)
            {
                var sb = new System.Text.StringBuilder(FormattableString.Invariant($"y={y,8:F0}:"));
                for (float x = cx - 200; x <= cx + 200; x += 50)
                {
                    var hit = h.Trace(out var hl, out _, new Vector(x, y, z0 - 2000), new Vector(x, y, z0), true);
                    sb.Append(hit != null ? FormattableString.Invariant($" {hl.Z,6:F0}") : "      -");
                }
                _o.WriteLine(sb.ToString());
            }
        });
        string script = Environment.GetEnvironmentVariable("H29_SCRIPT");
        if (script != null) SimRun(script, int.Parse(Environment.GetEnvironmentVariable("H29_TO") ?? "1500"), map);
    }
}
