using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.3 part 6: HP3's HUD items (Ported/kwGame/Hud.cs) on HP3_Adv1Express — HPHud spawns its 18 items, a bean pickup
/// fades the beans counter in with the new count (HPPawn.HandlePickup → KWHud.FadeHudItem(1)), it holds 3 s and fades
/// out to Idle; the health item lays out its three portraits. Skips without HP3\.
/// </summary>
public class Hp3HudTests
{
    readonly ITestOutputHelper _o;
    public Hp3HudTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Hp3Hud_BeanCounterFadesInAndOut()
    {
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Hp3SpellTests.RunIntro(w, host);
        var hud = Hp3Game.HudOf(Hp3Game.GetHeroController(w));
        Assert.NotNull(hud);
        Assert.Equal(18, hud.HudItems.Count);
        Assert.IsType<HudItemHealth>(hud.HudItems[0]);
        var beans = Assert.IsType<HudItemBeans>(hud.HudItems[1]);
        Assert.False(beans.IsDrawn);
        // H3.11 item 4: the idle companions now fetch the beans near the player (each pick-up shows the counter again);
        // this test times one pick-up's fade, so they do not fetch here.
        foreach (var c in w.AllActors<KWAIController>()) c.CompanionGoodiePickupType = null;
        string seen = null;
        int count = 0;
        Jellybean bean = null;
        foreach (var b in w.AllActors<Jellybean>().ToList())
        {
            bean = b;
            bool placed = Hp3Game.GetHeroController(w).Pawn.SetLocation(b.Location + new Vector(0, 0, 20));
            for (int i = 0; i < 10; i++)
            {
                host.Step(host.Tick, null);
                if (beans.IsDrawn && seen == null) { seen = beans.GetStateName().Text; count = beans.ItemCount; }
            }
            _o.WriteLine($"bean {b.ObjectName} placed {placed} hidden {b.bHidden} state {b.GetStateName()} picked {b.bDeleteMe}");
            if (seen != null) break;
        }
        for (int i = 0; i < 20; i++) host.Step(host.Tick, null);
        _o.WriteLine($"beans item {seen} count {count} fade {beans.DrawFade} now {beans.GetStateName()}; carried {((KWPawn)w.Level.PlayerHeroActor).GetInventoryCount("Jellybean")}; bean deleted {bean.bDeleteMe}; log {string.Join(" | ", CutLog.Lines(w).Where(l => l.StartsWith("hud")))}; hud owner {hud.Owner?.ObjectName} pc {Hp3Game.GetHeroController(w)?.ObjectName} hero ctrl {w.Level.PlayerHeroActor?.Controller?.ObjectName}");
        Assert.Equal("FadeIn", seen);
        Assert.True(count >= 1, "the counter took the new count");
        for (int i = 0; i < 60 * 3; i++) host.Step(host.Tick, null);
        Assert.Equal("Hold", beans.GetStateName().Text);
        Assert.Equal(255, beans.DrawFade);
        for (int i = 0; i < 60 * 2; i++) host.Step(host.Tick, null);
        Assert.False(beans.IsDrawn, "faded out to Idle after hold 3 s + fade 0.5 s");
        var health = (HudItemHealth)hud.HudItems[0];
        _o.WriteLine($"health: leader {health.Leader} companions {health.CompanionCount} icons {string.Join(", ", health.Icon.Select(ic => $"{ic.Pawn?.ObjectName}@{ic.SlotID}"))}");
        Assert.Equal(3, health.CompanionCount);
        Assert.Equal(0, health.Leader);
    }
}
