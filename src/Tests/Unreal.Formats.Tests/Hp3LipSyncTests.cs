using Unreal.Formats.Audio;
using Unreal.Formats.Core;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>
/// H3.7 T1: HP3's viseme lip-sync data (USound kind 2, FLipGenLipSync; Audio/Hp3LipSync.cs) on every AllDialog line.
/// The layout is checked by exact consumption; the frame-to-time mapping and the channel table by the speech energy of
/// the decoded voice (no audio is played: the PCM is only measured).
/// </summary>
public class Hp3LipSyncTests
{
    readonly ITestOutputHelper _o;
    public Hp3LipSyncTests(ITestOutputHelper o) { _o = o; }

    [Fact]
    public void Channel_rule_and_alpha_step_follow_engine_dll()
    {
        // Two frames (rate 30, first −1): frame −1 all 0; frame 0: curve 1 = 0.5, curve 6 = 0.3, curve 7 = 0.0005 (ignored),
        // curve 2 = 0.9, curve 0 = 1.0.
        var vals = new float[2 * 26];
        vals[26 + 1] = 0.5f; vals[26 + 6] = 0.3f; vals[26 + 7] = 0.0005f; vals[26 + 2] = 0.9f; vals[26 + 0] = 1.0f;
        var bytes = new List<byte>();
        foreach (int v in new[] { 1234, 30, -1, 0 }) bytes.AddRange(BitConverter.GetBytes(v));
        bytes.Add(0x40 | (52 & 0x3f)); bytes.Add((byte)(52 >> 6)); // compact index 52
        foreach (var f in vals) bytes.AddRange(BitConverter.GetBytes(f));
        var l = Hp3LipSync.Parse(bytes.ToArray());
        Assert.Equal(30, l.Rate); Assert.Equal(-1, l.First); Assert.Equal(0, l.Last); Assert.Equal(52, l.Values.Length);
        Assert.Equal(0, l.FrameAt(-0.5f));
        Assert.Equal(0, l.FrameAt(5f)); // clamped to Last
        Assert.Equal(0.9f, l.Channel(0, 0f), 5);           // AI = curve 2
        Assert.Equal(0.6f, l.Channel(1, 0f), 5);           // E = curve 0 · 0.6
        Assert.Equal((0.5f + 0.3f) / 2, l.Channel(4, 0f), 5); // CDGKNRSthYZ: 2 of 6 curves above 0.001, averaged
        Assert.Equal(0f, l.Channel(5, 0f));
        Assert.Equal(0.2f, Hp3LipSync.StepAlpha(0f, 0.72f, 0.2f), 6);
        Assert.Equal(0.72f, Hp3LipSync.StepAlpha(0.6f, 0.72f, 0.2f), 6);
        Assert.Equal(0.4f, Hp3LipSync.StepAlpha(0.6f, 0f, 0.2f), 6);
        var p = new Hp3LipSyncPlayer(l);
        Assert.False(p.Update(0.02));
        Assert.True(p.Update(0.04));
        Assert.Equal(0.2f, p.Alpha[0], 5);
        Assert.False(p.Update(0.05));
        p.Stop(); p.Fade(0.1f);
        Assert.Equal(0.1f, p.Alpha[0], 5);
        p.Fade(0.2f);
        Assert.True(p.Done);
    }

    [SkippableFact]
    public void All_dialogue_lines_parse_and_follow_the_speech_energy()
    {
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get("alldialog");
        int lines = 0, covered = 0;
        double minTail = double.MaxValue;
        var corr = new List<double>();
        const int MaxLag = 6;
        var lagSum = new double[2 * MaxLag + 1];
        int lagN = 0;
        var curveNonZero = new long[26];
        long frames = 0;
        double silentMouth = 0, voicedMouth = 0; int silentN = 0, voicedN = 0;
        foreach (var e in pkg.ExportsOfClass("Sound"))
        {
            if (e.SerialSize <= 0) continue;
            var s = Sound.Read(pkg, e);
            Assert.Equal(2, s.Hp3LipSyncKind);
            var l = Hp3LipSync.Parse(s.Hp3LipSyncData);
            Assert.NotNull(l);
            Assert.Equal(30, l.Rate);
            Assert.True(l.First <= 0 && l.Last > 0, s.Path);
            Assert.Equal(l.Frames * Hp3LipSync.CurvesPerFrame, l.Values.Length);
            lines++;
            double tail = (l.Last + 1) / (double)l.Rate - s.StoredDuration;
            if (tail >= -0.05) covered++;
            minTail = Math.Min(minTail, tail);
            for (int i = 0; i < l.Values.Length; i++) if (l.Values[i] != 0f) curveNonZero[i % 26]++;
            frames += l.Frames;
            if (lines % 4 != 0) continue; // energy on every fourth line (decoding all takes a while)
            var pcm = s.Decode();
            int ch = pcm.Channels, rate = pcm.SampleRate, n = pcm.Samples.Length / ch;
            int nf = Math.Min(l.Last + 1, (int)(n / (double)rate * l.Rate));
            if (nf < 12) continue;
            var en = new double[nf];
            var mouth = new double[nf];
            for (int k = 0; k < nf; k++)
            {
                int a = (int)((long)k * rate / l.Rate), b = (int)((long)(k + 1) * rate / l.Rate);
                double acc = 0;
                for (int i = a; i < b && i < n; i++) { double v = pcm.Samples[i * ch] / 32768.0; acc += v * v; }
                en[k] = Math.Sqrt(acc / Math.Max(1, b - a));
                float t = k / (float)l.Rate;
                for (int c = 0; c < Hp3LipSync.Channels; c++) mouth[k] += l.Channel(c, t);
            }
            double peak = en.Max();
            for (int k = 0; k < nf; k++)
            {
                if (en[k] < peak * 0.03) { silentMouth += mouth[k]; silentN++; }
                else if (en[k] > peak * 0.3) { voicedMouth += mouth[k]; voicedN++; }
            }
            corr.Add(Pearson(en, mouth, 0));
            for (int lag = -MaxLag; lag <= MaxLag; lag++) lagSum[lag + MaxLag] += Pearson(en, mouth, lag);
            lagN++;
        }
        corr.Sort();
        double median = corr[corr.Count / 2];
        int best = 0;
        for (int i = 1; i < lagSum.Length; i++) if (lagSum[i] > lagSum[best]) best = i;
        _o.WriteLine($"{lines} lines, {frames} frames; {covered} reach the end of the sound (shortest by {-minTail:F2} s; the engine holds the last frame); energy checked on {corr.Count}");
        _o.WriteLine($"Pearson(energy, Σ channels) median {median:F3}, quartiles {corr[corr.Count / 4]:F3} / {corr[corr.Count * 3 / 4]:F3}");
        _o.WriteLine("mean correlation by lag (mouth shifted later by +k frames): " +
                     string.Join(" ", Enumerable.Range(-MaxLag, 2 * MaxLag + 1).Select(k => $"{k}:{lagSum[k + MaxLag] / lagN:F3}")));
        _o.WriteLine($"mean Σ channels: silent frames {silentMouth / Math.Max(1, silentN):F3} ({silentN}), voiced {voicedMouth / Math.Max(1, voicedN):F3} ({voicedN})");
        _o.WriteLine("non-zero values by curve: " + string.Join(" ", curveNonZero.Select((c, i) => $"{i}:{c}")));
        Assert.Equal(2596, lines);
        // Measured 2026-11-19: median 0.43 at lag 0; the mean peaks at +2 frames (the visemes lead the voice by ~67 ms,
        // as lip-sync generators anticipate articulation); a wrong frame origin (First) would put the peak ~12 frames off.
        Assert.True(median > 0.35, $"median correlation {median:F3}");
        Assert.InRange(best - MaxLag, 0, 3);
        Assert.True(voicedMouth / voicedN > 1.5 * (silentMouth / Math.Max(1, silentN)), "mouth not more open while speaking");
    }

    /// <summary>Pearson correlation of x[k] and y[k − lag].</summary>
    static double Pearson(double[] x, double[] y, int lag)
    {
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0; int n = 0;
        for (int k = 0; k < x.Length; k++)
        {
            int j = k - lag;
            if (j < 0 || j >= y.Length) continue;
            sx += x[k]; sy += y[j]; sxx += x[k] * x[k]; syy += y[j] * y[j]; sxy += x[k] * y[j]; n++;
        }
        if (n < 2) return 0;
        double cov = sxy - sx * sy / n, vx = sxx - sx * sx / n, vy = syy - sy * sy / n;
        return vx <= 0 || vy <= 0 ? 0 : cov / Math.Sqrt(vx * vy);
    }
}

/// <summary>H3.7 T3 probe (manual, HP_PROBE=1): the Express's outside-view surfaces (panner materials, sky) — flags,
/// plane, texture scale and extent, node zones.</summary>
public class Hp3WindowViewProbe
{
    readonly ITestOutputHelper _o;
    public Hp3WindowViewProbe(ITestOutputHelper o) { _o = o; }

    [SkippableFact]
    public void Probe()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get("HP3_Adv1Express");
        var map = Unreal.Formats.Levels.LevelMap.Load(pkg);
        var m = map.MainModel;
        var bySurf = new Dictionary<int, List<int>>();
        for (int n = 0; n < m.Nodes.Length; n++) { if (!bySurf.TryGetValue(m.Nodes[n].iSurf, out var l)) bySurf[m.Nodes[n].iSurf] = l = new List<int>(); l.Add(n); }
        for (int s = 0; s < m.Surfs.Length; s++)
        {
            var sf = m.Surfs[s];
            string mat = Unreal.Formats.Levels.LevelMap.RefPathOf(pkg, sf.Texture) ?? "";
            if (!((sf.PolyFlags & 0x04000001) != 0 || mat.Contains("Pan") || mat.Contains("Moving") || mat.Contains("Sky") || mat.Contains("Sunset") || mat.Contains("Cloud") || mat.Contains("Grass") || (sf.PolyFlags & 0x80) != 0)) continue;
            float mnx = 1e9f, mny = 1e9f, mnz = 1e9f, mxx = -1e9f, mxy = -1e9f, mxz = -1e9f; int nv = 0; var zones = new HashSet<string>();
            if (bySurf.TryGetValue(s, out var nodes))
                foreach (var ni in nodes)
                {
                    var nd = m.Nodes[ni];
                    zones.Add($"{nd.iZone0}/{nd.iZone1}");
                    for (int v = 0; v < nd.NumVertices; v++)
                    {
                        var p = m.Points[m.Verts[nd.iVertPool + v].pVertex];
                        mnx = Math.Min(mnx, p.X); mny = Math.Min(mny, p.Y); mnz = Math.Min(mnz, p.Z); mxx = Math.Max(mxx, p.X); mxy = Math.Max(mxy, p.Y); mxz = Math.Max(mxz, p.Z); nv++;
                    }
                }
            var nrm = m.Vectors[sf.vNormal]; var tu = m.Vectors[sf.vTextureU]; var tv = m.Vectors[sf.vTextureV];
            double lu = Math.Sqrt(tu.X * tu.X + tu.Y * tu.Y + tu.Z * tu.Z), lv = Math.Sqrt(tv.X * tv.X + tv.Y * tv.Y + tv.Z * tv.Z);
            _o.WriteLine($"surf {s} {mat} flags 0x{sf.PolyFlags:x} n ({nrm.X:0.00},{nrm.Y:0.00},{nrm.Z:0.00}) |U| {lu:0.000} |V| {lv:0.000} U ({tu.X:0.0},{tu.Y:0.0},{tu.Z:0.0}) pan {sf.PanU},{sf.PanV} nodes {nodes?.Count ?? 0} box ({mnx:0},{mny:0},{mnz:0})..({mxx:0},{mxy:0},{mxz:0}) zones {string.Join(" ", zones)}");
        }
    }

    [SkippableFact]
    public void ProbeObjects()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        foreach (var path in (Environment.GetEnvironmentVariable("PROBE_OBJ") ?? "HP3_Natural.Paths.Dirt3Moving,HP3_Natural.Grass.GrassDyingMoving,HP3_Natural.Foliage.TreePineBoardMoving2,HP3_Natural.Horizon.MountainPan1,HP3_Adv1Express.Background.GrassPan2,HP3_Skybox.HogwartsExpress.CloudsPan,HPCharTextures.CutsceneProps.HP3DailyProphet_Photo").Split(','))
        {
            if (!game.Packages.Resolve(path, null, out var p, out var e)) { _o.WriteLine($"{path}: unresolved"); continue; }
            var props = Unreal.Formats.Core.ObjectReader.ReadObject(p, e, out _);
            _o.WriteLine($"{path} ({e.ClassName}):");
            foreach (var t in props.Tags)
            {
                string v = t.Type switch
                {
                    Unreal.Formats.Core.PropertyType.Float => props.GetFloat(t.Name, 0, t.ArrayIndex).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Unreal.Formats.Core.PropertyType.Int => props.GetInt(t.Name, 0, t.ArrayIndex).ToString(),
                    Unreal.Formats.Core.PropertyType.Byte => props.GetByte(t.Name, 0, t.ArrayIndex).ToString(),
                    Unreal.Formats.Core.PropertyType.Bool => t.BoolValue.ToString(),
                    Unreal.Formats.Core.PropertyType.Object => Unreal.Formats.Levels.LevelMap.RefPathOf(p, props.GetObject(t.Name, t.ArrayIndex)),
                    Unreal.Formats.Core.PropertyType.Str => props.GetString(t.Name, null, t.ArrayIndex),
                    Unreal.Formats.Core.PropertyType.Name => props.GetName(t.Name, null, t.ArrayIndex),
                    _ => "(" + t.Type + " " + t.StructName + " " + t.Size + " bytes: " + BitConverter.ToString(p.Data, t.ValueOffset, Math.Min(t.Size, 24)) + ")",
                };
                _o.WriteLine($"   {t.Name}[{t.ArrayIndex}] = {v}");
            }
        }
    }

    [SkippableFact]
    public void ProbeZones()
    {
        Skip.If(Environment.GetEnvironmentVariable("HP_PROBE") == null, "manual probe");
        var game = TestData.RequireHP3();
        var pkg = game.Packages.Get("HP3_Adv1Express");
        var map = Unreal.Formats.Levels.LevelMap.Load(pkg);
        foreach (var a in map.Actors.Where(a => a.ClassName.Contains("Zone") || a.ClassName.Contains("Volume") && a.Properties != null && (a.Properties.Has("bDistanceFog") || a.Properties.Has("DistanceFogColor"))))
        {
            var props = a.Properties;
            if (props == null) continue;
            var sb = new System.Text.StringBuilder();
            foreach (var t in props.Tags)
                if (t.Name.Contains("Fog") || t.Name.Contains("Ambient") || t.Name.Contains("Location") || t.Name.Contains("Tag") || t.Name.Contains("Sky"))
                    sb.Append($" {t.Name}[{t.ArrayIndex}]={(t.Type == Unreal.Formats.Core.PropertyType.Float ? props.GetFloat(t.Name, 0, t.ArrayIndex).ToString(System.Globalization.CultureInfo.InvariantCulture) : t.Type == Unreal.Formats.Core.PropertyType.Byte ? props.GetByte(t.Name, 0, t.ArrayIndex).ToString() : t.Type == Unreal.Formats.Core.PropertyType.Bool ? t.BoolValue.ToString() : BitConverter.ToString(pkg.Data, t.ValueOffset, Math.Min(t.Size, 16)))}");
            _o.WriteLine($"{a.ClassName} {a.Name}:{sb}");
        }
    }
}
