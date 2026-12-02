using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.10 (hp2boss-basilisk): the Adv12Chamber Basilisk fight. Golden adv12_basilisk (work\ref\hp2\traces\h2_10, script
/// tools/reflauncher2/scripts/h2/adv12_basilisk.txt: Adv12Chamber loaded directly, the intro fast-forwarded, the first
/// battle with Harry standing in reach, BeatBoss by console, the second battle with Harry out of reach, BeatBoss again,
/// the victory scene → Grandstaircase_hub) and sim tests for what the golden leaves out (the acid spray, the sword's fire,
/// the serpent heads). docs/milestones/H2.10.md.
/// </summary>
public class H210BasiliskTests
{
    readonly ITestOutputHelper _o;
    public H210BasiliskTests(ITestOutputHelper o) { _o = o; }

    static string Value(Actor a, string key) => key switch
    {
        "@State" => a.GetStateName().ToString(),
        "nCount" => a is StatusItem si ? si.nCount.ToString() : null,
        "HarryAnimSet" => a is harry h ? h.HarryAnimSet.ToString() : null,
        _ => null,
    };

    /// <summary>
    /// Replays golden <paramref name="name"/> on Adv12Chamber (placed harry, direct load) and compares the first frame of
    /// each (actor, key, value) of <paramref name="keys"/> (harry as Harry0; StatusItemHealth by class): returns
    /// (milestone, golden frame, sim frame or −1); the level change as "travel".
    /// </summary>
    internal List<(string m, int g, int s)> Milestones(string name, int to, (string actor, string key)[] keys, int players = 1)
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
        var leg = H24TransitionTests.Leg("Adv12Chamber", null, 0, to, null, null, (run, f) =>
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

    static void Within(List<(string m, int g, int s)> r, string m, int tol)
    {
        var x = r.FirstOrDefault(e => e.m == m);
        Assert.True(x.m != null, m + " not in the golden");
        Assert.True(x.s >= 0, m + " missing in the sim");
        Assert.True(Math.Abs(x.s - x.g) <= tol, $"{m}: golden {x.g}, sim {x.s} (tolerance {tol})");
    }

    internal static readonly (string, string)[] FightKeys =
    {
        ("Basilisk1", "@State"), ("CHGrate0", "@State"), ("CHGrate1", "@State"), ("CHGrate2", "@State"), ("CHGrate3", "@State"),
        ("CHGrate4", "@State"), ("CutScene0", "@State"), ("CutScene1", "@State"), ("CutScene2", "@State"), ("Harry0", "@State"),
        ("Harry0", "HarryAnimSet"), ("StatusItemHealth", "nCount"),
    };

    /// <summary>
    /// Golden adv12_basilisk: the intro (fast-forwarded; the sword in Harry's hand), the first battle (stateInitBasil1 →
    /// stateWait1 → stateAttack → stateAttackLunge, the bite 100 → 4), BeatBoss → InitiateStageTwo → the second battle
    /// (stateInitBasil2 / stateWait2; the grate over the hole nearest Harry rattles, bursts; out, sniff, back), BeatBoss
    /// again → the victory scene → the level change. See the milestone table in docs/milestones/H2.10.md.
    /// </summary>
    [SkippableFact]
    public void Adv12BasiliskFight()
    {
        var r = Milestones("adv12_basilisk", 3300, FightKeys);
        // the intro (fast-forwarded; harry ToggleUseSword) and the first battle — exact: InitBasil1 373, Wait1 382 (the
        // first attack timer is the fixed 3.5 s), Attack 594, AttackLunge 625, the head's bite 653 (100 → 4)
        foreach (var m in new[] { "Harry0.HarryAnimSet=HARRY_ANIM_SET_SWORD", "Harry0.@State=PlayerWalking", "Basilisk1.@State=stateInitBasil1",
                     "Basilisk1.@State=stateWait1", "Basilisk1.@State=stateAttack", "Basilisk1.@State=stateAttackLunge", "StatusItemHealth.nCount=4",
                     "CutScene0.@State=Running", "Basilisk1.@State=DoingCutAnimate", "CutScene2.@State=Running", "Harry0.HarryAnimSet=HARRY_ANIM_SET_MAIN", "travel" })
            Within(r, m, 0);
        // The second battle and every other milestone, exact since H2.10 (hp2boss) models the cut scenes' SloMo
        // (harry.SloMo → Level.TimeDilation): 17170VoldRevealedV2 plays the Basilisk's 'InPain' under "slomo .6" (before,
        // the whole second battle was 8 frames early, and the intro's end 4). Wait2's timing (the taunts' sound lengths), the
        // grates (CHGrate1 over hole 2, then CHGrate0 over hole 1: the holes nearest Harry in the corridor, alternately),
        // coming out, sniffing (Harry out of reach) and going back.
        foreach (var x in r)
        {
            Assert.True(x.s >= 0, x.m + " missing in the sim");
            Assert.True(x.s == x.g, $"{x.m}: golden {x.g}, sim {x.s}");
        }
        Assert.Contains(r, x => x.m == "Basilisk1.@State=stateComeOutAndSniff3");
        Assert.Contains(r, x => x.m == "CHGrate0.@State=OpenUp");
    }

    /// <summary>The second battle with Harry in reach (sim; the golden keeps him away: see Adv12BasiliskFight).</summary>
    [SkippableFact]
    public void SecondBattleSpraysAcid()
    {
        Basilisk b = null;
        int fromHole = -1, spray = -1, back = -1;
        int spits = 0, pools = 0, minHealth = int.MaxValue;
        var seen = new HashSet<Actor>();
        var leg = H24TransitionTests.Leg("Adv12Chamber", null, 0, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [10] = run =>
            {
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, -307.6f, -83.5f, -270.6f, 32768);
                b = (Basilisk)run.World.FindActor("Basilisk1");
                b.bDidFirstBattle = true;   // as after the first battle's BeatBoss
                b.Trigger(null, null);      // InitiateStageTwo's Trigger BasiliskEncounterTag2 → stateInitBasil2
            },
        }, (run, f) =>
        {
            if (b == null) return;
            var s = b.GetStateName().ToString();
            if (fromHole < 0 && s == "stateAttackFromHole") fromHole = f;
            if (spray < 0 && s == "stateAcidSpit") spray = f;
            if (spray > 0 && back < 0 && s == "stateWait2") back = f;
            foreach (var a in run.World.Actors)
            {
                if (a == null || !seen.Add(a)) continue;
                if (a is spellAcidSpit) spits++;
                if (a is AcidSpitPool) pools++;
            }
            minHealth = Math.Min(minHealth, ((harry)run.Host.PawnOf(0)).GetHealthCount());
        });
        _o.WriteLine($"fromHole {fromHole} spray {spray} back {back} spits {spits} pools {pools} min health {minHealth}");
        foreach (var kv in Unported.Calls().Where(k => !k.Key.StartsWith("Engine.")).Take(30)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.True(fromHole > 0, "no attack from the hole");
        Assert.True(spray > fromHole, "no acid spray (Easy)");
        Assert.True(spits > 5, "too few spits");
        Assert.True(minHealth < 100, "Harry not hurt");
    }

    /// <summary>
    /// The sword's fire on the first battle's head (sim): Harry's sword (the intro's harry ToggleUseSword) charged and
    /// fired at the Basilisk's head object → BasilHitBySpell: health down by the damage (×0.75 Medium, ×0.5 Hard), the
    /// hit acknowledged (stateHit) when it is strong enough.
    /// </summary>
    [SkippableFact]
    public void SwordFireHurtsTheBasilisk()
    {
        Basilisk b = null;
        int health0 = -1, hitFrame = -1;
        var leg = H24TransitionTests.Leg("Adv12Chamber", null, 0, 400, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [10] = run =>
            {
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, -307.6f, -83.5f, -270.6f, 0);
                h.ToggleUseSword();
                b = (Basilisk)run.World.FindActor("Basilisk1");
                run.World.FindActor("BossEncounterTrigger0").Trigger(run.World.FindActor("CutScene1"), null);   // the intro's last line (by the cut scene)
            },
            [200] = run =>
            {
                health0 = b.Health;
                var h = (harry)run.Host.PawnOf(0);
                var w = (baseWand)h.Weapon;
                Assert.True(w.bUsingSword);
                w.fSwordFXTime = w.fSwordFXTimeSpan;   // fully charged
                var head = b._BasiliskHeadColObj;
                // a fully charged fire from Harry toward the head; its touch on the head object is delivered directly (as the
                // engine's touch does when it reaches it)
                var spell = b.Spawn(typeof(spellSwordFire), h, default, h.Location + new Vector(0f, 0f, 40f), (head.Location - h.Location).Rotation()) as spellSwordFire;
                Assert.NotNull(spell);
                spell.InitSpell(h, null, default, 0f, w);
                spell.DamagePercent(1f);
                b.ColObjTouch(spell, head);
            },
        }, (run, f) => { if (b != null && hitFrame < 0 && b.IsInState("stateHit")) hitFrame = f; });
        _o.WriteLine($"Basilisk {b.GetStateName()} health {health0} -> {b.Health}, stateHit at {hitFrame}");
        Assert.Equal(100, health0);
        int dmg = 23;   // fFullDamage, Easy
        Assert.Equal(health0 - dmg, b.Health);
        Assert.True(hitFrame > 0, "the strong hit is acknowledged (stateHit)");
        var hud = Assert.IsType<HPHud>(((harry)leg.Host.PawnOf(0)).myHUD);
        Assert.NotNull(hud.managerEnemyHealth);
        Assert.Same(b, hud.managerEnemyHealth.Enemy);
        Assert.Equal(0.77f, b.GetHealth());
    }

    [SkippableFact]
    public void SecondBattleSwordFireFollowsTheCrosshair()
    {
        Basilisk basilisk = null;
        int healthBeforeCast = -1;
        H24TransitionTests.Leg("Adv12Chamber", null, 0, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [10] = run =>
            {
                var h = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(h, -307.6f, -83.5f, -270.6f, 32768);
                h.ToggleUseSword();
                basilisk = (Basilisk)run.World.FindActor("Basilisk1");
                basilisk.bDidFirstBattle = true;
                basilisk.Trigger(null, null);
            },
        }, input: _ => new() { new DeviceInput { Buttons = DeviceButtons.ModernControls } }, beforeEach: (run, _) =>
        {
            if (healthBeforeCast >= 0 || basilisk == null || !basilisk.IsInState("stateAcidSpit")) return;
            var h = (harry)run.Host.PawnOf(0);
            Assert.True(h.ModernActive);
            var wand = Assert.IsType<baseWand>(h.Weapon);
            var head = basilisk._BasiliskHeadColObj.Location;
            var view = (head - h.ModernPivot()).Rotation();
            // The first release is aimed away and leaves the cursor idle for subsequent sword casts.
            h.ViewRotation = view + new Rotator(0, 8192, 0);
            h.SpellCursor.UpdateCursor(true);
            wand.fSwordFXTime = wand.fSwordFXTimeSpan;
            h.Cast();

            var missedShot = Assert.IsType<spellSwordFire>(wand.LastCastedSpell);
            Assert.True(h.SpellCursor.IsInState("stateIdle"));
            var towardHeadFromMiss = head - missedShot.Location;
            Assert.True(Vector.Dot(missedShot.Rotation.Vector(), towardHeadFromMiss) < 0.9f * towardHeadFromMiss.Size(),
                "The shot aimed away from the Basilisk stayed off target");

            h.bModernControls = false;
            h.SpellCursor.UpdateCursor(true);
            Assert.True(h.SpellCursor.bEmit, "Classic aim restores the sword's idle cursor after a modern cast");
            h.bModernControls = true;

            // Sword aiming leaves targeting idle. Release after turning, before the cursor actor's next update.
            h.ViewRotation = (head - h.ModernPivot()).Rotation();
            wand.fSwordFXTime = wand.fSwordFXTimeSpan;
            healthBeforeCast = basilisk.Health;

            h.Cast();

            var shot = Assert.IsType<spellSwordFire>(wand.LastCastedSpell);
            Assert.NotSame(missedShot, shot);
            var towardHead = head - shot.Location;
            Assert.True(Vector.Dot(shot.Rotation.Vector(), towardHead) > 0.98f * towardHead.Size(),
                $"Sword launched from {shot.Location} along {shot.Velocity} with the crosshair on {head}");
        });
        Assert.Equal(100, healthBeforeCast);
        Assert.True(basilisk.Health < healthBeforeCast, "The angled shot damaged the phase-two Basilisk");
    }

    [SkippableTheory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void CoopPartnerCanDamageTheBasilisk(bool secondBattle, int slot)
    {
        Basilisk basilisk = null;
        int healthBeforeCast = -1;
        bool finished = false;
        var intro = secondBattle ? null : LauncherScript.Load("adv12_basilisk");
        var leg = H24TransitionTests.Leg("Adv12Chamber", null, 0, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [10] = run =>
            {
                basilisk = (Basilisk)run.World.FindActor("Basilisk1");
                if (!secondBattle) return;
                var lead = (harry)run.Host.PawnOf(0);
                H23WillowTests.Teleport(lead, -307.6f, -83.5f, -270.6f, 32768);
                lead.ToggleUseSword();
                basilisk.bDidFirstBattle = true;
                basilisk.Trigger(null, null);
            },
            [50] = run =>
            {
                if (slot == 2) Assert.True(run.Host.AddPlayer(slot));
            },
        }, input: frame =>
        {
            var inputs = Enumerable.Repeat(new DeviceInput { Buttons = DeviceButtons.ModernControls }, slot + 1).ToList();
            if (intro != null && frame < 400) inputs[0] = intro.Input(frame);
            return inputs;
        },
        beforeEach: (run, frame) =>
        {
            if (intro != null && frame < 400) Hp2CoopRound2Tests.WithParty(run, () => intro.Before(run, frame));
            if (basilisk == null || finished) return;
            var partner = run.Host.PawnOf(slot) as harry;
            if (partner == null) return;
            if (healthBeforeCast >= 0)
            {
                if (basilisk.Health >= healthBeforeCast) return;
                basilisk.BeatBoss();
                Assert.False(partner.bHarryUsingSword);
                Assert.False(((baseWand)partner.Weapon).bUsingSword);
                Assert.Null(partner.BossTarget);
                Assert.False(partner.SpellCursor.bSpellCursorAlwaysOn);
                finished = true;
                return;
            }
            if (frame == (secondBattle ? 51 : 410)) H23WillowTests.Teleport(partner, -307.6f, -38.5f, -270.6f, 0);
            if (frame < (secondBattle ? 200 : 411) || basilisk.bHidden || (secondBattle && !basilisk.IsInState("stateAcidSpit"))) return;
            Assert.Same(basilisk, partner.BossTarget);
            Assert.True(partner.ModernActive);
            Assert.True(partner.bHarryUsingSword);
            var sword = Assert.IsType<baseWand>(partner.Weapon);
            Assert.True(sword.bUsingSword);
            Assert.NotSame(((harry)run.Host.PawnOf(0)).Weapon, sword);
            var head = basilisk._BasiliskHeadColObj.Location;
            var yaw = (head - partner.Location).Rotation().Yaw;
            partner.ViewRotation = (head - ModernAim.Pivot(partner.Location, yaw, partner.ModernShoulder)).Rotation();
            sword.fSwordFXTime = sword.fSwordFXTimeSpan;
            healthBeforeCast = basilisk.Health;
            partner.Cast();
            var shot = Assert.IsType<spellSwordFire>(sword.LastCastedSpell);
            _o.WriteLine($"{frame}: {basilisk.GetStateName()}, head {head}, aim {partner.SpellCursor.vLOS_End}, shot {shot.Location} {shot.Velocity}");
        }, players: 2);

        Assert.Equal(100, healthBeforeCast);
        Assert.True(finished, $"Slot {slot} fired a sword hit in battle {(secondBattle ? 2 : 1)} at tick {leg.Ticks}");
    }

    /// <summary>
    /// The serpent heads (sim): Trigger2 (Event SnakeHead) starts every SnakeHead shooting (InitialDelayTime then the
    /// TimeToNextShot list, ÷ SpeedScalar 2) from the torch place each removed at PostBeginPlay; Harry in the line of fire
    /// is hurt (Damage 10 by the fireball).
    /// </summary>
    [SkippableFact]
    public void SerpentHeadsShoot()
    {
        int fireballs = 0;
        var seen = new HashSet<Actor>();
        SnakeHead s0 = null;
        int startHealth = 0, health = 0;
        var leg = H24TransitionTests.Leg("Adv12Chamber", null, 0, 600, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [10] = run =>
            {
                s0 = (SnakeHead)run.World.FindActor("SnakeHead0");
                var h = (harry)run.Host.PawnOf(0);
                startHealth = h.GetHealthCount();
                // Harry in front of SnakeHead0 (yaw −16416: it faces −Y), on the corridor floor
                H23WillowTests.Teleport(h, s0.vShootLocation.X, s0.vShootLocation.Y - 150f, 44.5f, 16384);
                run.World.FindActor("Trigger2").Touch(h);
            },
        }, (run, f) =>
        {
            foreach (var a in run.World.Actors)
                if (a is spellSnakeHeadFire && seen.Add(a)) fireballs++;
            health = ((harry)run.Host.PawnOf(0)).GetHealthCount();
        });
        _o.WriteLine($"SnakeHead0 {s0.GetStateName()} shoot from {s0.vShootLocation}; fireballs {fireballs}; health {startHealth} -> {health}");
        foreach (var kv in Unported.Calls().Where(k => !k.Key.StartsWith("Engine.")).Take(30)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.True(s0.IsInState("stateShooting"));
        Assert.True(fireballs >= 12, "the heads shoot");
        Assert.Empty(run_TorchFire03(leg));
    }

    static IEnumerable<Actor> run_TorchFire03(H22FlowTests.Run r) => r.World.Actors.Where(a => a != null && !a.bDeleteMe && a.GetType().Name == "TorchFire03");
}
