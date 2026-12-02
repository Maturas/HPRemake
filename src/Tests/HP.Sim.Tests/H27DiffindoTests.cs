using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.7 Ch3Diffindo (goldens h2_7, tools/reflauncher2/scripts/h2/ch3_*.txt): Ch3Diffindo entered from Grounds_hub in
/// GSTATE090 at global frame 40 (map tick k = frame 40 + k; docs/milestones/H2.7.md).
/// </summary>
public class H27DiffindoTests
{
    readonly ITestOutputHelper _o;
    public H27DiffindoTests(ITestOutputHelper o) { _o = o; }

    internal static readonly Dictionary<string, object> Ch3Travel = new() { ["CurrentGameState"] = "GSTATE090", ["PreviousLevelName"] = "Grounds_hub" };

    static readonly HashSet<string> StateClasses = new() { "Ectoplasma", "EctoplasmaBIG", "firecrabSmall", "firecrabLarge", "Hedwig", "GNOME", "CutScene", "ChallengeScoreManager" };

    /// <summary>The recording's changes of the compared fields (frame &gt; 40): @State of the classes above and harry,
    /// ChallengeScoreManager.nCurrScore, Mover KeyNum, SavePoint bActive.</summary>
    internal static HashSet<string> Expected(string name, int to)
    {
        var r = new HashSet<string>();
        foreach (var e in H23WillowTests.Events("h2_7", name))
        {
            if (e.f <= 40 || e.f > to) continue;
            string k = null;
            if (e.key == "@State" && StateClasses.Contains(e.cls)) k = e.actor + ".@State";
            else if (e.cls == "harry" && e.key == "@State") k = "Harry.@State";
            else if (e.cls == "ChallengeScoreManager" && e.key == "nCurrScore") k = e.actor + ".nCurrScore";
            else if (e.cls == "Mover" && e.key == "KeyNum") k = e.actor + ".KeyNum";
            else if (e.cls == "SavePoint" && e.key == "bActive") k = e.actor + ".bActive";
            if (k != null) r.Add($"{e.f:00000} {k} = {e.v}");
        }
        return r;
    }

    internal sealed class Tracker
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
            foreach (var a in run.World.Actors)
            {
                if (a == null || a.bDeleteMe) continue;
                string cls = a.GetType().Name;
                if (StateClasses.Contains(cls)) Note(f, a.ObjectName + ".@State", a.GetStateName().ToString());
                if (a.GetType() == typeof(Mover)) Note(f, a.ObjectName + ".KeyNum", ((Mover)a).KeyNum.ToString());
                if (a is SavePoint sp) Note(f, a.ObjectName + ".bActive", sp.bActive ? "True" : "False");
                if (a is ChallengeScoreManager m) Note(f, a.ObjectName + ".nCurrScore", m.nCurrScore.ToString());
            }
            Note(f, "Harry.@State", run.Host.PawnOf(0).GetStateName().ToString());
        }
    }

    void Report(HashSet<string> exp, HashSet<string> act)
    {
        foreach (var m in exp.Except(act).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("missing " + m);
        foreach (var m in act.Except(exp).OrderBy(x => x, StringComparer.Ordinal).Take(40)) _o.WriteLine("extra   " + m);
        _o.WriteLine($"expected {exp.Count}, matched {exp.Intersect(act).Count()}, extra {act.Except(exp).Count()}");
    }

    /// <summary>
    /// Golden ch3_arrival (no input): the ectoplasm and the fire crab leave stateIdle in map tick 2; Ch3DiffindoIntro
    /// (bLevelLoadStarts) runs 54–3414, walking Harry twice (stateMovingToLoc 54–122, 174–289), Mover3/Mover11 open 175,
    /// the save points activate 642; BeginChallenge 3395 (PlayerWalking, ChallengeInProgress, 1500, then −1 per second);
    /// the gnomes stand during the scene (stateJustStandThere 54, stateIdle 3395).
    /// </summary>
    [SkippableFact]
    public void Ch3ArrivalBeginsTheChallenge()
    {
        const int last = 3600;
        var exp = Expected("ch3_arrival", last - 1);
        var tr = new Tracker();
        var r = H24TransitionTests.Leg("Ch3Diffindo", Ch3Travel, 40, last, null, null, (run, f) => tr.Track(run, f));
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        foreach (var kv in Unported.Calls().Take(40)) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        var act = new HashSet<string>(tr.Seen.Where(x => int.Parse(x.Substring(0, 5)) < last));
        // After BeginChallenge the gnomes finish a random idle anim (GNOME.stateIdle: PlayIdleAnim's Rand(7), then
        // FinishAnim) before they patrol: random-stream driven (H2.5 open item), so not compared after 3395.
        static bool RandomGnome(string x) => x.Contains(" GNOME") && int.Parse(x.Substring(0, 5)) > 3395;
        exp.RemoveWhere(RandomGnome);
        act.RemoveWhere(RandomGnome);
        Report(exp, act);
        Assert.Empty(exp.Except(act));
        Assert.Empty(act.Except(exp));
    }
    /// <summary>
    /// Golden ch3_challenge: the fourteen ChallengeStars (teleports every 60 frames from 3500; StatusItemStars 1..14 of
    /// 14, each 18 frames after the touch), FinalStar0 at 4400 (EndChallenge, Idle), CutScene3 Ch3DiffindoEnd → Tally
    /// 5104 (mastered: award 250), PostTallyHold 5293, PostTallyHoldPoints 5533, then (5 s timer) Idle and LevelExit →
    /// Grounds_hub at 5833 — the recording ends at 5820 (re-entering Grounds_hub, where the chain started, crashes the
    /// launcher; its log shows the LoadMap). Compared exactly up to the final star, the tally relative to its start.
    /// </summary>
    [SkippableFact]
    public void Ch3ChallengeAllStarsMastered()
    {
        var keys = new[] { "@State", "nCurrScore", "nHighScore", "nAwardGryffPoints", "bFirstTime", "bMastered" };
        var evs = H23WillowTests.Events("h2_7", "ch3_challenge");
        var exp = evs.Where(e => e.f > 40 && e.f < 5820 && e.cls == "ChallengeScoreManager" && keys.Contains(e.key)).Select(e => (e.f, e.key, e.v)).ToList();
        var stars = evs.Where(e => e.f > 40 && e.cls == "StatusItemStars").Select(e => (e.f, e.key, e.v)).ToList();
        var tp = new (float x, float y, float z)[] { (-1022.5f, -1088.3f, -347.7f), (-1.0f, -672.2f, -62.3f), (-3777.3f, 127.7f, 54.7f),
            (-3104.2f, -2687.3f, 161.7f), (2175.6f, -510.2f, -218.3f), (1022.9f, -1727.2f, -94.3f), (0.5f, -2241.3f, -94.3f),
            (-1024.9f, -1984.4f, 193.7f), (-3103.8f, -360.2f, 290.2f), (-1598.4f, 1089.4f, 293.7f), (2175.5f, -1150.7f, -86.7f),
            (-1024.7f, -1981.8f, -86.7f), (-1824.3f, -1406.3f, 201.3f), (1011.6f, 5.8f, -334.3f) };
        var before = new Dictionary<int, Action<H22FlowTests.Run>>();
        for (int i = 0; i < tp.Length; i++) { var p = tp[i]; before[3500 + 60 * i] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), p.x, p.y, p.z, 49152); }
        before[4400] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), -0.3f, 1487.1f, -10f, 49152);
        var act = new List<(int f, string k, string v)>();
        var starAct = new List<(int f, string k, string v)>();
        var last = new Dictionary<string, string>();
        var r = H24TransitionTests.Leg("Ch3Diffindo", Ch3Travel, 40, 5999, null, before, (run, f) =>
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
        int shift = 5104 - ourTally;
        var e1 = new HashSet<string>(exp.Select(x => $"{x.f:00000} {x.key} = {x.v}"));
        var a1 = new HashSet<string>(act.Where(x => x.f + (x.f > 4400 ? shift : 0) < 5820).Select(x => $"{(x.f > 4400 ? x.f + shift : x.f):00000} {x.k} = {x.v}"));
        Report(e1, a1);
        _o.WriteLine($"tally {ourTally} (5104), shift {shift}; travel {r.Travel} at {r.Ticks}");
        _o.WriteLine("stars expected " + string.Join(" ", stars.Select(x => $"{x.f}:{x.key}={x.v}")));
        _o.WriteLine("stars actual   " + string.Join(" ", starAct.Select(x => $"{x.f}:{x.k}={x.v}")));
        Assert.Equal(stars.Select(x => (x.f, x.key, x.v)).ToList(), starAct.Select(x => (x.f, x.k, x.v)).ToList());
        Assert.InRange(shift, 0, 3);
        Assert.Empty(e1.Except(a1));
        Assert.Empty(a1.Except(e1));
        Assert.Equal("Grounds_hub", Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(5833, r.Ticks + shift);
    }
    /// <summary>The object name of a traced object reference (Class'Package.Name' → Name).</summary>
    internal static string RefName(string v)
    {
        int q = v.IndexOf('\'');
        if (q < 0) return v;
        var inner = v.Substring(q + 1).TrimEnd('\'');
        return inner.Substring(inner.LastIndexOf('.') + 1);
    }

    /// <summary>Change tracker for the aimed goldens: "frame key = value" on every change after the first value.</summary>
    internal sealed class Changes
    {
        public readonly HashSet<string> Seen = new();
        readonly Dictionary<string, string> _last = new();
        public bool Note(int f, string k, string v, bool record = true)
        {
            if (_last.TryGetValue(k, out var o) && o == v) return false;
            bool first = !_last.ContainsKey(k);
            _last[k] = v;
            if (!first && record) Seen.Add($"{f:00000} {k} = {v}");
            return !first;
        }
    }

    /// <summary>
    /// Golden ch3_rope (the launcher script replayed on the sim: teleports, camera turns and pitch sweeps by mousehold,
    /// LeftMouse): DiffindoWeb3 locked the frame LeftMouse goes down (3530), cast 3625 (release 3620 + the Cast notify),
    /// hit 3652 (stateHitByDiffindo, the impact sound), destroyed 3668 (fDiffindoTimer 0.25 s); DiffindoRope14
    /// (Drawbridge01's rope) locked 4314 as the pitch sweep crosses it, the possible target lost 4339 (the lock holds),
    /// cast 4425, hit 4467, destroyed 4483 → Event Drawbridge01: CutScene18 4483–4633 (Harry stateCutIdle 4483,
    /// PlayerWalking 4604), Mover4 (the drawbridge) KeyNum 1 at 4484.
    /// </summary>
    [SkippableFact]
    public void Ch3DiffindoCutsTheWebAndTheDrawbridgeRope()
    {
        var exp = new HashSet<string>();
        foreach (var e in H23WillowTests.Events("h2_7", "ch3_rope"))
        {
            if (e.f <= 3400) continue;
            if (e.cls == "SpellCursor" && e.key is "@State" or "aCurrentTarget" or "aPossibleTarget") exp.Add($"{e.f:00000} cursor.{e.key} = {RefName(e.v)}");
            else if (e.cls == "baseWand" && e.key == "LastCastedSpell" && e.v != "None") exp.Add($"{e.f:00000} cast");
            else if (e.cls == "harry" && e.key == "@State") exp.Add($"{e.f:00000} harry = {e.v}");
            else if (e.actor == "CutScene18" && e.key == "bPlaying") exp.Add($"{e.f:00000} CutScene18 = {e.v}");
            else if (e.actor == "Mover4" && e.key == "KeyNum") exp.Add($"{e.f:00000} Mover4 = {e.v}");
        }
        foreach (var e in H23WillowTests.Events("h2_7", "ch3_rope", "playsound"))
            if (e.f > 3400 && e.cls.StartsWith("Diffindo") && e.v.Contains("stateHitByDiffindo.BeginState")) exp.Add($"{e.f:00000} hit {e.actor}");
        foreach (var e in H23WillowTests.Events("h2_7", "ch3_rope", "destroy"))
            if (e.f > 3400 && e.cls.StartsWith("Diffindo")) exp.Add($"{e.f:00000} destroyed {e.actor}");

        var sc = LauncherScript.Load("ch3_rope");
        var ch = new Changes();
        var act = ch.Seen;
        var props = new List<HDiffindo>();
        var gone = new HashSet<HDiffindo>();
        Actor lastCast = null;
        H24TransitionTests.Leg("Ch3Diffindo", Ch3Travel, 40, 4800, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            if (props.Count == 0) props.AddRange(run.World.AllActors<HDiffindo>());
            var c = h.SpellCursor;
            bool rec = f > 3400;
            ch.Note(f, "cursor.@State", c.GetStateName().ToString(), rec);
            ch.Note(f, "cursor.aCurrentTarget", c.aCurrentTarget?.ObjectName.ToString() ?? "None", rec);
            ch.Note(f, "cursor.aPossibleTarget", c.aPossibleTarget?.ObjectName.ToString() ?? "None", rec);
            ch.Note(f, "harry", h.GetStateName().ToString(), rec);
            ch.Note(f, "CutScene18", (run.World.FindActor("CutScene18") as CutScene)?.bPlaying == true ? "True" : "False", rec);
            ch.Note(f, "Mover4", ((Mover)run.World.FindActor("Mover4")).KeyNum.ToString(), rec);
            var spell = (h.Weapon as baseWand)?.LastCastedSpell;
            if (spell != null && spell != lastCast) { act.Add($"{f:00000} cast"); lastCast = spell; }
            foreach (var p in props)
            {
                if (ch.Note(f, "state " + p.ObjectName, p.GetStateName().ToString(), false) && p.GetStateName() == "stateHitByDiffindo") act.Add($"{f:00000} hit {p.ObjectName}");
                if (p.bDeleteMe && gone.Add(p)) act.Add($"{f:00000} destroyed {p.ObjectName}");
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        foreach (var s in sc.Skipped) _o.WriteLine("skipped " + s);
        Report(exp, act);
        Assert.Empty(exp.Except(act));
        Assert.Empty(act.Except(exp));
    }

    internal static readonly Dictionary<string, object> Ch4Travel =new() { ["CurrentGameState"] = "GSTATE140", ["PreviousLevelName"] = "Grandstaircase_hub" };

    /// <summary>
    /// Golden ch4_arrival (Grandstaircase_hub direct, SetGState GSTATE140, TriggerChangeLevel4 ChangeLevelCh4Spongify at
    /// 40; no input): the ectoplasm and the fire crabs leave stateIdle in map tick 2; Ch4SpongifyIntro 54–2304 (Harry's
    /// walk 54–99; the crabs and Hedwig CutIdle; the gnomes stand), BeginChallenge 2277 (PlayerWalking,
    /// ChallengeInProgress). Every SpongifyPad is disabled and hidden from the load on (traced per tick: stateDisabled
    /// at 40, stateWaitForEvent only for pads with bEnableOnEvent). Gnome changes after 2277 are random (as Ch3).
    /// </summary>
    [SkippableFact]
    public void Ch4ArrivalBeginsTheChallenge()
    {
        const int last = 3600;
        var exp = Expected("ch4_arrival", last - 1);
        var tr = new Tracker();
        var pads = new List<string>();
        var r = H24TransitionTests.Leg("Ch4Spongify", Ch4Travel, 40, last, null, null, (run, f) =>
        {
            tr.Track(run, f);
            if (f == 41)
                foreach (var p in run.World.AllActors<SpongifyPad>())
                    if (p.GetStateName().ToString() != "stateDisabled" || !p.bHidden) pads.Add($"{p.ObjectName} {p.GetStateName()} hidden {p.bHidden}");
        });
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        var act = new HashSet<string>(tr.Seen.Where(x => int.Parse(x.Substring(0, 5)) < last));
        static bool RandomGnome(string x) => x.Contains(" GNOME") && int.Parse(x.Substring(0, 5)) > 2277;
        exp.RemoveWhere(RandomGnome);
        act.RemoveWhere(RandomGnome);
        Report(exp, act);
        foreach (var p in pads) _o.WriteLine("pad not disabled: " + p);
        Assert.Empty(pads);
        Assert.Empty(exp.Except(act));
        Assert.Empty(act.Except(exp));
    }
    /// <summary>
    /// Golden ch4_challenge: the ten ChallengeStars (teleports every 60 frames from 2400; StatusItemStars 1..10 of 10),
    /// FinalStar0 at 3100 (Idle), CutScene2 Ch4SpongifyEnd → Tally 4154 (mastered, award 250), PostTallyHold 4343,
    /// PostTallyHoldPoints 4583, LevelExit → Entryhall_hub 4883. The tally compared relative to its start.
    /// </summary>
    [SkippableFact]
    public void Ch4ChallengeAllStarsMastered()
    {
        var keys = new[] { "@State", "nCurrScore", "nHighScore", "nAwardGryffPoints", "bFirstTime", "bMastered" };
        var evs = H23WillowTests.Events("h2_7", "ch4_challenge");
        var exp = evs.Where(e => e.f > 40 && e.f < 4883 && e.cls == "ChallengeScoreManager" && keys.Contains(e.key)).Select(e => (e.f, e.key, e.v)).ToList();
        var stars = evs.Where(e => e.f > 40 && e.f < 4883 && e.cls == "StatusItemStars").Select(e => (e.f, e.key, e.v)).ToList();
        var tp = new (float x, float y, float z)[] { (-817.2f, 0.0f, 47.1f), (1599.7f, 0.0f, 559.1f), (1089.0f, 448.3f, 427.1f),
            (1924.0f, 1023.9f, 1050.7f), (1215.8f, 2361.0f, 1551.9f), (-576.4f, 1792.0f, 849.2f), (-1.2f, 816.0f, 559.1f),
            (576.5f, -576.1f, 820.3f), (-63.3f, -1792.1f, 821.7f), (-1791.8f, -1471.3f, 1071.1f) };
        var before = new Dictionary<int, Action<H22FlowTests.Run>>();
        for (int i = 0; i < tp.Length; i++) { var p = tp[i]; before[2400 + 60 * i] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), p.x, p.y, p.z, 49152); }
        before[3100] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), 573.9f, -1.5f, 1400f, 49152);
        var act = new List<(int f, string k, string v)>();
        var starAct = new List<(int f, string k, string v)>();
        var last = new Dictionary<string, string>();
        var r = H24TransitionTests.Leg("Ch4Spongify", Ch4Travel, 40, 5000, null, before, (run, f) =>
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
        int shift = 4154 - ourTally;
        var e1 = new HashSet<string>(exp.Select(x => $"{x.f:00000} {x.key} = {x.v}"));
        var a1 = new HashSet<string>(act.Where(x => x.f != r.Ticks).Select(x => $"{(x.f > 3100 ? x.f + shift : x.f):00000} {x.k} = {x.v}"));
        Report(e1, a1);
        int gryff = ((harry)r.Host.PawnOf(0)).managerStatus.GetStatusItem(typeof(StatusGroupHousePoints), typeof(StatusItemGryffindorPts)).nCount;
        _o.WriteLine($"tally {ourTally} (4154), shift {shift}; travel {r.Travel} at {r.Ticks} (4883); Gryffindor {gryff}");
        _o.WriteLine("stars expected " + string.Join(" ", stars.Select(x => $"{x.f}:{x.key}={x.v}")));
        _o.WriteLine("stars actual   " + string.Join(" ", starAct.Select(x => $"{x.f}:{x.k}={x.v}")));
        Assert.Equal(stars.Select(x => (x.f, x.key, x.v)).ToList(), starAct.Select(x => (x.f, x.k, x.v)).ToList());
        Assert.InRange(shift, 0, 3);
        Assert.Empty(e1.Except(a1));
        Assert.Empty(a1.Except(e1));
        Assert.Equal("Entryhall_hub", Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(4883, r.Ticks + shift);
        Assert.Equal(250, gryff);
    }

    /// <summary>
    /// Golden ch4_pad (launcher script replayed): the camera pitched down while aiming locks SpongifyPad0 at 2618, cast
    /// 2635, the spell reaches the pad 2670 (stateGoingToEnabled: raised 10 uu; it turns to its launch yaw 65388 in
    /// 2671), stateEnabled 2673; Harry teleported above it 2800 lands on it 2836 and is thrown towards SpongifyTarget0
    /// (velocity (44, −0.63, 743) after the bounce) and lands on the ledge 3010 (−910.4, −1.8, −307.5); after the class
    /// default fTimeEnabled (30 s) the pad lowers: stateGoingToDisabled 4474, stateDisabled 4476. Pad states, cursor and
    /// cast exact; Harry's flight per tick within 0.01 uu.
    /// </summary>
    [SkippableFact]
    public void Ch4SpongifyPadBouncesHarry()
    {
        var exp = new HashSet<string>();
        foreach (var e in H23WillowTests.Events("h2_7", "ch4_pad"))
        {
            if (e.f <= 2400) continue;
            if (e.cls == "SpellCursor" && e.key is "@State" or "aCurrentTarget" or "aPossibleTarget") exp.Add($"{e.f:00000} cursor.{e.key} = {RefName(e.v)}");
            else if (e.cls == "baseWand" && e.key == "LastCastedSpell" && e.v != "None") exp.Add($"{e.f:00000} cast");
        }
        var t = FullTrace.Load(TestData.Work(Path.Combine("ref", "hp2", "traces", "h2_7", "ch4_pad.csv")));
        var harryAt = new Dictionary<int, Vector>();
        string lastPad = null;
        for (int i = 0; i < t.Rows.Count; i++)
        {
            int f = t.Frame(i);
            if (t.S(i, "actor") == "SpongifyPad0")
            {
                string k = FormattableString.Invariant($"{t.S(i, "@State")} z={t.F(i, "Location.Z"):F1} yaw={t.I(i, "Rotation.Yaw")}");
                if (lastPad != null && k != lastPad) exp.Add($"{f:00000} pad = {k}");
                lastPad = k;
            }
            else if (t.S(i, "@Class") == "harry" && f >= 2830 && f <= 3020) harryAt[f] = t.V(i, "Location");
        }

        var sc = LauncherScript.Load("ch4_pad");
        var ch = new Changes();
        Actor lastCast = null;
        float worst = 0f; int worstF = -1;
        H24TransitionTests.Leg("Ch4Spongify", Ch4Travel, 40, 4600, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var c = h.SpellCursor;
            bool rec = f > 2400;
            ch.Note(f, "cursor.@State", c.GetStateName().ToString(), rec);
            ch.Note(f, "cursor.aCurrentTarget", c.aCurrentTarget?.ObjectName.ToString() ?? "None", rec);
            ch.Note(f, "cursor.aPossibleTarget", c.aPossibleTarget?.ObjectName.ToString() ?? "None", rec);
            var spell = (h.Weapon as baseWand)?.LastCastedSpell;
            if (spell != null && spell != lastCast) { ch.Seen.Add($"{f:00000} cast"); lastCast = spell; }
            var pad = (SpongifyPad)run.World.FindActor("SpongifyPad0");
            ch.Note(f, "pad", FormattableString.Invariant($"{pad.GetStateName()} z={pad.Location.Z:F1} yaw={pad.Rotation.Yaw & 0xffff}"), rec);
            if (harryAt.TryGetValue(f, out var g))
            {
                float d = (h.Location - g).Size();
                if (d > worst) { worst = d; worstF = f; }
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        Report(exp, ch.Seen);
        _o.WriteLine($"Harry flight 2830-3020 ({harryAt.Count} rows): worst {worst:F4} uu at {worstF}");
        Assert.Empty(exp.Except(ch.Seen));
        Assert.Empty(ch.Seen.Except(exp));
        Assert.InRange(worst, 0f, 0.01f);
    }

    /// <summary>
    /// Golden ch3_spider (launcher script replayed; the web cut of ch3_rope, then Harry stands still on the step above the
    /// spiders' floor and walks east 4100–4160): DiffindoWeb3's Event SpiderGroup1 wakes SpiderSmall0–4 at 3668
    /// (checkForwardDistance; WalkForward 3669), forward 64 uu, moveToMarker and at once Attack (Harry still, within 300) at
    /// 3717–3720; they cannot climb the 35 uu step (MaxStepHeight 5), HitWall → Wander (3738–3807) and stay pressing into
    /// it (each tick Wander → preAttackCheck → Attack → HitWall → Wander). Harry moving at 4100 → ImLost; the spiders
    /// following him are squished (DeadSpider) and destroyed 0.5 s later. Random stream: GroundSpeed = 75 + FRand·10 per
    /// spider, so the walk's end and the Attack/Wander frames differ by a few ticks; compared within tolerances. Open:
    /// SpiderSmall2 (south of Harry) keeps a velocity of 78.6 uu/s while blocked in the original (ours 0), so its Wander
    /// tick does not see it "lost" at 4100 and it attacks again at 4176 and climbs on at 4301; ours goes ImLost and is
    /// squished — not compared after 4100.
    /// </summary>
    [SkippableFact]
    public void Ch3SpidersWakeAttackAndAreSquished()
    {
        var gold = H23WillowTests.Events("h2_7", "ch3_spider").Where(e => e.cls == "SpiderSmall" && e.key == "@State" && e.f > 3600 && e.f < 4400).ToList();
        var goneGold = H23WillowTests.Events("h2_7", "ch3_spider", "destroy").Where(e => e.cls == "SpiderSmall" && e.f < 4400).ToDictionary(e => e.actor, e => e.f);
        var sc = LauncherScript.Load("ch3_spider");
        var ours = new List<(int f, string actor, string v)>();
        var last = new Dictionary<string, string>();
        var gone = new Dictionary<string, int>();
        var tracked = new List<Spider>();
        H24TransitionTests.Leg("Ch3Diffindo", Ch3Travel, 40, 4399, null, null, (run, f) =>
        {
            if (tracked.Count == 0) tracked.AddRange(run.World.AllActors<Spider>().Where(s => s.Tag == "SpiderGroup1"));
            foreach (var s in tracked)
            {
                string n = s.ObjectName.ToString();
                if (s.bDeleteMe) { gone.TryAdd(n, f); continue; }
                string v = s.GetStateName().ToString();
                if (last.TryGetValue(n, out var o) && o != v && f > 3600) ours.Add((f, n, v));
                last[n] = v;
            }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        string[] names = { "SpiderSmall0", "SpiderSmall1", "SpiderSmall2", "SpiderSmall3", "SpiderSmall4" };
        foreach (var n in names)
        {
            var g = gold.Where(e => e.actor == n).Select(e => (e.f, e.v)).ToList();
            var a = ours.Where(e => e.actor == n && e.f >= 3500).Select(e => (e.f, e.v)).ToList();
            _o.WriteLine($"{n} gold  " + string.Join(" ", g.Select(x => $"{x.f}:{x.v}")) + (goneGold.TryGetValue(n, out var gg) ? $" gone {gg}" : ""));
            _o.WriteLine($"{n} ours  " + string.Join(" ", a.Select(x => $"{x.f}:{x.v}")) + (gone.TryGetValue(n, out var ag) ? $" gone {ag}" : ""));
        }
        foreach (var n in names)
        {
            var g = gold.Where(e => e.actor == n && e.f < 4100).Select(e => (e.f, e.v)).ToList();
            var a = ours.Where(e => e.actor == n && e.f < 4100).Select(e => (e.f, e.v)).ToList();
            Assert.Equal(g.Select(x => x.v), a.Select(x => x.v));
            Assert.Equal((3668, "checkForwardDistance"), a[0]);
            Assert.Equal((3669, "WalkForward"), a[1]);
            Assert.InRange(a[2].f - g[2].f, -5, 5);   // moveToMarker: the forward walk's end (random GroundSpeed)
            Assert.InRange(a[3].f - g[3].f, -5, 5);   // Attack
            Assert.InRange(a[4].f - g[4].f, -60, 60); // Wander (HitWall at the step)
        }
        foreach (var n in new[] { "SpiderSmall0", "SpiderSmall1", "SpiderSmall3", "SpiderSmall4" })
        {
            var g = gold.Where(e => e.actor == n && e.f >= 4100).Select(e => (e.f, e.v)).ToList();
            var a = ours.Where(e => e.actor == n && e.f >= 4100).Select(e => (e.f, e.v)).ToList();
            Assert.Equal(g.Select(x => x.v), a.Select(x => x.v));
            Assert.Equal(4100, a[0].f);   // ImLost the tick Harry moves
            Assert.InRange(a[1].f - g[1].f, -20, 20);   // squished on his path
            Assert.InRange(gone[n] - a[1].f - (goneGold[n] - g[1].f), -1, 1);   // leaveDeadSpider 0.5 s
        }
    }

    /// <summary>
    /// Golden ch3_spiky (Harry teleported 136 uu west of SpikyPlant3 at 3500, standing): the plant's idle loop (Sleep(Rand(2))
    /// + the Idle anim) sees him within SightRadius (250 here) and shoots its ring (NumberOfSpikes 10, from DrawScale·3 above
    /// it, pitched up from the line to his head) at 3638, 3913 and 4247 (GrowBack: the thornless head for durationNoSpikes,
    /// ReadyAndWaiting 33 ticks later); the spike flying at Harry hits him 25 ticks after the shot (SpikeDamage 8 → 9 at
    /// Easy: Health 100 → 91 → 82 → 73); the others land and vanish 35–75 ticks after the shot. The shot frames follow the
    /// random stream (the sleep), so each ring is compared relative to its shot: the grow-back, the hit and every spike's
    /// end. (The script's Diffindo aim 3800–3900 did not lock in the original.)
    /// </summary>
    [SkippableFact]
    public void Ch3SpikyPlantShootsRings()
    {
        var shots = H23WillowTests.Events("h2_7", "ch3_spiky", "playsound").Where(e => e.actor == "SpikyPlant3" && e.key.Contains("spiky_bush_shoot")).Select(e => e.f).ToList();
        var sets = H23WillowTests.Events("h2_7", "ch3_spiky");
        var destroys = H23WillowTests.Events("h2_7", "ch3_spiky", "destroy").Where(e => e.cls == "SpikyPlantSpike").Select(e => e.f).ToList();
        static List<string> RingOf(int s, int next, IEnumerable<(int f, string what)> evs) =>
            evs.Where(e => e.f >= s && e.f < next).Select(e => $"+{e.f - s:000} {e.what}").OrderBy(x => x, StringComparer.Ordinal).ToList();
        var goldEvents = sets.Where(e => (e.actor == "SpikyPlant3" && e.key == "@State") || (e.cls == "StatusItemHealth" && e.key == "nCount"))
            .Select(e => (e.f, e.cls == "StatusItemHealth" ? "health " + e.v : e.v)).Concat(destroys.Select(f => (f, "spike gone"))).ToList();

        var sc = LauncherScript.Load("ch3_spiky");
        var ourShots = new List<int>();
        var ours = new List<(int f, string what)>();
        var seen = new HashSet<Actor>();
        var live = new HashSet<SpikyPlantSpike>();
        string lastState = null; int lastHealth = -1;
        H24TransitionTests.Leg("Ch3Diffindo", Ch3Travel, 40, 4299, null, null, (run, f) =>
        {
            var h = (harry)run.Host.PawnOf(0);
            var p = run.World.FindActor("SpikyPlant3");
            string st = p == null || p.bDeleteMe ? "gone" : p.GetStateName().ToString();
            if (f > 3400 && lastState != null && st != lastState) { ours.Add((f, st)); if (st == "GrowBack") ourShots.Add(f); }
            lastState = st;
            int hp = h.GetHealthCount();
            if (f > 3400 && lastHealth >= 0 && hp != lastHealth) ours.Add((f, "health " + hp));
            lastHealth = hp;
            foreach (var s in run.World.AllActors<SpikyPlantSpike>()) if (seen.Add(s)) live.Add(s);
            foreach (var s in live.Where(s => s.bDeleteMe).ToList()) { ours.Add((f, "spike gone")); live.Remove(s); }
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        _o.WriteLine("shots gold " + string.Join(",", shots) + " ours " + string.Join(",", ourShots));
        for (int i = 0; i < Math.Min(shots.Count, ourShots.Count); i++)
        {
            _o.WriteLine($"ring {i} gold " + string.Join(" | ", RingOf(shots[i], shots[i] + 100, goldEvents)));
            _o.WriteLine($"ring {i} ours " + string.Join(" | ", RingOf(ourShots[i], ourShots[i] + 100, ours)));
        }
        Assert.InRange(ourShots.Count, 2, 4);
        Assert.InRange(ourShots[0], 3501, 3700);
        for (int i = 0; i < Math.Min(shots.Count, ourShots.Count); i++)
        {
            if (shots[i] + 100 > 4299 || ourShots[i] + 100 > 4299) break;
            Assert.Equal(RingOf(shots[i], shots[i] + 100, goldEvents).Select(x => x.StartsWith("+") && x.Contains("health") ? x.Substring(0, x.IndexOf(' ')) + " hit" : x),
                RingOf(ourShots[i], ourShots[i] + 100, ours).Select(x => x.StartsWith("+") && x.Contains("health") ? x.Substring(0, x.IndexOf(' ')) + " hit" : x));
        }
    }

    /// <summary>
    /// Golden ch3_bowtruckle (Harry teleported to (-1900,-264) at 3500, falls to the ground 112 uu below the Bowtruckles'
    /// ledge, ~370 uu from Bowtruckle0): both see him the tick he lands in their SightRadius and throw at once (stateThrow
    /// 3500); each throw: face Harry, a twig in hand, the Attack anim, the throw 0.5 s in, ThrowDelay 1.5 s, stateIdle,
    /// and from there (Harry still in sight) the next throw a tick later — a cycle of exactly 92 ticks per Bowtruckle
    /// (Bowtruckle0 3592/3684/3776..., Bowtruckle1 3602/3694/...). A twig that reaches Harry costs 12 (ByTwig 10 × 1.2).
    /// Not compared: which twigs hit (the throw's spread is random, and the twig starts at the Bowtruckle's origin here,
    /// at the hand bone in the original), and the first throw's turn (10/24 ticks here, 2/12 in the original: the
    /// Bowtruckles' facing after their random wander).
    /// </summary>
    [SkippableFact]
    public void Ch3BowtrucklesThrowTwigs()
    {
        var gold = H23WillowTests.Events("h2_7", "ch3_bowtruckle").Where(e => e.f > 3400 && e.f < 4300 && (e.actor == "Bowtruckle0" || e.actor == "Bowtruckle1") && e.key == "@State").ToList();
        var goldHp = H23WillowTests.Events("h2_7", "ch3_bowtruckle").Where(e => e.f > 3400 && e.f < 4300 && e.cls == "StatusItemHealth").Select(e => int.Parse(e.v)).ToList();
        var sc = LauncherScript.Load("ch3_bowtruckle");
        var ours = new List<(int f, string actor, string v)>();
        var last = new Dictionary<string, string>();
        var hp = new List<int>();
        int twigs = 0; var seen = new HashSet<Actor>();
        H24TransitionTests.Leg("Ch3Diffindo", Ch3Travel, 40, 4299, null, null, (run, f) =>
        {
            foreach (var b in run.World.AllActors<Bowtruckle>())
            {
                string n = b.ObjectName.ToString();
                if (n != "Bowtruckle0" && n != "Bowtruckle1") continue;
                string v = b.GetStateName().ToString();
                if (f > 3400 && last.TryGetValue(n, out var o) && o != v) ours.Add((f, n, v));
                last[n] = v;
            }
            foreach (var t in run.World.AllActors<BowTruckleTwig>()) if (seen.Add(t) && f > 3400) twigs++;
            int h = ((harry)run.Host.PawnOf(0)).GetHealthCount();
            if (f > 3400 && (hp.Count == 0 ? h != 100 : h != hp[^1])) hp.Add(h);
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        foreach (var n in new[] { "Bowtruckle0", "Bowtruckle1" })
        {
            var g = gold.Where(e => e.actor == n && e.f >= 3500).Select(e => (e.f, e.v)).ToList();
            var a = ours.Where(e => e.actor == n && e.f >= 3500).Select(e => (e.f, e.v)).ToList();
            _o.WriteLine($"{n} gold " + string.Join(" ", g.Select(x => $"{x.f}:{x.v}")));
            _o.WriteLine($"{n} ours " + string.Join(" ", a.Select(x => $"{x.f}:{x.v}")));
            Assert.Equal(g.Select(x => x.v), a.Select(x => x.v));
            Assert.Equal((3500, "stateThrow"), a[0]);
            // After the first throw: Idle/Throw pairs every 92 ticks, as recorded.
            for (int i = 3; i < a.Count; i++) Assert.Equal(g[i].f - g[i - 2].f, a[i].f - a[i - 2].f);
        }
        _o.WriteLine($"twigs {twigs}; health gold {string.Join(",", goldHp)} ours {string.Join(",", hp)}");
        Assert.Equal(ours.Count(x => x.v == "stateThrow" && x.f >= 3500), twigs);
        Assert.NotEmpty(hp);
        foreach (var (x, y) in new[] { 100 }.Concat(hp).Zip(hp)) Assert.Equal(12, x - y);
    }

    /// <summary>
    /// Golden ch3_pixie (Harry teleported to (2700,-845) at 3500 and standing): CornishPixie0/1 wait during the intro
    /// (PlayerCutCapture → CutIdle → waitingForTrigger) and start their splines (CP01/CP02, PHYS_Interpolating) when it
    /// ends (PlayerCutRelease, 3395); neither leaves the spline before 4300 in the original, nor here. The damage Harry
    /// takes there is orangesnail10 ramming him (36 = nRamBodyDamage 30 × 1.2): 3618 exact, the second 3871 (ours 3882,
    /// the snail's patrol pause draws the random stream). Open: the pixies' spline phase (ours runs ~60 uu ahead from the
    /// start: the SplineManager's start/snap), compared only by state.
    /// </summary>
    [SkippableFact]
    public void Ch3PixiesFlyTheirSplines()
    {
        var gold = H23WillowTests.Events("h2_7", "ch3_pixie").Where(e => e.f > 3000 && e.f < 4300).ToList();
        var sc = LauncherScript.Load("ch3_pixie");
        var states = new List<(int f, string a, string v)>();
        var last = new Dictionary<string, string>();
        var hp = new List<(int f, int v)>();
        H24TransitionTests.Leg("Ch3Diffindo", Ch3Travel, 40, 4299, null, null, (run, f) =>
        {
            foreach (var p in run.World.AllActors<CornishPixie>())
            {
                string n = p.ObjectName.ToString();
                if (n != "CornishPixie0" && n != "CornishPixie1") continue;
                string v = p.GetStateName().ToString();
                if (f > 3000 && last.TryGetValue(n, out var o) && o != v) states.Add((f, n, v));
                last[n] = v;
            }
            int h = ((harry)run.Host.PawnOf(0)).GetHealthCount();
            if (f > 3400 && (hp.Count == 0 ? h != 100 : h != hp[^1].v)) hp.Add((f, h));
        }, f => new List<DeviceInput> { sc.Input(f) }, (run, f) => sc.Before(run, f));
        var g = gold.Where(e => (e.actor == "CornishPixie0" || e.actor == "CornishPixie1") && e.key == "@State").Select(e => (e.f, e.actor, e.v)).ToList();
        var gh = gold.Where(e => e.cls == "StatusItemHealth").Select(e => (e.f, int.Parse(e.v))).ToList();
        _o.WriteLine("gold " + string.Join(" ", g) + " | health " + string.Join(" ", gh));
        _o.WriteLine("ours " + string.Join(" ", states) + " | health " + string.Join(" ", hp));
        Assert.Equal(g, states);
        Assert.Equal(gh.Select(x => x.Item2), hp.Select(x => x.v));
        Assert.Equal(3618, hp[0].f);
        Assert.InRange(hp[1].f - gh[1].f, -20, 20);
    }
}
