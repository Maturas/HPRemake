using System.Globalization;
using HP.Fx.Particles;
using HP.Game.HP1;
using HP.Game.HP1.Engine;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using Unreal.Formats.Tests;
using Xunit.Abstractions;
using FxSystem = HP.Fx.Particles.ParticleSystem;

namespace HP.Sim.Tests;

/// <summary>
/// The spell lesson's particles end to end (docs/specs/hp1-magic.md §6, M3 fx): the Flipendo lesson runs in the port
/// with the lesson_pass recording's mouse/button script, every ParticleFX actor is described each tick and stepped in
/// HP.Fx once per tick (as the Unity presenter does), and the live particle counts and extents of the template
/// (SilverSparkle01) and of the trails (TemplateSparkle01 while drawing; TemplateSparkle01 + BadDrawPoint in the Judge
/// replay) are compared with the original's ParticlesEmitted from the reference launcher's ParticleFX trace
/// (work/ref/hp1/traces/m3/_fx/lesson_pass_fx.csv; the original's frames are aligned on the first Draw tick).
/// </summary>
public class MagicLessonParticleTests
{
    readonly ITestOutputHelper _out;
    public MagicLessonParticleTests(ITestOutputHelper o) { _out = o; }

    static readonly string M3 = TestData.Work(Path.Combine("ref", "hp1", "traces", "m3"));
    static readonly string[] Lesson = { "SilverSparkle01", "TemplateSparkle01", "BadDrawPoint" };
    static string FxTrace => Path.Combine(M3, "_fx", "lesson_pass_fx.csv");

    /// <summary>The original's ParticlesEmitted per (frame, actor name).</summary>
    static Dictionary<(int, string), int> OriginalEmitted()
    {
        var r = new Dictionary<(int, string), int>();
        string[] head = null;
        foreach (var line in File.ReadLines(FxTrace))
        {
            var p = line.Split(',');
            if (head == null) { head = p; continue; }
            r[(int.Parse(p[0], CultureInfo.InvariantCulture), p[3])] = int.Parse(p[Array.IndexOf(head, "ParticlesEmitted")], CultureInfo.InvariantCulture);
        }
        return r;
    }

    static SortedDictionary<int, (bool? alt, (float x, float y)? mouse)> Script(string path)
    {
        var ops = new SortedDictionary<int, (bool? alt, (float x, float y)? mouse)>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var p = raw.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2 || !p[0].StartsWith('f') || !int.TryParse(p[0].Substring(1), out int f)) continue;
            ops.TryGetValue(f, out var op);
            if (p[1] == "press" && p.Length > 2 && p[2] == "LeftMouse") op.alt = true;
            else if (p[1] == "release" && p.Length > 2 && p[2] == "LeftMouse") op.alt = false;
            else if (p[1] == "mousehold") op.mouse = (float.Parse(p[2], CultureInfo.InvariantCulture), float.Parse(p[3], CultureInfo.InvariantCulture));
            else continue;
            ops[f] = op;
        }
        return ops;
    }

    sealed class Fx
    {
        public ParticleFX Actor;
        public string Name;
        public readonly FxSystem System;
        public ParticleSystemDesc Desc;
        public Fx(ParticleFX a) { Actor = a; Name = a.ObjectName.Text; System = new FxSystem((uint)a.ActorId * 2654435761u | 1u); }
    }

    /// <summary>One tick of presentation: describe every live ParticleFX and step its HP.Fx system by one tick.</summary>
    static void StepParticles(World w, Dictionary<ParticleFX, Fx> systems)
    {
        foreach (var a in w.Actors)
        {
            if (a is not ParticleFX fx || fx.bDeleteMe) continue;
            if (!systems.TryGetValue(fx, out var s)) systems[fx] = s = new Fx(fx);
            s.Desc = fx.Describe(s.Desc);
            s.System.Tick(s.Desc, MagicHarness.Dt);
        }
    }

    static (float minY, float maxY, float minZ, float maxZ) Extent(IEnumerable<Vec3> local)
    {
        float a = float.MaxValue, b = float.MinValue, c = float.MaxValue, d = float.MinValue;
        foreach (var v in local) { a = Math.Min(a, v.Y); b = Math.Max(b, v.Y); c = Math.Min(c, v.Z); d = Math.Max(d, v.Z); }
        return (a, b, c, d);
    }

    [SkippableFact]
    public void TemplateAndTrailMatchTheOriginal()
    {
        string input = Path.Combine(M3, "lesson_pass.input.txt"), events = Path.Combine(M3, "lesson_pass_events.csv");
        Skip.IfNot(File.Exists(input) && File.Exists(events) && File.Exists(FxTrace), "lesson_pass recording / ParticleFX trace not present");
        var orig = OriginalEmitted();
        int origDraw = orig.Keys.Where(k => k.Item2 == "TemplateSparkle0").Min(k => k.Item1);       // DrawFX spawns on the Draw frame
        int origDrawEnd = orig.Keys.Where(k => k.Item2 == "TemplateSparkle0").Max(k => k.Item1);    // destroyed at Judge's begin
        int origReplayEnd = orig.Keys.Where(k => k.Item2 == "BadDrawPoint0").Max(k => k.Item1);
        var script = Script(input);

        var w = MagicHarness.LoadTut1(out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        var systems = new Dictionary<ParticleFX, Fx>();
        slt.Trigger(h, h);
        int t = 0;
        while (!slt.IsInState("Draw") && t++ < 60 * 30) { MagicHarness.Run(w, 1); StepParticles(w, systems); }
        Assert.True(slt.IsInState("Draw"));
        int shift = origDraw; // original frame = port tick since Draw + shift

        // Template at the Draw frame: every swept particle is alive and lies on the gesture, spanning it.
        var tpl = systems.Values.Single(s => s.Actor.ClassName == "SilverSparkle01");
        Assert.Equal(orig[(origDraw, "SilverSparkle0")], tpl.System.ParticlesEmitted);
        Assert.Equal(96, tpl.System.Particles.Count);
        var pts = GestureLibrary.Get(slt.SpellGesture);
        float ds = tpl.Desc.DrawScale;
        var patExt = Extent(pts.Select(p => new Vec3(0f, ds * (p.X - 0.5f), ds * (0.5f - p.Y))));
        var tplExt = Extent(tpl.System.Particles.Select(p => UMathFx.ToLocal(p.Position - tpl.Desc.Location, tpl.Desc.Rotation)));
        _out.WriteLine($"template: {tpl.System.Particles.Count} live, extent Y {tplExt.minY:F1}..{tplExt.maxY:F1} Z {tplExt.minZ:F1}..{tplExt.maxZ:F1}; " +
                       $"pattern Y {patExt.minY:F1}..{patExt.maxY:F1} Z {patExt.minZ:F1}..{patExt.maxZ:F1} (DrawScale {ds})");
        Assert.InRange(tplExt.minY, patExt.minY - 0.01f, patExt.minY + 0.1f * ds);
        Assert.InRange(tplExt.maxY, patExt.maxY - 0.1f * ds, patExt.maxY + 0.01f);
        Assert.InRange(tplExt.minZ, patExt.minZ - 0.01f, patExt.minZ + 0.1f * ds);
        Assert.InRange(tplExt.maxZ, patExt.maxZ - 0.1f * ds, patExt.maxZ + 0.01f);
        // Distinct places along the spiral (no clumps): at most 2 particles within 1 UU of each other.
        var lp = tpl.System.Particles.Select(p => p.Position).ToList();
        Assert.All(lp, a => Assert.True(lp.Count(b => (a - b).Size < 1f) <= 2));

        bool alt = false;
        (float x, float y) mouse = (0f, 0f);
        var wandPath = new List<Vector>();
        Fx trail = null;
        int compared = 0;
        for (int f = origDraw + 1; f <= origReplayEnd; f++)
        {
            bool press = false;
            if (script.TryGetValue(f, out var op))
            {
                if (op.alt == true && !alt) press = true;
                if (op.alt.HasValue) alt = op.alt.Value;
                if (op.mouse.HasValue) mouse = op.mouse.Value;
            }
            var d = new DeviceInput { MouseX = mouse.x, MouseY = mouse.y, Buttons = alt ? DeviceButtons.AltFire : 0, Pressed = press ? DeviceButtons.AltFire : 0 };
            w.SetInput(0, InputMapping.ToUE1(d, MagicHarness.Dt));
            w.Tick(MagicHarness.Dt);
            StepParticles(w, systems);
            foreach (var s in systems.Values)
            {
                if (s.Actor.bDeleteMe || !Lesson.Contains(s.Actor.ClassName) || !orig.TryGetValue((f, s.Name), out int oe)) continue;
                Assert.True(oe == s.System.ParticlesEmitted, $"f{f} {s.Name}: emitted {s.System.ParticlesEmitted}, original {oe}");
                compared++;
            }
            if (f <= origDrawEnd)
            {
                trail ??= systems.Values.Single(s => s.Name == "TemplateSparkle0");
                if (alt && !trail.Actor.bDeleteMe) wandPath.Add(trail.Actor.Location);
            }
            if (f == origDrawEnd - 1)
            {
                // The trail just before Judge: one particle per ~2 UU of the stroke, all alive, along the wand's path.
                Assert.Equal(orig[(f, "TemplateSparkle0")], trail.System.Particles.Count);
                var loc = trail.Desc.Location; var rot = trail.Desc.Rotation;
                var trExt = Extent(trail.System.Particles.Select(p => UMathFx.ToLocal(p.Position - loc, rot)));
                var wExt = Extent(wandPath.Select(v => UMathFx.ToLocal(new Vec3(v.X, v.Y, v.Z) - loc, rot)));
                _out.WriteLine($"trail f{f}: {trail.System.Particles.Count} live, extent Y {trExt.minY:F1}..{trExt.maxY:F1} Z {trExt.minZ:F1}..{trExt.maxZ:F1}; " +
                               $"wand path Y {wExt.minY:F1}..{wExt.maxY:F1} Z {wExt.minZ:F1}..{wExt.maxZ:F1}");
                Assert.InRange(trExt.minY - wExt.minY, -2f, 2f);
                Assert.InRange(trExt.maxY - wExt.maxY, -2f, 2f);
                Assert.InRange(trExt.minZ - wExt.minZ, -2f, 2f);
                Assert.InRange(trExt.maxZ - wExt.maxZ, -2f, 2f);
            }
        }
        foreach (var name in new[] { "TemplateSparkle1", "BadDrawPoint0" })
        {
            var s = systems.Values.Single(x => x.Name == name);
            _out.WriteLine($"{name} f{origReplayEnd}: emitted {s.System.ParticlesEmitted} (original {orig[(origReplayEnd, name)]}), live {s.System.Particles.Count}");
        }
        _out.WriteLine($"compared {compared} (frame, system) emitted counts, all equal");
        Assert.True(compared > 400);
    }

    /// <summary>
    /// K10: after a pass, SpellLearnTrigger.Judge's DrawWinFX spawns the spell's hitParticleEffectClass and WinFXClass[2]
    /// along the gesture (Pattern, Lifetime 3); both must emit and show particles (the lesson_pass recording, then idle).
    /// </summary>
    [SkippableFact]
    public void WinEffectPlaysAfterAPass()
    {
        string input = Path.Combine(M3, "lesson_pass.input.txt");
        Skip.IfNot(File.Exists(input) && File.Exists(FxTrace), "lesson_pass recording / ParticleFX trace not present");
        var orig = OriginalEmitted();
        int origDraw = orig.Keys.Where(k => k.Item2 == "TemplateSparkle0").Min(k => k.Item1);
        var script = Script(input);
        var w = MagicHarness.LoadTut1(out var h);
        var slt = (SpellLearnTrigger)w.FindActor("SpellLearnTrigger0");
        var systems = new Dictionary<ParticleFX, Fx>();
        slt.Trigger(h, h);
        int t = 0;
        while (!slt.IsInState("Draw") && t++ < 60 * 30) { MagicHarness.Run(w, 1); StepParticles(w, systems); }
        var before = new HashSet<ParticleFX>(systems.Keys);
        bool alt = false; (float x, float y) mouse = (0f, 0f);
        var born = new Dictionary<ParticleFX, int>(); var maxLive = new Dictionary<ParticleFX, int>(); var gone = new Dictionary<ParticleFX, int>();
        int last = script.Keys.Max() + 60 * 12;
        for (int f = origDraw + 1; f <= last; f++)
        {
            bool press = false;
            if (script.TryGetValue(f, out var op)) { if (op.alt == true && !alt) press = true; if (op.alt.HasValue) alt = op.alt.Value; if (op.mouse.HasValue) mouse = op.mouse.Value; }
            var d = new DeviceInput { MouseX = mouse.x, MouseY = mouse.y, Buttons = alt ? DeviceButtons.AltFire : 0, Pressed = press ? DeviceButtons.AltFire : 0 };
            w.SetInput(0, InputMapping.ToUE1(d, MagicHarness.Dt));
            w.Tick(MagicHarness.Dt);
            StepParticles(w, systems);
            foreach (var kv in systems)
            {
                if (before.Contains(kv.Key)) continue;
                if (!born.ContainsKey(kv.Key)) born[kv.Key] = f;
                if (kv.Key.bDeleteMe) { if (!gone.ContainsKey(kv.Key)) gone[kv.Key] = f; continue; }
                maxLive[kv.Key] = Math.Max(maxLive.TryGetValue(kv.Key, out int m) ? m : 0, kv.Value.System.Particles.Count);
            }
        }
        foreach (var kv in born)
            _out.WriteLine($"{kv.Key.ClassName} {kv.Key.ObjectName.Text}: f{kv.Value}..{(gone.TryGetValue(kv.Key, out int g) ? "f" + g : "alive")} emitted {systems[kv.Key].System.ParticlesEmitted} max live {maxLive.GetValueOrDefault(kv.Key)} hidden {kv.Key.bHidden} pattern {systems[kv.Key].Desc.Pattern?.Length ?? 0} scale {systems[kv.Key].Desc.DrawScale}");
        var hit = ((baseSpell)HP.Game.HP1.MagicNatives.ClassDefault(slt.Spell)).hitParticleEffectClass;
        foreach (var cls in new[] { hit, slt.WinFXClass[2] })
        {
            var s = born.Keys.Where(a => cls != null && cls.IsInstanceOfType(a)).ToList();
            Assert.True(s.Count > 0, $"{cls?.Name} not spawned");
            Assert.Contains(s, a => maxLive.GetValueOrDefault(a) > 0);
        }
    }
}
