using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.Hub4;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>M4.5 potion puzzle (Lev5_Final): the controller's shuffle rounds and the bottles.</summary>
public partial class M45SystemsTests
{
    static World LoadFinal(out Harry h) => LoadTut3(out h, "Lev5_Final");

    static void Flip(World w, Actor target)
    {
        var s = (baseSpell)target.Spawn(typeof(spellFlip), null, default, target.Location + new Vector(0, 0, 200f));
        Assert.NotNull(s);
        ((baseChar)target).TakeSpellEffect(s);
        s.Destroy();
    }

    /// <summary>
    /// The controller finds its six bottles in their places; a round: the start event and flash (dummies turn blue),
    /// 5 s, then 8 swaps 0.75 s apart with shuffle sounds; afterwards level 2, the bottles stand on the six places as the
    /// controller's Position1..6 say (the magic one included) and collide again; the puzzle is a solo section.
    /// </summary>
    [SkippableFact]
    public void PotionShuffleRoundMovesTheBottlesAsTracked()
    {
        var w = LoadFinal(out var h);
        var c = w.AllActors<PotionPuzzleControler>().Single();
        Assert.Equal(1, c.nComplexityLevel);
        Assert.NotNull(c.RealBottle);
        Assert.All(new DummyPotionBottle[] { c.DummyBottle0, c.DummyBottle1, c.DummyBottle2, c.DummyBottle3, c.DummyBottle4 }, Assert.NotNull);
        var sounds = new List<string>();
        var events = new List<string>();
        c.Trigger(null, null);
        Run(w, 1, default, sounds);
        Assert.True(c.IsInState("BeginShuffle"));
        Assert.Equal(PotionPuzzleControler.SoloPotion, w.Level.SoloSection);
        for (int i = 0; i < 60 * 30 && !c.IsInState("idle"); i++) Run(w, 1, default, sounds);
        for (int i = 0; i < 120; i++) Run(w, 1, default, sounds);
        Assert.Equal(2, c.nComplexityLevel);
        Assert.Equal(8, sounds.Count(s => s.StartsWith("HPSounds.Hub5_sfx.potion_shuffle")));
        Assert.Contains("HPSounds.Hub5_sfx.potion_start1", sounds);
        Assert.Equal("HProps.PotionBottleBlueMesh", c.DummyBottle0.Mesh.Path);
        var pos = new[] { c.Position1Bottle, c.Position2Bottle, c.Position3Bottle, c.Position4Bottle, c.Position5Bottle, c.Position6Bottle };
        Assert.Equal(6, pos.Distinct().Count());
        for (int i = 0; i < 6; i++)
        {
            var d = c.BottleLocation[i] - pos[i].Location; d.Z = 0f;
            _o.WriteLine($"place {i}: {pos[i].ObjectName} off {d.Size():0.0}");
            Assert.True(d.Size() < 20f, $"place {i} {pos[i].ObjectName} is {d.Size():0} away");
        }
        Assert.True(c.RealBottle.bCollideActors && c.RealBottle.bProjTarget);
    }

    /// <summary>
    /// Flipendo on the magic bottle starts the next round; at level 6 it wins (PotionWin, level 7, the solo section
    /// ends); Flipendo on a dummy loses (PotionLose) and ends the section; before the first round nothing happens.
    /// </summary>
    [SkippableFact]
    public void PotionBottlesWinAndLose()
    {
        var w = LoadFinal(out _);
        var c = w.AllActors<PotionPuzzleControler>().Single();
        Flip(w, c.RealBottle);
        Assert.True(c.IsInState("idle"));
        c.nComplexityLevel = 2;
        Flip(w, c.RealBottle);
        Run(w, 1);
        Assert.True(c.IsInState("BeginShuffle"));
        c.GotoState("idle");
        c.nComplexityLevel = 6;
        w.BeginSoloSection(PotionPuzzleControler.SoloPotion);
        var events = new List<string>();
        Flip(w, c.RealBottle);
        Assert.Equal(7, c.nComplexityLevel);
        Assert.True(c.RealBottle.IsInState("DrinkingPotion"));
        Assert.True(w.Level.SoloSection.IsNone);

        var w2 = LoadFinal(out _);
        var c2 = w2.AllActors<PotionPuzzleControler>().Single();
        c2.nComplexityLevel = 3;
        w2.BeginSoloSection(PotionPuzzleControler.SoloPotion);
        var lose = (CutScene)w2.FindActor("CutScene10");
        Flip(w2, c2.DummyBottle2);
        Assert.True(c2.DummyBottle2.IsInState("DrinkingPotion"));
        Assert.True(lose.bPlaying || w2.AllActors<CutScene>().Any(x => x.Tag == "PotionLose" && x.bPlaying), "PotionLose cut scene not started");
        Assert.True(w2.Level.SoloSection.IsNone);
    }
}
