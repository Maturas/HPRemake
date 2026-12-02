using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.4 (hp3dev4): the Hogwarts Express gaps closed after part 6 — the chest (kwGame.KWGenericSpawner: hit by
/// Alohomora it opens and tosses 4–6 beans), the flying books' flight and attacks (HGame.Poxie statePause/stateMove/
/// stateAttack, HGame.Pebble), the heroes' wands in hand (Inventory.AttachToPawn → AttachToBone), and the spell effect
/// actors (baseSpell charge/fly emitters, AllSpells fades). Skips without HP3\.
/// </summary>
public class Hp3ExpressGapsTests
{
    readonly ITestOutputHelper _o;
    public Hp3ExpressGapsTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Hp3Chest_OpensAndTossesBeans()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var chest = w.Actors.OfType<Hpgenericspawner>().FirstOrDefault(a => a.vulnerableToClass != null && a.GoodieToSpawn[0] != null);
        Skip.If(chest == null, "no chest in the map");
        int beans0 = w.Actors.Count(a => a is Jellybean && !a.bDeleteMe);
        Assert.NotNull(chest.vulnerableToClass);
        chest.GotoState("stateHitBySpell");   // what baseSpell.ProcessTouch does for a spawner hit by its spell
        for (int t = 0; t < 240; t++) host.Step(host.Tick, null);
        int beans1 = w.Actors.Count(a => a is Jellybean && !a.bDeleteMe);
        _o.WriteLine($"chest {chest.ObjectName} lives {chest.Lives} state {chest.GetStateName()} beans {beans0}→{beans1}");
        Assert.InRange(beans1 - beans0, System.Math.Max(1, chest.Limits.Min), System.Math.Max(chest.Limits.Min, chest.Limits.Max));
        Assert.Equal(0, chest.Lives);
        Assert.Null(chest.vulnerableToClass);
    }

    [SkippableFact]
    public void Hp3FlyingBooks_FlyAndThrow()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var books = w.Actors.OfType<FlyingBook>().ToList();
        Skip.If(books.Count == 0, "no FlyingBook");
        var harry = w.Level.PlayerHeroActor;
        var book = books[0];
        // Put harry near the book and activate it the way PoxieManager does (Trigger → GoActive).
        Hp3GameplayTests.Place(w, book.Location + new Vector(-200f, 0f, -40f), 0);
        book.Trigger(null, null);                       // GoActive (fly out)
        for (int t = 0; t < 180; t++) host.Step(host.Tick, null);
        if (book.IsInState("stateWaitToAttack")) book.Trigger(null, null);   // the manager starts the wave (stateWaitToAttack: Delay)
        var start = book.Location;
        bool moved = false, paused = false, attacked = false, pebble = false;
        float maxDist = 0f;
        for (int t = 0; t < 60 * 20; t++)
        {
            host.Step(host.Tick, null);
            if (book.bDeleteMe) break;
            if (book.IsInState("stateMove")) moved = true;
            if (book.IsInState("statePause")) paused = true;
            if (book.IsInState("stateAttack")) attacked = true;
            if (w.Actors.Any(a => a is Pebble && !a.bDeleteMe)) pebble = true;
            maxDist = System.Math.Max(maxDist, (book.Location - start).Size());
        }
        _o.WriteLine($"book {book.ObjectName}: moved {moved} paused {paused} attacked {attacked} pebble {pebble} maxDist {maxDist:0} state {book.GetStateName()}");
        Assert.True(moved && paused, "the book flies between pauses");
        Assert.True(attacked && pebble, "the book throws");
        Assert.True(maxDist > 20f, "the book moved");
    }

    [SkippableFact]
    public void Hp3Heroes_HoldTheirWands()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        foreach (var hero in w.Actors.OfType<HPHeroPawn>())
        {
            Assert.NotNull(hero.Wand);
            var att = hero.Wand.ThirdPersonActor;
            Assert.NotNull(att);
            Assert.IsType<AttachmentWand>(att);
            Assert.Equal("body_rhand", att.AttachmentBone.Text);
            Assert.Same(hero, att.Base);
            _o.WriteLine($"{hero.ObjectName}: wand {hero.Wand.GetType().Name} attachment {att.Mesh.Path} at {att.AttachmentBone} rel {att.RelativeLocation} hidden {att.bHidden}");
        }
    }

    [SkippableFact]
    public void Hp3Spell_SpawnsAndFadesItsEffects()
    {
        var w = Hp3GameplayTests.LoadNoCut("HP3_Adv1Express", out var host);
        var harry = (HPCharacter)w.Level.PlayerHeroActor;
        var wand = harry.EnsureWand();
        // A charged spell on the wand (StateCharge spawns the charge effect, which fades in).
        var spell = wand.Spawn(typeof(AlohomoraSpell), wand, default, harry.Location) as baseSpell;
        Assert.NotNull(spell);
        spell.InitSpell(harry, null, Vector.Zero, 0f, wand);
        host.Step(host.Tick, null);
        Assert.NotNull(spell.fxChargeParticleEffect);
        var charge = spell.fxChargeParticleEffect;
        for (int t = 0; t < 30; t++) host.Step(host.Tick, null);
        // AllSpells.stateFadeIn leaves the last step's opacity (it does not set 1 at the end), as the original.
        Assert.InRange(charge.FxOpacity, 0.8f, 1f);
        Assert.False(charge.IsInState("stateFadeIn"));
        spell.Launch();
        host.Step(host.Tick, null);
        Assert.NotNull(spell.fxFlyParticleEffect);
        var fly = spell.fxFlyParticleEffect;
        spell.Destroy();
        for (int t = 0; t < 30; t++) host.Step(host.Tick, null);
        _o.WriteLine($"charge {charge.GetType().Name} del {charge.bDeleteMe} state {charge.GetStateName()} op {charge.FxOpacity:0.00}; fly {fly.GetType().Name} del {fly.bDeleteMe} state {fly.GetStateName()} op {fly.FxOpacity:0.00} t {fly.fTimeSoFar:0.00}/{fly.fTimeToFade:0.00}");
        foreach (var a in w.Actors.OfType<KWGenericSpawner>()) _o.WriteLine($"spawner {a.GetType().Name} {a.ObjectName} lives {a.Lives} vuln {a.vulnerableToClass?.Name} goodie {a.GoodieToSpawn[0]?.Name}");
        Assert.True(charge.bDeleteMe && fly.bDeleteMe, "both effects faded out and went");
    }
}
