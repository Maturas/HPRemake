using System.Diagnostics;
using System.Text;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Game.HP1.HProps;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>Lead requests after the Unity tour (M3 finish): bean player search cost, co-op students.</summary>
public class M3CoopFinishTests
{
    readonly ITestOutputHelper _o;
    public M3CoopFinishTests(ITestOutputHelper o) { _o = o; }

    /// <summary>The bean's search before the M3 finish: every baseHarry of the actor list (AllActors) each call.</summary>
    static baseHarry ReferenceNearest(Jellybean b, float r)
    {
        static bool IsPlayerHarry(Actor a) => a is baseHarry h && h.bIsPlayer && h.PlayerIndex >= 0;
        baseHarry best = null;
        float bd = 0f;
        if (b.PlayerHarry != null && (b.Location - b.PlayerHarry.Location).Size() < r) { best = b.PlayerHarry; bd = (b.Location - b.PlayerHarry.Location).Size(); }
        foreach (var h in b.AllActors<baseHarry>())
        {
            if (h == b.PlayerHarry || !IsPlayerHarry(h)) continue;
            float d = (b.Location - h.Location).Size();
            if (d < r && (best == null || d < bd)) { best = h; bd = d; }
        }
        return best;
    }

    /// <summary>
    /// Jellybean.NearestPlayerWithin (per-tick cached player Harry list) gives the same Harry as the old full scan for
    /// every bean on every tick, with three players walking through the bean corridor of Lev_Tut1 (beans trace route);
    /// the beans are collected on the same ticks either way.
    /// </summary>
    [SkippableFact]
    public void BeanPlayerSearchIsUnchangedAndCheaper()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        host.AddPlayer(1);
        host.AddPlayer(2);
        var players = new[] { (Harry)host.PawnOf(0), (Harry)host.PawnOf(1), (Harry)host.PawnOf(2) };
        // The beans trace's run: x = 3135 on the 476.5 floor, -Y; the co-op Harrys 30 / 60 units behind and beside.
        for (int i = 0; i < 3; i++)
            MagicHarness.Place(w, players[i], new Vector(3135f + (i == 2 ? 25f : 0f), -4540f + 40f * i, 520f), -16384);
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, MagicHarness.Dt);
        int checks = 0, hits = 0;
        var beans = w.AllActors<Jellybean>().ToList();
        long tNew = 0, tOld = 0;
        var sw = new Stopwatch();
        for (int t = 0; t < 400; t++)
        {
            for (int s = 0; s < 3; s++) w.SetInput(s, fwd);
            w.Tick(MagicHarness.Dt);
            foreach (var b in beans)
            {
                if (b.bDeleteMe) continue;
                sw.Restart(); var a = b.NearestPlayerWithin(60f); tNew += sw.ElapsedTicks;
                sw.Restart(); var r = ReferenceNearest(b, 60f); tOld += sw.ElapsedTicks;
                Assert.Same(r, a);
                checks++;
                if (a != null) hits++;
            }
        }
        _o.WriteLine($"{checks} bean checks, {hits} with a Harry in range; time new {tNew * 1000.0 / Stopwatch.Frequency:F2} ms, old {tOld * 1000.0 / Stopwatch.Frequency:F2} ms; beans collected {beans.Count(b => b.bDeleteMe)}");
        Assert.True(hits > 0);
        Assert.True(tNew < tOld);
    }

    /// <summary>
    /// The intro's students with 1 and with 3 players: every student's AnimSequence exists on its mesh and its frame stays
    /// within 0..1 on every tick, except the original's own None at patrol-point pauses (the Unity tour saw a student on
    /// the stairs in an odd pose with 3 players: that is a pausing student — AnimSequence None, also in the original —
    /// drawn in the reference pose; extra players only change which student pauses where, through the RNG).
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void IntroStudentsAlwaysPlayAnAnimationOfTheirMesh(int players)
    {
        var w = HarryReplay.LoadTut1(out var h, out _);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        host.AddPlayer(0);
        for (int s = 1; s < players; s++) host.AddPlayer(s);
        var bad = new List<string>();
        var seen = new HashSet<string>();
        var sb = new StringBuilder();
        for (int t = 1; t <= 1500; t++)
        {
            for (int s = 0; s < players; s++) w.SetInput(s, InputFrame.Empty);
            w.Tick(1f / 60f);
            foreach (var a in w.Actors)
            {
                if (!(a is baseChar c) || !a.ObjectName.Text.StartsWith("gen_", StringComparison.OrdinalIgnoreCase) || a.bDeleteMe) continue;
                if (seen.Add(a.ObjectName.Text)) sb.AppendLine($"{t} {a.ObjectName} {a.GetType().Name} {a.Mesh} at {a.Location} state {a.GetStateName()} anim {a.AnimSequence}");
                bool known = !a.AnimSequence.IsNone && w.Anims != null && w.Anims.TryGetSequence(a.Mesh, a.AnimSequence, out _);
                // As in the original: the placed students show Pawn's default 'Fighter' on the load frame (intro@1), and
                // a student pausing at a patrol point (statePatrolPointPause) has AnimSequence None (intro@10..: the
                // trace's gen_fem_4) — the presentation must keep its last pose then.
                if (t == 1 && a.AnimSequence == "Fighter") known = true;
                if (a.AnimSequence.IsNone && a.IsInState("statePatrolPointPause")) known = true;
                if (!known || a.AnimFrame < -0.01f || a.AnimFrame > 1.01f)
                    if (bad.Count < 20) bad.Add($"{t} {a.ObjectName} {a.GetType().Name} {a.GetStateName()} anim {a.AnimSequence} frame {a.AnimFrame} rate {a.AnimRate} tween {a.TweenRate} at {a.Location}");
            }
        }
        _o.WriteLine(sb.ToString());
        foreach (var b in bad) _o.WriteLine("BAD " + b);
        Assert.Empty(bad);
    }
}
