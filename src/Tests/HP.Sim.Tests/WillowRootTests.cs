using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Owner bug (willowfix, 2026-11-14): the Whomping Willow's roots in Adv1Willow never moved (hgame.WhompingWillow and
/// hgame.WhompWRController were generated stubs, their state code not generated at all), so the root collision boxes
/// (BlockPlayerRoot&lt;N&gt;_&lt;1..3&gt;) blocked the way for good. No H2.3 golden comes within 500 uu of the roots; these tests
/// check the port against the original script (work/hp2/script/disasm_hgame/WhompWRController.txt) and the map's timing
/// table (WhompingWillow1.Root1Timing[0] = up rate 1, up time 1 s, down rate 0.5, on the ground 1 s).
/// </summary>
public class WillowRootTests
{
    readonly ITestOutputHelper _o;
    public WillowRootTests(ITestOutputHelper o) { _o = o; }

    const int T = 2141;   // player control from 2130 (willow_arrival)

    sealed class Result
    {
        public int Wake = -1, Unblock = -1, Reblock = -1, Crossed = -1, Hits;
        public readonly List<string> Seqs = new List<string>();
        public harry Harry;
    }

    /// <summary>
    /// Harry and his camera are turned east (+X: across Root1, which runs north from the trunk) 200 uu west of Root1's
    /// middle box (inside the 500 uu wake-up radius); from T+10 he runs forward (the device input of a held Up key).
    /// <paramref name="disable"/>: the willow is triggered first (hgame.WhompingWillow.Trigger: every root disabled).
    /// </summary>
    Result Run(bool disable)
    {
        var res = new Result();
        WhompWRController root1 = null;
        GenericColObj box = null;
        string lastSeq = null;
        int lastHealth = -1;
        var r = H23WillowTests.Willow(T + 600,
            before: new Dictionary<int, Action<H22FlowTests.Run>>
            {
                [T] = run =>
                {
                    var h0 = (harry)run.Host.PawnOf(0);
                    var b = run.World.AllActors<GenericColObj>(new Name("BlockPlayerRoot1_2")).First();
                    H23WillowTests.Teleport(h0, b.Location.X - 200f, b.Location.Y, -455f, 0);
                    h0.Cam.InitRotation(new Rotator(0, 0, 0));
                    if (disable) run.World.AllActors<WhompingWillow>().First().Trigger(h0, h0);
                },
            },
            input: f => f > T + 10 ? new List<DeviceInput> { new DeviceInput { aForward = 1f } } : null,
            each: (run, f) =>
            {
                if (f < T) return;
                var h = (harry)run.Host.PawnOf(0);
                root1 ??= run.World.AllActors<WhompWRController>().First(c => c.WhichRoot == 1 && c.Owner.ObjectName.Text == "WhompingWillow1");
                box ??= root1.ColObj[1];
                if (res.Wake < 0 && root1.IsInState("ThrashingAndSmashing")) res.Wake = f;
                string s = root1.AnimSequence.IsNone ? "None" : root1.AnimSequence.Text;
                if (s != lastSeq) { res.Seqs.Add(s + "@" + f); lastSeq = s; }
                if (res.Unblock < 0 && !box.bBlockPlayers) res.Unblock = f;
                if (res.Unblock > 0 && res.Reblock < 0 && box.bBlockPlayers) res.Reblock = f;
                if (res.Crossed < 0 && h.Location.X > box.Location.X + 60f) res.Crossed = f;
                int hp = h.GetHealthCount();
                if (lastHealth >= 0 && hp < lastHealth) res.Hits++;
                lastHealth = hp;
            });
        res.Harry = (harry)r.Host.PawnOf(0);
        _o.WriteLine($"wake {res.Wake}, box unblocked {res.Unblock}, reblocked {res.Reblock}, Harry across {res.Crossed} (at {res.Harry.Location}), hits {res.Hits}");
        _o.WriteLine("Root1 sequences: " + string.Join(" ", res.Seqs.Take(12)));
        return res;
    }

    /// <summary>
    /// Root1's channel wakes on its next 0.5 s poll, cycles Root1UP (0.5 s) → Root1Loop (1 s) → Root1Down → 1 s on the
    /// ground; its boxes stop blocking players early in the Up animation and block again late in the Down one; Harry runs
    /// across under the raised root. No WhompingWillow / WhompWRController function is left unported.
    /// </summary>
    [SkippableFact]
    public void RootsThrashAndLetHarryAcross()
    {
        Unported.Reset();
        var res = Run(disable: false);
        Assert.InRange(res.Wake, T, T + 31);                 // stateIdle polls every 0.5 s (30 ticks)
        var up = res.Seqs.First(x => x.StartsWith("Root1UP@"));
        var loop = res.Seqs.First(x => x.StartsWith("Root1Loop@"));
        var down = res.Seqs.First(x => x.StartsWith("Root1Down@"));
        int F(string x) => int.Parse(x[(x.IndexOf('@') + 1)..]);
        Assert.Equal(res.Wake, F(up));
        Assert.Equal(30, F(loop) - F(up));                   // Root1UP: 16 frames at 30 fps, rate 1
        Assert.InRange(F(down) - F(loop), 60, 61);           // Sleep(Root1Timing[0].step2_UpTime = 1 s)
        Assert.True(res.Unblock > res.Wake && res.Unblock < F(loop), "the boxes open while the root rises");
        Assert.True(res.Reblock > F(down), "the boxes close when the root lands");
        Assert.True(res.Crossed > 0, "Harry must get across Root1");
        Assert.DoesNotContain(Unported.Calls(), kv => kv.Key.Contains("Whomp"));
    }

    /// <summary>Control: with the roots disabled (the willow's Trigger) the root boxes stay solid and Harry, running at the
    /// same spot, cannot get across — the state the owner saw while the roots were stubs.</summary>
    [SkippableFact]
    public void DisabledRootsBlockTheWay()
    {
        var res = Run(disable: true);
        Assert.Equal(-1, res.Wake);
        Assert.Equal(-1, res.Unblock);
        Assert.Equal(-1, res.Crossed);
    }
}
