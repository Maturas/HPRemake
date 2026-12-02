using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.Hog2;
using HP.Sim;
using HP.Sim.Engine;
using static HP.Sim.Tests.M41SystemsTests;

namespace HP.Sim.Tests;

/// <summary>M4.5 Devil's Snare (Lev5_Snare): the tendrils, the sausage kids, Ron and Hermione, the exit.</summary>
public partial class M45SystemsTests
{
    static World LoadSnare(out Harry h) => LoadTut3(out h, "Lev5_Snare");

    /// <summary>Lev5_Snare ticks 600 frames with the snares growing, no Snare / kid / Ron / Hermione function unported.</summary>
    [SkippableFact]
    public void SnareMapTicksWithoutUnportedSnareFunctions()
    {
        Unported.Reset();
        var w = LoadSnare(out _);
        foreach (var s in w.AllActors<DevilsSnareNew>()) s.Trigger(null, null);
        Run(w, 600);
        foreach (var kv in Unported.Calls()) _o.WriteLine($"{kv.Key} {kv.Value}");
        Assert.Empty(Unported.Calls().Where(kv => kv.Key.Contains("DevilsSnare") || kv.Key.Contains("SausageRoll") || kv.Key.Contains("DevilKid")
                                                 || kv.Key.StartsWith("HarryPotter.HERMIONE") || kv.Key.StartsWith("HarryPotter.RON")));
    }

    /// <summary>
    /// The snares idle frozen at 'grow' frame 0; triggered they grow (the first growth slow) and recede in turn; each
    /// keeps a head target (Incendio) on its tendril; triggered again they recede and freeze.
    /// </summary>
    [SkippableFact]
    public void SnaresGrowAndRecedeWhenTriggered()
    {
        var w = LoadSnare(out _);
        var snares = w.AllActors<DevilsSnareNew>().ToList();
        Assert.Equal(5, snares.Count);
        var s = snares[0];
        Assert.True(s.IsInState("stateIdle"));
        Assert.Equal(0f, s.AnimRate);
        Assert.NotNull(s._DevilsSnareHead);
        Assert.Equal(5461, s.RotateRange);   // 30° × 65536 / 360 (integer)
        foreach (var x in snares) x.Trigger(null, null);
        var states = new List<string> { s.GetStateName().Text };
        bool fast = false;
        for (int i = 0; i < 60 * 30; i++)
        {
            Run(w, 1);
            var n = s.GetStateName().Text;
            if (states[^1] != n) states.Add(n);
            fast |= snares.Any(x => x.bGrowingFast);
        }
        _o.WriteLine(string.Join(" > ", states));
        Assert.True(states.Count(x => x == "stateGrowing") >= 2);
        Assert.Contains("stateReceding", states);
        Assert.True(fast, "no snare ever grew fast");
        s.Trigger(null, null);
        Assert.False(s.bActive);
        for (int i = 0; i < 60 * 10 && !s.IsInState("stateIdle"); i++) Run(w, 1);
        Assert.True(s.IsInState("stateIdle"), s.GetStateName().Text);
    }

    /// <summary>
    /// Harry standing on a growing snare's tendril is hurt (fDamageHarryAmount 5), the snare recedes and does no damage
    /// for 1.75 s; Incendio (HandleIncendioSpell through the head target) makes a growing snare recede.
    /// </summary>
    [SkippableFact]
    public void SnareHurtsHarryAndRecedesFromIncendio()
    {
        var w = LoadSnare(out var h);
        var s = w.AllActors<DevilsSnareNew>().First();
        s.Trigger(null, null);
        float life = h.lifePotions;
        bool hurt = false;
        Assert.True(w.FarMoveActor(h, s.Location + new Vector(60f, -60f, 40f), false, false), "into the pit");
        Run(w, 30);
        for (int i = 0; i < 60 * 20 && !hurt; i++)
        {
            if (s.IsInState("stateGrowing") && s.AnimFrame > 0.5f)
            {
                var bone = s.BonePos(s.BoneNames[1]);
                bool ok = w.FarMoveActor(h, new Vector(bone.X, bone.Y, h.Location.Z), false, false);
                if (!ok) ok = w.FarMoveActor(h, new Vector(bone.X, bone.Y, h.Location.Z + 20f), false, false);
                if (ok) h.Velocity = Vector.Zero;
                if (i % 20 == 0) _o.WriteLine($"{i} snare {s.Location} frame {s.AnimFrame:0.00} bone {bone} harry {h.Location} moved {ok} dz {bone.Z - h.Location.Z:0}");
            }
            Run(w, 1);
            hurt = h.lifePotions < life;
        }
        _o.WriteLine($"life {life} → {h.lifePotions}, snare {s.GetStateName()} no-damage {s.NoDamageTimer}");
        Assert.True(hurt, "the snare never hurt Harry");
        Assert.True(s.NoDamageTimer > 1.5f);
        Assert.True(s.IsInState("stateReceding"));

        var s2 = w.AllActors<DevilsSnareNew>().Skip(1).First();
        s2.Trigger(null, null);
        Run(w, 3);
        Assert.True(s2.IsInState("stateGrowing"));
        var sounds = new List<string>();
        s2._DevilsSnareHead.HandleIncendioSpell();
        Run(w, 1, default, sounds);
        Assert.True(s2.IsInState("stateReceding"), s2.GetStateName().Text);
    }

    /// <summary>
    /// The kids: Incendio on the head target moves each from idle1 through Idle2..Idle6 (five hits; the head target is
    /// gone at Idle6); with both at Idle6 their Event (EndCutScene → Dispatcher → CutScene2) runs the exit cut scene,
    /// whose CHANGELEVEL Lev5_FlyKeys is skipped to Lev5_Chess (AD4).
    /// </summary>
    [SkippableFact]
    public void BothKidsFreedRunTheExitToChess()
    {
        var w = LoadSnare(out var h);
        M48Flows.SkipBroomFlights(w);   // the exit's FlyKeys skipped as in M4.5 (M4.8: PlayBroomFlights off)
        var kids = w.AllActors<SausageRollKidOnAStick>().ToList();
        Assert.Equal(2, kids.Count);
        Assert.Equal(1, kids.Count(k => k.bIsReferee));
        Assert.Equal(new[] { "Ron", "Hermione" }, kids.Select(k => k.HeadBoneName.Text).OrderByDescending(x => x).ToArray());
        foreach (var k in kids)
        {
            var head = k._DevilKidHead;
            Assert.NotNull(head);
            for (int i = 0; i < 5; i++) { head.HandleIncendioSpell(); Run(w, 2); }
            Assert.Equal(6, k._iCurrentIdleAnim);
            Assert.Equal("Idle6", k.AnimSequence.Text);
            Assert.True(head.bDeleteMe);
        }
        var events = new List<string>();
        for (int i = 0; i < 60 * 120 && Hp1LevelFlow.PendingTravel(w) == null; i++)
        {
            Run(w, 1);
            events.AddRange(Customs(w));
        }
        Assert.All(kids, k => Assert.False(k.bActive));
        _o.WriteLine(string.Join(" | ", events.Where(e => e.StartsWith("ChangeLevel") || e.StartsWith("BroomSkip"))));
        Assert.Contains(events, e => e.StartsWith("BroomSkip:Lev5_FlyKeys"));
        Assert.Equal("Lev5_Chess", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Ron and Hermione (auto patrol, no station set) start running after 5 s, as in the m4_0 smoke trace.</summary>
    [SkippableFact]
    public void RonAndHermioneRunAfterFiveSeconds()
    {
        var w = LoadSnare(out _);
        var her = w.AllActors<HERMIONE>().Single();
        var ron = w.AllActors<RON>().Single();
        var h0 = her.Location; var r0 = ron.Location;
        Run(w, 280);
        Assert.True((her.Location - h0).Size() < 5f);
        Run(w, 320);
        _o.WriteLine($"Hermione {h0} → {her.Location} {her.AnimSequence}; Ron {r0} → {ron.Location}");
        Assert.Equal("run", her.AnimSequence.Text, ignoreCase: true);
        Assert.True((her.Location - h0).Size() > 50f);
        Assert.True((ron.Location - r0).Size() > 50f);
    }
}
