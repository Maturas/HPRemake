using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.6 Ch2Skurge (goldens h2_6 ch2_arrival / ch2_ecto, tools/reflauncher2/scripts/h2/ch2_*.txt): Ch2Skurge entered from
/// Grandstaircase_hub in GSTATE060 at global frame 40 (map tick k = frame 40 + k). The arrival scene Ch2SkurgeIntro walks
/// Harry in and begins the challenge (ChallengeScoreManager 2000 at 2170); every ectoplasm leaves stateIdle in the second
/// map tick; EctoplasmaBIG3 (placed DrawScale 0.8, below its class default 1) restarts its growth from 0 over fGrowTime.
/// </summary>
public class H26SkurgeTests
{
    readonly ITestOutputHelper _o;
    public H26SkurgeTests(ITestOutputHelper o) { _o = o; }

    internal static readonly Dictionary<string, object> Ch2Travel = new() { ["CurrentGameState"] = "GSTATE060", ["PreviousLevelName"] = "Grandstaircase_hub" };

    static bool IsEcto(string cls) => cls == "Ectoplasma" || cls == "EctoplasmaBIG" || cls == "Ectoblob";

    /// <summary>Per-tick change log of the compared fields (keys as "Actor.Field"; harry as "Harry.Field").</summary>
    sealed class Tracker
    {
        public readonly HashSet<string> Seen = new();
        readonly Dictionary<string, string> _last = new();
        public void Note(int f, string k, string v)
        {
            if (_last.TryGetValue(k, out var o) && o == v) return;
            bool first = !_last.ContainsKey(k);
            _last[k] = v;
            if (!first) Seen.Add($"{f:00000} {k} = {v}");
        }

        public void Track(H22FlowTests.Run run, int f)
        {
            foreach (var e in run.World.AllActors<Ectoplasma>())
            {
                Note(f, e.ObjectName + ".@State", e.GetStateName().ToString());
                Note(f, e.ObjectName + ".bHidden", e.bHidden ? "True" : "False");
                Note(f, e.ObjectName + ".eVulnerableToSpell", e.eVulnerableToSpell.ToString());
                Note(f, e.ObjectName + ".aSlimedHPawn", e.aSlimedHPawn == null ? "None" : "harry");
            }
            var h = (harry)run.Host.PawnOf(0);
            Note(f, "Harry.@State", h.GetStateName().ToString());
            Note(f, "Harry.iEctoRefCount", h.iEctoRefCount.ToString());
            Note(f, "Harry.GroundSpeed", ((int)Math.Round(h.GroundSpeed)).ToString());
            Note(f, "Harry.HarryAnimSet", h.HarryAnimSet.ToString());
            Note(f, "Harry.bEctoFlashed", h.bEctoFlashed ? "True" : "False");
            Note(f, "Harry.bPlayedEctoKnockBack", h.bPlayedEctoKnockBack ? "True" : "False");
            Note(f, "Harry.Health", h.GetHealthCount().ToString());
            var m = run.World.AllActors<ChallengeScoreManager>().FirstOrDefault();
            if (m != null)
            {
                Note(f, "ChallengeScoreManager0.@State", m.GetStateName().ToString());
                Note(f, "ChallengeScoreManager0.nCurrScore", m.nCurrScore.ToString());
            }
        }
    }

    /// <summary>The recording's changes of the same fields after the arrival (frame > 40).</summary>
    static HashSet<string> Expected(string name, int from, int to)
    {
        var r = new HashSet<string>();
        foreach (var e in H23WillowTests.Events("h2_6", name))
        {
            if (e.f <= from || e.f > to) continue;
            string k = null;
            if (IsEcto(e.cls) && e.key is "@State" or "bHidden" or "eVulnerableToSpell") k = e.actor + "." + e.key;
            else if (IsEcto(e.cls) && e.key == "aSlimedHPawn") { r.Add($"{e.f:00000} {e.actor}.aSlimedHPawn = {(e.v == "None" ? "None" : "harry")}"); continue; }
            else if (e.cls == "harry" && e.key is "@State" or "iEctoRefCount" or "GroundSpeed" or "HarryAnimSet" or "bEctoFlashed" or "bPlayedEctoKnockBack") k = "Harry." + e.key;
            else if (e.cls == "StatusItemHealth" && e.key == "nCount") k = "Harry.Health";
            else if (e.cls == "ChallengeScoreManager" && e.key is "@State" or "nCurrScore") k = e.actor + "." + e.key;
            if (k != null) r.Add($"{e.f:00000} {k} = {e.v}");
        }
        return r;
    }

    void Report(HashSet<string> exp, HashSet<string> act)
    {
        foreach (var m in exp.Except(act).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}, extra {act.Except(exp).Count()}");
    }

    /// <summary>
    /// Golden ch2_arrival (no input): every ectoplasm's stateIdle → stateShowing/Hiding in map tick 2 (frame 42); the
    /// intro (CutScene1, bLevelLoadStarts) walks Harry to the first mark (stateMovingToLoc 54–95, GroundSpeed 80 while
    /// walking), Flitwick's lines, the fly-through, BeginChallenge 2170 (PlayerWalking, ChallengeInProgress, 2000, then −1
    /// per second). EctoplasmaBIG3's growth: DrawScale = time in stateShowing / fGrowTime until its class default (1.0).
    /// </summary>
    [SkippableFact]
    public void Ch2ArrivalBeginsTheChallenge()
    {
        const int last = 3000;
        var exp = Expected("ch2_arrival", 40, last - 1);
        var gold = H23WillowTests.Events("h2_6", "ch2_arrival").Where(e => e.actor == "EctoplasmaBIG3" && e.key == "DrawScale" && e.f > 40)
            .ToDictionary(e => e.f, e => float.Parse(e.v, System.Globalization.CultureInfo.InvariantCulture));
        var tr = new Tracker();
        var big3 = new Dictionary<int, float>();
        var r = H24TransitionTests.Leg("Ch2Skurge", Ch2Travel, 40, last, null, null, (run, f) =>
        {
            tr.Track(run, f);
            var b = run.World.FindActor("EctoplasmaBIG3");
            if (b != null) big3[f] = b.DrawScale;
        });
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        var act = new HashSet<string>(tr.Seen.Where(x => int.Parse(x.Substring(0, 5)) < last));
        Report(exp, act);
        foreach (var f in new[] { 43, 100, 200, 341, 342, 343 })
            _o.WriteLine($"BIG3 DrawScale {f}: ours {(big3.TryGetValue(f, out var a) ? a : -1)} golden {(gold.TryGetValue(f, out var g) ? g : -1)}");
        Assert.Empty(exp.Except(act));
        Assert.Empty(act.Except(exp));
        foreach (var (f, g) in gold) Assert.InRange(big3[f], g - 1e-4f, g + 1e-4f);
    }

    /// <summary>
    /// Golden ch2_ecto: Skurge given (debug console) 2200; Up 2200–2300 touches CutScene12 (Flitwick on the ectoplasm,
    /// 2258–2998). Teleport to (0,700) facing south 3000; LeftMouse 3010 locks EctoplasmaBIG8 at once, release 3080 →
    /// spellSkurge 3085 → hit 3105 (stateHiding, Event EctoBlock0: Mover65 opens 3106, EctoplasmaBIG9 hides), both hidden
    /// 3157 (DrawScale 1 − t/0.85). Teleport to (80,−1060) 3300, Up 3360–3600 across Ectoplasma4: touch 3386 (EctoRefAdd:
    /// GroundSpeed 50, ecto anim set), its 0.5 s timer hurts 10 × 1.2 (DifficultyEasy) = 12 per tick from 3401 (the first
    /// one flashes and knocks back: bEctoFlashed, bPlayedEctoKnockBack), out of it 3520 (EctoRefSub restores 210).
    /// </summary>
    [SkippableFact]
    public void SkurgeClearsTheDoorwayAndTheFloorEctoplasmHurts()
    {
        const int last = 3700;
        var exp = Expected("ch2_ecto", 40, last - 1);
        var tr = new Tracker();
        int lockF = -1, castF = -1;
        var r = H24TransitionTests.Leg("Ch2Skurge", Ch2Travel, 40, last, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2200] = run => ((harry)run.Host.PawnOf(0)).AddToSpellBook(typeof(spellSkurge)),
            [3000] = run => Place(run, 0f, 700f, 812.5f),
            // The recording teleports to (80,−1060,440); FarMoveActor's FindSpot pushes Harry 14.25 uu south off GridMover0
            // there (launcher log: now at (80,−1074.25,440)), ours 12.25 (the zero-extent trace meets the rotated mover's
            // face 2 uu further north: open item, H2.6.md). Placed where the original's FindSpot put him.
            [3300] = run => Place(run, 80f, -1074.25f, 440f),
        }, (run, f) =>
        {
            tr.Track(run, f);
            var h = (harry)run.Host.PawnOf(0);
            if (lockF < 0 && h.SpellCursor?.aCurrentTarget?.ObjectName == "EctoplasmaBIG8") lockF = f;
            if (castF < 0 && run.World.AllActors<spellSkurge>().Any()) castF = f;
            var m = run.World.FindActor("Mover65") as Mover;
            if (m != null) tr.Note(f, "Mover65.KeyNum", m.KeyNum.ToString());
        }, f => new List<DeviceInput> { new DeviceInput {
            aForward = (f >= 2200 && f < 2300) || (f >= 3360 && f < 3600) ? 1f : 0f,
            Buttons = f >= 3010 && f < 3080 ? DeviceButtons.AltFire : 0,
            Pressed = f == 3010 ? DeviceButtons.AltFire : 0 } });
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("Ecto") || k.Key.Contains("Skurge") || k.Key.Contains("harry")).Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        var mover = H23WillowTests.Events("h2_6", "ch2_ecto").Where(e => e.actor == "Mover65" && e.key == "KeyNum" && e.f > 40).Select(e => $"{e.f:00000} Mover65.KeyNum = {e.v}");
        exp.UnionWith(mover);
        var act = new HashSet<string>(tr.Seen.Where(x => int.Parse(x.Substring(0, 5)) < last));
        Report(exp, act);
        _o.WriteLine($"lock {lockF} (3010), cast {castF} (3085)");
        Assert.Equal(3010, lockF);
        Assert.Equal(3085, castF);
        Assert.Empty(exp.Except(act));
        Assert.Empty(act.Except(exp));
    }

    /// <summary>
    /// Golden ch2_challenge: the ten ChallengeStars (teleports every 60 frames from 2300; +200 each when the pickup ends, 18
    /// frames after the touch; StatusItemStars 1..10 of 10), FinalStar1 at 3000 (EndChallenge, Idle), CutScene3
    /// Ch2SkurgeEnd → Tally 3168 (mastered: 200 + 50 points, 22 per tick), PostTallyHold 3352, PostTallyHoldPoints 3592,
    /// LevelExit → Entryhall_hub 3892 with 250 Gryffindor points. Compared exactly up to the final star, the tally relative
    /// to its start (as Ch1).
    /// </summary>
    [SkippableFact]
    public void Ch2ChallengeAllStarsMastered()
    {
        var keys = new[] { "@State", "nCurrScore", "nHighScore", "nAwardGryffPoints", "bFirstTime", "bMastered" };
        var evs = H23WillowTests.Events("h2_6", "ch2_challenge");
        var exp = evs.Where(e => e.f > 40 && e.cls == "ChallengeScoreManager" && keys.Contains(e.key)).Select(e => (e.f, e.key, e.v)).ToList();
        var stars = evs.Where(e => e.f > 40 && e.cls == "StatusItemStars").Select(e => (e.f, e.key, e.v)).ToList();
        var tp = new (float x, float y, float z)[] { (320.0f, -1616.3f, 424.6f), (-1472.0f, -2048.6f, 224.6f), (-1152.2f, -2048.2f, 233.9f),
            (-318.8f, -639.4f, 96.6f), (1152.0f, 1215.4f, -223.4f), (512.1f, 2208.0f, -701.4f), (96.8f, 2719.4f, -927.4f),
            (322.3f, -639.7f, -479.4f), (-702.8f, 896.5f, -543.4f), (-700.9f, 1056.0f, -223.4f) };
        var before = new Dictionary<int, Action<H22FlowTests.Run>>();
        for (int i = 0; i < tp.Length; i++) { var p = tp[i]; before[2300 + 60 * i] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), p.x, p.y, p.z, 49152); }
        before[3000] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), 0.4f, -42.6f, -740f, 49152);
        var act = new List<(int f, string k, string v)>();
        var starAct = new List<(int f, string k, string v)>();
        var last = new Dictionary<string, string>();
        var r = H24TransitionTests.Leg("Ch2Skurge", Ch2Travel, 40, 4000, null, before, (run, f) =>
        {
            void Note(List<(int, string, string)> into, string k, string v) { if (last.TryGetValue(k, out var o) && o == v) return; bool first = !last.ContainsKey(k); last[k] = v; if (!first) into.Add((f, k, v)); }
            var m = run.World.AllActors<ChallengeScoreManager>().FirstOrDefault();
            if (m != null)
            {
                Note(act, "@State", m.GetStateName().ToString());
                Note(act, "nCurrScore", m.nCurrScore.ToString());
                Note(act, "nHighScore", m.nHighScore.ToString());
                Note(act, "nAwardGryffPoints", m.nAwardGryffPoints.ToString());
                Note(act, "bFirstTime", m.bFirstTime ? "True" : "False");
                Note(act, "bMastered", m.bMastered ? "True" : "False");
            }
            var h = (harry)run.Host.PawnOf(0);
            var si = h.managerStatus.GetStatusGroup(typeof(StatusGroupStars))?.GetStatusItem(typeof(StatusItemStars));
            if (si != null) { Note(starAct, "nCount", si.nCount.ToString()); Note(starAct, "nMaxCount", si.nMaxCount.ToString()); }
        });
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        int ourTally = act.FirstOrDefault(x => x.k == "@State" && x.v == "Tally").f;
        int shift = 3168 - ourTally;
        var e1 = new HashSet<string>(exp.Select(x => $"{x.f:00000} {x.key} = {x.v}"));
        var a1 = new HashSet<string>(act.Where(x => x.f != r.Ticks).Select(x => $"{(x.f > 3000 ? x.f + shift : x.f):00000} {x.k} = {x.v}"));
        Report(e1, a1);
        int gryff = ((harry)r.Host.PawnOf(0)).managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount;
        _o.WriteLine($"tally {ourTally} (3168), shift {shift}; travel {r.Travel} at {r.Ticks} (3892); Gryffindor {gryff} (250)");
        _o.WriteLine("stars expected " + string.Join(" ", stars.Select(x => $"{x.f}:{x.key}={x.v}")));
        _o.WriteLine("stars actual   " + string.Join(" ", starAct.Select(x => $"{x.f}:{x.k}={x.v}")));
        Assert.Equal(stars.Select(x => (x.f, x.key, x.v)).ToList(), starAct.Select(x => (x.f, x.k, x.v)).ToList());
        Assert.InRange(shift, 0, 3);
        Assert.Empty(e1.Except(a1));
        Assert.Empty(a1.Except(e1));
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(3892, r.Ticks + shift);
        Assert.Equal(250, gryff);
    }

    /// <summary>
    /// The weapon bone (H2.6): the original's Harry in Ch2Skurge's first tick (idle_1 frame 0, at (−2.606, 1364.587,
    /// 813.137) facing south) has WeaponLoc (16.6687, 1359.6301, 809.4208) and WeaponRot (1763, −31487, −29003)
    /// (reflauncher2 trace of Pawn.WeaponLoc/WeaponRot, exploratory run h2_6x\wl). The roll sign and the truncation
    /// decide where spells start (the wand tip = WeaponLoc + 20 uu along the rotation's Z): Skurge in ch2_ecto.
    /// </summary>
    [SkippableFact]
    public void HarrysWandBoneMatchesTheOriginal()
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), "Ch2Skurge", null);
        var host = new SimHost(w);
        host.AddPlayer(0);
        var h = (harry)host.PawnOf(0);
        Assert.True(h.UpdateWeaponCoords());
        _o.WriteLine($"loc {h.Location} anim {h.AnimSequence} {h.AnimFrame} weapon {h.WeaponLoc} {h.WeaponRot}");
        Assert.InRange(h.WeaponLoc.X, 16.6677f, 16.6697f);
        Assert.InRange(h.WeaponLoc.Y, 1359.6291f, 1359.6311f);
        Assert.InRange(h.WeaponLoc.Z, 809.4198f, 809.4218f);
        Assert.Equal(new Rotator(1763, -31487, -29003), h.WeaponRot);
    }

    /// <summary>The recording's teleport. Its yaw (49152) does not hold in the original: Harry keeps facing where the
    /// camera faces (48319 in the golden trace before and after), so only the location is set here.</summary>
    static void Place(H22FlowTests.Run run, float x, float y, float z)
    {
        var h = (harry)run.Host.PawnOf(0);
        H23WillowTests.Teleport(h, x, y, z, h.Rotation.Yaw);
    }
}
