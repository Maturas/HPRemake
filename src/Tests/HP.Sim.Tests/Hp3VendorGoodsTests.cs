using System;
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
/// hp3content19 (H3.27): the rest of Fred and George's goods (VI_ChocolateFrog, VI_WizardCard, VI_FinalWizardCard,
/// VI_CauldronCake, VI_PumpkinPasty) and the student vendors (HPGenericStudent's vendor states, VI_StudentWizardCard).
/// </summary>
public class Hp3VendorGoodsTests
{
    readonly ITestOutputHelper _o;
    public Hp3VendorGoodsTests(ITestOutputHelper o) { _o = o; }

    static int Count(Run r, string inv) => (r.w.Level.InventoryCarrierPawn as KWPawn)?.GetInventoryCount(new Name(inv)) ?? 0;
    static int Cards(Run r) => Hp3Game.WizardCardManagerOf(r.w).GetFoundCardCount();

    static float Dist2D(Vector a, Vector b) => (new Vector(a.X, a.Y, 0f) - new Vector(b.X, b.Y, 0f)).Size();

    /// <summary>A point inside the shop, west of its door (walking out through the door plays 1051ShopExit).</summary>
    static readonly Vector Inside = new Vector(150f, -2380f, 0f);

    /// <summary>The approach to each table item from <see cref="Inside"/> (the tables block the hero: the items are bumped from
    /// the aisles, found with <see cref="Shop_MapProbe"/>); the last point is the item itself. Card 4 sits above the hero's
    /// head (its cylinder from Z 2197, the hero's top at 2190): it is bumped with a jump.</summary>
    static Hp3Autopilot.Waypoint[] Approach(Actor item)
    {
        var l = item.Location;
        var name = item.ObjectName.ToString();
        var north = new[] { Hp3Autopilot.P(60f, -2170f, 30f), Hp3Autopilot.P(40f, -1950f, 20f) };
        Hp3Autopilot.Waypoint[] via = name switch
        {
            "VI_WizardCard0" => new[] { Hp3Autopilot.P(78f, -2498f, 20f) },
            "VI_WizardCard1" => new[] { Hp3Autopilot.P(60f, -2600f, 30f), Hp3Autopilot.P(-330f, -2600f, 20f), Hp3Autopilot.P(-330f, -2491f, 12f) },
            "VI_WizardCard3" => new[] { Hp3Autopilot.P(60f, -2140f, 30f), Hp3Autopilot.P(-400f, -2140f, 20f), Hp3Autopilot.P(-335f, -2253f, 12f) },
            "VI_WizardCard5" => north.Append(Hp3Autopilot.P(-23f, -1950f, 12f)).ToArray(),
            "VI_WizardCard2" => north.Append(Hp3Autopilot.P(-100f, -1945f, 16f)).Append(Hp3Autopilot.P(-180f, -1930f, 12f)).ToArray(),
            "VI_WizardCard4" => north.Append(Hp3Autopilot.P(-125f, -1935f, 8f, jump: true)).ToArray(),
            // H3.28: the final card behind the west counter — round the tables by the north aisle, down the west aisle and
            // west between the crates (y ≈ −2360) behind the counter
            "VI_FinalWizardCard0" => new[] { Hp3Autopilot.P(60f, -2140f, 30f), Hp3Autopilot.P(-400f, -2140f, 20f), Hp3Autopilot.P(-450f, -2360f, 16f), Hp3Autopilot.P(-700f, -2360f, 12f) },
            _ => new[] { Hp3Autopilot.P(l.X + 110f, l.Y, 20f) },
        };
        return new[] { Hp3Autopilot.P(Inside.X, Inside.Y, 40f) }.Concat(via).Append(Hp3Autopilot.P(l.X, l.Y, 4f)).ToArray();
    }

    /// <summary>Walks the item's <see cref="Approach"/> by input until the vendor page opens (or <paramref name="done"/>).</summary>
    internal static void BumpItem(Run r, Actor item, string what, Func<bool> done = null)
    {
        done ??= () => Hp3Game.VendorPage(r.w) != null;
        for (int attempt = 0; attempt < 3 && !done(); attempt++)
        {
            var ap = new Hp3Autopilot(r.w, Approach(item)) { StuckTicks = 180 };
            for (int i = 0; i < 60 * 30 && !done() && !ap.Stuck; i++)
            {
                var input = new DeviceInput[1];
                ap.Think(r.controller, ref input[0]);
                r.Step(input);
            }
            if (!done()) r.o.WriteLine($"  {what}: attempt {attempt + 1} no bump ({r.Where}): {string.Join(" | ", ap.Log.TakeLast(6))}");
        }
        r.o.WriteLine($"{what}: page {Hp3Game.VendorPage(r.w) != null}, manager {Hp3Game.VendorManagerOf(r.w).GetStateName()}, {r.Where}");
        Assert.True(done(), $"{what}: the item should be bumped ({r.Where})");
    }

    /// <summary>Wait out the transaction (the hero is held), then walk the item's approach back to <see cref="Inside"/>.</summary>
    internal static void BackOff(Run r, Actor item)
    {
        r.Idle(60 * 30, () => Hp3Game.VendorManagerOf(r.w).GetStateName() == "Idle");
        var back = Approach(item).Reverse().Skip(1).Select(p => { p.Radius = Math.Max(p.Radius, 30f); p.Jump = false; return p; }).ToArray();
        r.WalkUntil(60 * 30, "back off inside the shop", () => Dist2D(r.Hero.Location, Inside) < 60f, back);
    }

    /// <summary>Dev (HP_PROBE=1): a character map of the shop at the hero's height (16 UU: '.' the hero fits, '#' not; the
    /// items' letters), to plan the approaches.</summary>
    [SkippableFact]
    public void Shop_MapProbe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.Start010(_o);
        Hp3InsideHubTests.RouteToTheShop(r);
        var hero = r.Hero;
        var ext = new Vector(hero.CollisionRadius, hero.CollisionRadius, hero.CollisionHeight);
        float z = hero.Location.Z;
        _o.WriteLine($"hero r {hero.CollisionRadius} h {hero.CollisionHeight} z {z}");
        var items = r.w.AllActors<VendorItem>().ToList();
        foreach (var v in items) _o.WriteLine($"  {v.ObjectName} {v.Location} r {v.CollisionRadius} h {v.CollisionHeight} coll {v.bCollideActors} hid {v.bHidden}");
        // Reachability: a flood fill over a 16 UU grid from the hero, a step allowed when the hero's cylinder sweeps to it
        // unblocked (items included).
        const float X0 = -950f, Y0 = -3000f, S = 16f; const int W = 95, H = 80;
        var reach = new bool[W, H];
        int hi = (int)((hero.Location.X - X0) / S), hj = (int)((hero.Location.Y - Y0) / S);
        var q = new System.Collections.Generic.Queue<(int, int)>();
        reach[hi, hj] = true; q.Enqueue((hi, hj));
        while (q.Count > 0)
        {
            var (i, j) = q.Dequeue();
            foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int ni = i + di, nj = j + dj;
                if (ni < 0 || nj < 0 || ni >= W || nj >= H || reach[ni, nj]) continue;
                r.w.SingleLineCheck(out var res, hero, new Vector(X0 + ni * S, Y0 + nj * S, z), new Vector(X0 + i * S, Y0 + j * S, z), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                if (res.Time < 1f) continue;
                reach[ni, nj] = true; q.Enqueue((ni, nj));
            }
        }
        for (int j = 0; j < H; j++)
        {
            float y = Y0 + j * S;
            var line = new System.Text.StringBuilder();
            for (int i = 0; i < W; i++)
            {
                float x = X0 + i * S;
                var it = items.FirstOrDefault(v => Math.Abs(v.Location.X - x) < 8f && Math.Abs(v.Location.Y - y) < 8f);
                if (it != null) { line.Append(it is VI_ChocolateFrog ? 'F' : it is VI_FinalWizardCard ? 'H' : it is VI_WizardCard ? (char)('0' + (it.ObjectName.ToString().Last() - '0')) : it is VI_PortraitPassword ? 'P' : it is VI_CauldronCake ? 'K' : 'T'); continue; }
                line.Append(reach[i, j] ? '.' : '#');
            }
            _o.WriteLine($"{y,6} {line}");
        }
    }

    /// <summary>
    /// H3.27: Fred and George's other goods by input (HP3_InsideHub's first visit: <see cref="Hp3InsideHubTests.RouteToTheShop"/>
    /// by input from the opening). The six shop cards are on the tables (VI_WizardCard0–5: WizardCardManager.GetAvailableShopCard
    /// hands each the next WCS_AvailableToFnGShop card), the frogs at their counter, the cakes and pasties hidden (GState070).
    /// **Staging (not by input), labelled:** the hero's health lowered by 40 (to see the frog's AddHealth) and 700 beans and
    /// 50 pasties put into the collection (the six cards' prices: 100 + 125 + 150 + 200 beans, 25 + 25 pasties): earning them
    /// by input needs most of the game. Then by input: a chocolate frog bumped and bought (10 beans, +50 health), each card
    /// bumped and bought (CommenceTransaction WCGenSol → the page → Yes → SaleAccepted: the price counted out → Purchased: a
    /// WizardCardInvItem → WizardCardFound); after the sixth every table item stays hidden (Reload: no shop card left).
    /// The final card (VI_FinalWizardCard0, on the west wall behind the counter: not reached by walking — see H3.27) keeps
    /// WC_HarryPotter and its outline (IsFinalCardAvailable false).
    /// </summary>
    [SkippableFact]
    public void Shop_FrogAndCards_ByInput()
    {
        var r = Hp3InsideHubTests.Start010(_o);
        Hp3InsideHubTests.RouteToTheShop(r);
        var wcm = Hp3Game.WizardCardManagerOf(r.w);
        var items = r.w.AllActors<VI_WizardCard>().Where(c => c.GetType() == typeof(VI_WizardCard)).OrderBy(c => c.ObjectName.ToString()).ToList();
        Assert.Equal(6, items.Count);
        foreach (var c in items) _o.WriteLine($"  {c.ObjectName} at {c.Location}: {c.WizardCardClass?.Name} {c.cost} {c.CurrencyType} hidden {c.bHidden} yaw {c.Rotation.Yaw} phys {c.Physics}");
        Assert.All(items, c => Assert.NotNull(c.WizardCardClass));
        Assert.Equal(6, items.Select(c => c.WizardCardClass).Distinct().Count());
        Assert.All(r.w.AllActors<VendorItem>().Where(v => v is VI_CauldronCake || v is VI_PumpkinPasty), v => Assert.True(v.bHidden && !v.bCollideActors, $"{v.ObjectName} hidden before GState070"));
        var final = r.w.AllActors<VI_FinalWizardCard>().Single();
        Assert.Equal(typeof(WC_HarryPotter), final.WizardCardClass);
        _o.WriteLine($"shop: {r.Where}; beans {Count(r, "Jellybean")} pasties {Count(r, "PumpkinPasty")} cards {Cards(r)} health {r.Hero.Health}");

        // Staging (see the summary).
        var hero = (KWPawn)r.Hero;
        hero.Health -= 40;
        int beans0 = Count(r, "Jellybean");
        (r.w.Level.InventoryCarrierPawn as KWPawn).AddToInventoryCollection(typeof(JellybeanCollection), 700);
        (r.w.Level.InventoryCarrierPawn as KWPawn).AddToInventoryCollection(typeof(PumpkinPastyCollection), 50);
        int beans = Count(r, "Jellybean"), pasties = Count(r, "PumpkinPasty");

        // A chocolate frog.
        var frog = r.w.AllActors<VI_ChocolateFrog>().OrderBy(f => f.ObjectName.ToString()).First(f => !f.bHidden);
        int health = hero.Health;
        BumpItem(r, frog, "the frog");
        Assert.True(Hp3Game.VendorManagerOf(r.w).bIsItemSaleable);
        Assert.True(Hp3Game.VendorClick(r.w, true));
        BackOff(r, frog);
        _o.WriteLine($"frog: health {health} → {hero.Health}, beans {beans} → {Count(r, "Jellybean")}");
        Assert.Equal(Math.Min(health + 50, (int)hero.MaxHealth), hero.Health);
        Assert.Equal(beans - 10, Count(r, "Jellybean"));
        beans -= 10;

        // The six cards.
        int found = Cards(r);
        for (int k = 0; k < 6; k++)
        {
            var target = items.First(i => !i.bHidden && i.bCollideActors && i.IsValid());
            BumpItem(r, target, $"card {k + 1} ({target.ObjectName})");
            var c = Assert.IsType<VI_WizardCard>(Hp3Game.VendorManagerOf(r.w).item);   // the item bumped (on the way, maybe another)
            var cls = c.WizardCardClass;
            int price = c.cost;
            bool beanPrice = c.CurrencyType == WizardCardManager.ECurrency.Jellybeans;
            _o.WriteLine($"  selling {c.ObjectName}: {cls.Name} {price} {c.CurrencyType}");
            Assert.True(Hp3Game.VendorManagerOf(r.w).bIsItemSaleable);
            Assert.True(Hp3Game.VendorClick(r.w, true));
            BackOff(r, c);
            if (beanPrice) beans -= price; else pasties -= price;
            _o.WriteLine($"  bought {cls.Name} for {price} {(beanPrice ? "beans" : "pasties")}: cards {Cards(r)}, beans {Count(r, "Jellybean")}, pasties {Count(r, "PumpkinPasty")}");
            Assert.True(wcm.HasWizardCardBeenFound(cls), $"{cls.Name} owned");
            Assert.Equal(found + k + 1, Cards(r));
            Assert.Equal(beans, Count(r, "Jellybean"));
            Assert.Equal(pasties, Count(r, "PumpkinPasty"));
        }
        r.Idle(60 * 4);   // RespawnTime 2.5 → Reload: no shop card left
        Assert.All(items, c => Assert.True(c.bHidden && !c.bCollideActors, $"{c.ObjectName} sold out"));
        Assert.Null(wcm.GetAvailableShopCard());

        // The final card: not yet available.
        Assert.False(wcm.IsFinalCardAvailable());
        Assert.False(final.bShowCardSkin);
        Assert.False(final.bHidden);
        foreach (var l in CutLog.Lines(r.w).Where(l => l.Contains("Vendor") || l.Contains("sold")).TakeLast(10)) _o.WriteLine("  log " + l);
        _o.WriteLine($"beans at the shop before the staging: {beans0}");
    }

    /// <summary>
    /// H3.27: the cauldron cakes and pumpkin pasties (GameStateAvailable 70) by input — HP3_InsideHub at GState070 (entered
    /// from the grounds, as the Monster Book test); the hero buys a cake (50 beans) and a pasty (30 beans) by input: one
    /// into each collection, VendorManager's stock 50 → 49 and 30 → 29, the items back after RespawnTime.
    /// **Staging (not by input), labelled:** the hero placed inside the shop (no by-input route to the seventh floor exists
    /// at GState070: the navigation network does not take the moving stairs) and the 80 beans put into the collection.
    /// </summary>
    [SkippableFact]
    public void Shop_CakeAndPasty_ByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_InsideHub", "GSTATE070", from: "HP3_GroundsHub");
        var vm = Hp3Game.VendorManagerOf(r.w);
        var cake = r.w.AllActors<VI_CauldronCake>().OrderBy(c => c.ObjectName.ToString()).First();
        var pasty = r.w.AllActors<VI_PumpkinPasty>().OrderBy(c => c.ObjectName.ToString()).First();
        Assert.False(cake.bHidden); Assert.True(cake.bCollideActors);
        Assert.Equal(EPhysics.PHYS_Rotating, cake.Physics);
        _o.WriteLine($"start {r.Where}; cake {cake.ObjectName} {cake.Location} pasty {pasty.ObjectName} {pasty.Location}; stock {vm.NumCakesForSale}/{vm.NumPastiesForSale}");
        // Staging: the hero placed inside the shop (see the summary).
        Assert.True(r.Hero.SetLocation(new Vector(Inside.X, Inside.Y, 2152.65f)));
        r.Idle(30);
        _o.WriteLine($"in the shop: {r.Where}; scenes {string.Join(", ", r.Scenes)}");
        int have = Count(r, "Jellybean");
        if (have < 80) (r.w.Level.InventoryCarrierPawn as KWPawn).AddToInventoryCollection(typeof(JellybeanCollection), 80 - have);   // staging
        int beans = Count(r, "Jellybean"), cakes = Count(r, "CauldronCake"), pasties = Count(r, "PumpkinPasty");
        foreach (var (item, inv, price) in new (VendorItem, string, int)[] { (cake, "CauldronCake", 50), (pasty, "PumpkinPasty", 30) })
        {
            if (Hp3Game.VendorPage(r.w) == null)
                r.WalkUntil(60 * 30, $"bump the {inv}", () => Hp3Game.VendorPage(r.w) != null, item is VI_CauldronCake ? Hp3Autopilot.P(140f, -2140f, 16f) : Hp3Autopilot.P(30f, item.Location.Y, 16f), Hp3Autopilot.P(item.Location.X, item.Location.Y, 4f));
            var sold = vm.item;
            _o.WriteLine($"selling {sold.ObjectName} {sold.cost} {sold.CurrencyType}");
            Assert.True(vm.bIsItemSaleable);
            Assert.True(Hp3Game.VendorClick(r.w, true));
            r.Idle(60 * 30, () => vm.GetStateName() == "Idle");
            beans -= sold.cost;
            if (sold is VI_CauldronCake) cakes++; else pasties++;
            _o.WriteLine($"  bought: beans {Count(r, "Jellybean")} cakes {Count(r, "CauldronCake")} pasties {Count(r, "PumpkinPasty")} stock {vm.NumCakesForSale}/{vm.NumPastiesForSale}");
            Assert.Equal(beans, Count(r, "Jellybean"));
            Assert.Equal(cakes, Count(r, "CauldronCake"));
            Assert.Equal(pasties, Count(r, "PumpkinPasty"));
            r.WalkUntil(60 * 10, "back off", () => Dist2D(r.Hero.Location, sold.Location) > 140f, Hp3Autopilot.P(Inside.X, Inside.Y, 30f));
        }
        Assert.Equal(49, vm.NumCakesForSale);
        Assert.Equal(29, vm.NumPastiesForSale);
        r.Idle(60 * 6);   // RespawnTime 5 → Reload (stock left)
        Assert.False(cake.bHidden);
        Assert.False(pasty.bHidden);
    }

    /// <summary>
    /// H3.27: a student vendor by input — HP3_InsideHub GState060 (after 6130TaskedTrans), the vendor student nearest the
    /// hero (HPGenericStudent7/9/10/12). The hero walks to it by input (the navigation network's path): Luring (in sight, a
    /// vendor card available), PreSetupForTransaction (the hero held, turned), SetupForTransaction (the camera's fly-in,
    /// CM_CutScene), DoingVendorTransaction (a VI_StudentWizardCard with the first WCS_AvailableToVendors card → the vendor
    /// page). The page's No: SaleDeclined → Cleanup (the hero and the camera back) → PostVendorTransaction. Then
    /// (**staging, labelled:** the card's price in beans put into the collection) again: Yes → the card thrown from the
    /// student's hand, picked up by the hero (WizardCardFound), the price counted out.
    /// </summary>
    [SkippableFact]
    public void StudentVendor_DeclineThenBuy_ByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_InsideHub", "GSTATE060");
        var vendor = r.w.AllActors<HPGenericStudent>().Where(s => s.bIsVendor && !s.bHidden).OrderBy(s => (s.Location - r.Hero.Location).Size()).First();
        DeclineThenBuy(r, vendor);
    }

    /// <summary>The decline-then-buy transaction with <paramref name="vendor"/> by input (see
    /// <see cref="StudentVendor_DeclineThenBuy_ByInput"/>); the card's price is staged into the collection (labelled).</summary>
    internal void DeclineThenBuy(Run r, HPGenericStudent vendor)
    {
        var wcm = Hp3Game.WizardCardManagerOf(r.w);
        var card = wcm.GetAvailableVendorCard();
        Assert.NotNull(card);
        _o.WriteLine($"vendor {vendor.ObjectName} at {vendor.Location} state {vendor.GetStateName()}; hero {r.Where}; first card {card.Name} {wcm.GetCost(card)} {(WizardCardManager.ECurrency)wcm.GetCurrency(card)}; beans {Count(r, "Jellybean")}");

        // Decline.
        Hp3InsideHubTests.NavWalk(r, vendor, 60 * 120, "be lured and stopped by the vendor", () => Hp3Game.VendorPage(r.w) != null);
        Assert.Contains(CutLog.Lines(r.w), l => l.Contains("vendor: PreSetupForTransaction"));
        Assert.Equal("DoingVendorTransaction", vendor.GetStateName().ToString());
        Assert.Same(vendor, Hp3Game.VendorManagerOf(r.w).VendorActor);
        var cam = r.controller.Camera;
        _o.WriteLine($"page open: {r.Where}; camera {cam?.Location} {cam?.CameraMode}; saleable {Hp3Game.VendorManagerOf(r.w).bIsItemSaleable}");
        Assert.Equal(BaseCam.ECamMode.CM_CutScene, cam.CameraMode);
        Assert.True(Hp3Game.VendorClick(r.w, false));
        r.Idle(60 * 20, () => Hp3Game.VendorManagerOf(r.w).GetStateName() == "Idle");
        _o.WriteLine($"declined: vendor {vendor.GetStateName()}, hero {r.Hero.GetStateName()} ctrl {r.controller.GetStateName()}, camera {cam.CameraMode}");
        Assert.Equal("PostVendorTransaction", vendor.GetStateName().ToString());
        Assert.False(wcm.HasWizardCardBeenFound(card));

        // Back off (beyond TransactionRadius → StateIdle), then buy.
        var away = r.Hero.Location + (r.Hero.Location - vendor.Location).SafeNormal() * 160f;
        r.WalkUntil(60 * 10, "back off from the vendor", () => Dist2D(r.Hero.Location, vendor.Location) > 130f, Hp3Autopilot.P(away.X, away.Y, 20f));
        r.Idle(30);
        Assert.NotEqual("PostVendorTransaction", vendor.GetStateName().ToString());
        int price = wcm.GetCost(card);
        var (curName, curColl) = wcm.GetCurrency(card) switch
        {
            1 => ("CauldronCake", typeof(CauldronCakeCollection)),
            2 => ("PumpkinPasty", typeof(PumpkinPastyCollection)),
            _ => ("Jellybean", typeof(JellybeanCollection)),
        };
        int have = Count(r, curName);
        if (have < price) (r.w.Level.InventoryCarrierPawn as KWPawn).AddToInventoryCollection(curColl, price - have);   // staging (see the summary)
        int beans = Count(r, curName);
        int found = Cards(r);
        r.WalkUntil(60 * 30, "be stopped by the vendor again", () => Hp3Game.VendorPage(r.w) != null, Hp3Autopilot.P(vendor.Location.X, vendor.Location.Y, 4f));
        Assert.True(Hp3Game.VendorManagerOf(r.w).bIsItemSaleable);
        Assert.True(Hp3Game.VendorClick(r.w, true));
        r.Idle(60 * 20, () => Hp3Game.VendorManagerOf(r.w).GetStateName() == "Idle" && wcm.HasWizardCardBeenFound(card));
        foreach (var l in CutLog.Lines(r.w).Where(l => l.Contains("vendor") || l.Contains("Vendor")).TakeLast(12)) _o.WriteLine("  log " + l);
        _o.WriteLine($"bought: cards {found} → {Cards(r)}, {curName} {beans} → {Count(r, curName)}; vendor {vendor.GetStateName()}; hero {r.Hero.GetStateName()} ctrl {r.controller.GetStateName()}; camera {cam.CameraMode}; next card {wcm.GetAvailableVendorCard()?.Name}");
        Assert.True(wcm.HasWizardCardBeenFound(card), $"{card.Name} caught");
        Assert.Equal(found + 1, Cards(r));
        Assert.Equal(beans - price, Count(r, curName));
        Assert.NotEqual(card, wcm.GetAvailableVendorCard());
        // The hero walks on.
        r.WalkUntil(60 * 10, "walk away after the sale", () => Dist2D(r.Hero.Location, vendor.Location) > 130f, Hp3Autopilot.P(away.X, away.Y, 20f));
    }

    /// <summary>
    /// H3.28: the student vendors of the other hubs by input — HP3_GroundsHub's HPGenericStudent8/9/10 (at GState100, the last
    /// day: the navigation network reaches all three from the level's start there; at GState060-090 the start by the
    /// Care of Magical Creatures gate has no path to them) and HP3_DungeonHUB's HPGenericStudent0/1 (any state: they stand
    /// by the start). The hero walks to the vendor by input (the navigation network's path) — the decline, the back-off and
    /// the purchase as in <see cref="StudentVendor_DeclineThenBuy_ByInput"/> (the card's price staged, labelled there).
    /// </summary>
    [SkippableTheory]
    [InlineData("HP3_GroundsHub", "GSTATE100", "HPGenericStudent8")]
    [InlineData("HP3_GroundsHub", "GSTATE100", "HPGenericStudent9")]
    [InlineData("HP3_GroundsHub", "GSTATE100", "HPGenericStudent10")]
    [InlineData("HP3_DungeonHUB", "GSTATE060", "HPGenericStudent0")]
    [InlineData("HP3_DungeonHUB", "GSTATE060", "HPGenericStudent1")]
    public void StudentVendor_Hubs_ByInput(string map, string gameState, string vendorName)
    {
        var r = Hp3InsideHubTests.StartMap(_o, map, gameState);
        var vendor = (HPGenericStudent)r.w.FindActor(vendorName);
        Assert.True(vendor is { bIsVendor: true, bHidden: false }, $"{vendorName} is a vendor in {map} {gameState}");
        DeclineThenBuy(r, vendor);
    }

    /// <summary>The cards found in the wizard card bonus room (HP3_BeanBonus: its five placed cards).</summary>
    static readonly string[] BonusRoomCards = { "WC_GodricGryffindor", "WC_HelgaHufflepuff", "WC_RowenaRavenclaw", "WC_SalazarSlytherin", "WC_Dumbledore" };

    /// <summary>
    /// H3.28: the final wizard card by input — the shop at GState010 by input (Hub010); VI_FinalWizardCard0 (WC_HarryPotter)
    /// hangs over a metal box behind the west counter: reached by input round the tables (the north aisle, the west aisle,
    /// west between the crates at y ≈ −2360; H3.27 took this corner for unreachable). Bumped first with too few cards:
    /// CardNotYetAvailable (Fred's ShopTalk_110). Then (**staging, labelled:** every card but the final one and the bonus
    /// room's five marked owned — IsFinalCardAvailable wants all but six) bumped again: GivingFinalCard → GotCardEvent
    /// WCBonusRoom_Trig_Disp, Purchased → WizardCardFound(WC_HarryPotter); the dispatcher's 3 s later WCBonusRoom_Trig
    /// (ChangeLevelTrigger14) → travel to HP3_BeanBonus.
    /// </summary>
    [SkippableFact]
    public void Shop_FinalCard_ByInput()
    {
        var r = Hp3InsideHubTests.Start010(_o);
        Hp3InsideHubTests.RouteToTheShop(r);
        var wcm = Hp3Game.WizardCardManagerOf(r.w);
        var final = r.w.AllActors<VI_FinalWizardCard>().Single();
        Assert.Equal(typeof(WC_HarryPotter), final.WizardCardClass);
        Assert.False(wcm.IsFinalCardAvailable());
        BumpItem(r, final, "the final card (not yet)", () => final.IsInState("CardNotYetAvailable"));
        Assert.Contains(CutLog.Lines(r.w), l => l.Contains("CardNotYetAvailable"));
        r.Idle(60 * 30, () => !final.IsInState("CardNotYetAvailable"));
        _o.WriteLine($"not yet: {r.Where}; final {final.GetStateName()}; cards {Cards(r)}");
        Assert.False(final.IsInState("CardNotYetAvailable"));
        r.WalkUntil(60 * 10, "back off from the final card", () => Dist2D(r.Hero.Location, final.Location) > 260f, Hp3Autopilot.P(-450f, -2360f, 20f));

        // Staging (see the summary).
        foreach (var c in wcm.Cards.ToList())
            if (c.CardClass != null && c.CardClass != typeof(WC_HarryPotter) && !BonusRoomCards.Contains(c.CardClass.Name)) wcm.MarkWizardCardAsOwned(c.CardClass);
        _o.WriteLine($"staged: cards {Cards(r)}/{wcm.Cards.Count}; available {wcm.IsFinalCardAvailable()}");
        Assert.True(wcm.IsFinalCardAvailable());
        r.Idle(90);   // the 1 s Timer: the card's own skin shows
        Assert.True(final.bShowCardSkin);
        int found = Cards(r);
        r.WalkUntil(60 * 20, "bump the final card", () => wcm.HasWizardCardBeenFound(typeof(WC_HarryPotter)),
            Hp3Autopilot.P(-450f, -2360f, 16f), Hp3Autopilot.P(-700f, -2360f, 12f), Hp3Autopilot.P(final.Location.X, final.Location.Y, 4f));
        Assert.True(wcm.HasWizardCardBeenFound(typeof(WC_HarryPotter)), $"WC_HarryPotter: {r.Where}");
        Assert.Equal(found + 1, Cards(r));
        r.Idle(60 * 6, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"final card: {r.Where}; final {(final.bDeleteMe ? "gone" : final.GetStateName().ToString())}; travel {Hp3Game.PendingTravel(r.w)}");
        Assert.StartsWith("HP3_BeanBonus", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// H3.28: the wizard card bonus room (HP3_BeanBonus, where the final card's WCBonusRoom_Trig travels) entered from the
    /// Inside Hub: the start (PlayerStart0's Cut_9230BeanRoomFinal_Enter), its five cards (the four founders and Dumbledore:
    /// two on the floor in the far corners, three stacked over the floor plate in the middle), then all five by input: the
    /// floor cards — Hufflepuff's in the west corner and Ravenclaw's in the south-east corner — walked to (grid routes);
    /// the stacked three by the Spongify pads whose flights cross the middle: the big pad (SpongifyPad2 → spongybig2, over
    /// the floor plate to the south pad) through Slytherin's (z −64), the south floor pad on the cross (SpongifyPad7 →
    /// spongyupcross1, up to the north-east ledge) through Gryffindor's (226), and that ledge's pad (SpongifyPad6 →
    /// spongycross2, across to the south-west ledge) through Dumbledore's (486). Each pad cast at (Spongify) first.
    /// </summary>
    [SkippableFact]
    public void BonusRoom_AllFiveCards_ByInput()
    {
        var r = Hp3InsideHubTests.StartMap(_o, "HP3_BeanBonus", "GSTATE010", from: "HP3_InsideHub");
        var wcm = Hp3Game.WizardCardManagerOf(r.w);
        _o.WriteLine($"bonus room: {r.Where}; scenes {string.Join(", ", r.Scenes)}; log {string.Join(" / ", CutLog.Lines(r.w).Where(l => l.Contains("9230")).Take(4))}");
        foreach (var c in r.w.AllActors<WizardCard>()) _o.WriteLine($"  {c.ObjectName} at {c.Location} hidden {c.bHidden} coll {c.bCollideActors} st {c.GetStateName()}");
        foreach (var name in new[] { "WC_HelgaHufflepuff0", "WC_RowenaRavenclaw0" })
        {
            var card = r.w.FindActor(name);
            var type = card.GetType();
            var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(card.Location.X, card.Location.Y, 0f), 16f, 40f, 400000);
            Assert.True(route != null, $"route to {name}: {Hp3GridRoute.LastFailure}");
            r.WalkUntil(60 * 40, $"pick up {name}", () => wcm.HasWizardCardBeenFound(type), route.Select(p => Hp3Autopilot.P(p.X, p.Y, 16f)).ToArray());
            r.Idle(30);
            _o.WriteLine($"{name}: found {wcm.HasWizardCardBeenFound(type)}; {r.Where} health {r.Hero?.Health}; cards {Cards(r)}");
            Assert.True(wcm.HasWizardCardBeenFound(type), name);
        }
        foreach (var (p, card) in (Environment.GetEnvironmentVariable("DEV_BIGPADS") ?? "SpongifyPad2 SpongifyPad7 SpongifyPad6").Split(' ')
            .Zip(new[] { "WC_SalazarSlytherin", "WC_GodricGryffindor", "WC_Dumbledore" }))
        {
            Hp3GlaciusTests.Bounce(r, p);
            r.Idle(30);
            _o.WriteLine($"after {p}: {r.Where}; cards {string.Join(", ", BonusRoomCards.Where(c => wcm.HasWizardCardBeenFound(Type.GetType($"HP.Game.HP3.HGame.{c}, HP.Game.HP3", true))))}");
            Assert.True(wcm.HasWizardCardBeenFound(Type.GetType($"HP.Game.HP3.HGame.{card}, HP.Game.HP3", true)), $"{card} on {p}'s flight");
        }
        Assert.Equal(5, Cards(r));
    }

    /// <summary>Dev (HP_PROBE=1): the shop at GState010 for the final card — the DevLook views (DEV_FSCAN, DEV_PROFILE, …),
    /// the final card's cylinder, then DEV_FINALWP "x y [j]; …" waypoints walked by input (j: jump there).</summary>
    [SkippableFact]
    public void Shop_FinalCardProbe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.Start010(_o);
        Hp3InsideHubTests.RouteToTheShop(r);
        var final = r.w.AllActors<VI_FinalWizardCard>().Single();
        _o.WriteLine($"final {final.ObjectName} at {final.Location} r {final.CollisionRadius} h {final.CollisionHeight} coll {final.bCollideActors}/{final.bBlockActors}/{final.bBlockPlayers} hid {final.bHidden}; hero {r.Where} r {r.Hero.CollisionRadius} h {r.Hero.CollisionHeight}");
        foreach (var a in r.w.Actors.Where(a => a != null && !a.bDeleteMe && a.Location.X < -400f && a.Location.X > -1100f && a.Location.Y > -2800f && a.Location.Y < -1900f && a.bCollideActors))
            _o.WriteLine($"  {a.GetType().Name} {a.ObjectName} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight} block {a.bBlockActors}/{a.bBlockPlayers} mesh {a.StaticMesh}");
        Hp3ExamTests.DevLook(r);
        if (Environment.GetEnvironmentVariable("DEV_FINALWP") is string wps)
        {
            var wp = wps.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim().Split(' ')).Select(v => Hp3Autopilot.P(float.Parse(v[0]), float.Parse(v[1]), 12f, jump: v.Length > 2)).ToArray();
            var ap = new Hp3Autopilot(r.w, new[] { Hp3Autopilot.P(Inside.X, Inside.Y, 40f) }.Concat(wp).ToArray()) { StuckTicks = 240 };
            for (int i = 0; i < 60 * 30 && !ap.Done && !ap.Stuck && Hp3Game.VendorPage(r.w) == null; i++)
            {
                var din = new DeviceInput[1];
                ap.Think(r.controller, ref din[0]);
                r.Step(din);
                if (i % 20 == 0) _o.WriteLine($"   t{i} {r.Where}");
            }
            _o.WriteLine($"walked: {r.Where}; final {final.GetStateName()}; page {Hp3Game.VendorPage(r.w) != null}; log {string.Join(" / ", CutLog.Lines(r.w).TakeLast(4))}");
        }
    }

    /// <summary>Dev (HP_PROBE=1): the vendor students of the hubs per game state — hidden, in the game state, their state,
    /// a navigation path from the start.</summary>
    [SkippableFact]
    public void StudentVendor_HubProbe()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        foreach (var map in (Environment.GetEnvironmentVariable("DEV_MAPS") ?? "HP3_GroundsHub HP3_DungeonHUB").Split(' '))
            foreach (var gs in (Environment.GetEnvironmentVariable("DEV_STATES") ?? "GSTATE040 GSTATE060 GSTATE070 GSTATE080 GSTATE090 GSTATE100").Split(' '))
            {
                Run r;
                try { r = Hp3InsideHubTests.StartMap(_o, map, gs); }
                catch (Exception e) { _o.WriteLine($"{map} {gs}: {e.Message}"); continue; }
                var wcm = Hp3Game.WizardCardManagerOf(r.w);
                _o.WriteLine($"{map} {gs}: hero {r.Where}; vendor card {wcm?.GetAvailableVendorCard()?.Name}");
                foreach (var s in r.w.AllActors<HPGenericStudent>().Where(s => s.bIsVendor))
                {
                    var path = r.controller.Pawn == null ? null : Hp3Game.PathToward(r.controller, s);
                    _o.WriteLine($"   {s.ObjectName} at {s.Location} hidden {s.bHidden} gs {s.bInCurrentGameState} st {s.GetStateName()} dist {(s.Location - r.Hero.Location).Size():0} path {path?.Count.ToString() ?? "none"}");
                }
            }
    }
}
