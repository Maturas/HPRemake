using HP.Coverage;
using HP.Game.HP1;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.Hub2;
using HP.Game.HP1.Hub5;
using HP.Game.HP1.HPMenu;
using HP.Game.HP1.Quidditch;
using HP.Game.HP1.Tut2;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M4.13 (hp1final; M4.12 §4 leftovers, docs/milestones/M4.13.md §3): broom flight by input.
/// (A) The broom goldens whose original recording takes a reference-launcher shortcut (teleport in front of each hoop,
/// "SET fProgressPercent 99.9" + teleport behind the snitch/key) are replayed with their own input up to the shortcut —
/// the referee's state there must be the original's — and are then flown **by input** (no teleport, no SET) to the
/// original's outcome: the same referee states after the shortcut, in order, and the same exit map.
/// (B) The broom sections flown with the **mouse** (DefUser.ini MouseX/MouseY → aBroomYaw/aBroomPitch: BroomHarry's
/// virtual stick fMouseYaw/fMousePitch) and with a **controller** (analog sticks through the 0.5 button threshold of
/// InputMapping.MapBroom; North = boost, South = action), where M4.12 flew them with the digital keys only.
/// The pilots are test players (not ports of anything).
/// </summary>
public class M413BroomByInputTests
{
    readonly ITestOutputHelper _o;
    public M413BroomByInputTests(ITestOutputHelper o) { _o = o; }

    public enum Pilot { Keys, Mouse, Pad }

    /// <summary>Counts of mouse motion per unit of BroomHarry's virtual stick: 1200 (20/dt) · 0.01 · Speed 6 · fBroomSensitivity 1/20000.</summary>
    const float StickPerCount = 1200f * 0.01f * 6f / 20000f;

    /// <summary>
    /// Flies at <paramref name="target"/> with the chosen device. Keys: M412's bang-bang broom keys. Mouse: moves the
    /// virtual stick (fMouseYaw: rate control with a 0.5 dead band; fMousePitch: pitch = (stick ∓ 0.15) · the pitch
    /// limit) to where the target asks, at most 150 counts per tick; the A key (boost) when far behind, the action on RightMouse. Pad:
    /// left stick Y 0.8 (pitch), right stick X 0.9 (yaw), resting at 0.3 under the button threshold otherwise; North =
    /// boost.
    /// </summary>
    public static DeviceInput Fly(Pilot pilot, BroomHarry h, Vector target, float keepBehind = 0f, bool mayBoost = true)
    {
        if (pilot == Pilot.Keys) return M412MinigameTests.Steer(h, target, keepBehind);
        var d = target - h.Location;
        float horiz = (float)Math.Sqrt(d.X * d.X + d.Y * d.Y);
        float dist = (float)Math.Sqrt(horiz * horiz + d.Z * d.Z) - keepBehind;
        int wantYaw = (int)Math.Round(Math.Atan2(d.Y, d.X) * 32768.0 / Math.PI);
        int dy = (short)(ushort)((wantYaw - h.Rotation.Yaw) & 0xffff);
        int wantPitch = (int)Math.Round(Math.Atan2(d.Z, horiz) * 32768.0 / Math.PI);
        int pitch = (short)(ushort)(h.Rotation.Pitch & 0xffff);
        int dp = wantPitch - pitch;
        bool boost = mayBoost && dist > 40f && Math.Abs(dy) < 6000;
        bool brake = dist < -20f;
        if (pilot == Pilot.Pad)
        {
            var i = new DeviceInput
            {
                aForward = dp > 900 ? 0.8f : dp < -900 ? -0.8f : 0.3f * Math.Sign(dp),
                aTurn = dy > 700 ? 0.9f : dy < -700 ? -0.9f : 0.3f * Math.Sign(dy),
            };
            if (boost) i.Buttons |= DeviceButtons.BroomBoost;
            else if (brake) i.Buttons |= DeviceButtons.BroomBrake;
            return i;
        }
        // Mouse: the stick position that gives the wanted yaw rate and pitch.
        float c = Math.Clamp(dy / 1000f, -1f, 1f);
        float wantYawStick = c > 0.05f ? Math.Max(0.51f, c + 0.3f) : c < -0.05f ? Math.Min(-0.51f, c - 0.3f) : 0f;
        float limit = h.PitchLimitUp * (0x4000 / 90.0f);
        float eff = Math.Clamp(wantPitch / limit, -1f, 1f);
        float wantPitchStick = eff > 0.01f ? eff + 0.15f : eff < -0.01f ? eff - 0.15f : 0f;
        float mx = Math.Clamp((wantYawStick - h.fMouseYaw) / StickPerCount, -150f, 150f);
        float my = Math.Clamp((wantPitchStick - h.fMousePitch) / StickPerCount, -150f, 150f);
        if (h.bInvertBroomPitch) my = -my;
        var m = new DeviceInput { MouseX = (float)Math.Round(mx), MouseY = (float)Math.Round(my) };
        if (boost) m.Buttons |= DeviceButtons.BroomBoost;   // A = Button bBroomBoost (RightMouse would also press Jump = the action)
        else if (brake) m.Buttons |= DeviceButtons.BroomBrake;
        return m;
    }

    /// <summary>The action key of each device: Ctrl (Jump), RightMouse (Jump | boost), pad South (Jump).</summary>
    static DeviceInput Action(Pilot pilot) => pilot == Pilot.Mouse
        ? new DeviceInput { Buttons = DeviceButtons.Jump | DeviceButtons.BroomBoost, Pressed = DeviceButtons.Jump }
        : new DeviceInput { Buttons = DeviceButtons.Jump, Pressed = DeviceButtons.Jump };

    static DeviceInput Chase(Pilot pilot, QuidditchReferee r)
    {
        var s = r.Snitch;
        float off = (1f - r.fProgressPercent / 100f) * r.fSnitchTrackingOffset;
        var v = s.Velocity;
        return Fly(pilot, (BroomHarry)r.Harry, s.Location + 0.25f * v, off + 0.25f * (float)Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z));
    }

    /// <summary>A Quidditch (or flying keys) chase by input from GamePlay: chase, the action key inside the catch window, GameWon.</summary>
    bool ChaseToWin(Pilot pilot, QuidditchReferee r, Func<DeviceInput, bool> step, Func<int> tick)
    {
        bool pressedLast = false;
        float best = 0f;
        for (int t = 0; t < 60 * 360; t++)
        {
            if (r.IsInState("GameWon")) { _o.WriteLine($"{pilot}: won at {tick()}, progress best {best:F1}"); return true; }
            best = Math.Max(best, r.fProgressPercent);
            DeviceInput input = default;
            var bar = (r.Harry?.myHUD as QuidHud)?.QHUDGame;
            if (r.IsInState("GameCatch"))
            {
                if (bar != null && !pressedLast && bar.iTargetPos < bar.iCatchPos - 4) { input = Action(pilot); pressedLast = true; }
                else pressedLast = false;
            }
            else if (r.IsInState("GamePlay") && r.Snitch != null) { input = Chase(pilot, r); pressedLast = false; }
            if (!step(input)) break;
        }
        _o.WriteLine($"{pilot}: no win, referee {r.GetStateName()}, progress best {best:F1}");
        return false;
    }

    // ============================================================================ (A) the goldens' shortcuts flown by input

    public static IEnumerable<object[]> ShortcutRecordings() => new[]
    {
        "m4_8/tut2_lesson", "m4_8/flykeys_catch", "m4_10/quid1_catch_win", "m4_10/quid2_catch_win", "m4_10/slytha_win",
    }.Select(n => new object[] { n });

    /// <summary>The first frame (after the start-up sets) whose ops are a teleport or a SET of the referee's progress.</summary>
    static int ShortcutFrame(M41Script s) => s.Ops.Where(kv => kv.Key > 3 && kv.Value.Any(p =>
            p[1] == "teleport" || (p[1] == "exec" && p.Length > 4 && p[4].Equals("fProgressPercent", StringComparison.OrdinalIgnoreCase))))
        .Select(kv => kv.Key).DefaultIfEmpty(-1).Min();

    [SkippableTheory]
    [MemberData(nameof(ShortcutRecordings))]
    public void GoldenUpToTheShortcutThenByInput(string name)
    {
        Skip.IfNot(M41Script.Exists(name), "no recording " + name);
        var script = M41Script.Load(name);
        var ev = M41Events.Load(name);
        int cut = ShortcutFrame(script);
        Assert.True(cut > 0, "no launcher shortcut in " + name);
        var p = new M41Player(name);
        while (p.Tick < cut - 1 && p.Step()) { }
        Assert.Equal(cut - 1, p.Tick);

        var referee = p.World.AllActors<HP.Game.HP1.HPBase.GameReferee>().Single();
        var refRows = ev.Rows.Where(r => r.Key == "@State" && (r.Kind == "set" || r.Kind == "init") && r.Class == referee.ClassName).ToList();
        string origAtCut = refRows.Where(r => r.Frame < cut).Select(r => r.Value).Last();
        var origAfter = refRows.Where(r => r.Frame >= cut).Select(r => r.Value).ToList();
        var exit = ev.Rows.FirstOrDefault(r => r.Kind == "level" && !r.Key.StartsWith("save", StringComparison.OrdinalIgnoreCase));
        _o.WriteLine($"{name}: shortcut at f{cut}; original {origAtCut} there, then {string.Join(" ", origAfter)}; exit {exit?.Key ?? "-"}");
        Assert.Equal(origAtCut, referee.GetStateName().Text);

        var states = new List<string>();
        string travel = null;
        bool Step(DeviceInput d)
        {
            p.StepWith(d);
            string s = referee.GetStateName().Text;
            if (states.Count == 0 || states[^1] != s) states.Add(s);
            travel ??= Hp1LevelFlow.PendingTravel(p.World);
            return travel == null;
        }
        var h = (BroomHarry)p.Harry;
        if (referee is BroomPracticeReferee bp)
        {
            int total = bp.MaxHoops[bp.CurrentPath - 1];
            for (int t = 0; t < 60 * 600 && bp.IsInState("GameTrial"); t++)
            {
                var next = bp.Hoops[bp.HoopIndex(bp.CurrentPath, bp.CurrentStage, bp.NextHoopToHit)];
                Step(next == null ? default : Fly(Pilot.Keys, h, next.Location));
            }
            _o.WriteLine($"hoops {bp.HoopsHit}/{total}");
            Assert.Equal(total, bp.HoopsHit);
        }
        else
        {
            var qr = (QuidditchReferee)referee;
            Assert.True(ChaseToWin(Pilot.Keys, qr, Step, () => p.Tick), "no win by input");
            _o.WriteLine($"score {qr.GryffScore}:{qr.OpponentScore}");
            if (!qr.bLeagueMode && qr is not FlyingKeyReferee) Assert.True(qr.GryffScore > qr.OpponentScore);
        }
        for (int t = 0; t < 60 * 240 && travel == null && (exit != null || states.Count < origAfter.Count + 1); t++) Step(default);
        _o.WriteLine($"port after the shortcut: {string.Join(" ", states)}; travel {travel ?? "-"} at {p.Tick}");
        // The original's states after its shortcut, in order, are the port's by input (other states may come between).
        int k = 0;
        foreach (var s in states) if (k < origAfter.Count && string.Equals(s, origAfter[k], StringComparison.OrdinalIgnoreCase)) k++;
        Assert.True(k == origAfter.Count, $"original {string.Join(" ", origAfter)} | port {string.Join(" ", states)}");
        if (exit != null)
        {
            Assert.NotNull(travel);
            string want = Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.Of(p.World)?.Resolve(exit.Key) ?? exit.Key);
            Assert.Equal(want, Hp1LevelFlow.MapOfUrl(travel), StringComparer.OrdinalIgnoreCase);
        }
    }

    // ============================================================================ (B) mouse and controller flight

    /// <summary>
    /// The original's broom mouse is off: HPBase.baseHarry.bAllowBroomMouse is a <c>globalconfig</c> bool ("Enables use of
    /// mouse for broom flight control") that DefUser.ini does not set (its [HPBase.baseHarry] has bInvertBroomPitch only)
    /// and no options page writes, so BroomHarry ignores aBroomYaw/aBroomPitch (BroomHarry.uc 674/693) unless the
    /// player sets it in User.ini. The mouse tests below set it, as that edit does.
    /// </summary>
    [SkippableFact]
    public void MouseNeedsTheOriginalsUserIniSwitch()
    {
        var (w, host, h) = M48Flows.Load("Lev_Tut2");
        var r = w.AllActors<BroomPracticeReferee>().Single();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameTrial"), 60 * 120));
        Assert.False(h.bAllowBroomMouse);
        int yaw0 = h.Rotation.Yaw;
        for (int i = 0; i < 30; i++) host.Step(host.Tick, new[] { new DeviceInput { MouseX = 150f, MouseY = 150f } });
        Assert.False(h.bYawUnderMouse || h.bPitchUnderMouse);
        Assert.Equal(yaw0, h.Rotation.Yaw);
        h.bAllowBroomMouse = true;
        for (int i = 0; i < 30; i++) host.Step(host.Tick, new[] { new DeviceInput { MouseX = 150f } });
        _o.WriteLine($"with the switch: stick {h.fMouseYaw:F2}, yaw +{(short)(ushort)((h.Rotation.Yaw - yaw0) & 0xffff)}");
        Assert.True(h.bYawUnderMouse);
        Assert.NotEqual(yaw0, h.Rotation.Yaw);
    }

    /// <summary>Lev_Tut2 (flying lesson) flown with the mouse / a controller: every hoop of the path → +20 points → Lev_Tut3.</summary>
    [SkippableTheory]
    [InlineData(Pilot.Mouse)]
    [InlineData(Pilot.Pad)]
    public void FlyingLessonToLevTut3(Pilot pilot)
    {
        var (w, host, h) = M48Flows.Load("Lev_Tut2");
        if (pilot == Pilot.Mouse) h.bAllowBroomMouse = true;   // the user.ini switch (see MouseNeedsTheOriginalsUserIniSwitch)
        var r = w.AllActors<BroomPracticeReferee>().Single();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GameTrial"), 60 * 120));
        int points = h.numHousePointsGryffindor;
        int total = r.MaxHoops[r.CurrentPath - 1];
        float maxStick = 0f;
        bool done = M48Flows.StepUntil(host, () => !r.IsInState("GameTrial"), 60 * 600, () =>
        {
            maxStick = Math.Max(maxStick, Math.Max(Math.Abs(h.fMouseYaw), Math.Abs(h.fMousePitch)));
            var next = r.Hoops[r.HoopIndex(r.CurrentPath, r.CurrentStage, r.NextHoopToHit)];
            return next == null ? default : Fly(pilot, h, next.Location);
        });
        _o.WriteLine($"{pilot}: hoops {r.HoopsHit}/{total}, referee {r.GetStateName()} at {host.Tick}, yaw/pitch under mouse {h.bYawUnderMouse}/{h.bPitchUnderMouse}, max stick {maxStick:F2}");
        Assert.True(done, $"lesson not over: {r.HoopsHit}/{total}");
        Assert.Equal(total, r.HoopsHit);
        if (pilot == Pilot.Mouse) Assert.True(maxStick > 0.5f, "the mouse moved BroomHarry's virtual stick");
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 240), "no travel; referee " + r.GetStateName());
        Assert.Equal("lev_tut3", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
        Assert.Equal(points + 20, h.numHousePointsGryffindor);
    }

    /// <summary>The story matches, the flying keys: intro by itself, the chase and the catch with the mouse / a controller, to the next map.</summary>
    [SkippableTheory]
    [InlineData("Lev2_Quid1", "Lev3_Intro", Pilot.Mouse)]
    [InlineData("Lev3_Quid2", "Lev4_Sneak", Pilot.Pad)]
    [InlineData("Lev5_FlyKeys", "Lev5_chess", Pilot.Mouse)]
    [InlineData("Lev5_FlyKeys", "Lev5_chess", Pilot.Pad)]
    public void ChaseToTheNextMap(string map, string next, Pilot pilot)
    {
        var w = MapSmoke.Load(TestData.RequireHP1(), Tut1.Registry(), map);
        if (map.Contains("Quid")) QuidLeague.Attach(w, new QuidLeague(n => 0));
        w.BeginPlay();
        var host = MapSmoke.Host(w);
        host.AddPlayer(0);
        if (pilot == Pilot.Mouse) ((BroomHarry)host.PawnOf(0)).bAllowBroomMouse = true;
        var r = w.AllActors<QuidditchReferee>().Single();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GamePlay"), 60 * 150), "intro: " + r.GetStateName());
        Assert.True(ChaseToWin(pilot, r, d => { host.Step(host.Tick, new[] { d }); return true; }, () => host.Tick), "no win");
        if (r is not FlyingKeyReferee) Assert.True(r.GryffScore > r.OpponentScore, $"score {r.GryffScore}:{r.OpponentScore}");
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 120), "no level change after the win");
        Assert.Equal(next, Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Lev2_RemChase with the mouse / a controller: fly into Draco until GameBump, the action key, → Lev2_HogFront_3.</summary>
    [SkippableTheory]
    [InlineData(Pilot.Mouse)]
    [InlineData(Pilot.Pad)]
    public void RemembrallChaseToHogFront3(Pilot pilot)
    {
        var (w, host, h) = M48Flows.Load("Lev2_RemChase");
        if (pilot == Pilot.Mouse) h.bAllowBroomMouse = true;
        var r = w.AllActors<RemembrallReferee>().Single();
        var d = w.AllActors<BroomDraco>().Single();
        Assert.True(M48Flows.StepUntil(host, () => r.IsInState("GamePlay"), 60 * 120));
        int tick = 0;
        bool won = M48Flows.StepUntil(host, () => r.IsInState("GameWon"), 60 * 300, () =>
        {
            tick++;
            if (r.IsInState("GameBump") && (tick & 15) == 0) return Action(pilot);
            return Fly(pilot, h, d.Location, -10000f, mayBoost: !r.IsInState("GameBump"));
        });
        _o.WriteLine($"{pilot}: bumps {d.Bumps}, referee {r.GetStateName()} at {host.Tick}");
        Assert.True(won, $"no win: bumps {d.Bumps}, {r.GetStateName()}");
        Assert.True(M48Flows.StepUntil(host, () => Hp1LevelFlow.PendingTravel(w) != null, 60 * 120), "no travel");
        Assert.Equal("Lev2_HogFront_3", Hp1LevelFlow.MapOfUrl(Hp1LevelFlow.PendingTravel(w)), StringComparer.OrdinalIgnoreCase);
    }
}
