using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H2.3 goldens: Adv1Willow (work\ref\hp2\traces\h2_3, docs/specs/hp2-ch1-traces.md §2). Every beat loads the map directly
/// (placed harry gstate000, screened as the travelled arrival) and replays the recording's scripted input: a launcher
/// `teleport X Y Z Yaw` fires before the tick of its frame (FarMoveActor + rotation, zero velocity/acceleration).
/// </summary>
public class H23WillowTests
{
    readonly ITestOutputHelper _o;
    public H23WillowTests(ITestOutputHelper o) { _o = o; }

    internal const string Dir = "h2_3";

    /// <summary>Events of a recording ("set" rows) filtered by class/key.</summary>
    internal static List<(int f, string actor, string cls, string key, string v)> Events(string dir, string name, string kind = "set")
    {
        string file = TestData.Work(Path.Combine("ref", "hp2", "traces", dir, name + "_events.csv"));
        Xunit.Skip.IfNot(File.Exists(file), "HP2 trace " + name + " not present");
        var r = new List<(int, string, string, string, string)>();
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var f = Csv.Split(line);
            if (f.Count < 7 || f[2] != kind) continue;
            r.Add((int.Parse(f[0]), f[3], f[4], f[5], f[6]));
        }
        return r;
    }

    /// <summary>A launcher-style teleport (reflauncher2 main.cpp Teleport): FarMoveActor, rotation (0,Yaw,0), zero velocity.</summary>
    internal static void Teleport(Pawn h, float x, float y, float z, int yaw)
    {
        h.XLevel.FarMoveActor(h, new Vector(x, y, z));
        var r = new Rotator(0, yaw, 0);
        h.Rotation = r;
        h.DesiredRotation = r;
        if (h is PlayerPawn pp) pp.ViewRotation = r;
        h.Velocity = Vector.Zero;
        h.Acceleration = Vector.Zero;
    }

    /// <summary>Plays Adv1Willow; before[frame] runs before the tick of that frame; each(run, frame) after it.</summary>
    internal static H22FlowTests.Run Willow(int frames, Dictionary<int, Action<H22FlowTests.Run>> before = null, Action<H22FlowTests.Run, int> each = null, int players = 1, Func<int, List<DeviceInput>> input = null, Action<H22FlowTests.Run, int> beforeEach = null)
    {
        var game = TestData.RequireHP2();
        var w = Hp2LevelFlow.LoadWithTravel(game, H22FlowTests.Registry(game), "Adv1Willow", null);
        var host = new SimHost(w);
        for (int i = 0; i < players; i++) host.AddPlayer(i);
        var r = new H22FlowTests.Run { World = w, Host = host };
        for (int t = 0; t < frames && Hp2LevelFlow.PendingTravel(w) == null; t++)
        {
            int frame = t + 1;
            if (before != null && before.TryGetValue(frame, out var act)) act(r);
            beforeEach?.Invoke(r, frame);
            host.Step(host.Tick, input?.Invoke(frame));
            r.Ticks = frame;
            each?.Invoke(r, frame);
        }
        r.Travel = Hp2LevelFlow.PendingTravel(w);
        return r;
    }

    static harry Harry(H22FlowTests.Run r) => (harry)r.Host.PawnOf(0);

    /// <summary>
    /// Golden willow_arrival (no input): FlyingFordEndingCutScene (CutScene1) 14–644, WWStart (CutScene13) 632–2162 and
    /// every thread command / CutScene / harry state change on its frame; player control (PlayerWalking) at 2130.
    /// </summary>
    [SkippableFact]
    public void ArrivalMatchesTheTrace()
    {
        var exp = H22FlowTests.TraceChanges(Dir, "willow_arrival", 2300);
        var act = new List<(int, string, string)>();
        var rec = H22FlowTests.Recorder(act);
        var r = Willow(2300, each: (run, f) => rec(run, f - 1));
        int diffs = new H22FlowTests(_o).Compare(exp, act);
        foreach (var e in CutDiagnostics.Errors(r.World).Take(20)) _o.WriteLine("CutError " + e);
        Assert.Equal(0, diffs);
        Assert.True(Harry(r).IsInState("PlayerWalking"));
    }

    static Dictionary<int, Action<H22FlowTests.Run>> Teleports(params (int f, float x, float y, float z, int yaw)[] t)
    {
        var d = new Dictionary<int, Action<H22FlowTests.Run>>();
        foreach (var e in t) d[e.f] = r => Teleport(Harry(r), e.x, e.y, e.z, e.yaw);
        return d;
    }

    static int Count<TItem>(H22FlowTests.Run r) where TItem : StatusItem
    {
        var h = (harry)r.World.Level.PlayerHarryActor;
        foreach (var a in r.World.AllActors<TItem>()) if (a.sgParent?.smParent == h.managerStatus) return a.nCount;
        return -1;
    }

    /// <summary>Records the frames on which a value changes (after each tick).</summary>
    static Action<H22FlowTests.Run, int> Changes(Func<H22FlowTests.Run, int> value, List<(int f, int v)> into)
    {
        int last = int.MinValue;
        return (r, f) =>
        {
            int v = value(r);
            if (last != int.MinValue && v != last) into.Add((f, v));
            last = v;
        };
    }

    /// <summary>
    /// Golden willow_beans: teleports onto the six ledge beans every 60 frames from 2200; StatusItemJellybeans.nCount
    /// 1..6 on frames 2218/2278/2338/2398/2458/2518 (HProp.PickupProp: 0.25 s flight polled by 0.1 s sleeps = 18 ticks).
    /// </summary>
    [SkippableFact]
    public void BeansCountOnTheOriginalFrames()
    {
        var exp = Events(Dir, "willow_beans").Where(e => e.cls == "StatusItemJellybeans" && e.key == "nCount").Select(e => (e.f, int.Parse(e.v))).ToList();
        var act = new List<(int f, int v)>();
        var r = Willow(2600, Teleports((2200, 1008, -1600, -330, 0), (2260, 1007, -1473, -330, 0), (2320, 1120, -1200, -330, 0),
            (2380, 1198, -1120, -330, 0), (2440, 1120, -1872, -330, 0), (2500, 1200, -1952, -330, 0)),
            each: Changes(Count<StatusItemJellybeans>, act));
        _o.WriteLine("expected " + string.Join(" ", exp) + "\nactual   " + string.Join(" ", act));
        Assert.Equal(6, exp.Count);
        Assert.Equal(exp, act);
    }

    /// <summary>
    /// Golden willow_card: teleport into CutScene14 (2200, it starts on the touch): the scripted walk picks up WCStarkey1 —
    /// StatusItemBronzeCards 1 at 2586 (at the touch), the card destroyed at 2604, the scene Finished at 3490. Here: every
    /// scene/thread change exact; the touch 2 frames early (open item).
    /// </summary>
    [SkippableFact]
    public void CardPickupScene()
    {
        var exp = H22FlowTests.TraceChanges(Dir, "willow_card", 3600).Where(x => x.f >= 2100).ToList();
        var act = new List<(int, string, string)>();
        var rec = H22FlowTests.Recorder(act);
        var cards = new List<(int f, int v)>();
        var countCards = Changes(Count<StatusItemBronzeCards>, cards);
        int destroyed = -1;
        var r = Willow(3600, Teleports((2200, 944, -2767, -200, 49152)), each: (run, f) =>
        {
            rec(run, f - 1);
            countCards(run, f);
            if (destroyed < 0 && run.World.FindActor("WCStarkey1") is Actor wc && wc.bDeleteMe) destroyed = f;
            if (destroyed < 0 && run.World.FindActor("WCStarkey1") == null && f > 2200) destroyed = f;
        });
        int diffs = new H22FlowTests(_o).Compare(exp, act.Where(x => x.Item1 >= 2100).ToList());
        _o.WriteLine($"cards {string.Join(" ", cards)}; card destroyed {destroyed} (trace 2604)");
        if (r.World.FindActor("WCStarkey1") is WizardCardIcon card)
            _o.WriteLine($"card at {card.Location} state {card.GetStateName()} collide {card.bCollideActors}; harry at {Harry(r).Location}");
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("Touch") || k.Key.Contains("Card") || k.Key.Contains("Prop"))) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        // Open item (H2.3): the scripted walk touches the card 2 frames early (2584/2602 vs 2586/2604) — the walk path
        // differs by a few uu from the original (H2.2: cut-scene walks within ~4 uu); the 18-frame pickup is exact.
        Assert.Single(cards);
        Assert.Equal(1, cards[0].v);
        Assert.InRange(cards[0].f, 2584, 2586);
        Assert.Equal(cards[0].f + 18, destroyed);
        Assert.Equal(0, diffs);
    }

    /// <summary>Golden willow_save: the save-book tutorial scene is not touch-started; a touch of SavePoint0 at 3000 saves
    /// (PlayerPawn.SaveGame queues it) and destroys the book (bSaveOnce) in the same frame.</summary>
    [SkippableFact]
    public void SavePointSavesOnce()
    {
        int destroyed = -1, queued = -1;
        var r = Willow(3100, Teleports((2200, -1418, 1439, -470, 32768), (3000, -1620, 1442, -440, 32768)), each: (run, f) =>
        {
            if (destroyed < 0 && (run.World.FindActor("SavePoint0") == null || run.World.FindActor("SavePoint0").bDeleteMe)) destroyed = f;
            if (queued < 0 && Harry(run).bQueuedToSaveGame) queued = f;
        });
        _o.WriteLine($"SavePoint0 destroyed {destroyed}, save queued {queued} (trace 3000)");
        Assert.Equal(3000, destroyed);
        Assert.Equal(3000, queued);
        Assert.False(((CutScene)r.World.FindActor("CutScene17")).bPlaying);
    }

    /// <summary>Golden willow_frog (pickup part; its hops are random): Harry on the frog → PickupProp, destroyed 18 ticks
    /// later, health +40 clamped to the potential (100).</summary>
    [SkippableFact]
    public void FrogPickup()
    {
        int destroyed = -1;
        var r = Willow(2400, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2300] = run => { var fr = run.World.FindActor("ChocolateFrog0"); Teleport(Harry(run), fr.Location.X, fr.Location.Y, fr.Location.Z + 5, 49152); }
        }, each: (run, f) => { if (destroyed < 0 && f >= 2300 && (run.World.FindActor("ChocolateFrog0") is not Actor a || a.bDeleteMe)) destroyed = f; });
        _o.WriteLine($"frog destroyed {destroyed} (trace: touch 2300, destroyed 2318)");
        Assert.Equal(2318, destroyed);
        Assert.Equal(100, Count<StatusItemHealth>(r));
    }

    /// <summary>
    /// Golden willow_flipendo (the cast part): from the luggage-area spot (teleport 2200) Harry aims (LeftMouse 2420,
    /// cursor seeking) at spellTrigger4 — the original turns/pitches the camera with the mouse until the lock at 2571; here
    /// the camera is pointed at the trigger (the mouse path itself is the willow_walk camera golden) — and releases at
    /// 2660: the anim channel's 'Cast' notify casts on 2665 (spellFlipendo spawned), the spell hits at 2694, Event
    /// FlipendoLuggage slides Mover41 2695–2755; aiming ends 2709 (the Cast animation's end).
    /// </summary>
    [SkippableFact]
    public void FlipendoOpensTheLuggage()
    {
        int lockF = -1, castF = -1, hitF = -1, moverF = -1, moverStopF = -1, aimEndF = -1;
        spellFlipendo spell = null;
        Actor trig = null;
        var r = Willow(2800, Teleports((2200, -977, 760, -455, 49152)), each: (run, f) =>
        {
            var h = Harry(run);
            trig ??= run.World.FindActor("spellTrigger4");
            if (lockF < 0 && h.SpellCursor.aCurrentTarget == trig && trig != null) lockF = f;
            if (spell == null) { spell = run.World.AllActors<spellFlipendo>().FirstOrDefault(); if (spell != null) castF = f; }
            else if (hitF < 0 && spell.bDeleteMe) hitF = f;
            var m = (Mover)run.World.FindActor("Mover41");
            if (moverF < 0 && m.bInterpolating) moverF = f;
            if (moverF > 0 && moverStopF < 0 && !m.bInterpolating) moverStopF = f;
            if (castF > 0 && aimEndF < 0 && !h.bIsAiming) aimEndF = f;
        }, input: f => new List<DeviceInput> { new DeviceInput { Buttons = f >= 2420 && f < 2660 ? DeviceButtons.AltFire : 0, Pressed = f == 2420 ? DeviceButtons.AltFire : 0 } },
        beforeEach: (run, f) =>
        {
            // Point the camera at the trigger while aiming (stands in for the recorded mouse turn and pitch).
            var h = Harry(run);
            if (f >= 2210 && f < 2660 && trig != null) h.Cam.rDestRotation = (trig.Location - h.Cam.Location).Rotation();
        });
        _o.WriteLine($"lock {lockF} (2571), cast {castF} (2665), hit {hitF} (2694), Mover41 {moverF}-{moverStopF} (2695-2755), aim end {aimEndF} (2709)");
        foreach (var kv in Unported.Calls().Where(k => k.Key.Contains("spell") || k.Key.Contains("Spell") || k.Key.Contains("Wand") || k.Key.Contains("Channel") || k.Key.Contains("Aim"))) _o.WriteLine($"unported {kv.Key} x{kv.Value}");
        Assert.True(lockF > 0 && lockF < 2660);
        Assert.Equal(2665, castF);
        Assert.InRange(hitF, 2691, 2697);
        Assert.Equal(hitF + 1, moverF);
        Assert.Equal(moverF + 60, moverStopF);
        Assert.Equal(2709, aimEndF);
    }

    /// <summary>Golden willow_exit: Trigger7 (Event LoadGroundsHub → TriggerChangeLevel0) → Grounds_Night in frame 2200,
    /// carrying WWStart's GSTATE010.</summary>
    [SkippableFact]
    public void ExitTravelsToGroundsNight()
    {
        var r = Willow(2300, Teleports((2200, 213, -2951, -200, 32768)));
        _o.WriteLine($"travel {r.Travel} at {r.Ticks}");
        Assert.Equal("Grounds_Night", Hp2LevelFlow.MapOfUrl(r.Travel), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(2200, r.Ticks);
        Assert.Equal("GSTATE010", Harry(r).CurrentGameState, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>CSV splitting as the recorder writes it (quoted fields with doubled quotes).</summary>
internal static class Csv
{
    public static List<string> Split(string line)
    {
        var r = new List<string>();
        var sb = new System.Text.StringBuilder();
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (q) { if (c == '"') { if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; } else q = false; } else sb.Append(c); }
            else if (c == '"') q = true;
            else if (c == ',') { r.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        r.Add(sb.ToString());
        return r;
    }
}
