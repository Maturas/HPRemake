using System.Globalization;
using HP.Game.HP1;
using HP.Game.HP1.HPBase;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Cut scenes, dialog and NPCs of Lev_Tut1 (docs/specs/hp1-cutscenes.md): the intro played by the ported
/// HPBase.CutScene interpreter against the original's recordings, interpreter unit tests, snapshots, co-op capture.
/// </summary>
public class StoryTests
{
    readonly ITestOutputHelper _o;
    public StoryTests(ITestOutputHelper o) { _o = o; }

    /// <summary>
    /// Lev_Tut1 with the HP1 classes and dialog content, begun, Harry possessed by player 0 (no input), with the
    /// original's first-frame rule (World.BeginPlay): simulation tick k = trace frame k.
    /// </summary>
    public static World LoadTut1() => HarryReplay.LoadTut1(out _, out _);

    static void Step(World w)
    {
        w.SetInput(0, InputFrame.Empty);
        w.Tick(1f / 60f);
    }

    static string Trim(string s) => s.Trim('"');

    /// <summary>
    /// The whole intro (CutScene4: Dumbledore, Harry, the camera, the dialog lines with their voice durations) from map
    /// load to the hand-over at frame 3461 and 140 ticks beyond, against work/ref/hp1/traces/tut1_long.csv (the original
    /// at -fixeddt=1/60, no input): Harry's location, rotation, physics and animation every tick.
    /// </summary>
    [SkippableFact]
    public void IntroCutSceneMatchesTheOriginalEveryTick()
    {
        var path = Path.Combine(TestData.RepoRoot, "work", "ref", "hp1", "traces", "tut1_long.csv");
        Skip.IfNot(File.Exists(path), "tut1_long.csv not recorded");
        var w = LoadTut1();
        var h = (baseHarry)w.FindActor("harry0");
        var tr = FullTrace.Load(path);
        int n = 0, exactLoc = 0, exactRot = 0, physBad = 0, animBad = 0, firstBad = -1;
        float maxErr = 0f;
        for (int r = 0; r < tr.Rows.Count; r++)
        {
            Step(w);
            n++;
            var tl = tr.V(r, "Location");
            float e = Math.Max(Math.Abs(tl.X - h.Location.X), Math.Max(Math.Abs(tl.Y - h.Location.Y), Math.Abs(tl.Z - h.Location.Z)));
            maxErr = Math.Max(maxErr, e);
            if (e == 0f) exactLoc++;
            if (tr.R(r, "Rotation") == h.Rotation) exactRot++;
            bool pb = Trim(tr.S(r, "Physics")) != h.Physics.ToString();
            bool ab = !string.Equals(Trim(tr.S(r, "AnimSequence")), h.AnimSequence.Text, StringComparison.OrdinalIgnoreCase);
            if (pb) physBad++;
            if (ab) animBad++;
            if ((e > 0f || pb || ab) && firstBad < 0)
            {
                firstBad = tr.Frame(r);
                _o.WriteLine($"first difference at trace frame {firstBad}: sim {h.Location} {h.Physics} {h.AnimSequence} vs {tl} {tr.S(r, "Physics")} {tr.S(r, "AnimSequence")}");
            }
        }
        _o.WriteLine($"intro: {n} ticks, location exact {exactLoc}, max err {maxErr}, rotation exact {exactRot}, physics≠ {physBad}, anim≠ {animBad}");
        Assert.Equal(n, exactLoc);
        Assert.Equal(n, exactRot);
        Assert.Equal(0, physBad);
        Assert.Equal(0, animBad);
    }

    /// <summary>
    /// The camera at the end of the intro: work/ref/hp1/traces/m2/stand_idle.csv records BaseCam from frame 3440 (in
    /// CutState, the script's last shots) through its release (Standardstate at 3523) without any input.
    /// </summary>
    [SkippableFact]
    public void IntroCameraMatchesTheOriginalAtTheHandOver()
    {
        var path = Path.Combine(TestData.RepoRoot, "work", "ref", "hp1", "traces", "m2", "stand_idle.csv");
        Skip.IfNot(File.Exists(path), "stand_idle.csv not recorded");
        var tr = FullTrace.Load(path);
        var w = LoadTut1();
        var cam = (BaseCam)w.FindActor("PotCam0");
        int first = tr.Frame(0);
        for (int k = 1; k < first; k++) Step(w);
        float maxLoc = 0f, maxLocCut = 0f; int maxRot = 0, stateBad = 0, n = 0;
        for (int r = 0; r < tr.Rows.Count; r++)
        {
            Step(w);
            n++;
            var tl = tr.V(r, "BaseCam.Location");
            float e = Math.Max(Math.Abs(tl.X - cam.Location.X), Math.Max(Math.Abs(tl.Y - cam.Location.Y), Math.Abs(tl.Z - cam.Location.Z)));
            var trot = tr.R(r, "BaseCam.Rotation");
            int re = Math.Max(Math.Abs(((trot.Yaw - cam.Rotation.Yaw) << 16) >> 16), Math.Abs(((trot.Pitch - cam.Rotation.Pitch) << 16) >> 16));
            string ts = Trim(tr.S(r, "BaseCam.@State"));
            if (!string.Equals(ts, cam.GetStateName().Text, StringComparison.OrdinalIgnoreCase)) stateBad++;
            if (ts == "CutState") maxLocCut = Math.Max(maxLocCut, e);
            maxLoc = Math.Max(maxLoc, e);
            maxRot = Math.Max(maxRot, re);
            if (r < 3 || (r > 80 && r < 86)) _o.WriteLine($"f{tr.Frame(r)} {ts}/{cam.GetStateName()} loc err {e} rot err {re} sim {cam.Location} {cam.Rotation}");
        }
        _o.WriteLine($"camera: {n} ticks, max loc err {maxLoc} (CutState {maxLocCut}), max rot err {maxRot}, state≠ {stateBad}");
        Assert.Equal(0, stateBad);
        Assert.Equal(0f, maxLocCut);
        Assert.True(maxLoc <= 2.5e-4f, $"camera location error {maxLoc}"); // Standardstate: 1 ulp allowed (hp1-harry-port.md §5)
        Assert.True(maxRot <= 1, $"camera rotation error {maxRot}");
    }

    [SkippableFact]
    public void ParserSplitsCapsAndMapsCommands()
    {
        var w = LoadTut1();
        var cs = (CutScene)w.FindActor("CutScene4");
        var c = CutScene.CUT_COMMAND.CUT_NONE; string v = "";
        cs.parseCutLine("Camspeed 0.4 0.1", ref c, ref v);
        Assert.Equal(CutScene.CUT_COMMAND.CUT_CAMSPEED, c);
        Assert.Equal("0.4 0.1", v);
        cs.parseCutLine("None MOVETO RonHallLoc", ref c, ref v);
        Assert.Equal(CutScene.CUT_COMMAND.CUT_NONE, c);
        cs.parseCutLine("Teleport StartCam", ref c, ref v);
        Assert.Equal(CutScene.CUT_COMMAND.CUT_GOTO, c);
        Assert.Equal("STARTCAM", v);
        cs.parseCutLine("Talk3 FRED_GEORGE_009", ref c, ref v);
        Assert.Equal(CutScene.CUT_COMMAND.CUT_TALK, c);
        cs.parseCutLine("Moveot HPLoc", ref c, ref v);
        Assert.Equal(CutScene.CUT_COMMAND.CUT_ERROR, c);
        Assert.Same(w.FindActor("CutMark87"), cs.lookupTarget("target1"));
        Assert.Same(w.FindActor("Tut1Dumbledore1"), cs.lookupTarget("cast3"));
        Assert.Same(w.FindActor("CutCameraPos18"), cs.lookupTarget("LOC3"));
        Assert.Same(w.FindActor("harry0"), cs.lookupTarget("Harry"));
        Assert.Null(cs.lookupTarget("NoSuchAlias"));
        Assert.Equal(0.3f, UStr.ToFloat("0.3"));
        Assert.Equal(0f, UStr.ToFloat("0."));
        Assert.Equal(1, UStr.ToInt("1 FR"));
    }

    /// <summary>A typo is reported (CUT_ERROR) and skipped; WAITFOR/CUE synchronise members; CUT_SLEEP waits.</summary>
    [SkippableFact]
    public void ErrorLinesAreSkippedAndCuesReleaseWaiters()
    {
        var w = LoadTut1();
        Step(w); // the first frame after the load ticks no actor
        var cs = (CutScene)w.FindActor("CutScene0");
        // A private script on a scene that is not playing: member 0 = a cut mark (no capture/move side effects).
        for (int i = 0; i < 7; i++) cs.Cast[i] = default;
        cs.Cast[0].actorName = w.FindActor("CutMark0");
        cs.Cast[1].actorName = w.FindActor("CutMark1");
        Array.Clear(cs.Cast0Script); Array.Clear(cs.Cast1Script);
        cs.Cast0Script[0] = "Movet0 nowhere";   // typo: CUT_ERROR, skipped
        cs.Cast0Script[1] = "WaitFor go";
        cs.Cast0Script[2] = "Sleep 0.05";
        cs.Cast1Script[0] = "Sleep 0.1";
        cs.Cast1Script[1] = "Cue Go";
        cs.bPlaying = true;
        cs.bTriggerStarts = false;
        int Ticks(Func<bool> cond) { int t = 0; while (!cond() && t < 100) { Step(w); t++; } return t; }
        Assert.Equal(2, Ticks(() => cs.Cast[0].bWaiting));
        Assert.Equal("GO", cs.Cast[0].strWaitingFor);
        // member 1: line 0 at tick 1 sets 0.1 s; counts down from tick 2; the cue line runs when the remaining time <= 0.
        int t1 = Ticks(() => !cs.Cast[0].bWaiting);
        Assert.InRange(t1, 4, 7);
        Assert.Equal("GO", cs.OldCues[0]);
        Assert.Equal(1, cs.numOldCues);
        Ticks(() => !cs.bPlaying);
        Assert.True(cs.Cast[0].bFinished && cs.Cast[1].bFinished);
    }

    /// <summary>A snapshot taken in the middle of the intro restores into a fresh world and plays on identically.</summary>
    [SkippableFact]
    public void SnapshotMidIntroResumesIdentically()
    {
        var a = LoadTut1();
        for (int t = 0; t < 1500; t++) Step(a);
        var snap = Snapshot.Save(a);
        var b = LoadTut1();
        Snapshot.Restore(b, snap);
        Assert.Equal(snap, Snapshot.Save(b));
        for (int t = 0; t < 900; t++) { Step(a); Step(b); }
        Assert.Equal(Snapshot.Save(a), Snapshot.Save(b));
        var hb = (baseHarry)b.FindActor("harry0");
        Assert.Equal("CutIdleing", hb.GetStateName().Text);
    }

    /// <summary>
    /// Co-op (labelled deviation): a second player's Harry is hidden and frozen while the intro has Harry captured,
    /// and stands beside Harry, visible and walking, after the release.
    /// </summary>
    [SkippableFact]
    public void CoopPlayersAreHiddenDuringCaptureAndPlacedBesideHarryOnRelease()
    {
        var host = new SimHost(Hp1Classes.LoadLevel(TestData.RequireHP1(), Tut1.Registry(), "Lev_Tut1"));
        host.World.BeginPlay();
        host.PlayerClass = typeof(HP.Game.HP1.HarryPotter.Harry);
        Assert.True(host.AddPlayer(0));
        Assert.True(host.AddPlayer(1));
        var h1 = (baseHarry)host.PawnOf(0);
        var h2 = host.PawnOf(1) as baseHarry;
        Skip.If(h2 == null, "SimHost gave player 2 a non-Harry pawn (UnrealEd camera follow-up not in this HP.Sim)");
        var none = new DeviceInput[3];
        for (int t = 0; t < 10; t++) host.Step(host.Tick, none);
        Assert.Equal("CutIdleing", h1.GetStateName().Text);
        Assert.True(h2.bHidden);
        Assert.Equal("CutIdleing", h2.GetStateName().Text);
        for (int t = 0; t < 3480; t++) host.Step(host.Tick, none);
        Assert.Equal("PlayerWalking", h1.GetStateName().Text, ignoreCase: true);
        Assert.False(h2.bHidden);
        Assert.Equal("PlayerWalking", h2.GetStateName().Text, ignoreCase: true);
        float d = (h2.Location - h1.Location).Size2D();
        _o.WriteLine($"co-op Harry at {h2.Location}, {d} from Harry {h1.Location}");
        Assert.InRange(d, 30f, 120f);
    }

    /// <summary>
    /// Every Lev_Tut1 cut scene runs to its end after the intro: Harry walks into its touch volume (or it is started
    /// directly when its volume is out of reach or it starts by trigger), then all cast members finish, Harry walks
    /// again and the camera is back in Standardstate. Catches interpreter hangs (cues never issued) and crashes.
    /// </summary>
    [SkippableFact]
    public void EveryLevTut1CutSceneRunsToTheEnd()
    {
        var w0 = LoadTut1();
        var names = new List<string>();
        foreach (var c in w0.AllActors<CutScene>()) if (c.ObjectName.Text != "CutScene4") names.Add(c.ObjectName.Text);
        Assert.Equal(15, names.Count);
        var intro = (CutScene)w0.FindActor("CutScene4");
        for (int t = 0; t < 3470 || (intro.bPlaying && t < 9000); t++) Step(w0);
        for (int t = 0; t < 60; t++) Step(w0);
        Assert.False(intro.bPlaying);
        var afterIntro = Snapshot.Save(w0);
        var bad = new List<string>();
        foreach (var name in names)
        {
            var w = LoadTut1();
            Snapshot.Restore(w, afterIntro);
            var h = (baseHarry)w.FindActor("harry0");
            var cs = (CutScene)w.FindActor(name);
            if (cs.bTouchStarts)
            {
                // Approach from a side that lies inside the world: a pawn put into the BSP's outside zone falls out of
                // the world (ZoneNumber 0, as in the original) — CutScene51/57 have the outside on their +X side.
                float d = cs.CollisionRadius + h.CollisionRadius + 5f;
                foreach (var off in new[] { new Vector(d, 0f, 0f), new Vector(-d, 0f, 0f), new Vector(0f, d, 0f), new Vector(0f, -d, 0f) })
                {
                    if (w.Model.PointRegion(w.Level, cs.Location + off).ZoneNumber == 0) continue;
                    w.FarMoveActor(h, cs.Location + off, false, true);
                    h.MoveSmooth(-off);
                    break;
                }
            }
            for (int t = 0; t < 3 && !cs.bPlaying; t++) Step(w);
            bool touched = cs.bPlaying;
            if (!cs.bPlaying)
            {
                // Harry goes to the scene's spot, or beside it when the spot lies in the BSP's outside zone (ZoneNumber 0:
                // the physics modes would send Harry FellOutOfWorld, as the original's) — CutScene57.
                var spot = cs.Location;
                if (w.Model.PointRegion(w.Level, spot).ZoneNumber == 0)
                    foreach (var off in new[] { new Vector(150f, 0f, 0f), new Vector(-150f, 0f, 0f), new Vector(0f, 150f, 0f), new Vector(0f, -150f, 0f) })
                        if (w.Model.PointRegion(w.Level, cs.Location + off).ZoneNumber != 0) { spot = cs.Location + off; break; }
                if (w.Model.PointRegion(w.Level, spot).ZoneNumber != 0) w.FarMoveActor(h, spot, false, true);
                cs.StartPlaying();
            }
            int ticks = 0;
            for (; ticks < 60 * 90 && cs.bPlaying; ticks++) Step(w);
            for (int t = 0; t < 120; t++) Step(w);
            string line = $"{name} (tag {cs.Tag}, {(touched ? "touched" : "started")}): {ticks} ticks, harry {h.GetStateName()}, camera {w.FindActor("PotCam0").GetStateName()}";
            _o.WriteLine(line);
            // CUTFLIPBEGIN's sibling CutScene59 ends by triggering the Flipendo lesson (SpellLearnTrigger): Harry and the
            // camera then belong to the lesson.
            bool lesson = h.IsInState("SpellLearning");
            bool ok = !cs.bPlaying && Enumerable.Range(0, 7).All(i => cs.Cast[i].actorName == null || cs.Cast[i].bFinished)
                && (lesson || (h.IsInState("PlayerWalking") && w.FindActor("PotCam0").IsInState("Standardstate")));
            // CutScene57's cast 1 is Tut1McGonagall4, placed in the BSP's outside zone: she falls out of the world at
            // tick 2 (as in the original, intro@2 → destroyed 20), so after the snapshot restore her reference is None,
            // her thread (whose last line is CUE CutEnd) is finished empty and the other members wait for CUTEND forever.
            if (!ok && name == "CutScene57" && cs.Cast[1].actorName == null) { _o.WriteLine("  (CutScene57: cast 1 fell out of the world, expected)"); continue; }
            if (!ok) bad.Add(line);
        }
        Assert.Empty(bad);
    }

    /// <summary>
    /// Peeves (Tut1.tut1Peeves) through his Lev_Tut1 phases, each started by the corridor triggers (event tut1Peeves):
    /// FindPath over the level's HPath network (native 553), the flight to baseStation1, the camera grab that starts
    /// cutscenepee, the taunt, the station patrol, and four Flipendo hits.
    /// </summary>
    [SkippableFact]
    public void PeevesFollowsHisStationsAndTriggers()
    {
        var w = LoadTut1();
        StoryEngine.StopCutScenes(w);
        var p = (HP.Game.HP1.Tut1.tut1Peeves)w.FindActor("tut1peeves0");
        Assert.Equal("HPath_A3", p.FindPath(w.FindActor("HPath_A1"), "baseStation1")?.ObjectName.Text);
        Assert.Equal("baseStation1", p.FindPath(w.FindActor("HPath_A3"), "baseStation1")?.ObjectName.Text);
        Assert.Equal("baseStation4", p.FindPath(w.FindActor("HPath_B1"), "baseStation4")?.ObjectName.Text);
        Assert.Null(p.FindPath(w.FindActor("HPath_A1"), "NoSuchStation"));
        void Run(int n, Func<bool> until = null) { for (int t = 0; t < n && (until == null || !until()); t++) Step(w); }
        Run(30);
        Assert.Equal("waitforTrigger", p.GetStateName().Text);
        p.TriggerEvent("tut1Peeves", null, null);
        Run(60 * 30, () => p.IsInState("waitforTrigger2"));
        Assert.Equal("waitforTrigger2", p.GetStateName().Text);
        Assert.True((p.Location - w.FindActor("baseStation1").Location).Size() < 50f);
        var pee = (CutScene)w.FindActor("CutScene5");
        p.TriggerEvent("tut1Peeves", null, null);
        Run(60 * 15, () => p.IsInState("Taunt"));
        Assert.Equal("Taunt", p.GetStateName().Text);
        Assert.True(pee.bPlaying || !pee.bCanPlay, "the camera grab starts cutscenepee");
        p.TriggerEvent("tut1Peeves", null, null);
        Run(60 * 40, () => p.IsInState("atStation"));
        Assert.Equal("atStation", p.GetStateName().Text);
        for (int i = 0; i < 4; i++)
        {
            p.TakeSpellEffect(new spellFlip());
            Assert.Equal("shot", p.GetStateName().Text);
            Run(120);
        }
        Assert.Equal(0f, p.hitCount);
        Assert.Equal("patrol", p.GetStateName().Text); // dieing → its exit path (none set in Lev_Tut1) → patrol
    }
}
