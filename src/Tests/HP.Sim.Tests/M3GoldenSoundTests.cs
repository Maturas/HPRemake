using System.Globalization;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// M3 golden data (work/ref/hp1/traces/m3/beans, recorded twice byte-identical by the trace agent): replays the
/// recorded inputs (teleport at f3540, Up held f3600..f4300) into the ported Lev_Tut1 and checks the engine-side
/// sound events: Trigger → SpecialEvent(PlaySoundEffect) → PlaySound on the original's frames, and the PlaySound
/// parameters the original's audio device received (default slot SLOT_Misc, TransientSoundVolume/Radius/Pitch).
/// </summary>
public class M3GoldenSoundTests
{
    readonly ITestOutputHelper _o;
    public M3GoldenSoundTests(ITestOutputHelper o) { _o = o; }

    static string Dir => Path.Combine(Unreal.Formats.Tests.TestData.Work("ref"), "hp1", "traces", "m3");

    sealed record OrigSound(int Frame, string Actor, string Sound, string Fn);

    static List<OrigSound> LoadSounds(string events)
    {
        var res = new List<OrigSound>();
        using var rd = new StreamReader(events);
        rd.ReadLine();
        string line;
        while ((line = rd.ReadLine()) != null)
        {
            var p = line.Split(',');
            if (p.Length < 7 || p[2] != "playsound") continue;
            // frame,time,kind,actor,class,key = sound,value = "fn=<function> slot=<n|default>"
            res.Add(new OrigSound(int.Parse(p[0], CultureInfo.InvariantCulture), p[3], p[5], string.Join(",", p.Skip(6))));
        }
        return res;
    }

    [SkippableFact]
    public void BeansRunTriggersTheGhostSoundsOnTheOriginalFrames()
    {
        Tut1.Registry();
        var events = Path.Combine(Dir, "beans_events.csv");
        Skip.IfNot(File.Exists(events), "m3 beans trace not recorded");
        var orig = LoadSounds(events);
        var w = HarryReplay.LoadTut1(out var h, out var cam);
        var got = new List<(int Frame, SimEvent E)>();
        for (int k = 1; k <= 4320; k++)
        {
            if (k == 3540)
            {
                // tools/reflauncher teleport 3135 -4540 520 -16384 200 60
                w.FarMoveActor(h, new Vector(3135, -4540, 520), false, false);
                var R = new Rotator(0, -16384, 0);
                h.Rotation = h.ViewRotation = h.DesiredRotation = R;
                h.Velocity = h.Acceleration = Vector.Zero;
                w.FarMoveActor(cam, new Vector(3135, -4540 + 200, 520 + 60), false, false);
                cam.Rotation = R;
            }
            var f = k >= 3600 && k < 4300 ? new InputFrame { aBaseY = 6000.00049f } : InputFrame.Empty;
            w.SetInput(0, f);
            w.Tick(HarryReplay.Dt);
            if (k >= 3530)
                foreach (var e in w.Events) if (e.Kind == SimEventKind.PlaySound) got.Add((k, e));
        }
        foreach (var g in got) _o.WriteLine($"sim f{g.Frame} {g.E.Source} {g.E.Asset} slot={g.E.Slot} vol={g.E.A} pitch={g.E.B} radius={g.E.C} dur={g.E.Duration:F3}");

        // Trigger9/Trigger11 (ghostly6/ghostly7) → SpecialEvent5/6 PlaySoundEffect.
        foreach (var name in new[] { "SpecialEvent5", "SpecialEvent6" })
        {
            var o = Assert.Single(orig, s => s.Actor == name);
            var mine = got.Where(g => g.E.Source?.ObjectName == name).ToList();
            var m = Assert.Single(mine);
            _o.WriteLine($"{name}: original f{o.Frame} {o.Sound}, sim f{m.Frame} {m.E.Asset}");
            Assert.Equal(o.Sound, m.E.Asset, ignoreCase: true);
            Assert.InRange(m.Frame, o.Frame - 1, o.Frame + 1);
            Assert.Equal(SoundSlot.Misc, m.E.Slot); // hear: slot=1 nooverride=0 vol=1 radius=0 pitch=1
            Assert.Equal(1f, m.E.A);
            Assert.Equal(0f, m.E.C);
            Assert.Equal(1f, m.E.B);
            Assert.True(m.E.Duration > 0f);
        }
        // Harry's PlaySound with omitted arguments: falldeep2 (slot default → 1, vol = TransientSoundVolume 2, radius 0).
        var fall = got.FirstOrDefault(g => g.E.Source == h && g.E.Asset.EndsWith("falldeep2", StringComparison.OrdinalIgnoreCase));
        if (fall.E.Asset != null)
        {
            Assert.Equal(SoundSlot.Misc, fall.E.Slot);
            Assert.Equal(h.TransientSoundVolume, fall.E.A);
            Assert.Equal(0f, fall.E.C);
        }
    }
}
