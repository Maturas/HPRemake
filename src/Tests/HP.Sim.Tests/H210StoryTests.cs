using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using static HP.Sim.UScript;

namespace HP.Sim.Tests;

/// <summary>
/// H2.10 (hp2boss) sim tests without a golden: the Aragog fight's chance-driven parts (attendant spiders, web balls and
/// sticky webs, Rictusempra while he rears up), Pig, Snape, Adv1TutManager and the trigger classes ported in
/// Ported/hgame/StoryMisc.cs. docs/milestones/H2.10.md.
/// </summary>
public class H210StoryTests
{
    readonly ITestOutputHelper _o;
    public H210StoryTests(ITestOutputHelper o) { _o = o; }

    static harry H(H22FlowTests.Run run) => (harry)run.Host.PawnOf(0);

    /// <summary>
    /// The whole fight on the adv9_aragog script in the sim: lair → PhaseOne; each anchor cut is one anchor less and
    /// sends attendant spiders crawling up from the pit (stateCrawlIn → preAttackSetup); the eighth → stateFalling → the
    /// fall scene (cutSceneCounter 2) → stateHarryHunting with the boss encounter on (Harry locked on); a spit grows
    /// sticky webs, a charge ends in a bite and the rear-up; Rictusempra while he rears up (RearsUpLoop) takes the map's
    /// damageVulnerable 15 (stateHitByRictusempra, home); back to hunting at 1 health the next hit beats him
    /// (stateBeatAragog) → the rescue scene → Grandstaircase_hub. The script's own hits (2200, 2510) are replaced by hits
    /// at those moments (the sim's random stream picks other attacks than the original). No unported Aragog function.
    /// </summary>
    [SkippableFact]
    public void AragogFightRunsToTheEnd()
    {
        var sc = LauncherScript.Load("adv9_aragog");
        var seen = new Dictionary<string, int>();
        void Mark(string k, int f) { if (!seen.ContainsKey(k)) seen[k] = f; }
        var crawled = new HashSet<Actor>();
        int maxAttendants = 0, healthAfterHit = -1;
        bool hit1 = false, hit2 = false;
        Unported.Reset();
        var leg = H24TransitionTests.Leg("Adv9Aragog", null, 0, 6000, null, null, (run, f) =>
        {
            var ag = (Aragog)run.World.FindActor("Aragog0");
            if (ag == null || ag.bDeleteMe) return;
            Mark("Aragog." + ag.GetStateName(), f);
            if (ag.IsInState("stateHitByRictusempra") && healthAfterHit < 0) healthAfterHit = ag.Health;
            if (f > 1700 && !hit1 && ag.IsInState("stateBiteHarry") && ag.AnimSequence == new Name("RearsUpLoop")) { hit1 = true; ag.HandleSpellRictusempra(null, default); }
            else if (hit1 && !hit2 && ag.IsInState("stateHarryHunting")) { hit2 = true; ag.Health = 1; ag.HandleSpellRictusempra(null, default); }
            if (H(run).bLockedOnTarget) Mark("lockedOn", f);
            int n = 0;
            foreach (var a in run.World.Actors)
            {
                if (a is SpiderAttendent s && !s.bDeleteMe)
                {
                    n++;
                    if (s.IsInState("stateCrawlIn")) crawled.Add(s);
                    else if (crawled.Contains(s)) Mark("attendantClimbedOut", f);
                }
                if (a is AragogStickyWeb w && !w.bDeleteMe && w.IsInState("DoneGrowing")) Mark("stickyWebGrown", f);
            }
            maxAttendants = Math.Max(maxAttendants, n);
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => { if (f < 1800) sc.Before(run, f); });
        foreach (var kv in seen.OrderBy(k => k.Value)) _o.WriteLine($"{kv.Value,5} {kv.Key}");
        _o.WriteLine($"attendants up from the pit {crawled.Count}, max alive {maxAttendants}, health after the rear-up hit {healthAfterHit}, travel {leg.Travel} at {leg.Ticks}");
        foreach (var kv in Unported.Calls().Where(k => !k.Key.StartsWith("Engine.")).Take(20)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        foreach (var s in new[] { "Aragog.PhaseOne", "Aragog.stateFalling", "Aragog.stateHarryHunting", "Aragog.stateSpellAttack", "Aragog.stateShootSpell",
                     "Aragog.statePhysicalAttack", "Aragog.stateMovetoAttack", "Aragog.stateBiteHarry", "Aragog.stateGoHome", "Aragog.stateHitByRictusempra",
                     "Aragog.stateBeatAragog", "lockedOn", "stickyWebGrown", "attendantClimbedOut" })
            Assert.True(seen.ContainsKey(s), s + " not reached");
        Assert.True(crawled.Count >= 8, "attendant spiders crawling up: " + crawled.Count);
        Assert.Equal(85, healthAfterHit);
        Assert.Equal("Grandstaircase_hub", leg.Travel);
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.Contains("Aragog") || k.Contains("SpiderAttendent") || k.Contains("EnemyHealthManager"));
    }

    /// <summary>
    /// A sticky web (Aragog's spit) slows Harry to fWebSpeed and hurts him iDamage per tick-timer; Diffindo cuts it
    /// (stateHiding) and Harry runs at full speed again (WebAnimRefCountSub).
    /// </summary>
    [SkippableFact]
    public void StickyWebSlowsAndHurts()
    {
        AragogStickyWeb web = null;
        float slowSpeed = float.MaxValue, afterSpeed = -1;
        int hp0 = -1, hpMin = int.MaxValue, refMax = 0;
        H24TransitionTests.Leg("Adv9Aragog", null, 0, 420, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run =>
            {
                var h = H(run);
                var ag = (Aragog)run.World.FindActor("Aragog0");
                ag.destroyAllSpiders();
                ag.WebLifetime = 30f;
                ag.createWeb(h.Location + h.Rotation.Vector() * 50f);
                web = ag.stickyWeb.Where(w => w != null && !w.bHidden).First();
                hp0 = h.GetHealthCount();
            },
            [380] = run => web.HandleSpellDiffindo(null, default),
            [400] = run => afterSpeed = H(run).GroundSpeed,
        }, (run, f) =>
        {
            if (f <= 200 || f >= 380) return;
            var h = H(run);
            slowSpeed = Math.Min(slowSpeed, h.GroundSpeed);
            refMax = Math.Max(refMax, h.iWebAnimRefCount);
            hpMin = Math.Min(hpMin, h.GetHealthCount());
        }, f => new List<DeviceInput> { new DeviceInput { aForward = f >= 220 && f < 232 ? 1f : 0f, Buttons = f < 150 && f % 20 < 10 ? DeviceButtons.SkipCutScene : 0, Pressed = f < 150 && f % 20 == 0 ? DeviceButtons.SkipCutScene : 0 } });
        _o.WriteLine($"web {web?.ObjectName} state {web?.GetStateName()} speed min {slowSpeed} → after {afterSpeed}, webs {refMax}, health {hp0} → {hpMin}");
        Assert.Equal(1, refMax);
        Assert.Equal(145f, slowSpeed);
        Assert.True(afterSpeed > slowSpeed);
        Assert.True(hpMin < hp0, "the web hurts");
        Assert.True(web.IsInState("stateHiding"));
    }

    /// <summary>Grounds_hub's Pig1: Harry close in sight → it squeals (stateSqueal) and patrols again; Rictusempra stuns it.</summary>
    [SkippableFact]
    public void PigSquealsAndStuns()
    {
        var states = new List<string>();
        Pig pig = null;
        var leg = H24TransitionTests.Leg("Grounds_hub", null, 0, 600, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [100] = run =>
            {
                pig = (Pig)run.World.FindActor("Pig1");
                Near(H(run), pig, 150f);
            },
            [400] = run => pig.HandleSpellRictusempra(null, default),
        }, (run, f) =>
        {
            if (pig == null) return;
            string s = $"{pig.GetStateName()}";
            if (f % 50 == 0) _o.WriteLine($"{f} dist {VSize(pig.Location - H(run).Location)} los {pig.LineOfSightTo(H(run))} t {pig.fCurrTime} sight {pig.SightRadius} harry {H(run).Location}");
            if (states.Count == 0 || states[^1].Split(' ')[1] != s) states.Add($"{f} {s}");
        });
        foreach (var s in states) _o.WriteLine(s);
        Assert.Contains(states, s => s.EndsWith(" stateSqueal"));
        Assert.Contains(states, s => s.EndsWith(" stateStun"));
        Assert.DoesNotContain(Unported.Calls().Select(c => c.Key), k => k.StartsWith("hgame.Pig."));
    }

    /// <summary>
    /// Grandstaircase_hub's Snape1 (entered from Entryhall_hub in GSTATE050 as the potion golden; the map's SightRadius 1: he never notices Harry by himself): sent to Harry
    /// (stateGotoHarry) and bumped, he captures Harry, says a line and takes its points (0–20) off Gryffindor; patrol again
    /// (without patrol points HPawn.patrol's start-up sends him to stateIdle).
    /// </summary>
    [SkippableFact]
    public void SnapeDeductsPoints()
    {
        Snape sn = null;
        int before = -1, after = -1;
        var states = new List<string>();
        var leg = H24TransitionTests.Leg("Grandstaircase_hub", H29PotionTests.PotionTravel, 40, 1500, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [400] = run =>
            {
                sn = (Snape)run.World.FindActor("Snape1");
                H(run).managerStatus.IncrementCount(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts), 50);
                before = sn.HousePointsCount();
                Near(H(run), sn, 60f);
                sn.GotoState("stateGotoHarry");
            },
            [410] = run => sn.Bump(H(run)),
            [1400] = run => after = sn.HousePointsCount(),
        }, (run, f) =>
        {
            if (f % 100 == 0) _o.WriteLine($"{f} harry {H(run).GetStateName()} cut notify {H(run).CutNotifyActor?.ObjectName}");
            if (sn == null) return;
            string s = $"{sn.GetStateName()} {sn.iPointsToDeduct}";
            if (states.Count == 0 || states[^1].Substring(states[^1].IndexOf(' ') + 1) != s) states.Add($"{f} {s}");
        });
        foreach (var s in states) _o.WriteLine(s);
        _o.WriteLine($"points {before} → {after}");
        Assert.Contains(states, s => s.Contains(" stateSaySomething"));
        Assert.Equal(before - sn.iPointsToDeduct, after);
        Assert.Contains(sn.GetStateName().ToString(), new[] { "patrol", "stateIdle" });
        Assert.Null(sn.PlayerHarry.CutNotifyActor);
    }

    /// <summary>
    /// Adv1Willow's Adv1TutManager0: in the forward step a trigger unlocks forward; Harry pushing forward (harry.PlayerMove
    /// → ForwardPushed) completes it — half a second later forward is locked again and the backward step begins.
    /// </summary>
    [SkippableFact]
    public void TutorialForwardStep()
    {
        Adv1TutManager tm = null;
        bool unlocked = false;
        string hstate = null;
        var leg = H24TransitionTests.Leg("Adv1Willow", null, 0, 900, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [600] = run =>
            {
                tm = (Adv1TutManager)run.World.FindActor("Adv1TutManager0");
                H(run).bLockOutForward = true;
                tm.GotoState("stateWaitForHarryMoveForward");
            },
            [610] = run => { tm.Trigger(H(run), H(run)); unlocked = !H(run).bLockOutForward; hstate = H(run).GetStateName().ToString(); },
        }, null, f => new List<DeviceInput> { new DeviceInput { aForward = f >= 650 && f < 750 ? 1f : 0f, Buttons = f < 500 && f % 20 < 10 ? DeviceButtons.SkipCutScene : 0, Pressed = f < 500 && f % 20 == 0 ? DeviceButtons.SkipCutScene : 0 } });
        _o.WriteLine($"harry {hstate}; state {tm.GetStateName()} forward locked {tm.PlayerHarry.bLockOutForward}");
        Assert.Same(tm, tm.PlayerHarry.Adv1TutManager);
        Assert.True(unlocked);
        Assert.Equal("stateWaitForHarryMoveBackward", tm.GetStateName().ToString());
        Assert.True(tm.PlayerHarry.bLockOutForward);
    }

    /// <summary>
    /// Adv1Willow's trigger classes: touched by Harry, hideTrigger0 (bUnHide) shows the SaveRon actors and hideTrigger2 hides
    /// them again (no player blocking). Triggered in NormalTrigger they take Engine.Trigger's state Trigger
    /// (GlobalTriggerHandler), as in the original: their own global Trigger is reached only without a state;
    /// MessageTrigger0 is now an Engine.MessageTrigger (nOnEvent LumosOff to the pawns tagged harry), DisableTrigger0 a
    /// DisableTrigger.
    /// </summary>
    [SkippableFact]
    public void WillowTriggers()
    {
        bool shown = false, hidden = false;
        HP.Game.HP2.Engine.MessageTrigger mt = null;
        H24TransitionTests.Leg("Adv1Willow", null, 0, 60, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [20] = run => { run.World.FindActor("hideTrigger0").Touch(H(run)); shown = SaveRon(run).All(a => !a.bHidden); },
            [30] = run => { run.World.FindActor("hideTrigger2").Touch(H(run)); hidden = SaveRon(run).All(a => a.bHidden && !a.bBlockPlayers); },
            [40] = run => mt = run.World.FindActor("MessageTrigger0") as HP.Game.HP2.Engine.MessageTrigger,
        });
        Assert.True(shown);
        Assert.True(hidden);
        Assert.NotNull(mt);
        Assert.Equal(new Name("LumosOff"), mt.nOnEvent);
    }

    /// <summary>Adv7SlythComRoom's ParticleTrigger1 (ChangeHarryParts): triggered, its ChangeHarryFX emitters toggle at once and again 2 s later.</summary>
    [SkippableFact]
    public void ParticleTriggerToggles()
    {
        var emits = new List<(int f, bool e)>();
        var leg = H24TransitionTests.Leg("Adv7SlythComRoom", H28Adv2SimTests_Travel(), 40, 400, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [100] = run => run.World.FindActor("ParticleTrigger1").Trigger(H(run), H(run)),
        }, (run, f) =>
        {
            var p = run.World.Actors.OfType<HP.Game.HP2.Engine.ParticleFX>().FirstOrDefault(a => a.Tag == new Name("ChangeHarryFX"));
            if (p == null) return;
            if (emits.Count == 0 || emits[^1].e != p.bEmit) emits.Add((f, p.bEmit));
        });
        foreach (var e in emits) _o.WriteLine($"{e.f} emit {e.e}");
        Assert.IsType<HP.Game.HP2.Engine.ParticleTrigger>(leg.World.FindActor("ParticleTrigger1"));
        Assert.True(emits.Count >= 3, "toggled twice");
    }

    /// <summary>Puts Harry dist uu from target (the first free spot of 16 directions, facing it).</summary>
    static void Near(harry h, Actor target, float dist)
    {
        for (int i = 0; i < 16; i++)
        {
            int yaw = target.Rotation.Yaw + i * 4096;
            var d = new Rotator(0, yaw, 0).Vector() * dist;
            H23WillowTests.Teleport(h, target.Location.X + d.X, target.Location.Y + d.Y, target.Location.Z + h.CollisionHeight - target.CollisionHeight + 2f, yaw + 32768);
            if (VSize(h.Location - target.Location) < dist + 60f) return;
        }
    }

    static IEnumerable<Actor> SaveRon(H22FlowTests.Run run) => run.World.Actors.Where(a => a != null && a.Tag == new Name("SaveRon"));

    static Dictionary<string, object> H28Adv2SimTests_Travel() => new() { ["CurrentGameState"] = "GSTATE120", ["PreviousLevelName"] = "Entryhall_hub" };
}
