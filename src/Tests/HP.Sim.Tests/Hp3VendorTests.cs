using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.Automation;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content17 (H3.25): Fred and George's shop in HP3_InsideHub — the portrait passwords bought (VendorManager,
/// VendorItem, VI_PortraitPassword, the vendor page) and used (PortraitPasswordTrigger).
/// </summary>
public class Hp3VendorTests
{
    readonly ITestOutputHelper _o;
    public Hp3VendorTests(ITestOutputHelper o) { _o = o; }

    /// <summary>Dev (HP_PROBE=1, DEV_STATE): the shop's goods, Fred and George, the portrait triggers.</summary>
    [SkippableFact]
    public void Vendor_Probe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, Environment.GetEnvironmentVariable("DEV_MAP") ?? "HP3_InsideHub", Environment.GetEnvironmentVariable("DEV_STATE") ?? "GSTATE060");
        _o.WriteLine($"state {r.w.Level.CurrentGameState} ({Hp3Game.GetNumericGameState(r.w)}); hero {r.Where}");
        foreach (var a in r.w.Actors.Where(a => a != null && !a.bDeleteMe && (a is VendorItem || a is PortraitPasswordTrigger || (a is HPCharacter && (a.Tag.Text == "Fred" || a.Tag.Text == "George")))).OrderBy(a => a.GetType().Name))
            _o.WriteLine($"  {a.GetType().Name} {a.ObjectName} at {a.Location} tag {a.Tag} ev {a.Event} st {a.GetStateName()} hid {a.bHidden} coll {a.bCollideActors}/{a.bBlockPlayers} r {a.CollisionRadius} h {a.CollisionHeight}"
                + (a is VendorItem vi ? $" cost {vi.cost} {vi.CurrencyType} avail {vi.GameStateAvailable}" : "") + (a is PortraitPasswordTrigger t ? $" pwd {t.Password} instate {t.bInCurrentGameState}" : ""));
        var ppm = Hp3Game.PortraitPasswordManagerOf(r.w);
        _o.WriteLine($"ppm vendors {ppm.GetVendorCount()} available {ppm.NumAvailable()} next {ppm.GetNextPortraitPwd()}");
    }

    /// <summary>Dev (HP_PROBE=1): from 8 directions around each scroll (the hero placed 150 UU off — dev only), walk at it
    /// by input: the closest approach and whether the vendor page opened.</summary>
    [SkippableFact]
    public void Vendor_ApproachProbe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.Start010(_o);
        Hp3InsideHubTests.RouteToTheShop(r);
        foreach (var s in r.w.AllActors<VI_PortraitPassword>().ToList())
            for (int d = 0; d < 8; d++)
            {
                float ang = d * MathF.PI / 4f;
                var hero = r.Hero;
                var start = new Vector(s.Location.X + 150f * MathF.Cos(ang), s.Location.Y + 150f * MathF.Sin(ang), hero.Location.Z + 10f);
                hero.SetLocation(start);
                float best = 1e9f;
                var ap = new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(s.Location.X, s.Location.Y, 2f) });
                for (int i = 0; i < 60 * 4 && Hp3Game.VendorPage(r.w) == null; i++)
                {
                    var input = default(DeviceInput);
                    ap.Think(Hp3Game.GetHeroController(r.w), ref input);
                    r.Step(new[] { input });
                    best = Math.Min(best, (new Vector(r.Hero.Location.X, r.Hero.Location.Y, 0) - new Vector(s.Location.X, s.Location.Y, 0)).Size());
                }
                bool page = Hp3Game.VendorPage(r.w) != null;
                _o.WriteLine($"{s.ObjectName} dir {d * 45}: start {start} best {best:0} page {page} at {r.Hero.Location}");
                _o.WriteLine($"   vm {Hp3Game.VendorManagerOf(r.w).GetStateName()} item {s.GetStateName()} hero {r.Hero.GetStateName()} ctrl {r.Hero.Controller?.GetStateName()} scene {KWCutScene.Playing(r.w)?.ScriptFileName} radius {r.Hero.CollisionRadius}; " + string.Join(" | ", CutLog.Lines(r.w).Where(l => l.Contains("Vendor")).TakeLast(3)));
                if (page) { Hp3Game.VendorClick(r.w, false); r.Idle(60 * 10, () => Hp3Game.VendorManagerOf(r.w).GetStateName() == "Idle"); s.GotoState(""); }
            }
    }

    static int Cakes(Run r) => (r.w.Level.InventoryCarrierPawn as KWPawn)?.GetInventoryCount(new Name("CauldronCake")) ?? 0;

    /// <summary>Walks by input from the shop's door (x ≈ 480) to <paramref name="scroll"/> until the vendor page opens.</summary>
    static void BumpScroll(Run r, VI_PortraitPassword scroll, string what)
    {
        var l = scroll.Location;
        r.WalkUntil(60 * 40, what, () => Hp3Game.VendorPage(r.w) != null,
            Hp3Autopilot.P(479f, -2300f, 40f), Hp3Autopilot.P(150f, -2600f, 40f), Hp3Autopilot.P(l.X, l.Y + 120f, 20f), Hp3Autopilot.P(l.X, l.Y, 4f));
        r.o.WriteLine($"{what}: page {Hp3Game.VendorPage(r.w) != null}, manager {Hp3Game.VendorManagerOf(r.w).GetStateName()}, {r.Where}");
    }

    /// <summary>Back off to the shop's door by input (the hero is held while a transaction runs: wait it out first).</summary>
    static void BackOff(Run r)
    {
        r.Idle(60 * 30, () => Hp3Game.VendorManagerOf(r.w).GetStateName() == "Idle");
        r.WalkUntil(60 * 20, "back to the shop's door", () => (new Vector(r.Hero.Location.X, r.Hero.Location.Y, 0f) - new Vector(479f, -2300f, 0f)).Size() < 60f,
            Hp3Autopilot.P(150f, -2600f, 40f), Hp3Autopilot.P(479f, -2300f, 40f));
    }

    /// <summary>
    /// H3.25: the eight portrait passwords bought by input at Fred and George's shop (HP3_InsideHub, the first visit:
    /// <see cref="Hp3InsideHubTests.RouteToTheShop"/> by input from the opening). First with no cakes: the scroll's bump →
    /// VendorManager InsufficientFunds (FGNoCakes), the page's OK (PopupDismissed). Then — **staging (not by input):** 139
    /// cauldron cakes, the eight passwords' price (10 + 12 + 12 + 15 + 15 + 20 + 25 + 30), are put into the hero's
    /// collection: earning them by input needs most of the game — the scrolls bumped one after the other: CommenceTransaction
    /// (PortPassSol) → the page → Yes → SaleAccepted (the price counted out of the collection) → Purchased (AddPassword:
    /// the next unowned password) → Cleanup (the hero released). A scroll beyond the passwords left goes (IsValid). After
    /// eight: the achievements list's "Portrait Passwords" is done (8/8) and no cakes are left.
    /// </summary>
    [SkippableFact]
    public void Vendor_BuyAllPasswords_ByInput() => PlayPasswords(0);

    /// <summary>The test's play; <paramref name="cakesCarried"/> cauldron cakes earned by input elsewhere (H3.28:
    /// <see cref="Hp3LongRouteTests"/>) are put into the collection with the staged rest; returns the shop's world.</summary>
    internal World PlayPasswords(int cakesCarried)
    {
        var r = Hp3InsideHubTests.Start010(_o);
        Hp3InsideHubTests.RouteToTheShop(r);
        var ppm = Hp3Game.PortraitPasswordManagerOf(r.w);
        var vm = Hp3Game.VendorManagerOf(r.w);
        var scrolls = r.w.AllActors<VI_PortraitPassword>().OrderBy(s => s.ObjectName.ToString()).ToList();
        Assert.Equal(3, scrolls.Count);
        Assert.Equal(3, ppm.GetVendorCount());
        _o.WriteLine($"shop: {r.Where}; cakes {Cakes(r)}; scrolls {string.Join(", ", scrolls.Select(s => $"{s.ObjectName} {s.cost} {s.CurrencyType}"))}");

        // No cakes: InsufficientFunds, the page's OK.
        int have = Cakes(r);
        Assert.True(have < 10, $"cakes at the shop {have}");
        BumpScroll(r, scrolls[0], "bump with no cakes");
        Assert.NotNull(Hp3Game.VendorPage(r.w));
        Assert.False(vm.bIsItemSaleable);
        Assert.Equal("InsufficientFunds", vm.GetStateName().ToString());
        Assert.False(Hp3Game.VendorClick(r.w, true), "the unaffordable page has no Yes");
        Assert.True(Hp3Game.VendorClick(r.w, false));
        BackOff(r);
        Assert.Equal(0, ppm.GetOwnedPortraitPasswordCount());

        // Staging: the price of all eight (see the summary) — less the cakes carried from by-input runs (H3.28).
        int carried = Math.Min(cakesCarried, 139 - have);
        _o.WriteLine($"cakes: {have} here, {carried} carried from by-input runs, {139 - have - carried} staged");
        (r.w.Level.InventoryCarrierPawn as KWPawn).AddToInventoryCollection(typeof(CauldronCakeCollection), 139 - have);
        Assert.Equal(139, Cakes(r));
        int[] prices = { 10, 12, 12, 15, 15, 20, 25, 30 };
        for (int k = 0; k < 8; k++)
        {
            var scroll = r.w.AllActors<VI_PortraitPassword>().Where(s => !s.bDeleteMe && !s.bHidden && s.bCollideActors).OrderBy(s => s.ObjectName.ToString()).FirstOrDefault();
            if (scroll == null)
            {
                r.Idle(60 * 6, () => r.w.AllActors<VI_PortraitPassword>().Any(s => !s.bDeleteMe && !s.bHidden));   // RespawnTime 5 → Reload
                scroll = r.w.AllActors<VI_PortraitPassword>().Where(s => !s.bDeleteMe && !s.bHidden && s.bCollideActors).OrderBy(s => s.ObjectName.ToString()).First();
            }
            int before = Cakes(r);
            BumpScroll(r, scroll, $"password {k + 1}");
            Assert.Equal(prices[k], scroll.cost);   // PrepareForSale: the next unowned password's price
            Assert.True(vm.bIsItemSaleable);
            Assert.True(Hp3Game.VendorClick(r.w, true));   // the page's Yes
            BackOff(r);
            _o.WriteLine($"  bought {k + 1}: {ppm.GetOwnedPortraitPasswordCount()}/8, cakes {before} → {Cakes(r)}, vendors {ppm.GetVendorCount()}, scrolls left {r.w.AllActors<VI_PortraitPassword>().Count(s => !s.bDeleteMe)}");
            Assert.Equal(k + 1, ppm.GetOwnedPortraitPasswordCount());
            Assert.Equal(before - prices[k], Cakes(r));
        }
        foreach (var l in CutLog.Lines(r.w).Where(l => l.Contains("Vendor") || l.Contains("bought") || l.Contains("Purchased")).TakeLast(8)) _o.WriteLine("  log " + l);
        Assert.Equal(0, Cakes(r));
        Assert.True(Hp3Game.Achievements(r.w)[6].done, "Portrait Passwords 8/8");
        Assert.Equal(-1, ppm.GetNextPortraitPwd());
        return r.w;
    }
}
