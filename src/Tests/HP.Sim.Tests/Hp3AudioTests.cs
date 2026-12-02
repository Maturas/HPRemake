using HP.Game.HP3.kwGame;
using HP.Sim;
using HP.Sim.Engine;
using Unreal.Formats.Audio;
using Unreal.Formats.Tests;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// H3.6: the Hogwarts Express (HP3_Adv1Express) with the own Bink audio decoder. Every sound the simulation asks for
/// during the intro cut scene and the first minute of play resolves to a Sound export and decodes (no audio is played);
/// GetSoundDuration of Bink sounds now returns the engine's value (FSoundData::GetPeriod) instead of 0. Skips without HP3\.
/// </summary>
public class Hp3AudioTests
{
    readonly ITestOutputHelper _o;
    public Hp3AudioTests(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Express_intro_and_first_minute_sounds_resolve_and_decode()
    {
        var game = TestData.RequireHP3();
        var w = Hp3CutSceneTests.Load("HP3_Adv1Express", out var host);
        foreach (var a in w.Actors)
            if (a != null && !a.AmbientSound.IsNone)
                _o.WriteLine($"ambient {a.GetType().Name} {a.ObjectName} {a.AmbientSound.Path} radius {a.SoundRadius} vol {a.SoundVolume} pitch {a.SoundPitch}");
        var played = new List<(int tick, string path)>();
        bool sawPlaying = false;
        int introEnd = -1;
        for (int i = 0; i < 60 * 240; i++)
        {
            host.Step(host.Tick, introEnd < 0 ? null : new[] { new DeviceInput { aForward = (i / 120) % 4 == 3 ? 0f : 1f, aTurn = (i / 200) % 2 == 0 ? 0.2f : -0.2f } });
            foreach (var e in host.Events)
                if (e.Kind == SimEventKind.PlaySound && !string.IsNullOrEmpty(e.Asset) && e.Asset != "None") played.Add((i, e.Asset));
            var p = KWCutScene.Playing(w);
            if (p != null) sawPlaying = true;
            if (sawPlaying && p == null && introEnd < 0) introEnd = i;
            if (introEnd >= 0 && i > introEnd + 60 * 60) break;
        }
        Assert.True(introEnd > 0, "intro did not end");
        int dialog = 0, introDialog = 0, decoded = 0, bink = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (tick, path) in played)
        {
            if (!seen.Add(path)) continue;
            Assert.True(w.GameText.TryGetSound(path, out var obj, out float dur), $"{path}: no such sound");
            string full = obj.Path;
            int dot = full.IndexOf('.');
            var pkg = game.Packages.Get(full.Substring(0, dot));
            string name = full.Substring(full.LastIndexOf('.') + 1);
            var exp = pkg.ExportsOfClass("Sound").First(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var s = Sound.Read(pkg, exp);
            var pcm = s.Decode();
            decoded++;
            if (s.Codec == SoundCodec.Bink) bink++;
            bool isDialog = full.StartsWith("AllDialog.", StringComparison.OrdinalIgnoreCase);
            if (isDialog) { dialog++; if (tick <= introEnd) introDialog++; }
            Assert.True(pcm.Frames > 0, full);
            Assert.Equal((float)s.StoredDuration, dur, 4);
            Assert.True(Math.Abs(pcm.Duration - dur) < 0.01, $"{full}: decoded {pcm.Duration:F3} s, GetSoundDuration {dur:F3} s");
            if (isDialog) Assert.InRange(pcm.Duration, 0.3, 20.0);
            _o.WriteLine($"t{tick} {full} {s.Codec} {pcm.SampleRate} Hz {pcm.Channels} ch {pcm.Duration:F3} s");
        }
        _o.WriteLine($"intro ended at tick {introEnd}; {played.Count} PlaySound events, {seen.Count} distinct sounds, {decoded} decoded ({bink} Bink), " +
                     $"{dialog} dialogue lines ({introDialog} in the intro)");
        Assert.True(introDialog >= 10, $"only {introDialog} intro dialogue lines");
        Assert.Equal(seen.Count, decoded);
    }
}
