using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.3 part 5: HP3_Adv1Express gameplay systems — ledge mounting (HP3 APawn::Mount + KWPawn Mounting/MountFinish),
/// pickups (Jellybean → JellybeanCollection on the inventory carrier), the save book, the chocolate frog.
/// Loads without cut scenes (engine from tick 0) unless a test needs one. Skips without HP3\.
/// </summary>
public class Hp3GameplayTests
{
    readonly ITestOutputHelper _o;
    public Hp3GameplayTests(ITestOutputHelper o) { _o = o; }

    internal static World LoadNoCut(string map, out SimHost host)
    {
        HP.Game.HP3.Unported.Reset();
        var w = Hp3Classes.LoadLevel(TestData.RequireHP3(), Hp3ScaffoldTests.Registry(), map, cutScenes: false);
        w.BeginPlay();
        host = HP.Coverage.MapSmoke.Host(w, Unreal.Formats.Core.GameId.HP3);
        Assert.True(host.AddPlayer(0));
        for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
        return w;
    }

    internal static void Place(World w, Vector at, int yaw)
    {
        var harry = w.Level.PlayerHeroActor;
        var hc = Hp3Game.GetHeroController(w);
        Assert.True(harry.SetLocation(at), $"harry placed at {at}");
        var r = new Rotator(0, yaw, 0);
        harry.SetRotation(r);
        hc.SetRotation(r);
    }

    /// <summary>
    /// 0030 climb tutorial: harry runs at the 64-unit crate stack inside MountVolume1 (the level is the mount base, so a
    /// touching MountVolume is required); APawn::Mount finds the ledge, KWPawn.Mount → Mounting picks climb64 (rise
    /// 48..80), MountFinish moves him by the helper's root motion and onto the top; he ends in StateIdle, walking, ≈ 64 up.
    /// </summary>
    [SkippableFact]
    public void Hp3Mount_ClimbsTheCrateStack()
    {
        var w = LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (KWPawn)w.Level.PlayerHeroActor;
        Place(w, new Vector(-416f, 0f, -55f), -16384);
        float z0 = harry.Location.Z;
        bool sawMounting = false, sawFinish = false;
        string anim = null;
        for (int t = 0; t < 240; t++)
        {
            host.Step(host.Tick, new[] { new DeviceInput { aForward = t < 90 ? 1f : 0f } });
            if (harry.IsInState("Mounting")) sawMounting = true;
            if (harry.IsInState("MountFinish")) { sawFinish = true; anim ??= harry.AnimSequence.Text; }
        }
        _o.WriteLine($"rise {harry.Location.Z - z0:0.0}, anim {anim}, state {harry.GetStateName()}, phys {harry.Physics}, at {harry.Location}");
        Assert.True(sawMounting && sawFinish, "Mounting → MountFinish");
        Assert.Equal("climb64NoTrans", anim);
        Assert.Equal("StateIdle", harry.GetStateName().ToString());
        Assert.Equal(EPhysics.PHYS_Walking, harry.Physics);
        Assert.InRange(harry.Location.Z - z0, 60f, 68f);
    }

    /// <summary>A plain wall does not mount (no MountVolume, the level is the base): harry stays down.</summary>
    [SkippableFact]
    public void Hp3Mount_NotWithoutMountVolume()
    {
        var w = LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (KWPawn)w.Level.PlayerHeroActor;
        Place(w, new Vector(-520f, -112f, -55f), 0);
        float z0 = harry.Location.Z;
        for (int t = 0; t < 120; t++) host.Step(host.Tick, new[] { new DeviceInput { aForward = 1f } });
        Assert.False(harry.IsMounting());
        Assert.InRange(harry.Location.Z - z0, -2f, 2f);
    }

    /// <summary>
    /// 0050 beans: the placed Jellybeans bounce into place (BounceIntoPlace → Landed → Pickup); harry walking through
    /// one picks it up (Pickup.Touch → SpawnCopy JellybeanCollection → KWPawn.AddInventory on the inventory carrier
    /// harry, count 1 → 2 …) and the bean is destroyed.
    /// </summary>
    [SkippableFact]
    public void Hp3Jellybeans_ArePickedUpAndCounted()
    {
        var w = LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (KWPawn)w.Level.PlayerHeroActor;
        Assert.Same(harry, w.Level.InventoryCarrierPawn);
        var beans = w.AllActors<Jellybean>().ToList();
        Assert.NotEmpty(beans);
        for (int i = 0; i < 180; i++) host.Step(host.Tick, null);
        foreach (var b in beans.Take(3)) _o.WriteLine($"{b.ObjectName} state {b.GetStateName()} phys {b.Physics} at {b.Location}");
        Assert.All(beans, b => Assert.Equal("Pickup", b.GetStateName().ToString()));
        int picked = 0;
        foreach (var b in beans.Where(b => b.Location.X > 300 && b.Location.X < 500))
        {
            Assert.True(harry.SetLocation(b.Location + new Vector(0f, 0f, 20f)) || Hp3Game.FancySetLocation(harry, b.Location));
            for (int i = 0; i < 10; i++) host.Step(host.Tick, null);
            if (b.bDeleteMe) picked++;
        }
        int count = harry.GetInventoryCount("Jellybean");
        _o.WriteLine($"picked {picked}, count {count}");
        Assert.True(picked >= 3, "beans picked up");
        Assert.Equal(picked, count);
    }

    /// <summary>0090 save book: touching it heals the party up to 35 % and asks to save ("save requested"; HP3 save
    /// games are not ported), then the book (bSaveOnce) is gone.</summary>
    [SkippableFact]
    public void Hp3SaveBook_TouchSavesOnce()
    {
        var w = LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (KWPawn)w.Level.PlayerHeroActor;
        var book = w.AllActors<SaveBook>().Single();
        harry.Health = 10;
        Assert.True(Hp3Game.FancySetLocation(harry, book.Location));
        for (int i = 0; i < 60; i++) host.Step(host.Tick, null);
        _o.WriteLine($"health {harry.Health}/{harry.MaxHealth}, book deleted {book.bDeleteMe}; harry {harry.Location} book {book.Location} col {book.bCollideActors} active {book.bActive} touching {string.Join(",", harry.Touching.Where(t => t != null).Select(t => t.ObjectName))} hero {w.Level.PlayerHeroActor?.ObjectName}");
        foreach (var kv in HP.Game.HP3.Unported.Calls()) if (kv.Key.Contains("Save")) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.Contains(CutLog.Lines(w), l => l.StartsWith("save requested by SaveBook"));
        Assert.True(book.bDeleteMe);
        Assert.True(harry.Health >= harry.MaxHealth * 0.35f - 1f);
    }
}
