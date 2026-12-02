using HP.Game.HP2;
using HP.Game.HP2.hgame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H2.6 diagnostics (per-tick dumps against the goldens; not assertions).</summary>
public class H26DiagTests
{
    readonly ITestOutputHelper _o;
    public H26DiagTests(ITestOutputHelper o) { _o = o; }

    static string Row(Pawn h) => FormattableString.Invariant($"{h.Location.X:F3},{h.Location.Y:F3},{h.Location.Z:F3},{h.Rotation.Yaw},{h.Velocity.X:F3},{h.Velocity.Y:F3},{h.Velocity.Z:F3},{h.Physics},{h.GetStateName()},{h.AnimSequence},{h.DesiredRotation.Yaw},acc={h.Acceleration.X:F2}/{h.Acceleration.Y:F2},gs={h.GroundSpeed}");

    [SkippableFact]
    public void DumpCardWalk()
    {
        var r = H23WillowTests.Willow(2610, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [2200] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), 944, -2767, -200, 49152),
        }, each: (run, f) =>
        {
            if ((f >= 2280 && f <= 2300) || (f >= 2555 && f <= 2610)) _o.WriteLine(FormattableString.Invariant($"{f},") + (Row((Pawn)run.Host.PawnOf(0))));
        });
    }

    [SkippableFact]
    public void DumpLessonWalk()
    {
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Entryhall_hub" };
        string last = null;
        H24TransitionTests.Leg("Grandstaircase_hub", start, 40, 2790, null, new Dictionary<int, Action<H22FlowTests.Run>>
        {
            [200] = run => H23WillowTests.Teleport((Pawn)run.Host.PawnOf(0), -1624, -7175, 1560, 16384),
        }, (run, f) =>
        {
            var h = (Pawn)run.Host.PawnOf(0);
            string st = h.GetStateName().ToString() + h.Physics;
            if (f >= 200) _o.WriteLine(FormattableString.Invariant($"{f},") + Row(h) + FormattableString.Invariant($",dest={h.Destination.X:F2}/{h.Destination.Y:F2},idx={h.MoveToLocIdx},v0={h.vMoveToLoc[0].X:F1}/{h.vMoveToLoc[0].Y:F1},v1={h.vMoveToLoc[1].X:F1}/{h.vMoveToLoc[1].Y:F1},v2={h.vMoveToLoc[2].X:F1}/{h.vMoveToLoc[2].Y:F1},v3={h.vMoveToLoc[3].X:F1}/{h.vMoveToLoc[3].Y:F1}"));
            last = st;
        });
    }

    [SkippableFact]
    public void DumpGroundsWalk()
    {
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE020", ["PreviousLevelName"] = "Entryhall_hub" };
        H24TransitionTests.Leg("Grounds_hub", start, 2557, 2960, null, null, (run, f) =>
        {
            var h = (Pawn)run.Host.PawnOf(0);
            if (f >= 2620) _o.WriteLine(FormattableString.Invariant($"{f},") + Row(h) + FormattableString.Invariant($",dest={h.Destination.X:F2}/{h.Destination.Y:F2}/{h.Destination.Z:F2},idx={h.MoveToLocIdx}"));
        });
    }

    /// <summary>The Skurge lesson's set-up in Grandstaircase_hub: lesson triggers, cut scenes and change-level triggers
    /// with their GState groups (for the lesson_skurge recording chain).</summary>
    [SkippableFact]
    public void DumpSkurgeLessonSetup()
    {
        var start = new Dictionary<string, object> { ["CurrentGameState"] = "GSTATE050", ["PreviousLevelName"] = "Entryhall_hub" };
        var r = H24TransitionTests.Leg("Grandstaircase_hub", start, 40, 41, null);
        foreach (var a in r.World.Actors.Where(a => (a is SpellLessonTrigger || a is CutScene || a is TriggerChangeLevel) && a.bInCurrentGameState))
        {
            string extra = a is SpellLessonTrigger t ? $" shape {t.LessonShape} wand {t.fWandSpeed} path {t.nameSplinePath} start {t.nameIPStart} end {t.nameIPEnd} loops {string.Join("/", t.nMaxLoops)}" : a is CutScene c ? $" file {c.FileName}" : "";
            _o.WriteLine($"{a.ObjectName} {a.GetType().Name} group '{a.Group.Text}' tag {a.Tag} event {a.Event} loc {a.Location} r {a.CollisionRadius}{extra}");
        }
        foreach (var ip in r.World.Actors.OfType<SpellLessonInterpolationPoint>().Where(p => p.Tag == "IP_SkurgeLesson").OrderBy(p => p.Position))
            _o.WriteLine($"IP {ip.ObjectName} pos {ip.Position} arrows {string.Join("/", ip.DirectionArrow)} loc {ip.Location}");
    }

    [SkippableFact]
    public void DumpPlayerStop()
    {
        H23WillowTests.Willow(2580, null, each: (run, f) =>
        {
            var h = (Pawn)run.Host.PawnOf(0);
            if (f >= 2498) _o.WriteLine(FormattableString.Invariant($"{f},{h.Velocity.Size2D():F4},zf={h.Region.Zone?.ZoneGroundFriction},") + Row(h));
        }, input: f => f >= 2500 && f < 2560 ? new List<DeviceInput> { new DeviceInput { aForward = 1f } } : null);
    }
}
