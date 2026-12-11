using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using Run = HP.Sim.Tests.Hp3InsideHubTests.Run;

namespace HP.Sim.Tests;

/// <summary>FB1210 D1/D2 probe (HP_PROBE=1): a DementorBattle (or boggart) fight logged per tick — every DementorBoss's
/// state, main channel (sequence, frame, rate, tween), overlay channels and the sounds it plays — to work\logs\sim.</summary>
public class Hp3DementorDiag
{
    readonly ITestOutputHelper _o;
    public Hp3DementorDiag(ITestOutputHelper o) { _o = o; }

    [SkippableTheory]
    [InlineData("HP3_DementorBattle", "GSTATE085", "DementorBossBattleOne")]
    [InlineData("HP3_DementorBattle", "GSTATE085", "NoFight")]
    public void DementorAnimSoundTrace(string map, string state, string tag)
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        var r = Hp3InsideHubTests.StartMap(_o, map, state);
        var lines = new List<string>();
        var any = r.w.Actors.OfType<DementorBoss>().First();
        foreach (var n in new[] { "Idle", "patrol", "AttackApproachFly", "Flee1", "Flee2", "Hit", "HitSwat", "HitRecover", "BlownBack", "ExitWardrobe", "AlertLeft", "Fighter", "Attack" })
            lines.Add(r.w.Level.XLevel.Anims.TryGetSequence(any.Mesh, n, out var si) ? FormattableString.Invariant($"SEQ {n} frames {si.NumFrames} rate {si.Rate} notifys {si.Notifys?.Length ?? 0}") : $"SEQ {n} missing");
        r.AfterStep = () => lines.AddRange(Hp3DementorTrace.Lines(r.w));
        var log = new List<string>();
        Hp3Adv2Tests.FightBoggarts(r, tag, 60 * 90, () => false, log);
        string dir = Path.Combine(TestData.Work("logs"), "sim");
        Directory.CreateDirectory(dir);
        File.WriteAllLines(Path.Combine(dir, $"dementor_trace_{map}_{tag}.txt"), log.Concat(lines));
        _o.WriteLine($"{lines.Count} lines");
    }
}

internal static class Hp3DementorTrace
{
    public static IEnumerable<string> Lines(World w)
    {
        foreach (var d in w.Actors.OfType<DementorBoss>())
        {
            if (d.bDeleteMe || !d.bCreatureActivated) continue;
            yield return FormattableString.Invariant(
                $"f{w.FrameCount} t{w.Level.TimeSeconds:0.000} {d.ObjectName} {d.GetStateName()} main {d.AnimSequence}@{d.AnimFrame:0.000} r{d.AnimRate:0.000} tw{d.TweenRate:0.00}/{d.TweenAlpha:0.00} loop{(d.bAnimLoop ? 1 : 0)} v{d.Velocity.Size2D():0} loc {d.Location.X:0.0},{d.Location.Y:0.0},{d.Location.Z:0.0} yaw{d.Rotation.Yaw} c12 {d.Ch12Seq}@{d.Ch12Frame:0.00}a{d.Ch12Alpha:0.00} c13 {d.Ch13Seq}@{d.Ch13Frame:0.00}a{d.Ch13Alpha:0.00}");
        }
        foreach (var e in w.Events)
            if (e.Kind == SimEventKind.PlaySound && e.Source is DementorBoss db)
                yield return FormattableString.Invariant($"f{w.FrameCount} SOUND {db.ObjectName} {db.GetStateName()} {e.Asset} vol{e.A:0.##} pitch{e.B:0.##} rad{e.C:0} dur{e.Duration:0.00}");
    }
}
