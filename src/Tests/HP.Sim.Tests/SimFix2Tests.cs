using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Fixes from the stable-build play test (2026-11-12 evening, work/M4_5_PROGRESS_sim2.md): co-op cameras after cut
/// scenes and snapshot restores, the wand across travel, deaths outside the damage path.
/// </summary>
public class SimFix2Tests
{
    readonly ITestOutputHelper _o;
    public SimFix2Tests(ITestOutputHelper o) { _o = o; }

    /// <summary>The Unity host's co-op camera (HPSimulation.GiveOwnCamera): a BaseCam of the same class per co-op Harry.</summary>
    static void GiveOwnCamera(World w, Harry pawn, BaseCam shared)
    {
        var cam = (BaseCam)w.SpawnActor(shared.GetType(), pawn, Name.None, pawn.Location + new Vector(-80f, 0f, 60f), pawn.Rotation, null);
        cam.P = pawn;
        pawn.ViewTarget = cam;
        pawn.Cam = cam;
    }

    static Harry[] ThreePlayers(out World w, out SimHost host)
    {
        w = MagicHarness.LoadTut1(out var h);
        host = new SimHost(w) { PlayerClass = typeof(Harry) };
        Assert.True(host.AddPlayer(1));
        Assert.True(host.AddPlayer(2));
        var players = new[] { (Harry)host.PawnOf(0), (Harry)host.PawnOf(1), (Harry)host.PawnOf(2) };
        var shared = players[0].Cam;
        Assert.NotNull(shared);
        GiveOwnCamera(w, players[1], shared);
        GiveOwnCamera(w, players[2], shared);
        for (int t = 0; t < 10; t++) { for (int s = 0; s < 3; s++) w.SetInput(s, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        return players;
    }

    void AssertOwnCameras(Harry[] players, string when)
    {
        for (int s = 0; s < 3; s++)
        {
            var p = players[s];
            _o.WriteLine($"{when}: player {s + 1} {p.ObjectName} cam {p.Cam?.ObjectName} (P {p.Cam?.P?.ObjectName}) target {p.StandardTarget?.ObjectName} (P {p.StandardTarget?.P?.ObjectName})");
            Assert.Same(p, p.StandardTarget.P);
            if (s > 0) Assert.Same(p, p.Cam.P);
        }
        Assert.NotSame(players[0].Cam, players[1].Cam);
        Assert.NotSame(players[1].Cam, players[2].Cam);
    }

    /// <summary>
    /// Three players across a cut scene (capture: CutDoIdle + CoopCutScene.Capture, release: CutRelease →
    /// PlayerWalking.BeginState) and across a snapshot restore: every co-op Harry keeps its own camera and camera
    /// target (labelled co-op; the original takes the first BaseCam / first player Harry).
    /// </summary>
    [SkippableFact]
    public void CoopCamerasSurviveCutScenesAndRestores()
    {
        var players = ThreePlayers(out var w, out var host);
        AssertOwnCameras(players, "joined");
        var cs = w.AllActors<CutScene>().First();
        cs.PlayerHarry = players[0];
        players[0].CutDoIdle();
        CoopCutScene.Capture(cs);
        for (int t = 0; t < 30; t++) { for (int s = 0; s < 3; s++) w.SetInput(s, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        players[0].CutRelease();
        CoopCutScene.Release(cs);
        for (int t = 0; t < 30; t++) { for (int s = 0; s < 3; s++) w.SetInput(s, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        AssertOwnCameras(players, "after the cut scene");

        var snap = host.Snapshot();
        for (int t = 0; t < 30; t++) { for (int s = 0; s < 3; s++) w.SetInput(s, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        host.Restore(snap);
        players = new[] { (Harry)host.PawnOf(0), (Harry)host.PawnOf(1), (Harry)host.PawnOf(2) };
        for (int t = 0; t < 30; t++) { for (int s = 0; s < 3; s++) w.SetInput(s, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        AssertOwnCameras(players, "after the restore");
    }

    /// <summary>
    /// Travel (Hp1LevelFlow.CaptureTravel/ApplyTravel): a Harry that leaves a map without a weapon and with no health
    /// does not take the next map's wand away (actor references are not carried) and starts with his default Health
    /// (Engine.PlayerPawn.TravelPostAccept); the plain travel values (beans) are carried.
    /// </summary>
    [SkippableFact]
    public void TravelKeepsTheWandAndRestoresHealth()
    {
        var w1 = MagicHarness.LoadTut1(out var h1);
        h1.Weapon = null;
        h1.Health = 0;
        h1.numBeans = 7;
        var values = Hp1LevelFlow.CaptureTravel(h1, Tut1.Registry());
        Assert.DoesNotContain(values.Keys, k => k.Equals("Weapon", StringComparison.OrdinalIgnoreCase));
        var w2 = MagicHarness.LoadTut1(out var h2);
        var wand = h2.Weapon;
        int health = h2.Health;
        Assert.NotNull(wand);
        Hp1LevelFlow.ApplyTravel(h2, values);
        Assert.Same(wand, h2.Weapon);
        Assert.Equal(health, h2.Health);
        Assert.Equal(7, h2.numBeans);
    }

    /// <summary>
    /// A Harry killed outside the damage path (Pawn.FellOutOfWorld → Died → Engine.PlayerPawn.Dying): hidden at once,
    /// frozen for a second (a press then does nothing), afterwards Fire asks for the load (LoadSelectedSlot, the host's
    /// stand-in for PlayerPawn.Dying.Fire → ShowLoadMenu).
    /// </summary>
    [SkippableFact]
    public void HarryDeadOutsideTheDamagePathAsksForTheLoadOnFire()
    {
        var w = MagicHarness.LoadTut1(out var h);
        for (int t = 0; t < 5; t++) { w.SetInput(0, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        h.FellOutOfWorld();
        Assert.True(h.IsInState("Dying"), h.GetStateName().ToString());
        Assert.True(h.bHidden);
        var fire = InputMapping.ToUE1(new DeviceInput { Buttons = DeviceButtons.Fire, Pressed = DeviceButtons.Fire }, MagicHarness.Dt);
        bool Load() => w.Events.Any(e => e.Kind == SimEventKind.Custom && e.Asset == baseHarry.LoadSelectedSlotEvent);
        w.SetInput(0, fire); w.Tick(MagicHarness.Dt);
        Assert.False(Load(), "load requested while frozen");
        for (int t = 0; t < 70; t++) { w.SetInput(0, InputFrame.Empty); w.Tick(MagicHarness.Dt); }
        bool load = false;
        w.SetInput(0, fire); w.Tick(MagicHarness.Dt);
        load = Load();
        Assert.True(load, "no LoadSelectedSlot request after Fire");
    }

    /// <summary>
    /// Every sound the hand ports name ("HPSounds.…" literals in src/Lib/HP.Game.HP1/Ported, all chapters; the front
    /// end's HPMenu is the frontend agent's) exists in the original packages under that path, as
    /// SimFixTests.Chapter2SoundsResolveInThePackages does for Chapter 2: the compiled packages are the reference, not the
    /// script source (e.g. the trolls' critters2_sfx). A miss lists where an object of that name lives.
    /// </summary>
    [SkippableFact]
    public void AllPortedSoundsResolveInThePackages()
    {
        var gd = Unreal.Formats.Tests.TestData.RequireHP1();
        var dir = Path.Combine(Unreal.Formats.Tests.TestData.RepoRoot, "src", "Lib", "HP.Game.HP1", "Ported");
        var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
        // A literal followed by "+" is a prefix the code completes (wipe_mouth + 1..4): it must resolve with a suffix.
        var rx = new System.Text.RegularExpressions.Regex(@"""(HPSounds\.[A-Za-z0-9_.]+)""(\s*\+)?");
        foreach (var f in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains(Path.DirectorySeparatorChar + "HPMenu" + Path.DirectorySeparatorChar)) continue;
            foreach (System.Text.RegularExpressions.Match m in rx.Matches(File.ReadAllText(f)))
                names.TryAdd(m.Groups[1].Value + (m.Groups[2].Success ? "*" : ""), Path.GetRelativePath(dir, f));
        }
        Assert.NotEmpty(names);
        var pkg = gd.Packages.Get("HPSounds");
        var bad = new List<string>();
        foreach (var (n, file) in names)
        {
            if (n.EndsWith("*"))
            {
                var pre = n.TrimEnd('*');
                bool any = false;
                foreach (var suf in new[] { "1", "2", "01", "02", "a", "wood1", "" })
                    if (!pre.EndsWith(".") && gd.Packages.Resolve(pre + suf, "Sound", out _, out _)) { any = true; break; }
                if (pre.EndsWith(".")) any = pkg.Exports.Any(e => pkg.ObjectPath(e.Index + 1).StartsWith(pre.Substring("HPSounds.".Length), StringComparison.OrdinalIgnoreCase));
                if (any) continue;
            }
            else if (gd.Packages.Resolve(n, "Sound", out _, out _)) continue;
            string obj = n.TrimEnd('*').Substring(n.TrimEnd('*').LastIndexOf('.') + 1);
            var where = pkg.Exports.Where(e => e.Name.Equals(obj, StringComparison.OrdinalIgnoreCase))
                .Select(e => pkg.ObjectPath(e.Index + 1)).ToList();
            bad.Add($"{file}: {n} -> {(where.Count > 0 ? string.Join(" | ", where) : "not found")}");
        }
        _o.WriteLine($"{names.Count} sounds");
        foreach (var b in bad) _o.WriteLine("MISSING " + b);
        Assert.Empty(bad);
    }
}
