using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Fixes after the M4.3/M4.4/M4.7 merges (work/SIMFIX_PROGRESS.md): the walk button's tween cycle and the co-op camera
/// targets.
/// </summary>
public class SimFixTests
{
    readonly ITestOutputHelper _o;
    public SimFixTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Holding the walk button (bRun → bIsWalking) standing still, then walking forward, then releasing it: Harry's
    /// TweenToRunning ↔ Pawn.TweenToWalking cycle (also in the original, which would stop with its fatal script-recursion
    /// error) ends after one hand-off, Harry moves slower than running and plays a run/strafe animation.
    /// (Before the fix this overflowed the stack and took the test host down.)
    /// </summary>
    [SkippableFact]
    public void HoldingTheWalkButtonDoesNotRecurse()
    {
        var w = MagicHarness.LoadTut1(out var h);
        MagicHarness.Place(w, h, h.Location, h.Rotation.Yaw);
        var walkStill = InputMapping.ToUE1(new DeviceInput { Buttons = DeviceButtons.Run }, MagicHarness.Dt);
        var walk = InputMapping.ToUE1(new DeviceInput { aForward = 1f, Buttons = DeviceButtons.Run }, MagicHarness.Dt);
        // Standing with the button held: PlayerWalking's AnimEnd hands the waiting pose to TweenToWalking.
        MagicHarness.Run(w, 60, walkStill);
        Assert.True(h.bIsWalking);
        // Directly: the hand-off itself.
        h.TweenToRunning(0.1f);
        // Walking forward (the first 30 ticks are on the flat floor in front of Harry's start).
        MagicHarness.Run(w, 30, walk);
        float walkSpeed = new Vector(h.Velocity.X, h.Velocity.Y, 0f).Size();
        var walkAnim = h.AnimSequence;
        MagicHarness.Run(w, 30, InputFrame.Empty);
        Assert.False(h.bIsWalking);
        _o.WriteLine($"walking {walkSpeed:0.#} uu/s (GroundSpeed {h.GroundSpeed}) anim {walkAnim}");
        // PlayerPawn walking speed: at most 0.3 of GroundSpeed (physWalking's bWalkingPlayer clamp).
        Assert.True(walkSpeed > 0f && walkSpeed <= 0.3f * h.GroundSpeed + 0.5f);
        Assert.False(walkAnim.IsNone);
    }

    /// <summary>
    /// Three players on Lev_Tut1: each co-op Harry's camera target (StandardTarget, CamTarget.seeking) follows its own
    /// Harry (labelled co-op; the original binds every CamTarget to the first player Harry), also after the players
    /// walk apart; player 1's stays bound to player 1 as in the original.
    /// </summary>
    [SkippableFact]
    public void CoopCameraTargetsFollowTheirOwnHarry()
    {
        var w = MagicHarness.LoadTut1(out var h);
        var host = new SimHost(w) { PlayerClass = typeof(Harry) };
        Assert.True(host.AddPlayer(1));
        Assert.True(host.AddPlayer(2));
        var players = new[] { (Harry)host.PawnOf(0), (Harry)host.PawnOf(1), (Harry)host.PawnOf(2) };
        for (int t = 0; t < 10; t++) { for (int s = 0; s < 3; s++) w.SetInput(s, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        // Players 2 and 3 in the bean corridor, 300 uu apart and far from player 1; players 2 and 3 run on.
        MagicHarness.Place(w, players[1], new Vector(3135f, -4540f, 520f), -16384);
        MagicHarness.Place(w, players[2], new Vector(3135f, -4240f, 520f), -16384);
        var fwd = InputMapping.ToUE1(new DeviceInput { aForward = 1f }, MagicHarness.Dt);
        for (int t = 0; t < 60; t++)
        {
            w.SetInput(0, InputFrame.Empty);
            w.SetInput(1, fwd);
            w.SetInput(2, fwd);
            w.Tick(MagicHarness.Dt);
        }
        for (int s = 0; s < 3; s++)
        {
            var p = players[s];
            Assert.NotNull(p.StandardTarget);
            float d = (p.StandardTarget.Location - p.Location).Size();
            _o.WriteLine($"player {s + 1}: {p.ObjectName} target {p.StandardTarget.ObjectName} follows {p.StandardTarget.P?.ObjectName}, {d:0.#} uu from its Harry");
            Assert.Same(p, p.StandardTarget.P);
            Assert.True(d < 200f, $"player {s + 1}'s camera target is {d} uu from its Harry");
        }
        Assert.True((players[1].Location - players[0].Location).Size() > 1000f && (players[2].Location - players[1].Location).Size() > 200f);
    }

    /// <summary>
    /// ULevel::FindSpot against the original: every Harry teleport the reference launcher logged for the M4.2
    /// recordings (FarMoveActor → FindSpot, "now at") lands on the same spot when the port's FarMoveActor moves the
    /// map's Harry to the requested point (≤ 0.01 uu; the log prints 6 significant digits). Known exception (open):
    /// f2_exit on Lev2_Fire2 lands 0.78 uu away.
    /// </summary>
    static readonly HashSet<string> KnownFindSpotDifferences = new(StringComparer.OrdinalIgnoreCase) { "f2_exit" };

    [SkippableFact]
    public void FindSpotPutsHarryWhereTheOriginalDid()
    {
        var logs = Path.Combine(M41Script.Dir42, "_logs");
        Skip.IfNot(Directory.Exists(logs), "no M4.2 recordings");
        var byMap = new Dictionary<string, List<(Vector Req, Vector Got, string Rec)>>(StringComparer.OrdinalIgnoreCase);
        static float F(string s) => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
        foreach (var input in Directory.GetFiles(M41Script.Dir42, "*.input.txt"))
        {
            var rec = Path.GetFileName(input).Replace(".input.txt", "");
            var log = Path.Combine(logs, rec + "_run1.log");
            if (!File.Exists(log)) continue;
            var map = M41Script.Load("m4_2/" + rec).Map;
            foreach (var l in File.ReadLines(log))
            {
                int a = l.IndexOf("teleport: ", StringComparison.Ordinal), b = l.IndexOf(" -> (", StringComparison.Ordinal), c = l.IndexOf("FarMoveActor 1, now at (", StringComparison.Ordinal);
                if (a < 0 || b < 0 || c < 0 || l.Contains("camera")) continue;
                var req = l.Substring(b + 5, l.IndexOf(')', b) - b - 5).Split(',');
                var got = l.Substring(c + 24).TrimEnd(')', ' ').Split(',');
                if (!byMap.TryGetValue(map, out var list)) byMap[map] = list = new();
                list.Add((new Vector(F(req[0]), F(req[1]), F(req[2])), new Vector(F(got[0]), F(got[1]), F(got[2])), rec));
            }
        }
        Skip.If(byMap.Count == 0, "no logged teleports");
        int n = 0, bad = 0;
        foreach (var (map, list) in byMap)
        {
            var w = HP.Game.HP1.Hp1Classes.LoadLevel(Unreal.Formats.Tests.TestData.RequireHP1(), Tut1.Registry(), map);
            var h = w.AllActors<Harry>().First();
            foreach (var (req, got, rec) in list.Distinct())
            {
                var loc = req;
                bool ok = w.FindSpot(h.GetCylinderExtent(), ref loc);
                float e = (loc - got).Size();
                n++;
                if ((!ok || e > 0.01f) && !KnownFindSpotDifferences.Contains(rec)) bad++;
                _o.WriteLine($"{(ok && e <= 0.01f ? "  " : "!!")} {rec} {map}: {req} -> port {(ok ? loc.ToString() : "fails")} | orig {got} ({e:0.###})");
            }
        }
        _o.WriteLine($"{n} teleports, {bad} differ");
        Assert.Equal(0, bad);
    }

    /// <summary>The Chapter 2 hand ports (docs/specs/hp1-lev2-sim.md §1).</summary>
    static readonly string[] Chapter2Ports =
    {
        "Hog2/VenomousTent.cs", "Hog2/DevilsSnare.cs", "Hog2/Doxie1.cs", "Hog2/Snail.cs", "Hog2/FireCrab.cs",
        "Hub2/SpikyBush.cs", "HPBase/FireSeeds.cs", "HPBase/spellIncendio.cs", "HPBase/Ch2Triggers.cs",
        "HPBase/baseHarry.Ch2.cs", "HarryPotter/Rollers.cs", "HarryPotter/Ch2Npcs.cs", "Tut1/Tut1Gnome.cs",
        "Engine/GradualMover.cs",
    };

    /// <summary>
    /// Every sound the Chapter 2 ports name ("HPSounds.…" literals) exists in the original packages under that path:
    /// the compiled packages, not the script source, are the reference (the source can name an older group, e.g.
    /// VenomousTent2's Critters_sfx where the compiled HPSounds has critters2_sfx). A miss lists where an object of
    /// that name lives.
    /// </summary>
    [SkippableFact]
    public void Chapter2SoundsResolveInThePackages()
    {
        var gd = Unreal.Formats.Tests.TestData.RequireHP1();
        var dir = Path.Combine(Unreal.Formats.Tests.TestData.RepoRoot, "src", "Lib", "HP.Game.HP1", "Ported");
        var names = new SortedSet<string>(StringComparer.Ordinal);
        var rx = new System.Text.RegularExpressions.Regex("\"(HPSounds\\.[A-Za-z0-9_.]+)\"");
        foreach (var f in Chapter2Ports)
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(File.ReadAllText(Path.Combine(dir, f))))
                names.Add(m.Groups[1].Value);
        Assert.NotEmpty(names);
        var pkg = gd.Packages.Get("HPSounds");
        Assert.NotNull(pkg);
        var bad = new List<string>();
        foreach (var n in names)
        {
            if (gd.Packages.Resolve(n, "Sound", out _, out _)) continue;
            string obj = n.Substring(n.LastIndexOf('.') + 1);
            var where = pkg.Exports.Where(e => e.Name.Equals(obj, StringComparison.OrdinalIgnoreCase))
                .Select(e => pkg.ObjectPath(e.Index + 1)).ToList();
            bad.Add($"{n} -> {(where.Count > 0 ? string.Join(" | ", where) : "not found")}");
        }
        _o.WriteLine($"{names.Count} sounds");
        foreach (var b in bad) _o.WriteLine("MISSING " + b);
        Assert.Empty(bad);
    }

    /// <summary>
    /// UCanvas::WrappedPrint centred (Engine.dll!0x1038805f): each line's middle is at CurX, then OrgX is added — the
    /// parchment loading screen's column (OrgX 15 %, CurX 35 % of the frame) is centred on the frame's middle.
    /// </summary>
    [Fact]
    public void CentredTextIsCentredOnCurX()
    {
        var rec = new RecordingCanvas();
        var c = new HP.Game.HP1.Engine.Canvas(rec, 640, 480);
        c.Font = new ObjRef("HPMenu.Fonts.Test");
        c.Style = 1;
        c.bCenter = true;
        c.OrgX = 640 * 0.15f;
        c.ClipX = 640 * 0.7f;
        c.CurX = 640 * 0.35f;
        c.DrawText("ABCD");
        var t = Assert.Single(rec.Texts);
        // RecordingCanvas glyphs are 8 wide (SpaceX 0): width 32 → x = (int)(224 − 16) + 96 = 304, middle 320.
        Assert.Equal(304f, t.X);
        Assert.True(HP.Game.HP1.FrontEnd.HPConsole.CanvasCentresAtCurX);
    }
}
