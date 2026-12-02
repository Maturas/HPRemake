using System.Globalization;
using System.Text.RegularExpressions;
using HP.Game.HP1.HarryPotter;
using HP.Game.HP1.HPBase;
using HP.Sim;
using HP.Sim.Engine;
using Xunit.Abstractions;

namespace HP.Sim.Tests;

/// <summary>
/// Golden sound test over the M3 recordings (work/ref/hp1/traces/m3/&lt;name&gt;_events.csv, kind playsound, recorded
/// twice byte-identical by the trace agent): replays each recording's input script (teleport, held keys, LeftMouse)
/// into the ported Lev_Tut1 from the map load and matches every sound the original started — actor (object name),
/// sound object path, slot, frame — against the simulation's PlaySound events.
/// <para>Match rules: same actor, same sound path (case-insensitive), same slot (the log's "default" = SLOT_Misc), frame
/// within ±1. Random choices (footstep variation 1–3, landing grunt 1–5, Knight clinks, the incantation) depend on the
/// engine RNG, whose parity with the original is not attempted (hp1-harry-port.md §4): for those the sound is compared
/// without its trailing number ("set" match). Spawned students (gen_*) are skipped (their class is a Rand draw and
/// their names follow the spawn order). Sounds of None are skipped (the original logs Pawn.PlayLanded's empty Land).</para>
/// </summary>
public class M3SoundTraceTests
{
    readonly ITestOutputHelper _o;
    public M3SoundTraceTests(ITestOutputHelper o) { _o = o; }

    static string Dir => Path.Combine(Unreal.Formats.Tests.TestData.Work("ref"), "hp1", "traces", "m3");

    sealed record OrigSound(int Frame, string Actor, string Sound, int Slot, string Fn);

    static List<OrigSound> LoadSounds(string events)
    {
        var res = new List<OrigSound>();
        // The trace agent may be re-recording in that folder: open shared.
        using var fs = new FileStream(events, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var rd = new StreamReader(fs);
        rd.ReadLine();
        string line;
        while ((line = rd.ReadLine()) != null)
        {
            var p = line.Split(',');
            if (p.Length < 7 || p[2] != "playsound") continue;
            var v = string.Join(",", p.Skip(6));
            var m = Regex.Match(v, @"fn=(\S+) slot=(\S+)");
            int slot = m.Success && m.Groups[2].Value != "default" ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : SoundSlot.Misc;
            res.Add(new OrigSound(int.Parse(p[0], CultureInfo.InvariantCulture), p[3], p[5], slot, m.Success ? m.Groups[1].Value : ""));
        }
        return res;
    }

    /// <summary>Input script of a recording (tools/reflauncher README): teleport, press/release of Up/Down/Left/Right/LeftMouse.</summary>
    sealed class Script
    {
        public int TraceFrom = 1, ExitAfter;
        public readonly Dictionary<int, List<string[]>> Ops = new();

        public static Script Load(string path)
        {
            var s = new Script();
            foreach (var raw in File.ReadAllLines(path))
            {
                var l = raw.Trim();
                if (l.StartsWith("# tracefrom=")) s.TraceFrom = int.Parse(l.Substring(12), CultureInfo.InvariantCulture);
                else if (l.StartsWith("# exitafter=")) s.ExitAfter = int.Parse(l.Substring(12), CultureInfo.InvariantCulture);
                if (l.Length == 0 || l[0] != 'f') continue;
                var p = l.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                int f = int.Parse(p[0].Substring(1), CultureInfo.InvariantCulture);
                if (!s.Ops.TryGetValue(f, out var list)) s.Ops[f] = list = new List<string[]>();
                list.Add(p);
            }
            return s;
        }
    }

    static float Fl(string s) => float.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Plays a recording's script and returns (frame, event) for every PlaySound from <c>tracefrom - 10</c> on.</summary>
    static List<(int Frame, SimEvent E)> Replay(Script sc, out World w)
    {
        w = HarryReplay.LoadTut1(out var h, out var cam);
        var got = new List<(int, SimEvent)>();
        bool up = false, down = false, left = false, right = false, alt = false;
        for (int k = 1; k <= sc.ExitAfter; k++)
        {
            bool press = false;
            if (sc.Ops.TryGetValue(k, out var ops))
                foreach (var p in ops)
                {
                    if (p[1] == "teleport")
                    {
                        // tools/reflauncher: FarMoveActor, rotations, velocity zeroed, BaseCam CamBack behind / CamUp above.
                        float x = Fl(p[2]), y = Fl(p[3]), z = Fl(p[4]);
                        int yaw = int.Parse(p[5], CultureInfo.InvariantCulture);
                        w.FarMoveActor(h, new Vector(x, y, z), false, false);
                        var R = new Rotator(0, yaw, 0);
                        h.Rotation = h.ViewRotation = h.DesiredRotation = R;
                        h.Velocity = h.Acceleration = Vector.Zero;
                        if (p.Length > 7)
                        {
                            double a = yaw * (2.0 * Math.PI / 65536.0);
                            float back = Fl(p[6]), upz = Fl(p[7]);
                            w.FarMoveActor(cam, new Vector((float)(x - Math.Cos(a) * back), (float)(y - Math.Sin(a) * back), z + upz), false, false);
                            cam.Rotation = R;
                        }
                    }
                    else if (p[1] == "press" || p[1] == "release")
                    {
                        bool v = p[1] == "press";
                        switch (p[2])
                        {
                            case "Up": up = v; break;
                            case "Down": down = v; break;
                            case "Left": left = v; break;
                            case "Right": right = v; break;
                            case "LeftMouse": if (v && !alt) press = true; alt = v; break;
                        }
                    }
                }
            var d = new DeviceInput
            {
                aForward = up ? 1f : down ? -1f : 0f,
                aTurn = left ? -1f : right ? 1f : 0f,
                Buttons = alt ? DeviceButtons.AltFire : 0,
                Pressed = press ? DeviceButtons.AltFire : 0,
            };
            w.SetInput(0, InputMapping.ToUE1(d, HarryReplay.Dt));
            w.Tick(HarryReplay.Dt);
            if (k >= sc.TraceFrom - 10)
                foreach (var e in w.Events) if (e.Kind == SimEventKind.PlaySound) got.Add((k, e));
        }
        return got;
    }

    // Sounds chosen by the engine RNG (FRand/Rand in the script): compared by set. Quirrell's lesson lines include the
    // SpellLearnTrigger.SayRandom picks (SayIntro: Quirrell_lesson_98 or _99, ...); the deterministic SayPoints lines
    // still match exactly first.
    static readonly Regex RandomSet = new(@"(HAR_foot_[a-z]+|Har_Emotes\.landing|Armour_Clinks_0|Har_inc\.[A-Za-z]+|armor_head_move|AllDialog\.Quirrell_lesson_)\d*$", RegexOptions.IgnoreCase);

    // Sounds whose timing is an RNG draw (state code sleeps FRand()*N between them: HarryPotter.ChocolateFrog.holdstill
    // croaks, HProps.Knight.idle head moves): only their counts are reported.
    static bool RandomTiming(string sound) => sound.IndexOf("frog_ribbit", StringComparison.OrdinalIgnoreCase) >= 0
        || sound.IndexOf("armor_head_move", StringComparison.OrdinalIgnoreCase) >= 0;

    static string SetOf(string s)
    {
        var m = RandomSet.Match(s);
        return m.Success ? s.Substring(0, s.Length - (s.Length - m.Index - m.Length)).TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9') : s;
    }

    public sealed record Result(int Original, int Exact, int SetMatch, int Missing, int Extra);

    Result Compare(string name)
    {
        var events = Path.Combine(Dir, name + "_events.csv");
        var input = Path.Combine(Dir, name + ".input.txt");
        Skip.IfNot(File.Exists(events) && File.Exists(input), $"m3 trace {name} not recorded");
        HP.Game.HP1.GestureLibrary.Load(Tut1.Registry());
        var sc = Script.Load(input);
        var orig = LoadSounds(events).Where(s => s.Frame >= sc.TraceFrom && s.Frame <= sc.ExitAfter && s.Sound != "None" && !s.Actor.StartsWith("gen_", StringComparison.OrdinalIgnoreCase)
            && !s.Fn.StartsWith("HPBase.baseHud.", StringComparison.OrdinalIgnoreCase)).ToList();
        var got = Replay(sc, out var w).Where(g => g.Frame >= sc.TraceFrom && !(g.E.Source?.ObjectName.Text ?? "").StartsWith("gen_", StringComparison.OrdinalIgnoreCase)).ToList();
        int origTimed = orig.Count(o => RandomTiming(o.Sound)), gotTimed = got.Count(g => RandomTiming(g.E.Asset ?? ""));
        orig = orig.Where(o => !RandomTiming(o.Sound)).ToList();
        got = got.Where(g => !RandomTiming(g.E.Asset ?? "")).ToList();
        _o.WriteLine($"{name}: RNG-timed sounds (frog croaks, knight head moves): original {origTimed}, simulation {gotTimed}");
        var used = new bool[got.Count];
        int exact = 0, set = 0, missing = 0;
        foreach (var o in orig)
        {
            int best = -1; bool bestExact = false;
            for (int i = 0; i < got.Count; i++)
            {
                if (used[i]) continue;
                var (f, e) = got[i];
                if (Math.Abs(f - o.Frame) > 1 || !string.Equals(e.Source?.ObjectName.Text, o.Actor, StringComparison.OrdinalIgnoreCase) || e.Slot != o.Slot) continue;
                if (string.Equals(e.Asset, o.Sound, StringComparison.OrdinalIgnoreCase)) { best = i; bestExact = true; break; }
                if (best < 0 && string.Equals(SetOf(e.Asset ?? ""), SetOf(o.Sound), StringComparison.OrdinalIgnoreCase)) best = i;
            }
            if (best < 0) { missing++; _o.WriteLine($"  missing f{o.Frame} {o.Actor} {o.Sound} slot={o.Slot} ({o.Fn})"); continue; }
            used[best] = true;
            if (bestExact) exact++; else set++;
        }
        int extra = 0;
        for (int i = 0; i < got.Count; i++)
            if (!used[i]) { extra++; _o.WriteLine($"  extra   f{got[i].Frame} {got[i].E.Source?.ObjectName} {got[i].E.Asset} slot={got[i].E.Slot}"); }
        var r = new Result(orig.Count, exact, set, missing, extra);
        _o.WriteLine($"{name}: original {r.Original} sounds, exact {r.Exact}, set {r.SetMatch}, missing {r.Missing}, extra {r.Extra}");
        return r;
    }

    /// <summary>
    /// beans: Harry runs over rug and stone, falls, lands, climbs two ledges, collects 5 beans and the frog; the
    /// ghost/armour SpecialEvents fire. Every sound must match (footsteps by surface set, grunt by set).
    /// </summary>
    [SkippableFact]
    public void BeansSoundsMatchTheOriginal()
    {
        var r = Compare("beans");
        Assert.Equal(0, r.Missing);
        Assert.Equal(0, r.Extra);
    }

    /// <summary>knight: the reticle and the dud cast at a Lev_Tut1 knight (lock-less): cast/target sounds.</summary>
    [SkippableFact]
    public void KnightSoundsMatchTheOriginal()
    {
        var r = Compare("knight");
        Assert.Equal(0, r.Missing);
        Assert.Equal(0, r.Extra);
    }

    /// <summary>intro: map load to the hand-over (Dumbledore's lines on Harry, footsteps, frog, special events).</summary>
    [SkippableFact]
    public void IntroSoundsMatchTheOriginal()
    {
        var r = Compare("intro");
        Assert.Equal(0, r.Missing);
        Assert.Equal(0, r.Extra);
    }

    /// <summary>class: corridor run, the Malfoy and Hermione cut scenes, Quirrell's class until the lesson's Draw.</summary>
    [SkippableFact]
    public void ClassSoundsMatchTheOriginal()
    {
        var r = Compare("class");
        Assert.Equal(0, r.Missing);
        Assert.Equal(0, r.Extra);
    }
}
