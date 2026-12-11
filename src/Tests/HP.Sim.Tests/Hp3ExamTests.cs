using System;
using System.Collections.Generic;
using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>
/// hp3content13 (H3.22): the final exams (H3.md §3 H3.8) — HP3_FA1Ron (Ron's Carpe Retractum exam, GState100, from
/// 9240RonExamIntroPt1), then HP3_FA2Hermione, HP3_FA3Harry.
/// </summary>
public class Hp3ExamTests
{
    readonly ITestOutputHelper _o;
    public Hp3ExamTests(ITestOutputHelper o) { _o = o; }

    internal static Run StartRon(ITestOutputHelper o) => Hp3InsideHubTests.StartMap(o, "HP3_FA1Ron", "GSTATE100");

    /// <summary>Dev (HP_PROBE=1): top-down floor pictures of a map (MAP_IMG_DIR, MAP_TOPS: the trace tops).</summary>
    [SkippableFact]
    public void Exam_MapImage()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var map = Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_FA1Ron";
        var r = Hp3InsideHubTests.StartMap(_o, map, Environment.GetEnvironmentVariable("PROBE_STATE") ?? "GSTATE100");
        var dir = Environment.GetEnvironmentVariable("MAP_IMG_DIR") ?? System.IO.Path.GetTempPath();
        var b = (Environment.GetEnvironmentVariable("MAP_BOX") ?? "-1500,-6700,6800,-2000").Split(',').Select(float.Parse).ToArray();
        float step = float.Parse(Environment.GetEnvironmentVariable("MAP_STEP") ?? "16");
        var tops = (Environment.GetEnvironmentVariable("MAP_TOPS") ?? "2200").Split(',').Select(float.Parse).ToArray();
        var zr = (Environment.GetEnvironmentVariable("MAP_Z") ?? "-1700,1800").Split(',').Select(float.Parse).ToArray();
        var marks = new List<(Vector, (byte, byte, byte))>();
        foreach (var a in r.w.Actors.Where(a => a != null && a.bInCurrentGameState))
        {
            (byte, byte, byte)? c = a switch
            {
                ChallengeStar => (255, 255, 0),
                RetractumTarget => (255, 255, 255),
                SpellTrigger => (255, 0, 255),
                SpongifyPad => (0, 120, 0),
                CutSceneTrigger => (255, 0, 0),
                TelePit => (90, 0, 90),
                SaveBook => (0, 255, 255),
                Trigger => (255, 128, 0),
                _ => null,
            };
            if (c is { } cc) marks.Add((a.Location, cc));
        }
        marks.Add((r.Hero.Location, (0, 0, 0)));
        foreach (var top in tops)
        {
            var path = System.IO.Path.Combine(dir, $"{map}_{top:0}.png");
            Hp3MapImage.Write(path, r.Hero, b[0], b[1], b[2], b[3], step, top, zr[0], zr[1], marks, int.Parse(Environment.GetEnvironmentVariable("MAP_SCALE") ?? "1"));
            _o.WriteLine($"wrote {path}");
        }
        foreach (var a in r.w.Actors.Where(a => a != null && a.bInCurrentGameState && (a is ChallengeStar || a is RetractumTarget || a is SpellTrigger || a is SpongifyPad || a is CutSceneTrigger || a is TelePit || a is SaveBook || a is Trigger)).OrderBy(a => a.Location.X))
            _o.WriteLine($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} ev {a.Event} at {a.Location}");
        _o.WriteLine($"hero {r.Where}");
    }

    /// <summary>
    /// The end of Ron's exam (staged: Ron placed on the last room's ledge — the route there by input is
    /// <see cref="Ron_Dev"/>'s stages, unfinished in F): he walks by input onto the last shield RFS05 (CutSceneTrigger16 →
    /// 10000RFAFinalStarPickUP → EndChallengeTrigger: every shield of the exam → 10100RonExamExitWIN, else
    /// 10101RonExamExitLOSE), whose ONEXIT triggers FinalExamGame → the exam page (HPPageFinalExam: the score, Replay /
    /// Exit). Exit → RonExamExitDONE_CS → RonExamExitDONE (ChangeLevel HP3_FA2Hermione); Replay → RonExamExitReplay
    /// (ChangeLevel HP3_FA1Ron).
    /// </summary>
    [SkippableTheory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Ron_LastShield_ExamPage(bool allShields, bool exit)
    {
        var r = StartRon(_o);
        var m = Hp3Game.ChallengeStarManagerOf(r.w);
        if (allShields)
            foreach (var tag in new[] { "RFS01", "RFS02", "RFS03", "RFS04" })   // staging: the four before the last found
            {
                var item = r.w.Level.Spawn<ChallengeStarInvItem>();
                item.StarName = tag;
                m.ChallengeStarFound(item);
                item.Destroy();
            }
        Assert.True(Hp3Game.FancySetLocation(r.Hero, new Vector(6011f, -3133f, 1400f)), "staging: Ron on the last ledge");
        r.Idle(30);
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "RFS05");
        Walk(r, 60 * 10, () => star.bDeleteMe || r.Played("10000RFAFinalStarPickUP"), star.Location);
        Assert.True(r.Played("10000RFAFinalStarPickUP"), $"the last shield → 10000RFAFinalStarPickUP: {r.Where}");
        r.Idle(60 * 60, () => Hp3Game.FinalExamPage(r.w) != null);
        string end = allShields ? "10100RonExamExitWIN" : "10101RonExamExitLOSE";
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; found {m.NumFound()}/{m.TotalInLevel()}");
        Assert.True(r.Played(end), $"{end} should play");
        var page = Hp3Game.FinalExamPage(r.w);
        Assert.NotNull(page);
        Assert.Equal(allShields ? 5 : 1, Hp3Game.FinalExamShields(r.w));
        Assert.Equal(EndChallengeOutcome(r), allShields);
        r.WaitScenes();
        Assert.True(Hp3Game.ChooseFinalExam(r.w, exit));   // the player's click on the page (see FinalExam.cs)
        Assert.Null(Hp3Game.FinalExamPage(r.w));
        r.Idle(60 * 20, () => Hp3Game.PendingTravel(r.w) != null);
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} travel {Hp3Game.PendingTravel(r.w)}; scenes {string.Join(", ", r.Scenes)}");
        _o.WriteLine($"cut scenes: {string.Join(", ", r.w.Actors.OfType<KWCutScene>().Select(c => $"{c.Tag}:{c.ScriptFileName}:{c.GetStateName()}"))}");
        foreach (var l in CutLog.Lines(r.w).TakeLast(15)) _o.WriteLine("  log " + l);
        // the exit scene starts and ends within the click (its two lines: FadeTo, ChangeLevel), so it is found in the cut-scene log
        Assert.Contains(CutLog.Lines(r.w), l => l.StartsWith(exit ? "[RONEXAMEXITDONE.CutScene]:SceneStarted" : "[RONEXAMEXITREPLAY.CutScene]:SceneStarted"));
        Assert.StartsWith(exit ? "HP3_FA2Hermione" : "HP3_FA1Ron", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    static bool EndChallengeOutcome(Run r) => r.w.Actors.OfType<EndChallengeTrigger>().Single().bAlreadyWon;

    // ------------------------------------------------------------------ HP3_FA1Ron stages

    internal static void Log(Run r, string s) => r.o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} {s}");

    internal static string Movers(Run r, params string[] names) => string.Join("; ", names.Select(n => r.w.FindActor(n) is Mover m ? $"{n} {m.Location} rot {m.Rotation} phys {m.Physics} rr {m.RotationRate} key {m.KeyNum}" : n + " ?"));

    /// <summary>The actor a point trace straight down from <paramref name="at"/> hits first (within 900 UU).</summary>
    internal static Actor Below(Run r, Vector at, out Vector hitAt)
    {
        r.w.SingleLineCheck(out var hit, r.Hero, at - new Vector(0f, 0f, 900f), at, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
        hitAt = hit.Location;
        return hit.Time < 1f ? hit.Actor ?? r.w.Level : null;
    }

    /// <summary>Debug: the separate floor pieces (connected cells, box-traced down from <paramref name="top"/>, heights in
    /// [z0, z1], neighbours within 24 UU of height) in a box: centre, height, extent, cell count.</summary>
    internal static List<(Vector c, float minX, float minY, float maxX, float maxY, int n)> FloorPieces(Run r, float x0, float y0, float x1, float y1, float step, float top, float z0, float z1, int minCells = 4)
    {
        var h = r.Hero;
        var ext = new Vector(h.CollisionRadius, h.CollisionRadius, h.CollisionHeight);
        int W = (int)((x1 - x0) / step) + 1, H = (int)((y1 - y0) / step) + 1;
        var z = new float[W, H];
        for (int i = 0; i < W; i++)
            for (int j = 0; j < H; j++)
            {
                r.w.SingleLineCheck(out var hit, h, new Vector(x0 + i * step, y0 + j * step, z0 - 100f), new Vector(x0 + i * step, y0 + j * step, top), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                z[i, j] = hit.Time > 0f && hit.Time < 1f && hit.Location.Z >= z0 && hit.Location.Z <= z1 ? hit.Location.Z : float.NaN;
            }
        var seen = new bool[W, H];
        var res = new List<(Vector, float, float, float, float, int)>();
        for (int i = 0; i < W; i++)
            for (int j = 0; j < H; j++)
            {
                if (seen[i, j] || float.IsNaN(z[i, j])) continue;
                var q = new Queue<(int, int)>(); q.Enqueue((i, j)); seen[i, j] = true;
                float sx = 0, sy = 0, sz = 0, mnx = float.MaxValue, mny = float.MaxValue, mxx = float.MinValue, mxy = float.MinValue; int n = 0;
                while (q.Count > 0)
                {
                    var (a, b) = q.Dequeue();
                    float x = x0 + a * step, y = y0 + b * step;
                    sx += x; sy += y; sz += z[a, b]; n++;
                    mnx = Math.Min(mnx, x); mny = Math.Min(mny, y); mxx = Math.Max(mxx, x); mxy = Math.Max(mxy, y);
                    foreach (var (da, db) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                    {
                        int c = a + da, d = b + db;
                        if (c < 0 || d < 0 || c >= W || d >= H || seen[c, d] || float.IsNaN(z[c, d]) || Math.Abs(z[c, d] - z[a, b]) > 24f) continue;
                        seen[c, d] = true; q.Enqueue((c, d));
                    }
                }
                if (n >= minCells) res.Add((new Vector(sx / n, sy / n, sz / n), mnx, mny, mxx, mxy, n));
            }
        return res;
    }

    /// <summary>Debug: a text top view (rows north → south... y ascending top to bottom) of point traces down from
    /// <paramref name="top"/>: '#' starts in solid, '.' nothing within 900 UU, a mover's name's last digit where a mover
    /// is hit, else the level floor's height band (a..z, 25 UU each from 1000).</summary>
    static readonly float ZBase = float.Parse(Environment.GetEnvironmentVariable("DEV_ZBASE") ?? "1000"), ZBand = float.Parse(Environment.GetEnvironmentVariable("DEV_ZBAND") ?? "25");

    internal static void ScanGrid(Run r, float x0, float y0, float x1, float y1, float step, float top)
    {
        r.o.WriteLine(FormattableString.Invariant($"grid x {x0}..{x1} y {y0}..{y1} step {step} top {top}; hero {r.Hero.Location}"));
        for (float y = y0; y <= y1; y += step)
        {
            var sb = new System.Text.StringBuilder(FormattableString.Invariant($"{y,6:0} "));
            for (float x = x0; x <= x1; x += step)
            {
                if (Math.Abs(x - r.Hero.Location.X) < step / 2 && Math.Abs(y - r.Hero.Location.Y) < step / 2) { sb.Append('@'); continue; }
                r.w.SingleLineCheck(out var hit, r.Hero, new Vector(x, y, top - 900f), new Vector(x, y, top), HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                if (hit.Time >= 1f) sb.Append('.');
                else if (hit.Time <= 0f) sb.Append('#');
                else if (hit.Actor is Mover mv) sb.Append(mv.ObjectName.ToString()[^1]);
                else sb.Append((char)('a' + Math.Clamp((int)((hit.Location.Z - ZBase) / ZBand), 0, 25)));
            }
            r.o.WriteLine(sb.ToString());
        }
    }

    /// <summary>Debug: a side view along X at <paramref name="y"/> (or along Y at x when <paramref name="alongY"/>):
    /// '#' a point in solid, a mover's last digit where a short trace down hits a mover, '.' open.</summary>
    internal static void SideGrid(Run r, float fixedC, float a0, float a1, float z0, float z1, float step, bool alongY)
    {
        r.o.WriteLine(FormattableString.Invariant($"side {(alongY ? "x" : "y")}={fixedC} {(alongY ? "y" : "x")} {a0}..{a1} z {z0}..{z1} step {step}"));
        for (float z = z1; z >= z0; z -= step)
        {
            var sb = new System.Text.StringBuilder(FormattableString.Invariant($"{z,6:0} "));
            for (float a = a0; a <= a1; a += step)
            {
                var p = alongY ? new Vector(fixedC, a, z) : new Vector(a, fixedC, z);
                r.w.SingleLineCheck(out var hit, r.Hero, p - new Vector(0f, 0f, step), p, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                sb.Append(hit.Time >= 1f ? '.' : hit.Time <= 0f ? '#' : hit.Actor is Mover mv ? mv.ObjectName.ToString()[^1] : '_');
            }
            r.o.WriteLine(sb.ToString());
        }
    }

    /// <summary>A turning platform's arms: their directions relative to the mover's yaw (degrees, found by point traces
    /// down from just above the arms at radius <paramref name="rad"/>) and their reach.</summary>
    internal static (List<double> offsets, float reach) Arms(Run r, Actor m, float rad = 250f, float z = 1300f)
    {
        var hits = new List<int>();
        for (int a = 0; a < 360; a++)
        {
            var pt = new Vector(m.Location.X + (float)Math.Cos(a * Math.PI / 180) * rad, m.Location.Y + (float)Math.Sin(a * Math.PI / 180) * rad, z);
            r.w.SingleLineCheck(out var hit, r.Hero, pt - new Vector(0f, 0f, 100f), pt, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
            if (hit.Time > 0f && hit.Time < 1f && hit.Actor == m) hits.Add(a);
        }
        // cluster consecutive angles (wrapping)
        var clusters = new List<List<int>>();
        foreach (var a in hits)
        {
            if (clusters.Count > 0 && a - clusters[^1][^1] <= 2) clusters[^1].Add(a); else clusters.Add(new List<int> { a });
        }
        if (clusters.Count > 1 && clusters[0][0] == 0 && clusters[^1][^1] == 359) { clusters[0].InsertRange(0, clusters[^1].Select(a => a - 360)); clusters.RemoveAt(clusters.Count - 1); }
        double yawDeg = m.Rotation.Yaw * 360.0 / 65536.0;
        var offs = clusters.Select(c => ((c.Average() - yawDeg) % 360 + 360) % 360).ToList();
        float reach = 0f;
        foreach (var o in offs)
            for (float rr = rad; rr < 700f; rr += 5f)
            {
                double ang = (o + yawDeg) * Math.PI / 180;
                var pt = new Vector(m.Location.X + (float)Math.Cos(ang) * rr, m.Location.Y + (float)Math.Sin(ang) * rr, z);
                r.w.SingleLineCheck(out var hit, r.Hero, pt - new Vector(0f, 0f, 100f), pt, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                if (!(hit.Time > 0f && hit.Time < 1f && hit.Actor == m)) { reach = Math.Max(reach, rr - 5f); break; }
            }
        return (offs, reach);
    }

    /// <summary>The point at <paramref name="rad"/> along the arm (offset <paramref name="off"/> degrees from the yaw) of
    /// turning platform <paramref name="m"/> now.</summary>
    internal static Vector ArmPoint(Actor m, double off, float rad)
    {
        double ang = (off + m.Rotation.Yaw * 360.0 / 65536.0) * Math.PI / 180;
        return new Vector(m.Location.X + (float)Math.Cos(ang) * rad, m.Location.Y + (float)Math.Sin(ang) * rad, m.Location.Z);
    }

    /// <summary>Debug: what the hero's box hits moving toward <paramref name="to"/> (at its own height).</summary>
    internal static string Ahead(Run r, Vector to)
    {
        var h = r.Hero;
        var end = new Vector(to.X, to.Y, h.Location.Z);
        r.w.SingleLineCheck(out var hit, h, end, h.Location, HP.Sim.Collision.TraceFlags.AllBlocking, new Vector(h.CollisionRadius, h.CollisionRadius, h.CollisionHeight));
        var a = hit.Actor;
        return $"{a?.GetType().Name} {a?.ObjectName} at {hit.Location} n {hit.Normal} t {hit.Time:0.00}" + (a == null || a is LevelInfo ? "" : $" [{a.ObjectName} loc {a.Location} rot {a.Rotation} tag {a.Tag} group {a.Group} phys {a.Physics} hidden {a.bHidden} coll {a.bCollideActors}/{a.bBlockActors} state {a.GetStateName()}:{Hp3LibraryTests.Fields(a)}]");
    }

    /// <summary>Whether <paramref name="m"/> is under the hero all round (point traces at the centre and 24 UU out).</summary>
    internal static bool Over(Run r, Actor m, float margin = 24f)
    {
        var at = r.Hero.Location;
        foreach (var d in new[] { Vector.Zero, new Vector(margin, 0f, 0f), new Vector(-margin, 0f, 0f), new Vector(0f, margin, 0f), new Vector(0f, -margin, 0f) })
            if (Below(r, at + d, out _) != m) return false;
        return true;
    }

    /// <summary>Carpe Retractum by input at a hanging target (RT_PullDrop): lock, cast, hang on the cord, wait until
    /// <paramref name="platform"/> passes under the hero and let go (jump) onto it.</summary>
    /// <summary>As <see cref="HangAndDrop(Run,string,string,Func{bool},int,float)"/> for any target and drop condition
    /// (a floor of the level passing under a moving target).</summary>
    internal static bool HangLog = Environment.GetEnvironmentVariable("HP_HANG") == "1";

    internal static void HangAndDropWhen(Run r, RetractumTarget rt, Func<bool> dropWhen, string what, Func<bool> castWhen = null, int waitTicks = 60 * 40)
    {
        r.Idle(60 * 3, () => KWCutScene.Playing(r.w) == null && r.Hero.Physics == EPhysics.PHYS_Walking);
        if (castWhen != null) { r.Idle(60 * 40, castWhen); Assert.True(castWhen(), $"cast spot for {rt.ObjectName}: {r.Where}"); }
        var locked = AimAndLockMoving(r, rt);
        r.Step(null);
        if (locked != rt)
        {
            var cam = r.controller.vCameraStart();
            r.w.SingleLineCheck(out var hit, r.Hero, rt.Location, cam, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
            Log(r, $"no lock: cam {cam} → {rt.Location} hit {hit.Actor?.ObjectName} at {hit.Location} t {hit.Time:0.00}; cursor at {(r.controller.Cursor as Actor)?.Location}");
        }
        Assert.True(locked == rt, $"lock {rt.ObjectName}: got {locked?.ObjectName}; {r.Where}");
        r.Idle(60 * 6, () => rt.bReachedDest);
        Assert.True(rt.bReachedDest, $"hanging at {rt.ObjectName}: {r.Where}");
        for (int i = 0; i < waitTicks && !dropWhen(); i++)
        {
            r.Step(null);
            if (HangLog && i % 20 == 0) Log(r, $"  hang {r.Where} {r.Hero.GetStateName()} rt {rt.Location} {rt.GetStateName()} below {Below(r, r.Hero.Location, out var bz)?.ObjectName} {bz.Z:0}");
        }
        Log(r, $"hanging at {rt.ObjectName} {r.Where}; below {Below(r, r.Hero.Location, out var at)?.ObjectName} at {at}");
        Assert.True(dropWhen(), $"{what} should pass under the hero: {r.Where}");
        Hp3Ch2Tests.Press(r, DeviceButtons.Jump);
        r.Idle(60 * 3, () => r.Hero.Physics == EPhysics.PHYS_Walking);
        Log(r, $"dropped from {rt.ObjectName}: {r.Where} base {r.Hero.Base?.ObjectName}");
        Assert.Equal(EPhysics.PHYS_Walking, r.Hero.Physics);
    }

    /// <summary>As Hp3Ch1Tests.AimAndLock for a moving target: the camera is turned at where the target will be
    /// <paramref name="lead"/> seconds on (its velocity measured tick to tick), with a faster turn.</summary>
    internal static Actor AimAndLockMoving(Run r, Actor target, float lead = 0.25f)
    {
        var c = r.controller;
        var last = target.Location;
        for (int i = 0; i < 300; i++)
        {
            var vel = (target.Location - last) * 60f;
            last = target.Location;
            var cam = c.rCameraRot();
            var aim = (target.Location + vel * lead - c.vCameraStart()).Rotation();
            r.Step(new[] { new DeviceInput
            {
                aTurn = Math.Clamp((short)(aim.Yaw - cam.Yaw) / 1500f, -1f, 1f),
                aLookUp = Math.Clamp((short)(aim.Pitch - cam.Pitch) / 1500f, -1f, 1f),
                Buttons = i >= 25 ? DeviceButtons.Fire : DeviceButtons.None,
            } });
            if ((c.Cursor as SpellCursor)?.aCurrentTarget is Actor locked) return locked;
        }
        return null;
    }

    /// <summary>Whether the level's floor under the hero (point traces at the centre and 24 UU out) is inside the box and
    /// between the heights.</summary>
    internal static bool OverFloor(Run r, float x0, float y0, float x1, float y1, float z0, float z1)
    {
        var at = r.Hero.Location;
        if (at.X < x0 || at.X > x1 || at.Y < y0 || at.Y > y1) return false;
        foreach (var d in new[] { Vector.Zero, new Vector(24f, 0f, 0f), new Vector(-24f, 0f, 0f), new Vector(0f, 24f, 0f), new Vector(0f, -24f, 0f) })
        {
            var a = Below(r, at + d, out var hz);
            if (a == null || a is Mover || hz.Z < z0 || hz.Z > z1) return false;
        }
        return true;
    }

    internal static void HangAndDrop(Run r, string target, string platform, Func<bool> castWhen = null, int waitTicks = 60 * 40, float margin = 24f)
    {
        var rt = (RetractumTarget)r.w.FindActor(target);
        var m = r.w.FindActor(platform);
        r.Idle(60 * 3, () => KWCutScene.Playing(r.w) == null && r.Hero.Physics == EPhysics.PHYS_Walking);
        if (castWhen != null) { r.Idle(60 * 40, castWhen); Assert.True(castWhen(), $"cast spot for {target}: {r.Where}"); }
        var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, rt);
        r.Step(null);
        Assert.True(locked == rt, $"lock {target}: got {locked?.ObjectName}; {r.Where}");
        r.Idle(60 * 6, () => rt.bReachedDest);
        Assert.True(rt.bReachedDest, $"hanging at {target}: {r.Where}");
        r.Idle(waitTicks, () => Over(r, m, margin));
        Log(r, $"hanging at {target} {r.Where}; over {platform} {Over(r, m, margin)}; below {Below(r, r.Hero.Location, out var at)?.ObjectName} at {at}");
        Assert.True(Over(r, m, margin), $"{platform} should pass under the hero: {r.Where}");
        Hp3Ch2Tests.Press(r, DeviceButtons.Jump);
        r.Idle(60 * 3, () => r.Hero.Physics == EPhysics.PHYS_Walking);
        Log(r, $"dropped from {target}: {r.Where} base {r.Hero.Base?.ObjectName}");
        Assert.Same(m, r.Hero.Base);
    }

    /// <summary>Walks by input toward the points in turn (radius 16) for at most <paramref name="ticks"/> or until
    /// <paramref name="until"/>; no assertion (the caller checks).</summary>
    internal static bool Walk(Run r, int ticks, Func<bool> until, params Vector[] points)
    {
        var pilot = new HP.Game.HP3.Automation.Hp3Autopilot(r.w, points.Select(p => HP.Game.HP3.Automation.Hp3Autopilot.P(p.X, p.Y, 16f))) { StuckTicks = int.MaxValue };
        for (int i = 0; i < ticks && !until(); i++)
        {
            var din = new DeviceInput[1];
            pilot.Think(r.controller, ref din[0]);
            r.Step(din);
        }
        return until();
    }

    /// <summary><paramref name="p"/> turned about <paramref name="centre"/> by <paramref name="yaw"/> (UU yaw units).</summary>
    internal static Vector Rot(Vector p, Vector centre, int yaw)
    {
        double a = yaw * Math.PI / 32768.0;
        float dx = p.X - centre.X, dy = p.Y - centre.Y;
        return new Vector(centre.X + (float)(dx * Math.Cos(a) - dy * Math.Sin(a)), centre.Y + (float)(dx * Math.Sin(a) + dy * Math.Cos(a)), p.Z);
    }

    /// <summary>Walks by input toward <paramref name="target"/>; once within <paramref name="takeoff"/> (2D) jumps and keeps
    /// running at it until landed (or <paramref name="until"/>).</summary>
    internal static bool JumpToward(Run r, Vector target, float takeoff, int ticks, Func<bool> until)
    {
        var pilot = new HP.Game.HP3.Automation.Hp3Autopilot(r.w, new[] { HP.Game.HP3.Automation.Hp3Autopilot.P(target.X, target.Y, 8f) }) { StuckTicks = int.MaxValue };
        bool jumped = false;
        for (int i = 0; i < ticks && !until(); i++)
        {
            var din = new DeviceInput[1];
            pilot.Think(r.controller, ref din[0]);
            if (!jumped && (target - r.Hero.Location).Size2D() < takeoff && r.Hero.Physics == EPhysics.PHYS_Walking)
            {
                jumped = true;
                din[0].Buttons |= DeviceButtons.Jump; din[0].Pressed |= DeviceButtons.Jump;
            }
            else if (jumped && i > 0 && r.Hero.Physics == EPhysics.PHYS_Walking && (target - r.Hero.Location).Size2D() < takeoff - 20f) { r.Step(din); break; }
            r.Step(din);
        }
        return until();
    }

    /// <summary>A running jump by input: walk to <paramref name="takeoff"/>, run at <paramref name="land"/> with a jump at
    /// the take-off, until landed; asserts the hero landed at least at <paramref name="minZ"/> near the landing point.</summary>
    internal static void Hop(Run r, string what, Vector takeoff, Vector land, float minZ)
    {
        r.Idle(60 * 2, () => r.Hero.Physics == EPhysics.PHYS_Walking && KWCutScene.Playing(r.w) == null);
        var dir = new Vector(land.X - takeoff.X, land.Y - takeoff.Y, 0f);
        dir = dir * (1f / Math.Max(1f, dir.Size2D()));
        var pilot = new HP.Game.HP3.Automation.Hp3Autopilot(r.w, new[]
        {
            HP.Game.HP3.Automation.Hp3Autopilot.P(takeoff.X - dir.X * 50f, takeoff.Y - dir.Y * 50f, 10f),
            HP.Game.HP3.Automation.Hp3Autopilot.P(takeoff.X, takeoff.Y, 12f, jump: true),
            HP.Game.HP3.Automation.Hp3Autopilot.P(land.X, land.Y, 20f),
        }) { StuckTicks = int.MaxValue };
        bool air = false;
        for (int i = 0; i < 60 * 12; i++)
        {
            var din = new DeviceInput[1];
            pilot.Think(r.controller, ref din[0]);
            r.Step(din);
            if (r.Hero.Physics == EPhysics.PHYS_Falling) air = true;
            if (HangLog && (air || i % 10 == 0)) Log(r, $"   hop {r.Hero.Location} v {r.Hero.Velocity} {r.Hero.Physics}");
            if (air && r.Hero.Physics == EPhysics.PHYS_Walking) { r.Idle(5); break; }
        }
        Log(r, $"hop {what}: {r.Where} (aimed {land})");
        Assert.True(r.Hero.Location.Z >= minZ && (r.Hero.Location - land).Size2D() < 120f, $"hop {what}: {r.Where}");
    }

    /// <summary>
    /// Test player's timing search (not game code): a running jump by input from where the hero stands toward
    /// <paramref name="aim"/> (a turning platform's centre), tried now and, when it does not land on
    /// <paramref name="onto"/>, tried again a few ticks later from the same moment (the simulation snapshot restored) —
    /// as a player waits for the platform to come round. The kept run is plain input.
    /// </summary>
    internal static void JumpOnto(Run r, Actor onto, Func<Vector> aim, string what, int tries = 300, int every = 6, int runUp = 10, bool atEdge = false, int[] runUps = null)
    {
        string ontoName = onto.ObjectName.ToString();
        if (runUps != null) tries = runUps.Length;   // a still platform: the run-up's length searched instead of the moment
        for (int k = 0; k < tries; k++)
        {
            if (runUps != null) { runUp = runUps[k]; every = 0; }
            onto = r.w.FindActor(ontoName);   // a restored snapshot rebuilds the actors
            var snap = r.host.Snapshot();
            var scenes = r.Scenes.ToList();
            bool air = false;
            string cross = null;
            for (int i = 0; i < 60 * 4; i++)
            {
                if (cross == null && air && r.Hero.Location.Z < 1300f) cross = $"crossed z1300 at {r.Hero.Location} yaw {onto.Rotation.Yaw} below {Below(r, r.Hero.Location, out var bz)?.ObjectName} {bz.Z:0}";
                var c = r.controller;
                var a = aim();
                var cam = c.rCameraRot();
                var want = new Vector(a.X - r.Hero.Location.X, a.Y - r.Hero.Location.Y, 0f).Rotation();
                var din = new DeviceInput
                {
                    aTurn = Math.Clamp((short)(want.Yaw - cam.Yaw) / 2000f, -1f, 1f),
                    aForward = i < 15 ? 0f : 1f,
                };
                bool jumpNow = atEdge
                    ? !air && i >= 15 && r.Hero.Physics == EPhysics.PHYS_Walking && r.Hero.Base != null && Below(r, r.Hero.Location + new Vector(a.X - r.Hero.Location.X, a.Y - r.Hero.Location.Y, 0f).SafeNormal() * 30f, out _) != r.Hero.Base
                    : i == 15 + runUp;
                if (jumpNow) { din.Buttons = DeviceButtons.Jump; din.Pressed = DeviceButtons.Jump; }
                r.Step(new[] { din });
                if (r.Hero.Physics == EPhysics.PHYS_Falling) air = true;
                if (air && r.Hero.Physics == EPhysics.PHYS_Walking) break;
            }
            r.Idle(10);
            onto = r.w.FindActor(ontoName);
            if (r.Hero.Base == onto && r.Hero.Physics == EPhysics.PHYS_Walking) { Log(r, $"jump onto {what} (try {k}): {r.Where}"); return; }
            if (HangLog && k % 5 == 0) Log(r, $"  try {k}: {r.Where} base {r.Hero.Base?.ObjectName}; {cross}");
            r.host.Restore(snap);
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear(); r.Scenes.AddRange(scenes);
            r.Idle(every);
        }
        Assert.Fail($"no jump onto {what}: {r.Where}");
    }

    /// <summary>A cast by input without moving: waits for <paramref name="when"/>, locks <paramref name="target"/> and
    /// releases. Returns the locked actor.</summary>
    internal static Actor Cast(Run r, Actor target, Func<bool> when = null)
    {
        r.Idle(60 * 4, () => KWCutScene.Playing(r.w) == null && r.Hero != null);
        if (when != null) r.Idle(60 * 40, when);
        var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, target);
        r.Step(null);
        Log(r, $"cast at {target.ObjectName}: locked {locked?.ObjectName}; {r.Where}");
        return locked;
    }

    /// <summary>Section A: from the start corridor over the pit by the hanging targets.</summary>
    internal static void RonA(Run r)
    {
        Log(r, $"start {r.Where}; {Movers(r, "Mover30", "Mover17", "Mover49", "Mover16")}");
        r.WalkUntil(60 * 20, "to the corridor end", () => r.Hero.Location.X > -790f, HP.Game.HP3.Automation.Hp3Autopilot.P(-780f, -2800f, 16f));
        HangAndDrop(r, "RetractumTarget17", "Mover30");
        HangAndDrop(r, "RetractumTarget0", "Mover17", () => r.Hero.Location.X > 230f && r.Hero.Location.Y > -2900f);
        HangAndDrop(r, "RetractumTarget7", "Mover49");
        Log(r, $"on Mover49 {r.Where}; {Movers(r, "Mover49", "Mover16", "Mover28")}");
    }

    /// <summary>Section A's star: Carpe Retractum at the rope switch (SpellTrigger2 → Shield1Dis: the rope, 10000RonExamQC_01
    /// opens Shield1gate), the star RFS01 on the hub, then up by RetractumTarget18 onto the top platform (Mover16).</summary>
    internal static void RonASwitch(Run r)
    {
        var sw = r.w.FindActor("SpellTrigger2");
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "RFS01");
        Log(r, $"switch at {sw.Location} vuln {sw.vulnerableToClass?.Name} state {sw.GetStateName()}; star {star.Location}; {r.Where}");
        for (int k = 0; k < 4 && !r.Played("10000RonExamQC_01"); k++)
        {
            Cast(r, sw, () => r.Hero.Location.X < 1300f);
            r.Idle(60 * 3, () => r.Played("10000RonExamQC_01"));
            Log(r, $"cast {k} at the rope switch: {r.Where}; state {sw.GetStateName()}");
        }
        Assert.True(r.Played("10000RonExamQC_01"), $"the rope switch → QC_01: {r.Where}");
        r.WaitScenes();
        Log(r, $"after QC_01 {r.Where}; {Movers(r, "Mover28", "Mover2")}");
    }

    internal static void RonAStar(Run r)
    {
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "RFS01");
        if (Environment.GetEnvironmentVariable("DEV_STOP") == "astar") return;
        int before = ((HPHeroPawn)r.Hero).GetInventoryCount("ChallengeStar");
        for (int k = 0; k < 6 && !star.bDeleteMe; k++)
        {
            JumpToward(r, star.Location, 175f, 60 * 6, () => star.bDeleteMe);
            Log(r, $"star try {k}: {r.Where} star gone {star.bDeleteMe}");
            r.Idle(40);
        }
        Assert.True(star.bDeleteMe, $"RFS01 picked up: {r.Where}");
        Assert.Equal(before + 1, ((HPHeroPawn)r.Hero).GetInventoryCount("ChallengeStar"));
    }

    /// <summary>From the hub up by RetractumTarget18 onto the top platform (Mover16).</summary>
    internal static void RonATop(Run r)
    {
        r.Idle(60, () => r.Hero.Physics == EPhysics.PHYS_Walking);
        // The cursor ray from the hub stops under the top platform's hub: back onto a Mover49 arm off the hub's south
        // stem, then cast from the arm's south end.
        var m49 = r.w.FindActor("Mover49");
        var land = new Vector(1416f, -3070f, r.Hero.Location.Z);
        Walk(r, 60 * 4, () => r.Hero.Location.Y < -2925f, new Vector(1416f, -2930f, 0f));
        Log(r, $"stem end {r.Where}");
        // the arm reaches the landing point in ~0.5 s: it is now 2000 yaw units behind it (rotation +4000/s)
        var lead = Rot(land, m49.Location, -2000);
        r.Idle(60 * 30, () => Below(r, lead + new Vector(0f, 0f, 200f), out _) == m49);
        JumpToward(r, land, 1000f, 60 * 3, () => false);
        r.Idle(30);
        Log(r, $"jumped to the arm: {r.Where} base {r.Hero.Base?.ObjectName}");
        Assert.Same(m49, r.Hero.Base);
        HangAndDrop(r, "RetractumTarget18", "Mover16", () => r.Hero.Location.Y < -2990f);
        Log(r, $"on Mover16: {r.Where}");
    }

    /// <summary>Section B: from the top of tower A by RetractumTarget5 (RDT2) onto B's turning platform (Mover1).</summary>
    internal static void RonB(Run r)
    {
        HangAndDrop(r, "RetractumTarget5", "Mover1", () => r.Hero.Location.Y < -3000f);
        Log(r, $"on Mover1: {r.Where}; {Movers(r, "Mover1")}");
    }

    /// <summary>Section C: from B's platform over to the round hall (the circling targets RT1).</summary>
    internal static void RonC(Run r)
    {
        string Rts() => string.Join("; ", new[] { "RetractumTarget4", "RetractumTarget9", "RetractumTarget11", "RetractumTarget19" }.Select(n => { var a = (RetractumTarget)r.w.FindActor(n); return $"{n} {a.Location} act {a.bActive} {a.GetStateName()} base {a.Base?.ObjectName} phys {a.Physics}"; }));
        Log(r, $"{r.Where}; {Rts()}");
        var rts = new[] { "RetractumTarget4", "RetractumTarget9", "RetractumTarget11", "RetractumTarget19" }.Select(n => (RetractumTarget)r.w.FindActor(n)).ToArray();
        RetractumTarget North() => rts.FirstOrDefault(t => t.Location.Y > -4880f && Math.Abs(t.Location.X - 1416f) < 260f);
        // From the south end of B's platform when a circling target is near the north of its round.
        r.Idle(60 * 60, () => r.Hero.Location.Y < -4250f && North() != null);
        var rt = North();
        Assert.True(rt != null, $"a target near the north: {r.Where}; {Rts()}");
        HangAndDropWhen(r, rt, () => OverFloor(r, 1330f, -6110f, 1500f, -5950f, 700f, 1100f), "the south platform");
        Log(r, $"south platform: {r.Where}");
    }

    /// <summary>Section C, south: Carpe Retractum at the bell rope (SpellTrigger34 → PullDis: the rope, the bell,
    /// 10000RonExamQC_02 opens Portcullis1, TrapDoorA), then the star RFS02 where the bridge meets the ring.</summary>
    internal static void RonCRope(Run r)
    {
        var sw = r.w.FindActor("SpellTrigger34");
        for (int k = 0; k < 4 && !r.Played("10000RonExamQC_02"); k++)
        {
            if (k > 0) Walk(r, 60 * 3, () => false, new Vector(1416f, -6200f, 0f));
            Cast(r, sw);
            r.Idle(60 * 3, () => r.Played("10000RonExamQC_02"));
        }
        Assert.True(r.Played("10000RonExamQC_02"), $"the bell rope → QC_02: {r.Where}");
        r.WaitScenes();
    }

    static RetractumTarget[] CircleTargets(Run r) => new[] { "RetractumTarget4", "RetractumTarget9", "RetractumTarget11", "RetractumTarget19" }.Select(n => (RetractumTarget)r.w.FindActor(n)).ToArray();

    /// <summary>Section C, east: from the south platform (a gate of bars shuts it off from the ring) by a circling target
    /// onto the east ledge, through the raised portcullis onto the ring and round to the star RFS02.</summary>
    internal static void RonCRing(Run r)
    {
        var rts = CircleTargets(r);
        // a target coming round toward the platform (the round runs south → east): just west of south, near
        RetractumTarget Near() => rts.FirstOrDefault(t => t.Location.Y < -5900f && t.Location.X < 1416f && t.Location.X > 1000f);
        r.Idle(60 * 60, () => Near() != null);
        var rt = Near();
        Assert.True(rt != null, $"a target near the platform: {r.Where}");
        HangAndDropWhen(r, rt, () => OverFloor(r, 1975f, -5470f, 2160f, -5300f, 700f, 1100f), "the east ledge");
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "RFS02");
        Walk(r, 60 * 20, () => star.bDeleteMe, new Vector(2000f, -5392f, 0f), new Vector(1760f, -5392f, 0f), new Vector(1700f, -5150f, 0f), new Vector(1416f, -5060f, 0f), new Vector(1150f, -5140f, 0f), new Vector(1070f, -5392f, 0f), new Vector(1140f, -5640f, 0f), star.Location);
        Log(r, $"RFS02 {star.bDeleteMe}: {r.Where}; {Movers(r, "Mover40")}; ahead: {Ahead(r, star.Location)}");
        Assert.True(star.bDeleteMe, $"RFS02 picked up: {r.Where}");
    }

    /// <summary>Section C, up: Spongify the ring's pad (SpongifyPad3 → SpongifyTarget4) up to the gallery, then the
    /// gallery's pad (SpongifyPad1 → SpongifyTarget1) up through the star RFS03 over the hall.</summary>
    internal static void RonCUp(Run r)
    {
        Log(r, $"skeletons: {string.Join(", ", r.w.Actors.OfType<CharmedSkeleton>().Where(s => !s.bDeleteMe && !s.bHidden).Select(s => $"{s.ObjectName} {s.Tag} {s.GetStateName()} at {s.Location}"))}");
        // The ring's three skeletons (Trigger1/Trigger9 raised them as Ron came round): fought first.
        r.SmartStrafe = true;
        try { Hp3ShackTests.FightWave(r, "CharmedSkeleton8", "CharmedSkeleton11", "CharmedSkeleton7"); }
        finally { r.SmartStrafe = false; }
        Log(r, $"ring clear: {r.Where} health {r.Hero.Health}");
        Hp3GlaciusTests.Bounce(r, "SpongifyPad3");
        r.Idle(30);
        Log(r, $"gallery: {r.Where}; skeletons: {string.Join(", ", r.w.Actors.OfType<CharmedSkeleton>().Where(s => !s.bDeleteMe && !s.bHidden).Select(s => $"{s.ObjectName} {s.Tag} {s.GetStateName()} at {s.Location}"))}");
    }


    /// <summary>
    /// hp3content20 (H3.28): RFS03 — the gallery round hall C is cut in two by the bar gates at y ≈ −5392 (GL_gate_SM,
    /// StaticMeshActor6/64, from the outer wall to the central block): the south half, with the pad up to the shield
    /// (SpongifyPad1 → SpongifyTarget1 on the central block's top, RFS03), is reached from outside. Out of the north
    /// gallery's window onto the balcony, ledge to ledge round the tower's east (NE, E1, E, E2, SE: running jumps), a last
    /// jump west onto the ledge outside the south gallery's east window and in through it (Trigger3 → MTrigB → Skeletons2).
    /// </summary>
    internal static void RonCSouth(Run r)
    {
        if (Hp3HermExamTests.DevRoutes(r) | DevLook(r)) return;
        var toBalcony = Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(1620f, -4860f, 0f), 16f, 40f, 200000);
        Assert.True(toBalcony != null, $"route to the north window: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 15, () => (r.Hero.Location - new Vector(1620f, -4860f, r.Hero.Location.Z)).Size2D() < 16f, toBalcony.ToArray());
        Log(r, $"balcony: {r.Where}");
        var hops = (Environment.GetEnvironmentVariable("DEV_SHOPS") ?? "1690 -4870 1965 -4870; 1940 -4950 1936 -5180; 1955 -5240 2122 -5372; 2112 -5455 1950 -5592; 1930 -5668 1925 -5935; 1885 -5905 1630 -5905").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var h in hops)
        {
            var v = h.Trim().Split(' ').Select(float.Parse).ToArray();
            Hop(r, h, new Vector(v[0], v[1], 0f), new Vector(v[2], v[3], 0f), 1330f);
        }
        var inside = new Vector(1620f, -5780f, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, inside, 16f, 40f, 200000);
        Assert.True(route != null, $"route into the south gallery: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 15, () => (r.Hero.Location - new Vector(inside.X, inside.Y, r.Hero.Location.Z)).Size2D() < 20f, route.ToArray());
        r.WaitScenes();
        Log(r, $"south gallery: {r.Where} health {r.Hero.Health}; skeletons {Skels(r)}");
    }

    /// <summary>hp3content20: the south gallery's skeletons (Skeletons2, raised as Ron came in), then Spongify at
    /// SpongifyPad1 and the bounce up onto the central block's top through the shield RFS03.</summary>
    internal static void RonCPad(Run r)
    {
        if (Hp3HermExamTests.DevRoutes(r) | DevLook(r)) return;
        var near = r.w.Actors.OfType<CharmedSkeleton>().Where(s => !s.bDeleteMe && !s.bHidden && s.Location.Y < -5392f && s.Location.Z > 1250f).Select(s => s.ObjectName.ToString()).ToArray();
        Log(r, $"south skeletons: {string.Join(", ", near)}");
        if (near.Length > 0 && Environment.GetEnvironmentVariable("DEV_FIGHT2") == "1")
        {
            r.SmartStrafe = true;
            try { Hp3ShackTests.FightWave(r, near); }
            finally { r.SmartStrafe = false; }
        }
        Log(r, $"south gallery clear: {r.Where} health {r.Hero.Health}");
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "RFS03");
        Hp3GlaciusTests.Bounce(r, "SpongifyPad1");
        r.Idle(30);
        Walk(r, 60 * 4, () => star.bDeleteMe, star.Location);
        Log(r, $"RFS03 {star.bDeleteMe}: {r.Where}");
        Assert.True(star.bDeleteMe, $"RFS03 picked up: {r.Where}");
    }

    /// <summary>hp3content20: off the central block's west side down onto the south gallery (its north end is closed by a
    /// blocking volume, BlockingVolume2, and a railing), out of the south gallery's west window onto the ledge outside
    /// and ledge to ledge round the tower's west (the north route's hops mirrored: S, SW, W) to the outer-wall room.</summary>
    internal static void RonCBack(Run r)
    {
        if (Hp3HermExamTests.DevRoutes(r) | DevLook(r)) return;
        Walk(r, 60 * 6, () => r.Hero.Physics == EPhysics.PHYS_Walking && r.Hero.Location.Z < 1450f, new Vector(1330f, -5470f, 0f), new Vector(1230f, -5560f, 0f));
        r.Idle(20);
        Log(r, $"south gallery again: {r.Where} health {r.Hero.Health}; skeletons {Skels(r)}");
        var sw = new Vector(1200f, -5905f, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, sw, 16f, 40f, 200000);
        Assert.True(route != null, $"route to the south-west window: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 15, () => (r.Hero.Location - new Vector(sw.X, sw.Y, r.Hero.Location.Z)).Size2D() < 20f, route.ToArray());
        Log(r, $"south-west ledge: {r.Where} health {r.Hero.Health}");
        var hops = (Environment.GetEnvironmentVariable("DEV_WHOPS") ?? "1130 -5924 880 -5924; 890 -5839 896 -5594; 865 -5529 722 -5412").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var h in hops)
        {
            var v = h.Trim().Split(' ').Select(float.Parse).ToArray();
            Hop(r, h, new Vector(v[0], v[1], 0f), new Vector(v[2], v[3], 0f), 1330f);
        }
    }

    /// <summary>Section C, round the tower: out of the north gallery's window onto the balcony and ledge to ledge round
    /// the outside of the tower (running jumps).</summary>
    internal static void RonCLedges(Run r)
    {
        if (Hp3HermExamTests.DevRoutes(r) | DevLook(r)) return;
        // hp3content20: after RFS03 (stages csouth … cback) Ron already came round the west from the south side
        if (Hp3Game.ChallengeStarManagerOf(r.w).HasChallengeStarBeenFound("RFS03")) { Log(r, $"cledges: round the west already: {r.Where}"); return; }
        var toBalcony = Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(1620f, -4860f, 0f), 16f, 40f, 200000);
        Assert.True(toBalcony != null, $"route to the north window: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 15, () => (r.Hero.Location - new Vector(1620f, -4860f, r.Hero.Location.Z)).Size2D() < 16f, toBalcony.ToArray());
        Log(r, $"balcony: {r.Where}");
        var hops = (Environment.GetEnvironmentVariable("DEV_HOPS") ?? "1545 -4880 1235 -4880; 1130 -4860 880 -4860; 890 -4945 896 -5190; 865 -5255 722 -5372").Split(';', StringSplitOptions.RemoveEmptyEntries);
        foreach (var h in hops)
        {
            var v = h.Trim().Split(' ').Select(float.Parse).ToArray();
            Hop(r, h, new Vector(v[0], v[1], 0f), new Vector(v[2], v[3], 0f), 1330f);
        }
        if (Environment.GetEnvironmentVariable("DEV_REACH") is string box)
        {
            var b = box.Split(' ').Select(float.Parse).ToArray();
            for (float yy = b[3]; yy >= b[1]; yy -= 20f)
            {
                var sb = new System.Text.StringBuilder($"reach y {yy}: ");
                for (float xx = b[0]; xx <= b[2]; xx += 20f) sb.Append(Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(xx, yy, 0f), 8f, 120f, 60000) != null ? 'o' : '.');
                Log(r, sb.ToString());
            }
        }
    }

    /// <summary>Section D: the save book in the outer-wall room, Alohomora at the padlocked door (AlohomoraTrigger1 →
    /// Door1Dis: Lock1, Door1), through the jammed doors (Trigger6 → DoorJamDis) into the fire-crab room (Trigger16
    /// drops the portcullis behind, Trigger15 → FCroomDispatcher wakes the crabs).</summary>
    internal static void RonD(Run r)
    {
        var lk = r.w.FindActor("AlohomoraTrigger1");
        var inRoom = Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(480f, -5330f, 0f), 16f, 40f, 200000);
        Assert.True(inRoom != null, $"route into the outer-wall room: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 15, () => (r.Hero.Location - new Vector(480f, -5330f, r.Hero.Location.Z)).Size2D() < 20f, inRoom.ToArray());
        Func<bool> open = () => r.w.FindActor("Mover13") is Mover m && (m.KeyNum != 0 || m.bInterpolating);
        for (int k = 0; k < 3 && !open(); k++) { Cast(r, lk); r.Idle(90, open); }
        Assert.True(open(), $"Alohomora opens Door1: {r.Where}");
        Hp3ShackTests.WaitMovers(r, "Door1");
        Log(r, $"door open: {r.Where}; {Movers(r, "Mover13", "Mover0", "Mover12", "Mover9")}");
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, new Vector(440f, -4900f, 0f), 16f, 60f, 300000);
        Assert.True(route != null, $"route through the door: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 20, () => (r.Hero.Location - new Vector(440f, -4900f, r.Hero.Location.Z)).Size2D() < 24f, route.ToArray());
        Log(r, $"past the door: {r.Where}; {Movers(r, "Mover0", "Mover12", "Mover9")}");
        r.Idle(60 * 2);
        Walk(r, 60 * 10, () => r.Hero.Location.Y > -4650f, new Vector(440f, -4800f, 0f), new Vector(440f, -4620f, 0f));
        r.WaitScenes();
        Log(r, $"crab room: {r.Where}; {Movers(r, "Mover0", "Mover12", "Mover9")}; crabs {string.Join(", ", r.w.Actors.OfType<firecrab>().Where(c => !c.bDeleteMe).Select(c => $"{c.ObjectName} {c.Tag} {c.GetStateName()} at {c.Location}"))}; counter {((HP.Game.HP3.GamePlay.Counter)r.w.FindActor("Counter2")).NumToCount}");
    }

    /// <summary>The fire-crab room: each crab knocked over and pushed by Rictusempra (cast from the side away from the
    /// trap) into the pit at the room's north end (Trigger2 → Counter2, four crabs → 10000RonExamQC_03: the portcullises
    /// and the exit door open).</summary>
    internal static void RonDCrabs(Run r)
    {
        // hp3content20: test player's timing search (not game code, as JumpOnto): the crab fight started after a wait of
        // k·0.25 s, tried from the same moment (snapshot restored) until Ron comes out of it with at least half his health
        // (the crabs' fire is random: on the RFS03 route one try cost 80); else the best try is played again. The kept run
        // is plain input.
        int best = -1, bestHealth = -1;
        for (int k = 0; k < 8; k++)
        {
            var snap = r.host.Snapshot();
            var scenes = r.Scenes.ToList();
            r.Idle(k * 15);
            bool ok = true;
            try { RonDCrabsOnce(r); } catch (Xunit.Sdk.XunitException) { ok = false; }
            int health = ok && r.Hero != null ? r.Hero.Health : -1;
            Log(r, $"crab fight try {k}: done {ok} health {health}");
            if (health >= 50) return;
            if (health > bestHealth) { bestHealth = health; best = k; }
            r.host.Restore(snap);
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear(); r.Scenes.AddRange(scenes);
        }
        Assert.True(best >= 0, "no crab fight try got through");
        r.Idle(best * 15);
        RonDCrabsOnce(r);
    }

    static void RonDCrabsOnce(Run r)
    {
        var counter = (HP.Game.HP3.GamePlay.Counter)r.w.FindActor("Counter2");
        var pit = new Vector(440f, -3690f, 0f);
        for (int round = 0; round < 60 && !r.Played("10000RonExamQC_03"); round++)
        {
            r.WaitScenes();
            var crab = r.w.Actors.OfType<firecrab>().Where(c => !c.bDeleteMe && c.Location.Z > 1200f).OrderBy(c => (c.Location - pit).Size2D()).FirstOrDefault();
            if (crab == null) { r.Idle(30); continue; }
            var toward = new Vector(pit.X - crab.Location.X, pit.Y - crab.Location.Y, 0f).SafeNormal();
            var stance = crab.Location - toward * 170f;
            stance = new Vector(Math.Clamp(stance.X, 170f, 690f), Math.Clamp(stance.Y, -4780f, -3800f), 0f);
            Walk(r, 60 * 3, () => r.Hero == null || KWCutScene.Playing(r.w) != null || (r.Hero.Location - new Vector(stance.X, stance.Y, r.Hero.Location.Z)).Size2D() < 20f || crab.bDeleteMe, stance);
            if (r.Played("10000RonExamQC_03")) break;
            if (crab.bDeleteMe) continue;
            var locked = Hp3Ch1Tests.AimAndLock(r.host, r.controller, crab);
            r.Step(null);
            r.Idle(40);
            Log(r, $"crab round {round}: {crab.Tag} at {crab.Location} {crab.GetStateName()} locked {locked?.ObjectName}; counter {counter.NumToCount}; {r.Where} health {r.Hero.Health}");
        }
        Assert.True(r.Played("10000RonExamQC_03"), $"the four crabs in the pit → QC_03: {r.Where}");
        r.WaitScenes();
    }

    /// <summary>Out of the crab room through the opened door (ExitFCroom) onto the bridge over B (Trigger8 → RDT2: the pit
    /// below becomes a TelePit) to the star RFS04 at its middle.</summary>
    internal static void RonBBridge(Run r)
    {
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "RFS04");
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, star.Location, 16f, 60f, 400000);
        Assert.True(route != null, $"route to RFS04: {Hp3GridRoute.LastFailure}; {Movers(r, "Mover10", "Mover4", "Mover35")}");
        Walk(r, 60 * 30, () => star.bDeleteMe, route.ToArray());
        Log(r, $"RFS04 {star.bDeleteMe}: {r.Where} health {r.Hero.Health}");
        Assert.True(star.bDeleteMe, $"RFS04 picked up: {r.Where}");
    }

    /// <summary>Section E, the jumping room: from the bridge east through the hall to the room's ledge, Alohomora at the
    /// Hogwarts crest (SpellTrigger0 → OpenCrest), Depulso at the switch it uncovers (SpellTrigger3 → CrestRictusDis:
    /// 10000RonExamQC_04 opens the gate OpenGA3).</summary>
    internal static void RonE(Run r)
    {
        var ledge = new Vector(2276f, -3652f, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, ledge, 16f, 60f, 400000);
        Assert.True(route != null, $"route to the jumping room: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 40, () => (r.Hero.Location - new Vector(ledge.X, ledge.Y, r.Hero.Location.Z)).Size2D() < 24f, route.ToArray());
        Log(r, $"jumping room ledge: {r.Where} health {r.Hero.Health}");
        var crest = r.w.FindActor("SpellTrigger0");
        var sw = r.w.FindActor("SpellTrigger3");
        Log(r, $"crest {crest.vulnerableToClass?.Name} {crest.GetStateName()} proj {crest.bProjTarget}; switch {sw.vulnerableToClass?.Name} {sw.GetStateName()} proj {sw.bProjTarget}");
        for (int k = 0; k < 3 && !r.Played("10000RonExamQC_04"); k++)
        {
            if (crest.bProjTarget && crest.bCollideActors) { Cast(r, crest); r.Idle(90); }
            Log(r, $"after crest {k}: {Movers(r, "Mover3", "Mover7")}; switch {sw.GetStateName()} proj {sw.bProjTarget}");
            Cast(r, sw);
            r.Idle(120, () => r.Played("10000RonExamQC_04"));
        }
        Assert.True(r.Played("10000RonExamQC_04"), $"the crest switch → QC_04: {r.Where}");
        r.WaitScenes();
        Log(r, $"after QC_04: {r.Where}; {Movers(r, "Mover41", "Mover33", "Mover32", "Mover43")}");
    }

    /// <summary>Section E: from the ledge's south end onto the three turning platforms in turn (Mover33, Mover32,
    /// Mover43), each by a timed running jump.</summary>
    internal static void RonEPlatforms(Run r)
    {
        Walk(r, 60 * 10, () => r.Hero.Location.Y < -3930f, new Vector(2290f, -3800f, 0f), new Vector(2310f, -3940f, 0f));
        Log(r, $"ledge end: {r.Where}");
        var m33 = r.w.FindActor("Mover33");
        if (Environment.GetEnvironmentVariable("DEV_SCAN") is string scan)
        {
            Log(r, Movers(r, "Mover33", "Mover32", "Mover43", "Mover41"));
            foreach (var n in new[] { "Mover33", "Mover32", "Mover43" })
            {
                var (offs, reach) = Arms(r, r.w.FindActor(n));
                Log(r, $"{n} arms {string.Join(", ", offs.Select(o => o.ToString("0.0")))} reach {reach}");
            }
            foreach (var n in new[] { "SpellTrigger1", "RetractumTarget26", "Trigger10", "Trigger12", "Trigger13" })
                if (r.w.FindActor(n) is Actor a) Log(r, $"{n} {a.GetType().Name} at {a.Location} tag {a.Tag} ev {a.Event} state {a.GetStateName()} r {a.CollisionRadius} h {a.CollisionHeight}");
            foreach (var a in r.w.Actors.Where(a => a != null && (a.Tag.ToString() is "cr2" or "CRPostRise" or "CRPostRiseTarget" or "RS1" or "PostDispatcher" or "twolastD")))
                Log(r, $"tag {a.Tag}: {a.GetType().Name} {a.ObjectName} at {a.Location} state {a.GetStateName()}");
            var s = scan.Split(' ').Select(float.Parse).ToArray();   // x0 y0 x1 y1 step top [times every]
            int times = s.Length > 6 ? (int)s[6] : 1, every = s.Length > 7 ? (int)s[7] : 60;
            for (int k = 0; k < times; k++)
            {
                if (k > 0) r.Idle(every);
                Log(r, $"scan {k}: {Movers(r, "Mover33", "Mover32", "Mover43")}");
                ScanGrid(r, s[0], s[1], s[2], s[3], s[4], s[5]);
            }
            foreach (var side in (Environment.GetEnvironmentVariable("DEV_SIDE") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var v = side.Trim().Split(' ');   // x|y fixed a0 a1 z0 z1 step
                var n = v.Skip(1).Select(float.Parse).ToArray();
                SideGrid(r, n[0], n[1], n[2], n[3], n[4], n[5], v[0] == "x");
            }
            return;
        }
        if (Environment.GetEnvironmentVariable("DEV_STOP") == "m33")
        {
            foreach (var n in new[] { "Mover33", "Mover32", "Mover43" })
            {
                var mv = r.w.FindActor(n);
                Log(r, $"{n} yaw {mv.Rotation.Yaw}");
                for (int ang = 0; ang < 360; ang += 15)
                {
                    var sb = new System.Text.StringBuilder($"  {n} a{ang,3}: ");
                    for (float rad = 25f; rad <= 450f; rad += 25f)
                    {
                        var pt = mv.Location + new Vector((float)Math.Cos(ang * Math.PI / 180) * rad, (float)Math.Sin(ang * Math.PI / 180) * rad, 110f);
                        var a = Below(r, pt, out var hz);
                        sb.Append(a == mv ? $"{hz.Z:0} " : a == null ? "   . " : a is LevelInfo ? $"L{hz.Z,4:0}" : "   o ");
                    }
                    Log(r, sb.ToString());
                }
            }
            return;
        }
        JumpOnto(r, m33, () => new Vector(2480f, -3960f, 0f), "Mover33", runUp: 4);
        // The three platforms turn together (−2000/s, two opposite arms each, 350 UU long, arms at yaw ± 90°) with fixed
        // phases: the arm tips of neighbours pass within ~90 UU of each other twice a turn. Ride out to the arm's tip and
        // jump across when the other's tip comes near.
        foreach (var (prev, name) in new[] { ("Mover33", "Mover32"), ("Mover32", "Mover43") })
        {
            RideToTip(r, prev, float.Parse(Environment.GetEnvironmentVariable("DEV_RSTART") ?? "160"));
            WaitGap(r, prev, name, 300f, float.Parse(Environment.GetEnvironmentVariable("DEV_GAP") ?? "420"));
            RunJumpOnto(r, prev, name, float.Parse(Environment.GetEnvironmentVariable("DEV_RJUMP") ?? "320"));
        }
        Log(r, $"on Mover43: {r.Where}");
    }

    /// <summary>
    /// Test player's timing search (as <see cref="JumpOnto"/>): from where the hero stands on <paramref name="from"/>'s
    /// arm, a run out along the arm (turning with it) and a jump at <paramref name="rJump"/> from the hub, steering in the
    /// air at <paramref name="onto"/>'s nearest arm; tried from successive moments (snapshot restored) until it lands on
    /// <paramref name="onto"/>. The kept run is plain input.
    /// </summary>
    internal static void RunJumpOnto(Run r, string from, string onto, float rJump, int tries = 90, int every = 4)
    {
        for (int k = 0; k < tries; k++)
        {
            var snap = r.host.Snapshot();
            var scenes = r.Scenes.ToList();
            bool air = false, jumped = false;
            string info = null;
            for (int i = 0; i < 60 * 4; i++)
            {
                var hub = r.w.FindActor(from).Location;
                var h = r.Hero.Location;
                Vector want;
                if (!jumped)
                {
                    want = new Vector(h.X - hub.X, h.Y - hub.Y, 0f);   // out along the arm
                    if (want.Size2D() >= rJump) { jumped = true; info = $"jump at {h} r {want.Size2D():0}"; }
                }
                else want = NearTip(r, onto, 240f, 0.2f) - h;
                var cam = r.controller.rCameraRot();
                short dy = (short)(want.Rotation().Yaw - cam.Yaw);
                var din = new DeviceInput { aTurn = Math.Clamp(dy / 1500f, -1f, 1f), aForward = jumped || Math.Abs(dy) < 2500 ? 1f : 0f };
                if (jumped && !air) { din.Buttons = DeviceButtons.Jump; din.Pressed = DeviceButtons.Jump; }
                r.Step(new[] { din });
                if (r.Hero.Physics == EPhysics.PHYS_Falling) air = true;
                if (air && r.Hero.Physics == EPhysics.PHYS_Walking) break;
                if (air && r.Hero.Location.Z < 1250f) { info += $"; fell at {r.Hero.Location} target arm {NearTip(r, onto, 240f)}"; break; }
            }
            r.Idle(10);
            if (r.Hero.Base == r.w.FindActor(onto) && r.Hero.Physics == EPhysics.PHYS_Walking) { Log(r, $"run-jump onto {onto} (try {k}): {r.Where}; {info}"); return; }
            if (HangLog && k % 3 == 0) Log(r, $"  try {k}: {r.Where} base {r.Hero.Base?.ObjectName}; {info}");
            r.host.Restore(snap);
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear(); r.Scenes.AddRange(scenes);
            r.Idle(every);
        }
        Assert.Fail($"no run-jump onto {onto}: {r.Where}");
    }

    /// <summary>
    /// Section E, the far side: from Mover43's arm, Depulso at the switch in the far wall (SpellTrigger1 → PostDispatcher:
    /// RS1, the post rises (CRPostRise) with the Carpe target RT26 (CRPostRiseTarget)), then Carpe Retractum at RT26 (RT_Target:
    /// pulled over to its landing cr2, in Trigger10 → twolastD: the door to F opens).
    /// </summary>
    internal static void RonEFar(Run r)
    {
        var sw = r.w.FindActor("SpellTrigger1");
        var rt = (RetractumTarget)r.w.FindActor("RetractumTarget26");
        RideToTip(r, "Mover43", 250f);
        Log(r, $"switch {sw.GetStateName()} proj {sw.bProjTarget} coll {sw.bCollideActors}; rt {rt.GetStateName()} act {rt.bActive}");
        bool Facing(Vector at, float maxDist)
        {
            var hub = r.w.FindActor("Mover43").Location;
            var radial = new Vector(r.Hero.Location.X - hub.X, r.Hero.Location.Y - hub.Y, 0f);
            var to = new Vector(at.X - r.Hero.Location.X, at.Y - r.Hero.Location.Y, 0f);
            return to.Size2D() < maxDist && Vector.Dot(radial, to) > 0.8f * radial.Size2D() * to.Size2D();
        }
        Func<bool> risen = () => rt.bActive || rt.GetStateName().ToString() != "StateNonActive";
        for (int k = 0; k < 6 && !risen(); k++)
        {
            r.Idle(60 * 40, () => Facing(sw.Location, 800f));
            Cast(r, sw);
            r.Idle(90, risen);
            Log(r, $"switch try {k}: {r.Where}; rt {rt.GetStateName()} act {rt.bActive}; {Movers(r, "Mover5", "Mover8")}");
        }
        Assert.True(risen(), $"Depulso at SpellTrigger1 raises RT26: {r.Where}");
        r.WaitScenes();
        Hp3ShackTests.WaitMovers(r, "CRPostRise");
        var cr2 = r.w.Actors.First(a => a.Tag.ToString() == "cr2").Location;
        for (int k = 0; k < 6 && (r.Hero.Location - cr2).Size2D() > 150f; k++)
        {
            r.Idle(60 * 40, () => Facing(rt.Location, 800f) && r.Hero.Base == r.w.FindActor("Mover43"));
            var locked = Cast(r, rt);
            r.Idle(60 * 6, () => r.Hero.Physics == EPhysics.PHYS_Walking && r.Hero.Base != r.w.FindActor("Mover43"));
            Log(r, $"RT26 try {k}: locked {locked?.ObjectName}; {r.Where} base {r.Hero.Base?.ObjectName}");
        }
        Assert.True((r.Hero.Location - cr2).Size2D() < 150f, $"pulled over to cr2 {cr2}: {r.Where}");
        r.WaitScenes();
        Log(r, $"far side: {r.Where}; {Movers(r, "Mover39")}");
    }

    /// <summary>Section F, in: along the corridor (Trigger21) to its end over the round room; a circling target over to the
    /// first falling platform (Mover44, FallPlatA: Trigger13 lowers both while Ron stands on one) down into the room. (A
    /// jump from the corridor's end falls short of the platform: down to the floor with 20 damage.)</summary>
    internal static void RonF(Run r)
    {
        if (DevLook(r)) return;
        var end = new Vector(4390f, -3146f, 0f);
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, end, 16f, 60f, 400000);
        Assert.True(route != null, $"route to the corridor's end: {Hp3GridRoute.LastFailure}; {Movers(r, "Mover39")}");
        Walk(r, 60 * 20, () => (r.Hero.Location - new Vector(end.X, end.Y, r.Hero.Location.Z)).Size2D() < 20f, route.ToArray());
        Log(r, $"corridor end: {r.Where}; ahead {Ahead(r, new Vector(4800f, -3146f, 0f))}");
        // a circling target over to the first falling platform (FallPlatA: Trigger13 lowers it while Ron stands on it)
        int hp = r.Hero.Health;
        CircleTo(r, "Mover44");
        r.Idle(60 * 8, () => r.Hero.Location.Z < 900f && r.Hero.Physics == EPhysics.PHYS_Walking);
        Log(r, $"down: {r.Where} base {r.Hero.Base?.ObjectName} health {hp} → {r.Hero.Health}; {Movers(r, "Mover44", "Mover36")}");
        Assert.True(r.Hero.Location.Z < 900f, $"down in the round room: {r.Where}");
    }

    static readonly string[] FCircle = { "RetractumTarget1", "RetractumTarget2", "RetractumTarget3", "RetractumTarget8" };

    /// <summary>Section F: Carpe Retractum at one of the targets circling the tower (RT1: RetractumTarget1/2/3/8, RT_PullDrop),
    /// hanging on until <paramref name="platform"/> passes under, then letting go onto it.</summary>
    internal static void CircleTo(Run r, string platform)
    {
        var rts = FCircle.Select(n => (RetractumTarget)r.w.FindActor(n)).ToArray();
        var m = r.w.FindActor(platform);
        string Rts() => string.Join("; ", rts.Select(t => $"{t.ObjectName} {t.Location} {t.GetStateName()} base {t.Base?.ObjectName}"));
        Log(r, $"circle: {Rts()}");
        RetractumTarget Near() => rts.Where(t => (t.Location - r.Hero.Location).Size2D() < float.Parse(Environment.GetEnvironmentVariable("DEV_CIRCLE_R") ?? "520")).OrderBy(t => (t.Location - r.Hero.Location).Size2D()).FirstOrDefault();
        r.Idle(60 * 40, () => Near() != null);
        var rt = Near();
        Assert.True(rt != null, $"a circling target near: {r.Where}; {Rts()}");
        HangAndDropWhen(r, rt, () => Over(r, m, 20f), platform);
        Assert.Same(m, r.Hero.Base);
    }

    static string Skels(Run r) => string.Join(", ", r.w.Actors.OfType<CharmedSkeleton>().Where(s => !s.bDeleteMe && !s.bHidden).Select(s => $"{s.ObjectName} {s.Tag} {s.GetStateName()} at {s.Location}"));

    /// <summary>Section F, the round room's floor (from the lowered platform, in Trigger0): Depulso at the tower's switch
    /// (SpellTrigger17 → Exitdis), Alohomora at the grate's padlock (AlohomoraTrigger2 → FPadlock1Dis: Lock2, PadlockDoorA,
    /// the Spongify pad FspPad1), then straight to the pad (SpongifyPad2 → spF1) and back up to the corridor's end while
    /// the room's skeletons (FroomSkeletonsDis, raised as Ron steps off Trigger0) are still getting up. (Fighting them on
    /// the floor with the test's fight helper cost 60 health or Ron's life.)</summary>
    internal static void RonFFloor(Run r)
    {
        if (DevLook(r)) return;
        // From the platform (inside Trigger0): Alohomora at the grate's padlock first; stepping off Trigger0 raises the
        // room's skeletons (FroomSkeletonsDis, 3–4 s), so Ron makes straight for the pad and away up before they close in.
        // Depulso at the tower's switch (SpellTrigger17 → Exitdis: RictusExit, ExitPort — the last room's door — and MTrigC);
        // the switch only shows from the room's west side (RictusExit covers it from the east).
        var sw = r.w.FindActor("SpellTrigger17");
        Func<bool> exit = () => !sw.bCollideActors || ((Mover)r.w.FindActor("Mover14")).KeyNum != 0 || ((Mover)r.w.FindActor("Mover14")).bInterpolating;
        // (the turning tower (Jblock) between: the spell gets through when its gap comes round)
        for (int k = 0; k < 16 && !exit(); k++)
        {
            if (k % 2 == 0) Walk(r, 60 * 2, () => (r.Hero.Location - new Vector(4880f, -3144f + 30f * (k / 2 % 3 - 1), r.Hero.Location.Z)).Size2D() < 12f, new Vector(4880f, -3144f + 30f * (k / 2 % 3 - 1), 0f));
            Cast(r, sw);
            r.Idle(90, exit);
        }
        Assert.True(exit(), $"Depulso at the tower's switch → ExitPort: {r.Where}; {Movers(r, "Mover11", "Mover14")}");
        var lk = r.w.FindActor("AlohomoraTrigger2");
        Func<bool> open = () => !lk.bCollideActors || ((Mover)r.w.FindActor("Mover38")).KeyNum != 0;
        for (int k = 0; k < 4 && !open(); k++) { Cast(r, lk); r.Idle(60, open); }
        Assert.True(open(), $"Alohomora at the grate's padlock: {r.Where}");
        Log(r, $"grate open: {Movers(r, "Mover38")}; pad {r.w.FindActor("SpongifyPad2").GetStateName()}; health {r.Hero.Health}");
        // The pad launches from where Ron stands toward SpongifyTarget2 on the corridor's end: from its west half the
        // flight meets the corridor's end wall below the top. Come at it from the west so he stops east of its centre.
        var pad = r.w.FindActor("SpongifyPad2");
        Walk(r, 60 * 8, () => (r.Hero.Location - new Vector(4440f, -3144f, r.Hero.Location.Z)).Size2D() < 16f, new Vector(4560f, -3260f, 0f), new Vector(4440f, -3200f, 0f), new Vector(4440f, -3144f, 0f));
        Log(r, $"west of the pad: {r.Where}");
        Hp3GlaciusTests.Bounce(r, "SpongifyPad2");
        r.Idle(30);
        Log(r, $"back up: {r.Where} health {r.Hero.Health}; skeletons {Skels(r)}");
        Assert.True(r.Hero.Location.Z > 1300f, $"up on the corridor's end: {r.Where}");
    }

    /// <summary>Section F, east: a circling target again, over to the second falling platform (Mover36: Trigger12 lowers it)
    /// down to the room's east side, where the imps wait (ImpsLastStart).</summary>
    internal static void RonFEast(Run r)
    {
        if (DevLook(r)) return;
        int hp = r.Hero.Health;
        r.Idle(60 * 10, () => r.w.FindActor("Mover36").Location.Z > 1300f);
        CircleTo(r, "Mover36");
        r.Idle(60 * 8, () => r.Hero.Location.Z < 900f && r.Hero.Physics == EPhysics.PHYS_Walking);
        Log(r, $"east floor: {r.Where} base {r.Hero.Base?.ObjectName} health {hp} → {r.Hero.Health}; {Movers(r, "Mover44", "Mover36")}; skeletons {Skels(r)}");
        Log(r, $"imps: {string.Join(", ", r.w.Actors.OfType<Imp>().Where(i => !i.bDeleteMe).Select(i => $"{i.ObjectName} {i.GetStateName()} at {i.Location}"))}; mgr {r.w.FindActor("ImpCombatManager0").GetStateName()}");
        Assert.True(r.Hero.Location.Z < 900f, $"down on the east side: {r.Where}");
    }

    /// <summary>Section F, east: the six imps (ImpCombatManager0, two at a time; their crackers caught and thrown back);
    /// when they are done the manager sends TrapDoorBDispatcher: the trapdoor over SpongifyPad0 opens (TrapDoorB), the
    /// last obstacle (LastOBL) and the Carpe target RT28 (RTLASTOB).</summary>
    internal static void RonFImps(Run r)
    {
        if (DevLook(r)) return;
        // hp3content20: as the crab fight, a timing search (the imps' throws are random): retried after k·0.25 s from the
        // same moment until the fight is won with Ron alive
        Retimed(r, "the imps", () => RonFImpsOnce(r), () => r.Hero != null && r.Hero.Health > 0);
    }

    /// <summary>hp3content20: test player's timing search (not game code, as <see cref="JumpOnto"/>): <paramref name="play"/>
    /// after a wait of k·<paramref name="every"/> ticks, from the same moment (snapshot restored) for k = 0, 1, … until it
    /// gets through (no failed assertion) and <paramref name="good"/> holds. The kept run is plain input.</summary>
    internal static void Retimed(Run r, string what, Action play, Func<bool> good, int tries = 8, int every = 15)
    {
        for (int k = 0; k < tries; k++)
        {
            var snap = r.host.Snapshot();
            var scenes = r.Scenes.ToList();
            r.Idle(k * every);
            string err = null;
            try { play(); } catch (Xunit.Sdk.XunitException e) { err = e.Message.Split('\n')[0]; }
            if (err == null && good()) { if (k > 0) Log(r, $"{what}: through after a wait of {k * every} ticks"); return; }
            Log(r, $"{what} try {k} failed: {err ?? "not good"}; {r.Where}");
            r.host.Restore(snap);
            r.controller = Hp3Game.GetHeroController(r.w);
            r.Scenes.Clear(); r.Scenes.AddRange(scenes);
        }
        Assert.Fail($"{what}: no try got through: {r.Where}");
    }

    static void RonFImpsOnce(Run r)
    {
        var mgr = r.w.FindActor("ImpCombatManager0");
        var imps = r.w.Actors.OfType<Imp>().Where(i => !i.bDeleteMe && i.Tag == "ImpRonEnd").ToArray();
        Hp3Ch1Tests.FightImps(r.w, r.host, r.controller, Assert.IsAssignableFrom<HPHeroPawn>(r.Hero), r.o, imps,
            k => new Vector(k % 2 == 0 ? 5420f : 5500f, -3150f + 70f * (k % 3 - 1), 0f), rounds: 40, keepMoving: true);
        r.Idle(60 * 3);
        Log(r, $"imps done: {imps.Count(i => i.bDeleteMe)}/{imps.Length}; mgr {mgr.GetStateName()}; {r.Where} health {r.Hero.Health}; {Movers(r, "Mover19", "Mover15")}; pad {r.w.FindActor("SpongifyPad0").GetStateName()}; RT28 {r.w.FindActor("RetractumTarget28").GetStateName()}; skeletons {Skels(r)}");
        Assert.True(imps.All(i => i.bDeleteMe), $"the imps: {r.Where}");
    }

    /// <summary>Section F, the tower: Depulso at the tower's switch (SpellTrigger17 → Exitdis: RictusExit, ExitPort — the
    /// last room's door — and MTrigC), then the pad under the opened trapdoor (SpongifyPad0 → sp4) up onto the tower's top.</summary>
    internal static void RonFTower(Run r)
    {
        if (DevLook(r)) return;
        // (as SpongifyPad2: come at the pad from its target's side, so Ron stops on its far side and the flight clears the top)
        var padAt = r.w.FindActor("SpongifyPad0").Location;
        var toT = r.w.FindActor("SpongifyTarget0").Location - padAt;
        var near = padAt + new Vector(toT.X, toT.Y, 0f).SafeNormal() * 90f;
        Walk(r, 60 * 6, () => (r.Hero.Location - new Vector(near.X, near.Y, r.Hero.Location.Z)).Size2D() < 16f, new Vector(5470f, -3300f, 0f), new Vector(near.X, near.Y, 0f));
        Log(r, $"the pad's tower side: {r.Where}; rt28 act {((RetractumTarget)r.w.FindActor("RetractumTarget28")).bActive} type {((RetractumTarget)r.w.FindActor("RetractumTarget28")).type}");
        Hp3GlaciusTests.Bounce(r, "SpongifyPad0");
        r.Idle(30);
        Log(r, $"tower top: {r.Where} base {r.Hero.Base?.ObjectName} health {r.Hero.Health}");
        Assert.True(r.Hero.Location.Z > 1300f, $"up on the tower: {r.Where}");
    }

    /// <summary>Section F, the end: from the tower's top Carpe Retractum at RT28 (RTLASTOB, RT_Target: over to ExitR), through
    /// the opened ExitPort to the last shield RFS05 (CutSceneTrigger16 → 10000RFAFinalStarPickUP).</summary>
    internal static void RonFLast(Run r)
    {
        if (DevLook(r)) return;
        var rt = (RetractumTarget)r.w.FindActor("RetractumTarget28");
        var exitR = r.w.Actors.First(a => a.Tag.ToString() == "ExitR").Location;
        Func<bool> over = () => r.Hero.Physics == EPhysics.PHYS_Walking && r.Hero.Location.X > exitR.X - 100f && r.Hero.Location.Z > 1300f;
        for (int k = 0; k < 4 && !over(); k++)
        {
            var locked = Cast(r, rt);
            r.Idle(60 * 6, over);
            Log(r, $"RT28 try {k}: locked {locked?.ObjectName}; {r.Where}");
        }
        Assert.True(over(), $"pulled over past ExitR {exitR}: {r.Where}");
        r.WaitScenes();
        Log(r, $"exit ledge: {r.Where} health {r.Hero.Health}; {Movers(r, "Mover14", "Mover15", "Mover26")}");
        var star = r.w.Actors.OfType<ChallengeStar>().First(s => s.Tag == "RFS05");
        var route = Hp3GridRoute.Find(r.Hero, r.Hero.Location, star.Location, 16f, 60f, 300000);
        Assert.True(route != null, $"route to RFS05: {Hp3GridRoute.LastFailure}");
        Walk(r, 60 * 20, () => star.bDeleteMe || r.Played("10000RFAFinalStarPickUP"), route.ToArray());
        Assert.True(r.Played("10000RFAFinalStarPickUP"), $"the last shield → 10000RFAFinalStarPickUP: {r.Where}");
    }

    /// <summary>Dev: DEV_LIST "x0 y0 x1 y1" lists the gameplay actors in the box; DEV_FSCAN "x0 y0 x1 y1 step top[,top..]"
    /// prints top views (<see cref="ScanGrid"/>).</summary>
    internal static bool DevLook(Run r)
    {
        bool any = false;
        if (Environment.GetEnvironmentVariable("DEV_LIST") is string list)
        {
            any = true;
            var lv = list.Split(' ');
            var b = lv.Take(4).Select(float.Parse).ToArray();
            bool all = lv.Length > 4 && lv[4] == "all";
            foreach (var a in r.w.Actors.Where(a => a != null && !a.bDeleteMe && a.Location.X >= b[0] && a.Location.X <= b[2] && a.Location.Y >= b[1] && a.Location.Y <= b[3]
                && (all && a.bCollideActors || a is Mover || a is Triggers || a is SpellTrigger || a is RetractumTarget || a is SpongifyPad || a is ChallengeStar || a is Pawn || a is HP.Game.HP3.kwGame.Dispatcher || a is KWCutScene || a is TelePit || a.GetType().Name.Contains("Trigger") || a is SaveBook)).OrderBy(a => a.Location.X))
                Log(r, $"  {a.GetType().Name} {a.ObjectName} at {a.Location} tag {a.Tag} ev {a.Event} st {a.GetStateName()} gs {a.bInCurrentGameState} hid {a.bHidden} coll {a.bCollideActors}");
        }
        foreach (var ev in (Environment.GetEnvironmentVariable("DEV_WHO") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            any = true;
            foreach (var a in r.w.Actors.Where(a => a != null && (a.Event.ToString().Equals(ev, StringComparison.OrdinalIgnoreCase) || a.Tag.ToString().Equals(ev, StringComparison.OrdinalIgnoreCase)
                || (a is HP.Game.HP3.kwGame.Dispatcher d && d.OutEvents.Any(o => o.ToString().Equals(ev, StringComparison.OrdinalIgnoreCase))))))
                Log(r, $"  {ev}: {a.GetType().Name} {a.ObjectName} at {a.Location} tag {a.Tag} ev {a.Event} st {a.GetStateName()}");
        }
        if (Environment.GetEnvironmentVariable("DEV_MESHBOX") is string mb)
        {
            any = true;
            var v = mb.Split(' ');
            var b = v.Take(4).Select(float.Parse).ToArray();
            foreach (var a in r.w.Actors.Where(a => a != null && !a.StaticMesh.IsNone && a.bCollideActors && a.Location.X >= b[0] && a.Location.X <= b[2] && a.Location.Y >= b[1] && a.Location.Y <= b[3]
                && (v.Length < 5 || a.StaticMesh.ToString().Contains(v[4], StringComparison.OrdinalIgnoreCase))).OrderBy(a => a.Location.X))
            {
                var sm = r.w.StaticMeshPrimitive(a);
                Log(r, $"  {a.ObjectName} {a.StaticMesh} at {a.Location} yaw {a.Rotation.Yaw} scale {a.DrawScale} {a.DrawScale3D} block {a.bBlockActors}" + (sm == null ? "" : $" box {sm.BoxMin}..{sm.BoxMax}"));
            }
        }
        foreach (var n in (Environment.GetEnvironmentVariable("DEV_MESH") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            any = true;
            var a = r.w.FindActor(n);
            if (a == null) continue;
            var sm = r.w.StaticMeshPrimitive(a);
            Log(r, $"  {n} mesh {a.StaticMesh} at {a.Location} rot {a.Rotation} scale {a.DrawScale} {a.DrawScale3D} coll {a.bCollideActors}/{a.bBlockActors}/{a.bBlockPlayers} zero {a.bBlockZeroExtentTraces} box {a.bBlockNonZeroExtentTraces} cyl {a.bUseCylinderCollision} world {a.bWorldGeometry} ct {a.CollideType}"
                + (sm == null ? " (no primitive)" : $" tris {sm.TriMaterial.Length} box {sm.BoxMin}..{sm.BoxMax} simple {(sm.CollisionModel != null)} line {sm.UseSimpleLineCollision} boxcoll {sm.UseSimpleBoxCollision} path {sm.Path}"));
        }
        foreach (var n in (Environment.GetEnvironmentVariable("DEV_FIELDS") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            any = true;
            if (r.w.FindActor(n) is Actor a) Log(r, $"  {n} {a.GetType().Name} at {a.Location} r {a.CollisionRadius} h {a.CollisionHeight} st {a.GetStateName()}: {Hp3LibraryTests.Fields(a)}");
        }
        foreach (var side in (Environment.GetEnvironmentVariable("DEV_LSIDE") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            any = true;
            var v = side.Trim().Split(' ');   // x|y fixed a0 a1 z0 z1 step
            var n = v.Skip(1).Select(float.Parse).ToArray();
            SideGrid(r, n[0], n[1], n[2], n[3], n[4], n[5], v[0] == "x");
        }
        foreach (var tr in (Environment.GetEnvironmentVariable("DEV_TRACE") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            // hp3content15: DEV_TRACE "x0 y0 z0 x1 y1 z1 [extent]; …" — a trace from the first point to the second: what it hits
            any = true;
            var n = tr.Trim().Split(' ').Select(float.Parse).ToArray();
            var ext = n.Length > 6 ? new Vector(n[6], n[6], n[6]) : Vector.Zero;
            r.w.SingleLineCheck(out var hit, r.Hero, new Vector(n[3], n[4], n[5]), new Vector(n[0], n[1], n[2]), HP.Sim.Collision.TraceFlags.AllBlocking, ext);
            Log(r, $"  trace {tr.Trim()}: time {hit.Time:0.###} at {hit.Location} normal {hit.Normal} actor {hit.Actor?.ObjectName} {hit.Actor?.GetType().Name} item {hit.Item}" + (hit.Primitive != null && hit.Item >= 0 && hit.Item < hit.Primitive.Nodes.Length && hit.Primitive.Nodes[hit.Item].iSurf >= 0 ? $" surf {hit.Primitive.Nodes[hit.Item].iSurf} flags 0x{hit.Primitive.SurfFlags[hit.Primitive.Nodes[hit.Item].iSurf]:x} tex {hit.Primitive.SurfTextures[hit.Primitive.Nodes[hit.Item].iSurf]} nodeflags 0x{hit.Primitive.Nodes[hit.Item].NodeFlags:x} nv {hit.Primitive.Nodes[hit.Item].NumVertices}" : ""));
        }
        foreach (var (fr, alongX) in new[] { (Environment.GetEnvironmentVariable("DEV_FRONT"), false), (Environment.GetEnvironmentVariable("DEV_FRONTX"), true) })
        {
            if (fr == null) continue;
            // hp3content15: DEV_FRONT "y0 y1 x0 x1 z0 z1 step [extent]" — a front view: per (x, z) a trace along Y from y0
            // to y1 ('.' through, '#' blocked by the level, a mover's last digit, 'm' another actor)
            any = true;
            var n = fr.Trim().Split(' ').Select(float.Parse).ToArray();
            var ext = n.Length > 7 ? new Vector(n[7], n[7], n[7]) : Vector.Zero;
            r.o.WriteLine(FormattableString.Invariant($"front y {n[0]}..{n[1]} x {n[2]}..{n[3]} z {n[4]}..{n[5]} step {n[6]} ext {ext.X}"));
            for (float z = n[5]; z >= n[4]; z -= n[6])
            {
                var sb = new System.Text.StringBuilder(FormattableString.Invariant($"{z,6:0} "));
                for (float x = n[2]; x <= n[3]; x += n[6])
                {
                    // DEV_FRONTX "x0 x1 y0 y1 z0 z1 step": the same along X (columns are y)
                    var (s0, s1) = alongX ? (new Vector(n[0], x, z), new Vector(n[1], x, z)) : (new Vector(x, n[0], z), new Vector(x, n[1], z));
                    r.w.SingleLineCheck(out var hit, r.Hero, s1, s0, HP.Sim.Collision.TraceFlags.AllBlocking, ext);
                    sb.Append(hit.Time >= 1f ? '.' : hit.Actor is Mover mv ? mv.ObjectName.ToString()[^1] : hit.Actor is LevelInfo || hit.Actor == null ? '#' : 'm');
                }
                r.o.WriteLine(sb.ToString());
            }
        }
        foreach (var prof in (Environment.GetEnvironmentVariable("DEV_PROFILE") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            // hp3content15: DEV_PROFILE "x|y fixed a0 a1 z0 z1 step" — a side profile by horizontal traces along the other
            // axis (thin walls show): per z row, traces from a0 to a1 restarted past each hit; '|' a level wall's face,
            // a mover's last digit, 'm' another actor, '.' open
            any = true;
            var v = prof.Trim().Split(' ');
            var n = v.Skip(1).Select(float.Parse).ToArray();
            bool fixedX = v[0] == "x";   // x fixed: the traces run along Y
            r.o.WriteLine(FormattableString.Invariant($"profile {v[0]}={n[0]} {(fixedX ? "y" : "x")} {n[1]}..{n[2]} z {n[3]}..{n[4]} step {n[5]}"));
            int cols = (int)((n[2] - n[1]) / n[5]) + 1;
            for (float z = n[4]; z >= n[3]; z -= n[5])
            {
                var row = Enumerable.Repeat('.', cols).ToArray();
                float a = n[1];
                for (int guard = 0; guard < 200 && a < n[2]; guard++)
                {
                    var s0 = fixedX ? new Vector(n[0], a, z) : new Vector(a, n[0], z);
                    var s1 = fixedX ? new Vector(n[0], n[2], z) : new Vector(n[2], n[0], z);
                    r.w.SingleLineCheck(out var hit, r.Hero, s1, s0, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                    if (hit.Time >= 1f) break;
                    float ha = fixedX ? hit.Location.Y : hit.Location.X;
                    int c = Math.Clamp((int)((ha - n[1]) / n[5]), 0, cols - 1);
                    row[c] = hit.Actor is Mover mv ? mv.ObjectName.ToString()[^1] : hit.Actor is LevelInfo || hit.Actor == null ? '|' : 'm';
                    a = Math.Max(ha, a) + 2f;
                }
                r.o.WriteLine(FormattableString.Invariant($"{z,6:0} ") + new string(row));
            }
        }
        foreach (var wm in (Environment.GetEnvironmentVariable("DEV_WALLS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            // hp3content15: DEV_WALLS "x0 y0 x1 y1 step z" — a wall map at height z (rows y ascending): per cell, short
            // traces from its corner to the next cell in +x and +y: ' ' both clear, '|' the +x one blocked, '_' the +y one,
            // '+' both, '#' the corner in solid; a mover's last digit when a mover blocks
            any = true;
            var n = wm.Trim().Split(' ').Select(float.Parse).ToArray();
            r.o.WriteLine(FormattableString.Invariant($"walls x {n[0]}..{n[2]} y {n[1]}..{n[3]} step {n[4]} z {n[5]}"));
            for (float y = n[1]; y <= n[3]; y += n[4])
            {
                var sb = new System.Text.StringBuilder(FormattableString.Invariant($"{y,6:0} "));
                for (float x = n[0]; x <= n[2]; x += n[4])
                {
                    var p = new Vector(x, y, n[5]);
                    r.w.SingleLineCheck(out var hx, r.Hero, p + new Vector(n[4], 0f, 0f), p, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                    r.w.SingleLineCheck(out var hy, r.Hero, p + new Vector(0f, n[4], 0f), p, HP.Sim.Collision.TraceFlags.AllBlocking, Vector.Zero);
                    bool bx = hx.Time < 1f, by = hy.Time < 1f;
                    char c = (bx && hx.Time <= 0f) || (by && hy.Time <= 0f) ? '#' : bx && by ? '+' : bx ? '|' : by ? '_' : ' ';
                    if ((bx ? hx.Actor : by ? hy.Actor : null) is Mover mv && c != '#') c = mv.ObjectName.ToString()[^1];
                    sb.Append(c);
                }
                r.o.WriteLine(sb.ToString());
            }
        }
        if (Environment.GetEnvironmentVariable("DEV_FSCAN") is string fs)
        {
            any = true;
            var v = fs.Split(' ');
            var n = v.Take(5).Select(float.Parse).ToArray();
            foreach (var top in v[5].Split(',').Select(float.Parse)) ScanGrid(r, n[0], n[1], n[2], n[3], n[4], top);
        }
        if (any) Hp3NightTests.DevLooked = true;
        return any;
    }

    /// <summary>The arm offsets of the exam's turning platforms (measured with <see cref="Arms"/>: yaw ± 90°).</summary>
    static readonly double[] ArmOffsets = { 90.0, 270.0 };

    /// <summary>The point at <paramref name="rad"/> on <paramref name="name"/>'s arm nearest the hero,
    /// <paramref name="lead"/> seconds on (the platforms turn at −2000/s).</summary>
    internal static Vector NearTip(Run r, string name, float rad, float lead = 0f)
    {
        var m = r.w.FindActor(name);
        double leadDeg = -2000.0 * lead * 360.0 / 65536.0;
        return ArmOffsets.Select(o => ArmPoint(m, o + leadDeg, rad)).OrderBy(p => (p - r.Hero.Location).Size2D()).First();
    }

    /// <summary>By input along the arm the hero stands on, out to <paramref name="rad"/> from the hub (the target turns
    /// with the arm), then stands still.</summary>
    internal static void RideToTip(Run r, string name, float rad)
    {
        r.Idle(20);
        for (int i = 0; i < 60 * 4; i++)
        {
            var m = r.w.FindActor(name);
            Assert.True(r.Hero.Base == m, $"riding {name}: {r.Where} base {r.Hero.Base?.ObjectName}");
            var tip = NearTip(r, name, rad, 0.1f);
            var d = new Vector(tip.X - r.Hero.Location.X, tip.Y - r.Hero.Location.Y, 0f);
            if (d.Size2D() < 12f) break;
            var cam = r.controller.rCameraRot();
            r.Step(new[] { new DeviceInput { aTurn = Math.Clamp((short)(d.Rotation().Yaw - cam.Yaw) / 2000f, -1f, 1f), aForward = Math.Abs((short)(d.Rotation().Yaw - cam.Yaw)) < 3000 ? Math.Clamp(d.Size2D() / 60f, 0.3f, 1f) : 0f } });
        }
        r.Idle(5);
        Log(r, $"tip of {name}: {r.Where} r {(r.Hero.Location - r.w.FindActor(name).Location).Size2D():0} base {r.Hero.Base?.ObjectName}");
    }

    /// <summary>Rides (no input) until <paramref name="to"/>'s nearest arm point at <paramref name="rad"/> is within
    /// <paramref name="gap"/> of the hero.</summary>
    internal static void WaitGap(Run r, string from, string to, float rad, float gap)
    {
        r.Idle(60 * 40, () => (NearTip(r, to, rad) - r.Hero.Location).Size2D() < gap || r.Hero.Base != r.w.FindActor(from));
        Log(r, $"gap to {to}: {(NearTip(r, to, rad) - r.Hero.Location).Size2D():0} {r.Where} base {r.Hero.Base?.ObjectName}");
        Assert.True(r.Hero.Base == r.w.FindActor(from), $"still on {from}: {r.Where}");
    }

    static (string, Action<Run>)[] RonStages => new (string, Action<Run>)[]
    {
        ("a", RonA),
        ("aswitch", RonASwitch),
        ("astar", RonAStar),
        ("atop", RonATop),
        ("b", RonB),
        ("c", RonC),
        ("crope", RonCRope),
        ("cring", RonCRing),
        ("cup", RonCUp),
        ("csouth", RonCSouth),
        ("cpad", RonCPad),
        ("cback", RonCBack),
        ("cledges", RonCLedges),
        ("d", RonD),
        ("dcrabs", RonDCrabs),
        ("bbridge", RonBBridge),
        ("e", RonE),
        ("eplat", RonEPlatforms),
        ("efar", RonEFar),
        ("f", RonF),
        ("ffloor", RonFFloor),
        ("feast", RonFEast),
        ("fimps", RonFImps),
        ("ftower", RonFTower),
        ("flast", RonFLast),
    };

    /// <summary>
    /// HP3_FA1Ron by input from its opening (10000RonExamIntroPt2) to its end and the next level (H3.22–H3.23): section A's
    /// turning platforms and hanging targets, the rope switch (QC_01) and RFS01, the top platform, the hanging target over to
    /// B, a circling target over to C's south platform, the bell rope (QC_02), a circling target to the east ledge, the
    /// ring to RFS02, the ring's three skeletons, the Spongify pad up to the north gallery, out of its window and ledge to
    /// ledge round the tower's west to the outer-wall room, Alohomora at the padlocked door, the four fire crabs pushed into
    /// the pit (QC_03), the bridge over B to RFS04, the hall to the jumping room, the crest and its switch (QC_04); E's
    /// three turning platforms (running jumps arm to arm), Depulso at SpellTrigger1 and RT26 over to F; F's circling
    /// targets, falling platforms, tower switch, padlock, the pads, the imps, RT28 and the last shield RFS05; the exam page's
    /// Exit → HP3_FA2Hermione.
    /// hp3content20 (H3.28): the WIN ending — from the north gallery out of its window and round the tower's east to the
    /// ledge outside the south gallery, in through its window, Spongify at SpongifyPad1 up onto the central block through
    /// RFS03, off the block's west side, out of the south gallery's west window and round the tower's west (the north
    /// route's hops mirrored) to the outer-wall room: all five shields → 10100RonExamExitWIN. The crab and imp fights are
    /// timing searches (the random fire and throws).
    /// </summary>
    [SkippableFact]
    public void Ron_ByInput_WholeExam()
    {
        var r = StartRon(_o);
        foreach (var (name, play) in RonStages)
        {
            _o.WriteLine($"== {name}");
            play(r);
        }
        var m = Hp3Game.ChallengeStarManagerOf(r.w);
        Assert.True(r.Played("10000RonExamQC_04"));
        // the end: all five shields → 10100RonExamExitWIN, the page, Exit → HP3_FA2Hermione
        r.Idle(60 * 60, () => Hp3Game.FinalExamPage(r.w) != null);
        foreach (var tag in new[] { "RFS01", "RFS02", "RFS03", "RFS04", "RFS05" }) Assert.True(m.HasChallengeStarBeenFound(tag), $"{tag} by input");
        _o.WriteLine($"t{r.w.Level.TimeSeconds:0.0} scenes {string.Join(", ", r.Scenes)}; found {m.NumFound()}/{m.TotalInLevel()}; health {r.Hero?.Health}");
        Assert.True(r.Played("10100RonExamExitWIN"), "10100RonExamExitWIN should play");
        Assert.False(r.Played("10101RonExamExitLOSE"));
        Assert.NotNull(Hp3Game.FinalExamPage(r.w));
        Assert.Equal(5, Hp3Game.FinalExamShields(r.w));
        r.WaitScenes();
        Assert.True(Hp3Game.ChooseFinalExam(r.w, true));   // the player's click on the page's Exit (see FinalExam.cs)
        r.Idle(60 * 20, () => Hp3Game.PendingTravel(r.w) != null);
        Assert.StartsWith("HP3_FA2Hermione", Hp3Game.PendingTravel(r.w), StringComparison.OrdinalIgnoreCase);
    }

    [SkippableFact]
    public void Ron_Dev()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = StartRon(_o);
        try { Hp3NightTests.DevStages(r, "fa1ron", RonStages); }
        finally { DevImage(r); }
    }

    /// <summary>Dev: when DEV_IMG_BOX (x0,y0,x1,y1) is set, floor pictures of the current state (DEV_IMG_TOPS, step
    /// DEV_IMG_STEP, MAP_Z range) to %TEMP%\dev_&lt;top&gt;.png.</summary>
    internal static void DevImage(Run r)
    {
        var box = Environment.GetEnvironmentVariable("DEV_IMG_BOX");
        if (box == null || r.Hero == null) return;
        var b = box.Split(',').Select(float.Parse).ToArray();
        var zr = (Environment.GetEnvironmentVariable("MAP_Z") ?? "-200,1800").Split(',').Select(float.Parse).ToArray();
        float step = float.Parse(Environment.GetEnvironmentVariable("DEV_IMG_STEP") ?? "8");
        var marks = r.w.Actors.Where(a => a != null && a.bInCurrentGameState && (a is ChallengeStar || a is RetractumTarget || a is SpellTrigger || a is Trigger || a is SpongifyPad))
            .Select(a => (a.Location, a is ChallengeStar ? ((byte)255, (byte)255, (byte)0) : a is RetractumTarget ? ((byte)255, (byte)255, (byte)255) : ((byte)255, (byte)0, (byte)255))).ToList();
        marks.Add((r.Hero.Location, (0, 0, 0)));
        foreach (var top in (Environment.GetEnvironmentVariable("DEV_IMG_TOPS") ?? "1500").Split(',').Select(float.Parse))
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"dev_{top:0}.png");
            Hp3MapImage.Write(path, r.Hero, b[0], b[1], b[2], b[3], step, top, zr[0], zr[1], marks, int.Parse(Environment.GetEnvironmentVariable("MAP_SCALE") ?? "2"));
            r.o.WriteLine($"wrote {path}");
        }
    }
}
