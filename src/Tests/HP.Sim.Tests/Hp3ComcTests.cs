using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content4: HP3_COMC at GState040 (Care of Magical Creatures, as the grounds' ChangeLevelCOMC loads it) —
/// 4072COMCIntro, Buckbeak handed to the player (AviforPawn OnEvent GoActive → PlayerFlapping), the tutorial track
/// (HippoFlyGame23, CoMC_PathManager's 29 rings, 1500 points = 15 rings to pass) flown by input, the finish (Trigger2 →
/// EndMiniGame), the win (4076COMCExit: GState060, ChangeLevel HP3_InsideHub) or the tutorial loss (COMCTutorialLose,
/// Buckbeak back at the start, a new try).
/// </summary>
public class Hp3ComcTests
{
    readonly ITestOutputHelper _o;
    public Hp3ComcTests(ITestOutputHelper o) { _o = o; }

    internal static Hp3InsideHubTests.Run Start(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_COMC", "GSTATE040");

    internal static HippoFlyGame Game(World w) => w.Actors.OfType<HippoFlyGame>().First(g => g.Tag == "HippoFlyGame23");

    /// <summary>The flight path's markers in order (the tutorial track's PathManager chain).</summary>
    internal static List<PathMarker> Track(World w) => w.Actors.OfType<PathManager>().First(p => p.Tag == "CoMC_PathManager").PathMarkers.Where(m => m != null).ToList();

    /// <summary>How far along the track a point is: marker index + the projection's fraction of its segment.</summary>
    internal static float Progress(List<PathMarker> track, Vector p)
    {
        float best = float.MaxValue, prog = 0f;
        for (int i = 0; i < track.Count; i++)
        {
            var m = track[i];
            var a = m.Location;
            var b = m.NextOnPath != null ? m.NextOnPath.Location : a + m.vPathVec;
            var ab = b - a;
            float len2 = Vector.Dot(ab, ab);
            float t = len2 > 0f ? Math.Clamp(Vector.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
            float d = (a + ab * t - p).Size();
            if (d < best) { best = d; prog = i + t; }
        }
        return prog;
    }

    /// <summary>How the test pilot flies (all by input).</summary>
    internal sealed class Pilot
    {
        /// <summary>Flap while the height in this many seconds (at the current climb rate) is below the target's.</summary>
        public float Lead = 0.25f;
        /// <summary>The camera turn input is the yaw error / TurnGain (clamped to ±1).</summary>
        public float TurnGain = 3000f;
        /// <summary>Line up with a ring: aim this fraction of the distance (at most 600 UU) before it on its axis.</summary>
        public float Axis = 0.3f;
        /// <summary>False: fly the track 600 UU above the markers and leave the rings alone (a losing run).</summary>
        public bool TakeRings = true;
    }

    /// <summary>
    /// The flight by input, as a player would fly it: the camera (turn keys) turned toward the next lit ring ahead on the
    /// track (lined up with its axis), else the next track marker, at the end the finish; the flap button held while the
    /// predicted height is below the target's, and on the ground to take off. Runs until <paramref name="until"/>.
    /// </summary>
    internal static void Fly(Hp3InsideHubTests.Run r, Pilot pilot, int ticks, Func<bool> until, List<string> log)
    {
        var track = Track(r.w);
        var rings = r.w.Actors.OfType<HippoRing>().Where(x => x.PathManagerTags.Contains((Name)"CoMC_PathManager")).ToList();
        var ringProg = rings.ToDictionary(x => x, x => Progress(track, x.Location));
        for (int t = 0; t < ticks && !until(); t++)
        {
            var hc = Hp3Game.GetHeroController(r.w);
            var p = hc?.Pawn;
            var din = new DeviceInput();
            if (p is AviforPawn && KWCutScene.Playing(r.w) == null && hc.Camera != null)
            {
                float prog = Progress(track, p.Location);
                var next = !pilot.TakeRings ? null : rings.Where(x => x.IsInState("StateActive") && ringProg[x] > prog - 0.05f && ringProg[x] < prog + 2.5f)
                                                         .OrderBy(x => ringProg[x]).FirstOrDefault();
                Vector target;
                if (next != null)
                {
                    target = next.Location;
                    var axis = next.Rotation.Vector();
                    axis.Z = 0f;
                    axis = axis.SafeNormal();
                    var to = target - p.Location;
                    to.Z = 0f;
                    if (Vector.Dot(axis, to) < 0f) axis = -axis;
                    target -= axis * Math.Min(to.Size() * pilot.Axis, 600f);
                    target.Z = next.Location.Z;
                }
                else
                {
                    int i = Math.Min((int)prog + 1, track.Count - 1);
                    target = track[i].Location;
                    if ((int)prog + 1 >= track.Count) target = new Vector(-15018f, -12937f, 1300f);   // Trigger2, the finish
                    if (!pilot.TakeRings) target.Z += 600f;
                }
                float dx = target.X - p.Location.X, dy = target.Y - p.Location.Y;
                int want = (int)(MathF.Atan2(dy, dx) * 32768f / MathF.PI);
                int err = Wrap(want - hc.Camera.Rotation.Yaw);
                din.aTurn = Math.Clamp(err / pilot.TurnGain, -1f, 1f);
                if (p.Location.Z + p.Velocity.Z * pilot.Lead < target.Z || p.Physics == EPhysics.PHYS_Walking) din.Buttons |= DeviceButtons.Jump;
                if (t % 120 == 0)
                    log.Add(FormattableString.Invariant($"t{r.w.Level.TimeSeconds:0.0} at ({p.Location.X:0},{p.Location.Y:0},{p.Location.Z:0}) v ({p.Velocity.X:0},{p.Velocity.Y:0},{p.Velocity.Z:0}) {p.Physics} prog {prog:0.00} ring {next?.ObjectName} score {Game(r.w).CurGame.Score}"));
            }
            r.Step(new[] { din });
        }
    }

    static int Wrap(int a) { a &= 65535; return a >= 32768 ? a - 65536 : a; }

    static void AssertFlying(Hp3InsideHubTests.Run r, string controllerState = "PlayerFlapping")
    {
        var hc = Hp3Game.GetHeroController(r.w);
        var av = Assert.IsType<AviforPawn>(hc.Pawn);
        Assert.Equal(controllerState, hc.GetStateName().ToString());
        Assert.Equal("StateActive", av.GetStateName().ToString());
        Assert.Same(r.w.Actors.OfType<PathManager>().First(p => p.Tag == "CoMC_PathManager"), av.PathManager);
        Assert.Equal("PlayingMiniGame", Game(r.w).GetStateName().ToString());
        Assert.Equal(29, r.w.Actors.OfType<HippoRing>().Count(x => x.IsInState("StateActive")));
    }

    /// <summary>
    /// The lesson by input: 4072COMCIntro hands Buckbeak to the player (the hero stands casting at him), the tutorial
    /// track flown through the rings to the finish — at least 15 rings, so 4076COMCExit (the class pets Buckbeak, Draco)
    /// follows, sets GState060 and changes level to HP3_InsideHub. ≈70 s of flight.
    /// </summary>
    [SkippableFact]
    public void Comc040_FliesTheTutorialTrackToTheInsideHubByInput()
    {
        var r = Start(_o);
        Assert.True(r.Played("4072COMCIntro"));
        AssertFlying(r);
        var harry = r.w.Actors.OfType<HPHeroPawn>().First(h => h.Tag == "harry");
        Assert.Equal("stateControllingCreature", harry.GetStateName().ToString());
        var g = Game(r.w);
        var log = new List<string>();
        Fly(r, new Pilot(), 60 * 150, () => g.GetStateName() != "PlayingMiniGame", log);
        foreach (var l in log) _o.WriteLine(l);
        _o.WriteLine($"finish: game {g.GetStateName()} score {g.CurGame.Score} scenes {string.Join(",", r.Scenes)}");
        Assert.True(g.CurGame.Score >= g.PassScore[0], $"the run should pass: {g.CurGame.Score} of {g.PassScore[0]}");
        Assert.True(g.PlayerWon);
        Assert.True(r.Played("4076COMCExit"), "the win plays 4076COMCExit");
        r.Idle(60 * 120, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"exit: game {g.GetStateName()} total {g.CurGame.TotalScore} state {r.w.Level.CurrentGameState} travel {Hp3Game.PendingTravel(r.w)}");
        Assert.Equal("PostTally", g.GetStateName().ToString());
        Assert.Equal("GState060", r.w.Level.CurrentGameState, ignoreCase: true);
        Assert.StartsWith("HP3_InsideHub", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The tutorial loss by input: a run that keeps above the rings ends under 1500 points at the finish → COMCTutorialLose
    /// (Hagrid; the game tallies and starts the track again, Buckbeak back at the start) → the player flies again; the
    /// second run takes the rings and wins (4076COMCExit).
    /// </summary>
    [SkippableFact]
    public void Comc040_TutorialLossFliesAgainByInput()
    {
        var r = Start(_o);
        AssertFlying(r);
        var g = Game(r.w);
        var log = new List<string>();
        Fly(r, new Pilot { TakeRings = false }, 60 * 150, () => g.GetStateName() != "PlayingMiniGame", log);
        foreach (var l in log) _o.WriteLine(l);
        _o.WriteLine($"first run: game {g.GetStateName()} score {g.CurGame.Score} scenes {string.Join(",", r.Scenes)}");
        Assert.False(g.PlayerWon);
        Assert.True(g.CurGame.Score < g.PassScore[0]);
        Assert.True(r.Played("COMCTutorialLose"), "the loss plays COMCTutorialLose");
        r.WaitScenes(90f);
        var hc2 = Hp3Game.GetHeroController(r.w);
        _o.WriteLine($"after the loss: {r.Where} ctrl {hc2.GetStateName()} pawn state {hc2.Pawn?.GetStateName()} game {g.GetStateName()} lit {r.w.Actors.OfType<HippoRing>().Count(x => x.IsInState("StateActive"))} path {(hc2.Pawn as AviforPawn)?.PathManager?.Tag}");
        // The scene's end gives the pawn back through KWHeroController.SwitchToPawn → Possess → EnterStartState, and the
        // exit's "AviforPawn OnEvent GoActive" returns at once (already the main player). hp3content5, **not the original
        // (labelled in AviforPawn.OnEvent):** the creature's LandMovementState is PlayerFlapping while possessed, so the
        // second run is flown from PlayerFlapping again (as the scripts read it would be PlayerWalking).
        AssertFlying(r, "PlayerFlapping");
        Assert.Equal(0, g.CurGame.Score);
        log.Clear();
        Fly(r, new Pilot(), 60 * 150, () => g.GetStateName() != "PlayingMiniGame", log);
        foreach (var l in log) _o.WriteLine(l);
        _o.WriteLine($"second run: game {g.GetStateName()} score {g.CurGame.Score} scenes {string.Join(",", r.Scenes)}");
        Assert.True(g.PlayerWon);
        Assert.True(r.Played("4076COMCExit"));
    }
}
