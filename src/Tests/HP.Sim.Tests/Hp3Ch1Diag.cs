using System.Linq;
using HP.Game.HP3;
using HP.Game.HP3.HGame;
using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H3.5 probe (HP_PROBE=1): HP3_Ch1CarpeRetractum's gameplay actors (tag, event, group, state) and the
/// unported calls after the intro. Output: work\logs\sim\hp3_ch1_probe.txt.</summary>
public class Hp3Ch1Diag
{
    readonly ITestOutputHelper _o;
    public Hp3Ch1Diag(ITestOutputHelper o) { _o = o; }

    static readonly string[] Skip_ = { "StaticMeshActor", "Light", "PathNode", "InventorySpot", "Brush", "SpriteEmitter",
        "WallTorchFlame", "CutMark", "AmbientSound", "ZoneInfo", "BlockingVolume", "navShortcut", "CutKeyPointMark", "Dustsmall",
        "MeshEmitter", "Emitter", "Spotlight", "DustParticles", "CameraBlockingVolume", "CutCamPosition", "Jellybean", "Polys",
        "Model", "StaticMeshInstance", "ReachSpec", "CandleLight", "DefaultPhysicsVolume", "AIMarker", "ColorModifier" };

    [SkippableFact]
    public void Probe()
    {
        Skip.If(System.Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        string map = System.Environment.GetEnvironmentVariable("PROBE_MAP") ?? "HP3_Ch1CarpeRetractum";
        var w = Hp3CutSceneTests.Load(map, out var host);
        var lines = new System.Collections.Generic.List<string>();
        foreach (var a in w.Actors.Where(a => a != null && !Skip_.Contains(a.GetType().Name) && !(a is KWCutScene)).OrderBy(a => a.GetType().Name).ThenBy(a => a.ObjectName.ToString()))
        {
            string extra = a switch
            {
                Mover m => $" keys {m.NumKeys} initState {m.InitialState}",
                ChallengeStar s => $" final {s.bIsFinalShield}",
                _ => ""
            };
            lines.Add($"{a.GetType().Name} {a.ObjectName} tag {a.Tag} event {a.Event} group {a.Group} state {a.GetStateName()} inGS {a.bInCurrentGameState} at {a.Location}{extra}");
        }
        foreach (var s in w.Actors.OfType<HP.Game.HP3.GamePlay.ScriptedSequence>())
        {
            lines.Add($"sequence {s.ObjectName} at {s.Location} actions {s.Actions.Count}");
            foreach (var act in s.Actions)
            {
                if (act == null) { lines.Add("   null"); continue; }
                var fs = act.GetType().GetFields().Where(f => f.DeclaringType != typeof(object) && f.DeclaringType.Namespace != "HP.Sim")
                    .Select(f => { var v = f.GetValue(act); return v == null || (v is string str && str == "") || (v is bool b && !b) || (v is float fl && fl == 0) || (v is int ii && ii == 0) ? null : $"{f.Name}={v}"; })
                    .Where(x => x != null);
                lines.Add($"   {act.GetType().Name} {string.Join(" ", fs)}");
            }
        }
        if (System.Environment.GetEnvironmentVariable("PROBE_RUN") != null)
        {
            Hp3Ch1Tests.RunIntro(w, host);
            foreach (var kv in Unported.Calls().OrderByDescending(kv => kv.Value)) lines.Add($"unported {kv.Key} x{kv.Value}");
        }
        string dir = Unreal.Formats.Tests.TestData.Work(System.IO.Path.Combine("logs", "sim"));
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllLines(System.IO.Path.Combine(dir, $"hp3_ch1_probe_{map}.txt"), lines);
        _o.WriteLine($"{lines.Count} lines");
    }
}
