using System.Globalization;
using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.11 experimental PvP duels (agent hp2pvp; not the original; docs/milestones/H2.11.md): player 1 Harry against player 2
/// (Ron, a co-op harry pawn) on the arena duellist's spot, driven by scripted inputs for both players.
/// </summary>
public class H211PvpTests
{
    readonly ITestOutputHelper _o;
    public H211PvpTests(ITestOutputHelper o) { _o = o; }

    /// <summary>One player's scripted input: (from, to, buttons, strafe) spans, held over [from, to).</summary>
    internal class Script
    {
        /// <summary>When set, the spans count from this tick (â’1: not yet: nothing held).</summary>
        public Func<int> Base;
        /// <summary>Another script held at the same time.</summary>
        public Script Also;
        readonly List<(int from, int to, DeviceButtons b, float strafe, float fwd)> _spans = new();
        public Script Hold(int from, int to, DeviceButtons b) { _spans.Add((from, to, b, 0f, 0f)); return this; }
        public Script Strafe(int from, int to, float s) { _spans.Add((from, to, DeviceButtons.None, s, 0f)); return this; }
        public Script Forward(int from, int to, float f) { _spans.Add((from, to, DeviceButtons.None, 0f, f)); return this; }
        /// <summary>Charge (AltFire held) for <paramref name="hold"/> ticks every <paramref name="period"/> ticks.</summary>
        public Script Casts(int from, int to, int period, int hold)
        {
            for (int t = from; t + hold < to; t += period) Hold(t, t + hold, DeviceButtons.AltFire);
            return this;
        }
        public DeviceInput At(int t, DeviceInput prev)
        {
            var d = Also != null ? Also.At(t, prev) : new DeviceInput();
            int rt = t;
            if (Base != null) { int b = Base(); rt = b < 0 ? int.MinValue : t - b; }
            foreach (var s in _spans)
                if (rt >= s.from && rt < s.to) { d.Buttons |= s.b; d.aStrafe += s.strafe; d.aForward += s.fwd; }
            d.Pressed = d.Buttons & ~prev.Buttons;
            return d;
        }
    }

    internal sealed class Result
    {
        public World World;
        public SimHost Host;
        public PvpDuelDirector Director;
        public int StartTick = -1, OverTick = -1;
        public List<string> Log = new();
        public int Hash;
    }

    /// <summary>Loads <paramref name="arena"/> with PvP on, seats two players and steps both scripts.</summary>
    internal static Result Run(string arena, Script p1, Script p2, int ticks, Action<Result, int> each = null, int joinRonAt = 0)
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), arena, null);
        var dir = PvpDuel.Enable(w);
        var host = new SimHost(w) { PlayerClass = typeof(harry) };
        host.AddPlayer(0);
        if (joinRonAt <= 0) host.AddPlayer(1);
        var r = new Result { World = w, Host = host, Director = dir };
        var prev = new DeviceInput[2];
        var last = new Dictionary<string, string>();
        unchecked { r.Hash = 17; }
        for (int t = 0; t < ticks; t++)
        {
            if (joinRonAt > 0 && t == joinRonAt) host.AddPlayer(1);
            var i0 = p1.At(t, prev[0]);
            var i1 = p2.At(t, prev[1]);
            prev[0] = i0; prev[1] = i1;
            host.Step(host.Tick, new List<DeviceInput> { i0, i1 });
            var h0 = (harry)host.PawnOf(0);
            var h1 = host.PawnOf(1) as harry;
            if (r.StartTick < 0 && dir.Phase == PvpDuelDirector.EPhase.Dueling) r.StartTick = t;
            if (r.OverTick < 0 && dir.Phase >= PvpDuelDirector.EPhase.Over) r.OverTick = t;
            var vals = new List<(string, string)>
            {
                ("phase", dir.PhaseName),
                ("H.state", h0.GetStateName().ToString()), ("H.health", h0.GetHealthCount().ToString(CultureInfo.InvariantCulture)),
                ("H.chan", h0.HarryAnimChannel?.GetStateName().ToString() ?? "-"), ("H.spell", h0.CurrentDuelSpell.ToString(CultureInfo.InvariantCulture)),
            };
            if (h1 != null)
            {
                vals.Add(("R.state", h1.GetStateName().ToString()));
                vals.Add(("R.health", h1.GetHealthCount().ToString(CultureInfo.InvariantCulture)));
                vals.Add(("R.chan", h1.HarryAnimChannel?.GetStateName().ToString() ?? "-"));
                vals.Add(("R.spell", h1.CurrentDuelSpell.ToString(CultureInfo.InvariantCulture)));
            }
            foreach (var (k, v) in vals)
            {
                if (last.TryGetValue(k, out var o) && o == v) continue;
                last[k] = v;
                r.Log.Add($"{t,5} {k} = {v}");
            }
            unchecked
            {
                r.Hash = r.Hash * 31 + h0.Location.GetHashCode();
                r.Hash = r.Hash * 31 + h0.GetHealthCount();
                if (h1 != null) { r.Hash = r.Hash * 31 + h1.Location.GetHashCode(); r.Hash = r.Hash * 31 + h1.GetHealthCount(); }
            }
            each?.Invoke(r, t);
        }
        return r;
    }

    /// <summary>Harry: Rictusempra charged 0.75 s every 1.5 s. Ron: alternates Mimblewimble (key 2) and the shield (key 3)
    /// with short charges, mostly weaker â€” Harry should win.</summary>
    internal static (Script harry, Script ron) MatchScripts(int start)
    {
        var h = new Script().Casts(start + 30, start + 6000, 90, 45);
        var ron = new Script()
            .Hold(start + 10, start + 14, DeviceButtons.DuelMimblewimble)
            .Casts(start + 60, start + 600, 150, 20)
            .Hold(start + 640, start + 644, DeviceButtons.DuelExpelliarmus)
            .Casts(start + 660, start + 1200, 45, 15)
            .Hold(start + 1240, start + 1244, DeviceButtons.DuelRictusempra)
            .Casts(start + 1260, start + 6000, 200, 10);
        return (h, ron);
    }

    static void Dump(ITestOutputHelper o, Result r)
    {
        foreach (var l in r.Log) o.WriteLine(l);
        var d = r.Director;
        o.WriteLine($"start {r.StartTick} over {r.OverTick} winner {d.Winner} casts {d.CastsHarry}/{d.CastsRon} hits {d.HitsHarry}/{d.HitsRon} rebounds {d.ReboundsHarry}/{d.ReboundsRon} health {d.HealthHarry}/{d.HealthRon} time {d.TimeDueling:0.00}");
    }

    /// <summary>
    /// Duel01, both players scripted: the level-load scene's DuelTrigger (333, the original's 334) starts the PvP duel;
    /// the AI duellist is gone, Ron stands on its spot facing Harry; spells hit both ways (Rictusempra, Mimblewimble),
    /// Ron's shield rebounds Harry's spells; the first at 0 health loses (here Harry, deterministic); 2 s later duel mode is
    /// off on both, health restored, nobody dead; no duel stub reached.
    /// </summary>
    [SkippableFact]
    public void FullMatchRunsToAWinner()
    {
        HP.Game.HP2.Unported.Reset();
        var (h, ron) = MatchScripts(590);   // the duel starts at 588 (Ron's bow, L62)
        bool checkedStart = false;
        var r = Run("Duel01", h, ron, 2200, (res, t) =>
        {
            if (checkedStart || res.Director.Phase != PvpDuelDirector.EPhase.Dueling) return;
            checkedStart = true;
            var h0 = (harry)res.Host.PawnOf(0); var h1 = (harry)res.Host.PawnOf(1);
            Assert.Empty(res.World.Actors.OfType<Duellist>().Where(d => !d.bDeleteMe));
            Assert.True(h0.bInDuelingMode && h1.bInDuelingMode);
            Assert.Same(h1, h0.PvpRival); Assert.Same(h0, h1.PvpRival);
            Assert.Equal(0, h0.Rotation.Yaw & 65535); Assert.Equal(32768, h1.Rotation.Yaw & 65535);
            Assert.InRange(h1.Location.X - h0.Location.X, 400f, 800f);
            Assert.InRange(System.Math.Abs(h1.Location.X - res.Director.DuellistSpot.X), 0f, 1f);
            Assert.False(h1.bHidden);
            Assert.NotNull(h0.HudSpellSelector); Assert.NotNull(h1.HudSpellSelector);
            Assert.Same(h1.HudSpellSelector, ((HPHud)h1.myHUD).managerSpellSelector);
            Assert.Same(h0.HudSpellSelector, ((HPHud)h0.myHUD).managerSpellSelector);
        });
        Dump(_o, r);
        var d = r.Director;
        Assert.True(checkedStart);
        // The trigger at 333 (the original's 334); then Ron's bow (L62) before the duel starts.
        Assert.True(r.Director.bTriggered);
        Assert.InRange(r.StartTick, 334, 333 + 5 * 60);
        Assert.Equal(PvpDuelDirector.EPhase.Done, d.Phase);
        Assert.Equal(1, d.Winner);
        Assert.Equal(0, d.HealthHarry);
        Assert.True(d.HealthRon > 0);
        Assert.True(d.HitsHarry >= 3 && d.HitsRon >= 2, "both players hit");
        Assert.True(d.ReboundsRon >= 1, "Ron's shield rebounded a spell");
        Assert.Contains(r.Log, l => l.EndsWith("H.chan = stateReactMimbleWimble"));
        Assert.Contains(r.Log, l => l.EndsWith("R.chan = stateDefenceCast"));
        var a0 = (harry)r.Host.PawnOf(0); var a1 = (harry)r.Host.PawnOf(1);
        Assert.False(a0.bInDuelingMode || a1.bInDuelingMode);
        Assert.Null(a0.PvpRival);
        Assert.Equal(100, a0.GetHealthCount()); Assert.Equal(100, a1.GetHealthCount());
        Assert.False(a0.IsInState("stateDead") || a1.IsInState("stateDead"));
        Assert.Null(Hp2LevelFlow.PendingTravel(r.World));
        var stubs = HP.Game.HP2.Unported.Calls().Where(k => k.Key.Contains("Duel") || k.Key.Contains("SpellSelector") || k.Key.Contains("Pvp")).ToList();
        Assert.Empty(stubs);
    }

    /// <summary>The same scripts twice give the same course (positions and health every tick, the same change log).</summary>
    [SkippableFact]
    public void MatchIsDeterministic()
    {
        var (h, ron) = MatchScripts(400);
        var a = Run("Duel01", h, ron, 1700);
        var b = Run("Duel01", h, ron, 1700);
        Assert.Equal(a.Hash, b.Hash);
        Assert.Equal(a.Log, b.Log);
        Assert.Equal(a.Director.Winner, b.Director.Winner);
    }

    /// <summary>
    /// Every arena (Duel01â€“Duel10; Arena is no longer offered, L61): the intro scene leads to the PvP duel (the skip key held by player 1 from 60),
    /// Ron on the duellist's spot; Harry wins with fully charged Rictusempras while Ron only strafes.
    /// </summary>
    [SkippableTheory]
    [InlineData("Duel01")] [InlineData("Duel02")] [InlineData("Duel03")] [InlineData("Duel04")] [InlineData("Duel05")] [InlineData("Duel06")]
    [InlineData("Duel07")] [InlineData("Duel08")] [InlineData("Duel09")] [InlineData("Duel10")]
    public void EveryArenaDuelsToAWinner(string arena)
    {
        HP.Game.HP2.Unported.Reset();
        int start = -1;
        var h = new Script().Hold(60, 1500, DeviceButtons.SkipCutScene);
        var ron = new Script();
        // Harry: from the duel's start, charge 1.2 s and release, again and again (the script is applied relative to it).
        var hRel = new Script { Base = () => start, Also = h }.Casts(30, 4000, 110, 72);
        var r = Run(arena, hRel, ron, 6000, (res, t) =>
        {
            if (start < 0 && res.Director.Phase == PvpDuelDirector.EPhase.Dueling) start = t;
        });
        Dump(_o, r);
        Assert.True(r.StartTick > 0, arena + ": duel started");
        Assert.Equal(0, r.Director.Winner);
        Assert.True(r.Director.HitsRon >= 2);
        Assert.Equal(PvpDuelDirector.EPhase.Done, r.Director.Phase);
        var stubs = HP.Game.HP2.Unported.Calls().Where(k => k.Key.Contains("Duel") || k.Key.Contains("Pvp")).ToList();
        Assert.Empty(stubs);
    }

    /// <summary>
    /// L62 (owner feedback FB1119): no NPC duellist is ever drawn; Ron stands as the opponent (the duellist's spot, facing
    /// Harry) from the start of the intro and plays the bow before the duel starts. L61: Arena is not offered.
    /// </summary>
    [SkippableFact]
    public void L62RonIsTheOpponentFromTheIntroAndBows()
    {
        bool bowed = false, everDuellistShown = false, ronAway = false, ronHidden = false;
        int checkedIntro = 0;
        var r = Run("Duel01", new Script(), new Script(), 700, (res, t) =>
        {
            var h1 = (harry)res.Host.PawnOf(1);
            foreach (var d in res.World.Actors.OfType<Duellist>()) if (!d.bDeleteMe && !d.bHidden) everDuellistShown = true;
            if (res.Director.Phase >= PvpDuelDirector.EPhase.Dueling) return;
            if (t < 5) return;
            checkedIntro++;
            var spot = res.Director.DuellistSpot;
            if (System.Math.Abs(h1.Location.X - spot.X) > 2f || System.Math.Abs(h1.Location.Y - spot.Y) > 2f || (h1.Rotation.Yaw & 65535) != 32768) ronAway = true;
            if (h1.bHidden) ronHidden = true;
            if (h1.AnimSequence == "Bow") bowed = true;
        });
        Dump(_o, r);
        _o.WriteLine($"intro ticks {checkedIntro} duellist shown {everDuellistShown} ron away {ronAway} hidden {ronHidden} bowed {bowed}");
        Assert.True(r.StartTick > 333);
        Assert.True(checkedIntro > 300);
        Assert.False(everDuellistShown, "the AI duellist is never drawn");
        Assert.False(ronAway, "Ron stands on the duellist's spot facing Harry through the intro");
        Assert.False(ronHidden, "Ron is visible in the intro");
        Assert.True(bowed, "Ron plays the bow");
        Assert.DoesNotContain("Arena", PvpDuel.Arenas);
    }

    /// <summary>Player 2 joins after the trigger (online late join): the duel starts when he is there.</summary>
    [SkippableFact]
    public void LateJoinerStartsTheDuel()
    {
        var r = Run("Duel01", new Script(), new Script(), 900, joinRonAt: 500);
        Dump(_o, r);
        Assert.True(r.Director.bTriggered);
        Assert.InRange(r.StartTick, 500, 500 + 5 * 60);   // after his bow (L62)
    }
}
