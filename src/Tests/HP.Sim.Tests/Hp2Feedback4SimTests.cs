using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Owner feedback L47, L49, L54, L55 (H2.md, fourth round, 2026-11-14), the simulation side.</summary>
public class Hp2Feedback4SimTests
{
    readonly ITestOutputHelper _o;
    public Hp2Feedback4SimTests(ITestOutputHelper o) { _o = o; }

    static readonly Dictionary<string, object> Ch2Travel = new() { ["CurrentGameState"] = "GSTATE060", ["PreviousLevelName"] = "Grandstaircase_hub" };

    /// <summary>
    /// L47: Lumos cast at gargoyle3 (Adv3DungeonQuest, Harry where golden adv3_lumos teleports him) leaves the wand and
    /// flies to the gargoyle (spellLumos stateIdle → StateFlying, the port merged from hp2dev5; the owner's build
    /// hp_2026-11-14g_exp predates it: its log shows hgame.LumosLight.Tick unported), the gargoyle turns green and the
    /// wand lights.
    /// </summary>
    [SkippableFact]
    public void L47LumosFliesToTheGargoyle()
    {
        Vector? first = null;
        float farthest = 0f;
        var r = Hp2Feedback3SimTests.CastAt("Adv3DungeonQuest", H28AdventureTests.Adv3Travel, new[] { typeof(spellLumos) }, w => w.FindActor("gargoyle3"), 100, 200f, 120,
            offset: new Vector(-243f, -3f, 0f), offsetYaw: 0,
            each: (run, f, c) =>
            {
                foreach (var a in run.World.Actors)
                    if (a is spellLumos s && !s.bDeleteMe)
                    {
                        first ??= s.Location;
                        farthest = Math.Max(farthest, (s.Location - first.Value).Size());
                        Assert.Equal("StateFlying", s.GetStateName().ToString());
                    }
            });
        foreach (var s in r.Spells) _o.WriteLine("spell " + s);
        _o.WriteLine($"flew {farthest} uu; gargoyle {r.Target.GetStateName()} lumos {((harry)r.Run.Host.PawnOf(0)).bLumosOn}");
        Assert.Contains(r.Spells, s => s.Contains(" spellLumos "));
        Assert.True(farthest > 150f, $"the Lumos ball flew {farthest} uu");
        Assert.Equal("Green", r.Target.GetStateName().ToString());
        Assert.True(((harry)r.Run.Host.PawnOf(0)).bLumosOn);
    }

    /// <summary>
    /// L49: the vendor bar's hit test (hgame.VendorManager.IsMouseOverVendorButton through GetVendorBarX/Y): on the 640
    /// canvas the recording's pointer (launcher mouseto 428 52) is over Yes, 34 lower over No; the bar scales with the
    /// canvas width (Canvas.GetHudScaleFactor) and stays centred.
    /// </summary>
    [Fact]
    public void L49VendorBarButtons()
    {
        Assert.Equal(1, VendorManager.VendorButtonAt(428, 52, 640));
        Assert.Equal(2, VendorManager.VendorButtonAt(428, 86, 640));
        Assert.Equal(0, VendorManager.VendorButtonAt(428, 70, 640));
        Assert.Equal(0, VendorManager.VendorButtonAt(300, 52, 640));
        // 853 wide (16:9 at 480 high): factor 1.333, bar x = 426.5 − 244 = 182.5.
        float f = 853 / 640f, bx = VendorManager.VendorBarX(853), by = VendorManager.VendorBarY(853);
        Assert.Equal(1, VendorManager.VendorButtonAt(bx + 280 * f, by + 32 * f, 853));
        Assert.Equal(2, VendorManager.VendorButtonAt(bx + 280 * f, by + 66 * f, 853));
    }

    /// <summary>
    /// L49 (hard lock at a trader): the sim side of a purchase driven by the presentation's pointer — Fred (Grounds_hub,
    /// GSTATE040, as golden hub_vendor) engages, the vendor bar comes up with its textures, Yes/No strings and price; the
    /// pointer from VendorButtonAt over Yes and the cast button buy the Nimbus, and Harry is released.
    /// </summary>
    [SkippableFact]
    public void L49PurchaseThroughTheVendorBar()
    {
        int bar = -1;
        VendorManager seen = null;
        string barInfo = null;
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE040", ["PreviousLevelName"] = "Entryhall_hub" };
        var r = H24TransitionTests.Leg("Grounds_hub", start, 40, 2300, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [600] = run => ((harry)run.Host.PawnOf(0)).managerStatus.AddBeans(800),
            [700] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), 802, 140, 60, 16384),
        }, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (bar < 0 && h.bConsoleVendorBar)
            {
                bar = f;
                seen = run.World.AllActors<VendorManager>().First();
                barInfo = $"{seen.textureVendorBarLeft.Path} {seen.textureItemToSell.Path} yes='{seen.strYes}' no='{seen.strNo}' price={seen.nCurrPrice}";
            }
            // The presentation's pointer (HudPresenter → Hp2HudRenderer.UpdateVendorPointer) at the recording's spot.
            if (h.bConsoleVendorBar) h.VendorBarPointer = VendorManager.VendorButtonAt(428, 52, 640);
        }, f => new List<DeviceInput> { new DeviceInput {
            aForward = f >= 720 && f < 760 ? 1f : 0f,
            Buttons = bar > 0 && f >= bar + 30 && f < bar + 40 ? DeviceButtons.AltFire : 0, Pressed = bar > 0 && f == bar + 30 ? DeviceButtons.AltFire : 0 } });
        var hh = (harry)r.Host.PawnOf(0);
        _o.WriteLine($"bar at {bar}: {barInfo}; nimbus {hh.bHaveNimbus2001} beans {hh.managerStatus.GetBeanCount()} vm {seen?.GetStateName()} stationary {hh.bKeepStationary} captured {hh.bIsCaptured}");
        Assert.True(bar > 0, "the vendor bar never came up");
        Assert.Equal("HP2_Menu.Icons.HP2VendorBarLeft", seen.textureVendorBarLeft.Path);
        Assert.Equal("HP2_Menu.Icons.HP2Nimbus2001", seen.textureItemToSell.Path);
        Assert.False(string.IsNullOrEmpty(seen.strYes));
        Assert.True(hh.bHaveNimbus2001);
        Assert.Equal(100, hh.managerStatus.GetBeanCount());
        Assert.Equal("Idle", seen.GetStateName().ToString());
        Assert.False(hh.bKeepStationary);
        Assert.False(hh.bConsoleVendorBar);
    }

    /// <summary>
    /// L54 (imps stood still: hgame.Imp was a scaffold stub): golden ch4_challenge teleports Harry within Imp3's sight
    /// radius (2D) at 2580; the imp leaves its patrol for stateMoveTowardHarry, fidgets 1 s and cries (playAttackSound)
    /// at 2640 in the recording — the sim's cry comes at the same tick (±1).
    /// </summary>
    [SkippableFact]
    public void L54ImpGoesForHarry()
    {
        int golden = H23WillowTests.Events("h2_7", "ch4_challenge", "playsound").Where(e => e.actor == "Imp3" && e.key.Contains("imp_attack")).Select(e => e.f).First();
        var sc = LauncherScript.Load("ch4_challenge");
        int sim = -1;
        var states = new List<string>();
        string last = null;
        H24TransitionTests.Leg("Ch4Spongify", H27DiffindoTests.Ch4Travel, 40, golden + 30, null, null, (run, f) =>
        {
            var imp = run.World.FindActor("Imp3");
            if (imp == null) return;
            var st = imp.GetStateName().ToString();
            if (st != last && f > 2500) { states.Add($"{f} {st}"); last = st; }
            foreach (var e in run.World.Events)
                if (sim < 0 && e.Kind == SimEventKind.PlaySound && e.Source == imp && e.Asset.Contains("imp_attack")) sim = f;
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        _o.WriteLine($"golden cry {golden}, sim {sim}; Imp3 states: {string.Join(", ", states)}");
        Assert.Contains(states, s => s.EndsWith(" stateMoveTowardHarry"));
        Assert.InRange(sim, golden - 1, golden + 1);
    }

    /// <summary>
    /// L54: Flipendo on an imp (numAttacksDefault 1): knocked back and stunned — pick-up-able for timeStunned (Harry can
    /// carry and throw it, as a gnome) — instead of nothing.
    /// </summary>
    [SkippableFact]
    public void L54FlipendoStunsAnImp()
    {
        bool stunned = false, pickable = false;
        var r = Hp2Feedback3SimTests.CastAt("Ch4Spongify", H27DiffindoTests.Ch4Travel, null, w => w.FindActor("Imp1"), 2400, 150f, 120,
            each: (run, f, c) =>
            {
                var imp = (Imp)c.Target;
                stunned |= imp.bStunned;
                pickable |= imp.bObjectCanBePickedUp;
            });
        var i = (Imp)r.Target;
        _o.WriteLine($"locked {r.LockedSpell} spells {string.Join(", ", r.Spells)}; imp {i.GetStateName()} stunned {i.bStunned} timeStunned {i.timeStunned}");
        Assert.Equal("spellFlipendo", r.LockedSpell);
        Assert.True(stunned && pickable);
    }

    /// <summary>
    /// L55 (co-op, not the original): player 2 aims at a chest and casts — the spell cursor now aims from player 2's own
    /// Harry and camera (it took player 1's: SpellCursor.PreBeginPlay runs before the possession sets PlayerIndex), locks
    /// on, Alohomora flies and the chest opens.
    /// </summary>
    [SkippableFact]
    public void L55CoopPartnerCastsAlohomora()
    {
        var r = Hp2Feedback3SimTests.CastAt("Ch2Skurge", Ch2Travel, null, w => w.Actors.First(a => a is chestbronze && a.GetType() == typeof(chestbronze)), 3000, 150f, player: 1);
        var p2 = (harry)r.Run.Host.PawnOf(1);
        _o.WriteLine($"locked {r.LockedSpell} spells {string.Join(", ", r.Spells)}; cursor's Harry {p2.SpellCursor.PlayerHarry?.ObjectName} (player 2 {p2.ObjectName})");
        Assert.Same(p2, p2.SpellCursor.PlayerHarry);
        Assert.Equal("spellAlohomora", r.LockedSpell);
        Assert.Contains(r.Spells, s => s.Contains(" spellAlohomora "));
        Assert.True(((chestbronze)r.Target).bOpened);
    }
}
