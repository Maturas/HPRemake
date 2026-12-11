using System;
using System.Linq;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>H3.29 dev (HP_PROBE=1): the emitters near the hero's start in a map (DEV_MAP, DEV_STATE): class, hidden,
/// killed, opacity.</summary>
public class Hp3TorchDiag
{
    readonly ITestOutputHelper _o;
    public Hp3TorchDiag(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void EmittersNearStart()
    {
        Skip.IfNot(Environment.GetEnvironmentVariable("HP_PROBE") == "1", "probe");
        foreach (var d in Unreal.Formats.Particles.Ue2EmitterReader.ForClass(Hp3ScaffoldTests.Registry(), Environment.GetEnvironmentVariable("DEV_CLASS") ?? "WallTorchFlame"))
            foreach (var f in d.GetType().GetFields())
            {
                var v = f.GetValue(d);
                _o.WriteLine($"  def {f.Name} = {(v is System.Collections.IEnumerable en && !(v is string) ? "[" + string.Join("; ", en.Cast<object>().Select(x => x is Unreal.Formats.Particles.Ue2ColorKey ck ? $"{ck.Time}:{ck.R},{ck.G},{ck.B},{ck.A}" : x is Unreal.Formats.Particles.Ue2SizeKey sk ? $"{sk.Time}:{sk.Size}" : x?.ToString())) + "]" : v is Unreal.Formats.Particles.Ue2RangeVector rv ? $"({rv.X.Min}..{rv.X.Max}, {rv.Y.Min}..{rv.Y.Max}, {rv.Z.Min}..{rv.Z.Max})" : v is Unreal.Formats.Particles.Ue2Range rr ? $"{rr.Min}..{rr.Max}" : v)}");
            }
        var r =Hp3InsideHubTests.StartMap(_o, Environment.GetEnvironmentVariable("DEV_MAP") ?? "HP3_DungeonHUB", Environment.GetEnvironmentVariable("DEV_STATE") ?? "GSTATE060");
        float range = float.Parse(Environment.GetEnvironmentVariable("DEV_RANGE") ?? "1500");
        _o.WriteLine($"hero {r.Where}");
        foreach (var e in r.w.Actors.OfType<HP.Game.HP3.Engine.Emitter>().Where(e => !e.bDeleteMe).OrderBy(e => (e.Location - r.Hero.Location).Size()))
        {
            float d = (e.Location - r.Hero.Location).Size();
            if (d > range) break;
            _o.WriteLine(FormattableString.Invariant($"{e.ObjectName} {e.GetType().Name} d{d:0} at {e.Location} hidden {e.bHidden} killed {e.bKilled} opacity {e.FxOpacity} ingame {e.bInCurrentGameState} state {e.GetStateName()} tag {e.Tag} owner {e.Owner?.ObjectName} base {e.Base?.ObjectName}"));
        }
    }
}
