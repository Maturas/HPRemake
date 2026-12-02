using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.8: HP3's sound events as the original scripts make them (UE2 PlaySound: Volume/Radius/Pitch defaults from the
/// Transient* values, Attenuate/No3D), and the sound sources ported for the audit of HP3_Adv1Express / HP3_GroundsDADA:
/// dialogue (SLOT_Talk, 1.4, Attenuate false), KWACTION_PlaySound, AmbientSoundTrigger, footsteps by material, ambient
/// actors' UE2 SoundRadius. Skips without HP3\.
/// </summary>
public class Hp3SoundEventTests
{
    readonly ITestOutputHelper _o;
    public Hp3SoundEventTests(ITestOutputHelper o) { _o = o; }

    sealed class Run
    {
        public readonly List<(int tick, SimEvent e)> Sounds = new();
        public readonly Dictionary<string, int> Materials = new();
        public int IntroEnd = -1;
    }

    static Run Play(World w, SimHost host, int seconds, int maxTicks = 60 * 240)
    {
        var run = new Run();
        bool sawPlaying = false;
        for (int i = 0; i < maxTicks; i++)
        {
            host.Step(host.Tick, run.IntroEnd < 0 ? null : new[] { new DeviceInput { aForward = (i / 120) % 4 == 3 ? 0f : 1f, aTurn = (i / 200) % 2 == 0 ? 0.2f : -0.2f } });
            foreach (var e in host.Events)
            {
                if (e.Kind != SimEventKind.PlaySound && e.Kind != SimEventKind.StopSound) continue;
                run.Sounds.Add((i, e));
                if (e.Kind == SimEventKind.PlaySound && e.Source is KWPawn kp && e.Asset != null && e.Asset.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string m = kp.LastFootstepMaterial.ToString();
                    run.Materials[m] = run.Materials.TryGetValue(m, out var n) ? n + 1 : 1;
                }
            }
            var p = KWCutScene.Playing(w);
            if (p != null) sawPlaying = true;
            if (run.IntroEnd < 0 && (sawPlaying && p == null || i > 60 * 120)) run.IntroEnd = i;
            if (run.IntroEnd >= 0 && i > run.IntroEnd + 60 * seconds) break;
        }
        return run;
    }

    [SkippableFact]
    public void Express_sound_events_follow_the_UE2_rules()
    {
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        Assert.True(w.IsUE2);
        // Ambient actors: UE2 float SoundRadius loaded (not HP.Sim's byte default).
        int amb = 0;
        foreach (var a in w.Actors)
            if (a != null && !a.AmbientSound.IsNone)
            {
                amb++;
                _o.WriteLine($"ambient {a.GetType().Name} {a.ObjectName} {a.AmbientSound.Path} radius {a.Ue2SoundRadius} vol {a.SoundVolume} pitch {a.SoundPitch} occl {a.Ue2SoundOcclusion} full {a.bFullVolume}");
            }
        Assert.True(amb >= 10, $"{amb} ambient actors");
        Assert.Contains(w.Actors, a => a != null && !a.AmbientSound.IsNone && a.Ue2SoundRadius != 64f && a.Ue2SoundRadius > 255f);
        var harry = w.Actors.OfType<HP.Game.HP3.HGame.HPHeroPawn>().FirstOrDefault();
        Assert.NotNull(harry);
        _o.WriteLine($"harry Transient vol {harry!.TransientSoundVolume} radius {harry.TransientSoundRadius} pitch {harry.TransientSoundPitch}; footstep vol {harry.FootstepVolume} radius {harry.FootstepRadius}, frames [{string.Join(",", harry.FootFramesRun)}] on {harry.MovementAnims[0]}");

        var run = Play(w, host, 60);
        Assert.True(run.IntroEnd > 0);
        var plays = run.Sounds.Where(s => s.e.Kind == SimEventKind.PlaySound).ToList();
        Assert.All(plays, s => Assert.True((s.e.Flags & SimEvent.FlagUe2) != 0, $"{s.e.Asset}: not a UE2 event"));
        var dialog = plays.Where(s => s.e.Asset.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(dialog.Count >= 10, $"{dialog.Count} lines");
        foreach (var (tick, e) in dialog.Take(3)) _o.WriteLine($"t{tick} {e.Asset} on {e.Source?.ObjectName} slot {e.Slot} vol {e.A} pitch {e.B} radius {e.C} flags {e.Flags}");
        // KWCutController.DeliverLocalizedDialog: SLOT_Talk, 1.4, radius 10000, Attenuate false.
        Assert.Contains(dialog, s => s.e.Slot == SoundSlot.Talk && s.e.A == 1.4f && s.e.C == 10000f && (s.e.Flags & SimEvent.FlagAttenuate) == 0);
        // H3.11: bump lines (KWAIController.DoBumpLine) are played with Attenuate true — the cut-scene/dialogue lines not.
        Assert.All(dialog.Where(s => !s.e.Asset.Contains("bumpline", StringComparison.OrdinalIgnoreCase)), s => Assert.True((s.e.Flags & SimEvent.FlagAttenuate) == 0, $"{s.e.Asset} attenuated"));
        Assert.All(dialog.Where(s => s.e.Asset.Contains("bumpline", StringComparison.OrdinalIgnoreCase)), s => Assert.True((s.e.Flags & SimEvent.FlagAttenuate) != 0, $"{s.e.Asset} bump line not attenuated"));
        var effects = plays.Where(s => !s.e.Asset.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var g in effects.GroupBy(s => s.e.Asset).OrderBy(g => g.First().tick))
        {
            var (tick, e) = g.First();
            _o.WriteLine($"t{tick} x{g.Count()} {e.Asset} on {e.Source?.GetType().Name} {e.Source?.ObjectName} slot {e.Slot} vol {e.A:0.###} pitch {e.B:0.###} radius {e.C} flags {e.Flags}");
        }
        // Cut-scene effects (KWACTION_PlaySound): SLOT_None, the action's Volume/Pitch, the source's TransientSoundRadius.
        Assert.Contains(effects, s => s.tick <= run.IntroEnd && s.e.Slot == SoundSlot.None && s.e.C > 0f);
        // AmbientSoundTrigger: speakers play with radius fromCamera.Max.
        var speakers = effects.Where(s => s.e.Source is KWSpeaker).ToList();
        _o.WriteLine($"speaker sounds {speakers.Count}, footsteps by material: {string.Join(", ", run.Materials.Select(kv => $"{kv.Key} {kv.Value}"))}");
        var foot = effects.Where(s => s.e.Asset.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0 && s.e.C == ((KWPawn)s.e.Source!).FootstepRadius).ToList();
        Assert.True(foot.Count >= 10, $"{foot.Count} footsteps in a minute of walking");
        Assert.All(foot, s => Assert.True(s.e.NoOverride && s.e.Slot == SoundSlot.None && s.e.B >= 0.9f && s.e.B <= 1.1f));
        Assert.Contains(run.Materials.Keys, k => k != "MTYPE_None");
    }

    [SkippableFact]
    public void GroundsDada_footsteps_follow_the_ground()
    {
        TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_GroundsDADA", out var host);
        var run = Play(w, host, 40);
        var foot = run.Sounds.Where(s => s.e.Kind == SimEventKind.PlaySound && s.e.Asset.IndexOf("foot", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        _o.WriteLine($"intro end {run.IntroEnd}; {foot.Count} footsteps; materials: {string.Join(", ", run.Materials.Select(kv => $"{kv.Key} {kv.Value}"))}");
        foreach (var g in foot.GroupBy(s => s.e.Asset).Take(12)) _o.WriteLine($"  {g.Key} x{g.Count()}");
        var hero = w.Actors.OfType<HP.Game.HP3.HGame.HPHeroPawn>().First();
        var mat = hero.Ue2TraceMaterial(hero.Location - new Vector(0, 0, 1.5f * hero.CollisionHeight), hero.Location, out var hit, out _, out _);
        _o.WriteLine($"under the hero at {hero.Location}: {hit?.GetType().Name} {hit?.ObjectName} material {mat.Path} type {hero.Ue2MaterialType(mat)}");
        Assert.True(foot.Count >= 5, $"{foot.Count} footsteps");
    }
}
