using System.Text;
using Unreal.Formats.Audio;
using Unreal.Formats.Audio.Mpeg;
using Unreal.Formats.Core;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

public class AudioTests
{
    readonly ITestOutputHelper _out;
    public AudioTests(ITestOutputHelper output) { _out = output; }

    static IEnumerable<(string file, Package pkg)> PackagesWith(GameData game, string className)
    {
        foreach (var f in game.Packages.AllPackageFiles.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            var p = Package.Load(f);
            if (p.Exports.Any(e => e.ClassName == className && e.SerialSize > 0)) yield return (f, p);
        }
    }

    /// <summary>docs/analysis/HP1.md §3 + work/hp1/sounds_census.txt: 5034 Sound exports, 4860 'mp2' + 174 'WAV'.</summary>
    [SkippableFact]
    public void HP1_all_sounds_parse_with_census_numbers()
    {
        var game = TestData.RequireHP1();
        int total = 0, mp2 = 0, wav = 0, smpl = 0, looping = 0, trailing1 = 0, k3IsLen = 0, k5InRange = 0, stereoMatches = 0;
        int mpeg2Mono22 = 0, mpeg1Mono44 = 0, mpeg2Stereo22 = 0, v69 = 0;
        foreach (var (_, pkg) in PackagesWith(game, "Sound"))
            foreach (var e in pkg.ExportsOfClass("Sound").Where(e => e.SerialSize > 0))
            {
                var s = Sound.Read(pkg, e);
                total++;
                if (s.IsLooping) looping++;
                if (pkg.Version == 69) { v69++; Assert.Empty(s.Trailer); }
                else Assert.Equal(7, s.Trailer.Length);
                if (s.Codec == SoundCodec.MpegLayer2)
                {
                    mp2++;
                    Assert.Equal("mp2", s.Format, ignoreCase: true);
                    if (s.Mpeg.Trailing == 1 && s.Package.Data[s.PayloadOffset + s.Mpeg.End] == 0) trailing1++;
                    var h = s.Mpeg.First;
                    if (h.Version == MpegVersion.Mpeg2 && h.SampleRate == 22050 && s.Channels == 1 && h.Kbps == 64) mpeg2Mono22++;
                    if (h.Version == MpegVersion.Mpeg1 && h.SampleRate == 44100 && s.Channels == 1) mpeg1Mono44++;
                    if (h.Version == MpegVersion.Mpeg2 && h.SampleRate == 22050 && s.Channels == 2 && h.Kbps == 96) mpeg2Stereo22++;
                    if (s.StoredLength == s.PayloadLength) k3IsLen++;
                    long pcm = (long)s.Mpeg.SamplesPerChannel * s.Channels * 2;
                    if (s.StoredUncompressedLength is int k5 && pcm - k5 >= 0 && pcm - k5 < 3 * 1152 * 2 * s.Channels) k5InRange++;
                    if (s.StoredStereo == (s.Channels == 2 ? 1 : 0)) stereoMatches++;
                }
                else
                {
                    Assert.Equal(SoundCodec.RiffWave, s.Codec);
                    Assert.Equal("WAV", s.Format, ignoreCase: true);
                    Assert.True(s.Wave.IsPcm);
                    wav++;
                    if (s.Wave.Loops.Count > 0) smpl++;
                    if (s.Trailer.Length == 7)
                    {
                        Assert.Equal(s.Wave.DataOffset - s.PayloadOffset, s.StoredStartPos); // k2 = data offset (44)
                        Assert.Equal(s.Wave.DataLength, s.StoredLength);                  // k3 = data length
                        Assert.Equal(s.Wave.Channels == 2 ? 1 : 0, s.StoredStereo);
                    }
                }
            }
        Assert.Equal(5034, total);
        Assert.Equal(4860, mp2);
        Assert.Equal(174, wav);
        Assert.Equal(26, v69);
        Assert.Equal(27, smpl);
        Assert.Equal(4860, trailing1);         // every stream = whole frames + 1 trailing 0x00
        Assert.Equal(4681, mpeg2Mono22);
        Assert.Equal(102, mpeg1Mono44);
        Assert.Equal(56, mpeg2Stereo22);
        Assert.Equal(4858, k3IsLen);           // 2 x s_menu_enter have an all-zero trailer
        Assert.Equal(4858, k5InRange);
        Assert.Equal(4860, stereoMatches);     // k6 = stereo (s_menu_enter: 0 and mono)
        Assert.Equal(167 + 14, looping);       // 167 trailer k0 = 1 (v76) + 14 v69 WAVs with smpl (SetupVarsForVersion70)
    }

    [SkippableFact]
    public void HP1_loose_wavs_decode()
    {
        var game = TestData.RequireHP1();
        string snd = Path.Combine(game.Root, "Sounds");
        var files = Directory.GetFiles(snd, "*.wav").Concat(Directory.GetFiles(Path.Combine(snd, "wavs"), "*.wav")).ToList();
        Assert.Equal(4, files.Count);
        foreach (var f in files)
        {
            var data = File.ReadAllBytes(f);
            var w = WaveFile.Parse(data);
            var pcm = w.Decode(data);
            Assert.True(pcm.Frames > 1000);
            Assert.Equal(w.DataLength / w.BlockAlign, pcm.Frames);
        }
    }

    /// <summary>
    /// The decoder against the ffmpeg oracle (work\hp1\sounds_pcm, test oracle only): a deterministic sample of
    /// ≥ 100 sounds covering every format variant must have exactly the same sample count (no delay offset) and
    /// differ by at most 1 LSB.
    /// </summary>
    [SkippableFact]
    public void HP1_mp2_decode_matches_reference_pcm()
    {
        var game = TestData.RequireHP1();
        string oracle = TestData.Work(Path.Combine("hp1", "sounds_pcm"));
        Skip.IfNot(Directory.Exists(oracle), "work\\hp1\\sounds_pcm oracle not present");
        var files = game.Packages.AllPackageFiles;
        var byVariant = new Dictionary<string, List<(Sound s, string refPath)>>();
        foreach (var (file, pkg) in PackagesWith(game, "Sound"))
        {
            var exports = pkg.ExportsOfClass("Sound").Where(e => e.SerialSize > 0).ToList();
            var names = AudioNames.UniqueNames(exports.Select(e => AudioNames.SafeName(e.Path)));
            string dir = Path.Combine(oracle, AudioNames.PackageDirName(file, files));
            for (int i = 0; i < exports.Count; i++)
            {
                var s = Sound.Read(pkg, exports[i]);
                if (s.Codec != SoundCodec.MpegLayer2) continue;
                string key = $"{s.Mpeg.First.Version} {s.SampleRate} Hz {s.Channels} ch {string.Join("/", s.Mpeg.Bitrates)} kbps";
                if (!byVariant.TryGetValue(key, out var list)) byVariant[key] = list = new List<(Sound, string)>();
                list.Add((s, Path.Combine(dir, names[i] + ".wav")));
            }
        }
        Assert.Equal(7, byVariant.Count);
        int compared = 0;
        double worstSnr = double.MaxValue;
        foreach (var kv in byVariant.OrderBy(k => k.Key))
        {
            // Up to 30 per variant, evenly spread (the dominant variant gets 30 of 4681); 111 sounds in total.
            var list = kv.Value;
            int step = (list.Count + 29) / 30;
            int maxDiff = 0;
            double variantWorst = double.MaxValue;
            for (int i = 0; i < list.Count; i += step)
            {
                var (s, refPath) = list[i];
                var pcm = s.Decode();
                var refData = File.ReadAllBytes(refPath);
                var w = WaveFile.Parse(refData);
                var reference = w.Decode(refData);
                Assert.Equal(reference.Channels, pcm.Channels);
                Assert.Equal(reference.SampleRate, pcm.SampleRate);
                Assert.Equal(reference.Frames, pcm.Frames);
                Assert.Equal(s.Mpeg.Frames * 1152, pcm.Frames);
                double sig = 0, err = 0;
                for (int k = 0; k < pcm.Samples.Length; k++)
                {
                    int d = pcm.Samples[k] - reference.Samples[k];
                    maxDiff = Math.Max(maxDiff, Math.Abs(d));
                    sig += (double)reference.Samples[k] * reference.Samples[k];
                    err += (double)d * d;
                }
                double snr = err == 0 ? 999 : 10 * Math.Log10(sig / err);
                variantWorst = Math.Min(variantWorst, snr);
                compared++;
            }
            worstSnr = Math.Min(worstSnr, variantWorst);
            _out.WriteLine($"{kv.Key}: {list.Count} sounds, compared {(list.Count + step - 1) / step}, max |diff| {maxDiff} LSB, worst SNR {variantWorst:F1} dB");
            Assert.True(maxDiff <= 1, $"{kv.Key}: max diff {maxDiff}");
        }
        Assert.True(compared >= 100, $"only {compared} compared");
        // Quiet footstep sounds (RMS ~150 LSB) bound the SNR at ~50 dB with 1-LSB rounding differences.
        Assert.True(worstSnr > 45, $"worst SNR {worstSnr:F1}");
    }

    /// <summary>94 Music exports (HP1.md §3), trailer = [payload length, 0, stereo, PCM bytes], decode vs oracle.</summary>
    [SkippableFact]
    public void HP1_music_parses_and_decodes()
    {
        var game = TestData.RequireHP1();
        string oracle = TestData.Work(Path.Combine("hp1", "music_pcm"));
        var all = new List<(string file, Music m)>();
        foreach (var (file, pkg) in PackagesWith(game, "Music"))
            foreach (var e in pkg.ExportsOfClass("Music").Where(e => e.SerialSize > 0))
                all.Add((file, Music.Read(pkg, e)));
        Assert.Equal(94, all.Count);
        Assert.Equal(2, all.Count(x => x.m.Package.Name == "Engine"));
        foreach (var (_, m) in all)
        {
            Assert.Equal(SoundCodec.MpegLayer2, m.Codec);
            Assert.Equal(4, m.Trailer.Length);
            Assert.Equal(m.PayloadLength, m.StoredLength);
            Assert.Equal(0, m.StoredStartPos);
            Assert.Equal(m.Channels == 2 ? 1 : 0, m.StoredStereo);
            Assert.Equal(1, m.Mpeg.Trailing);
            long pcm = (long)m.Mpeg.SamplesPerChannel * m.Channels * 2;
            Assert.InRange(pcm - m.StoredUncompressedLength!.Value, 0, 3 * 1152 * 2 * m.Channels - 1);
        }
        Assert.Equal(84, all.Count(x => x.m.SampleRate == 22050 && x.m.Channels == 2 && x.m.Mpeg.Bitrates.Max == 96));
        Assert.Equal(4, all.Count(x => x.m.SampleRate == 44100));
        Assert.Equal(2, all.Count(x => x.m.Channels == 1));

        Skip.IfNot(Directory.Exists(oracle), "work\\hp1\\music_pcm oracle not present");
        // The shortest track of each variant against the oracle.
        foreach (var g in all.GroupBy(x => $"{x.m.SampleRate}/{x.m.Channels}/{x.m.Mpeg.Bitrates.Max}"))
        {
            var (file, m) = g.OrderBy(x => x.m.PayloadLength).First();
            var pcm = m.Decode();
            var refData = File.ReadAllBytes(Path.Combine(oracle, AudioNames.MusicName(file, m.Name, m.Path) + ".wav"));
            var reference = WaveFile.Parse(refData).Decode(refData);
            Assert.Equal(reference.Frames, pcm.Frames);
            int maxDiff = 0;
            for (int k = 0; k < pcm.Samples.Length; k++) maxDiff = Math.Max(maxDiff, Math.Abs(pcm.Samples[k] - reference.Samples[k]));
            _out.WriteLine($"{g.Key}: {m.Path} {pcm.Frames} frames, max |diff| {maxDiff}");
            Assert.True(maxDiff <= 1, $"{m.Path}: max diff {maxDiff}");
        }
    }

    /// <summary>
    /// Stored duration (what AActor.GetSoundDuration returns) vs decoded length: the stored PCM length is
    /// 240..3043 frames shorter than frames*1152 (most often 481 = 480 + 1); it never exceeds the decoded clip.
    /// </summary>
    [SkippableFact]
    public void HP1_stored_duration_is_within_three_frames_of_decoded_length()
    {
        var game = TestData.RequireHP1();
        var pkg = game.Packages.Get("HPSounds");
        int checkedCount = 0, zero = 0;
        foreach (var e in pkg.ExportsOfClass("Sound"))
        {
            var s = Sound.Read(pkg, e);
            if (s.Codec != SoundCodec.MpegLayer2) continue;
            double decoded = s.Mpeg.Seconds;
            if (s.StoredDuration == 0) { zero++; Assert.Contains("s_menu_enter", s.Path); continue; }
            Assert.InRange(decoded - s.StoredDuration, 0.0, 3 * 1152.0 / s.SampleRate);
            checkedCount++;
        }
        Assert.Equal(1, zero);
        Assert.True(checkedCount > 700);
        // A WAV: duration = data bytes / byte rate (FSoundData::GetPeriod).
        var wav = pkg.ExportsOfClass("Sound").Select(e => Sound.Read(pkg, e)).First(s => s.Codec == SoundCodec.RiffWave);
        Assert.Equal(wav.Decode().Duration, wav.StoredDuration, 6);
    }

    [SkippableFact]
    public void HP1_wav_smpl_loop_points_and_looping_mp2()
    {
        var game = TestData.RequireHP1();
        var amb = game.Packages.Get("Ambient");
        var kit = Sound.Read(amb, amb.FindExport("s_kit_loop", "Sound"));
        Assert.True(kit.IsLooping); // v69: from the smpl chunk (SetupVarsForVersion70)
        var pcm = kit.Decode();
        Assert.Equal(98945, pcm.Frames);
        Assert.Equal(0, pcm.LoopStart);
        Assert.Equal(98945, pcm.LoopEnd); // smpl end 98944 is inclusive
        var hum = Sound.Read(game.Packages.Get("Magic_sfx"), game.Packages.Get("Magic_sfx").FindExport("Spells.s_wand_wavehum", "Sound"));
        Assert.True(hum.IsLooping); // v76: trailer k0
        var hp = hum.Decode();
        Assert.Equal(10, hp.LoopStart);
        Assert.Equal(18370, hp.LoopEnd);
        // An mp2 marked looping (trailer k0 = 1): whole clip is the loop region.
        var hub = game.Packages.Get("Hub1_sfx");
        var torch = Sound.Read(hub, hub.FindExport("torch_big1", "Sound"));
        Assert.True(torch.IsLooping);
        var tp = torch.Decode();
        Assert.Equal(0, tp.LoopStart);
        Assert.Equal(tp.Frames, tp.LoopEnd);
    }

    /// <summary>
    /// Joint stereo (intensity from subband 4, MPEG-1 44.1 kHz 64 kbit/s, ISO 11172-3 Table B.2c), which no HP1
    /// asset uses: 6 frames encoded by libtwolame, reference = ffmpeg's decode, every 53rd sample.
    /// </summary>
    [Fact]
    public void Layer2_joint_stereo_vector_matches_reference()
    {
        var data = Convert.FromBase64String(JointStereoClip);
        var info = MpegStreamInfo.Scan(data, 0, data.Length);
        Assert.Equal(6, info.Frames);
        Assert.Equal(MpegChannelMode.JointStereo, info.First.Mode);
        Assert.Equal(0, info.First.ModeExtension);
        var pcm = Layer2Decoder.Decode(data, 0, data.Length);
        Assert.Equal(2, pcm.Channels);
        Assert.Equal(6912, pcm.Frames);
        for (int i = 0; i < JointStereoReference.Length; i++)
            Assert.InRange(pcm.Samples[i * 53] - JointStereoReference[i], -1, 1);
        // Bit-exact determinism (platform-independent arithmetic): FNV-1a of the output.
        Assert.Equal(Fnv(pcm.Samples), Fnv(Layer2Decoder.Decode(data, 0, data.Length).Samples));
    }

    [Fact]
    public void Wav_writer_roundtrip_with_loop()
    {
        var samples = new short[] { 0, 1, -1, 32767, -32768, 1234, -4321, 7, 8, 9 };
        var pcm = new PcmAudio(22050, 2, samples) { LoopStart = 1, LoopEnd = 4 };
        var bytes = WaveFile.ToBytes(pcm);
        var w = WaveFile.Parse(bytes);
        Assert.Equal(new[] { "fmt ", "data", "smpl" }, w.Chunks);
        var back = w.Decode(bytes);
        Assert.Equal(samples, back.Samples);
        Assert.Equal(22050, back.SampleRate);
        Assert.Equal(1, back.LoopStart);
        Assert.Equal(4, back.LoopEnd);
        Assert.Equal(5, back.Frames);
        Assert.Equal(new[] { 0f, 1 / 32768f }, back.ToFloat().Take(2));
    }

    /// <summary>HP2 (v79) KnowWonder Sound layout + EA-XA, bit-exact against tools/hp2/sounds.py output.</summary>
    [SkippableFact]
    public void HP2_ea_xa_matches_reference_decoder()
    {
        var game = TestData.RequireHP2();
        string oracle = TestData.Work(Path.Combine("hp2", "sounds", "HPSounds.u"));
        var pkg = game.Packages.Get("HPSounds");
        Assert.NotNull(pkg);
        var sounds = pkg.ExportsOfClass("Sound").Select(e => Sound.Read(pkg, e)).ToList();
        Assert.Equal(1114, sounds.Count);
        var xa = sounds.Where(s => s.Codec == SoundCodec.EaXa).ToList();
        Assert.True(xa.Count > 500);
        Assert.All(sounds, s => Assert.True(s.Codec == SoundCodec.EaXa || s.Codec == SoundCodec.RiffWave, s.Path));
        Skip.IfNot(Directory.Exists(oracle), "work\\hp2\\sounds oracle not present");
        int compared = 0;
        for (int i = 0; i < xa.Count; i += Math.Max(1, xa.Count / 40))
        {
            var s = xa[i];
            var pcm = s.Decode();
            Assert.Equal(s.Hp2Samples, pcm.Frames);
            Assert.Equal(s.Hp2Duration, pcm.Duration, 3);
            string refPath = Path.Combine(oracle, Path.Combine(s.Path.Split('.').Select(AudioNames.SafeName).ToArray())) + ".wav";
            var refData = File.ReadAllBytes(refPath);
            var reference = WaveFile.Parse(refData).Decode(refData);
            Assert.Equal(reference.Samples, pcm.Samples);
            compared++;
        }
        Assert.True(compared >= 40);
    }

    static ulong Fnv(short[] s)
    {
        ulong h = 1469598103934665603UL;
        foreach (var v in s) { h ^= (ushort)v; h *= 1099511628211UL; }
        return h;
    }

    const string JointStereoClip =
            "//1AQEVEbbSZqquqKjTUEVV2XHW3noG4XoIZEeSuW9vRzB9nUvUHFSyD+u5xw8QfDNU6G2aSOmibnYFVYzVB648NGWOByQ2pESLn" +
            "pEIcotk5t82kiy3jkuk1RNxLu3tDLuknVJOWYObLmr2zS7C7yq/Vtm2llhxxVEIlK6IyrsW6UrCTNmLMtT3R4tiro4rRqzKqzkHX" +
            "UVu1o2a1raijiEEzVS6HZhbMY566wpYLqeucFyCZgmIkQ7SRr+xSBKsicV9TzbZTTGqIui45lC2bwP/9QEBFNHG2Uqrq6qo41BBR" +
            "VRlxp116J+CGJIEiwt28OwLQzawMgrGoeGmKJKpTWsjsy7zFB6oVBcZfXnKtNYkTJKHNERGo2zi6Jv7pXOt1SXpi5VoesaU9YDwm" +
            "HMMzSxLqEY2b7VnbXKphdC8zVF0uhboT1bQizEk1m41VZkmQZNX1mXZi5SdqUuubrouBK6oj4levqBetowHba6o1C5A3C4mK2NxS" +
            "041VSpKkjuQNWaNt2nUtJYtVjhowD+IT5QVxFvriU5F1SSOKM1ks4AD//UBARFSNJJq6CqorNROOQUXTWZWaccedehdggglijbG5" +
            "RVJcVVc/IULk5MI21TGWqa4O3lu1ATPu8rQyRG6j2QWjm63tJs+90Jbl6acmO+Fm7kMLr4fCE1vce4YthFg91Lu+hHH8/O0JUAKl" +
            "tRZtWltySmewhYhmebJQpYN1Rfvql6ZOSWWdWaha2dU8AB1jYUCNTquszTSMNizsWiR7wcEBVc1dyomVJSIZgNHz1Ilkh2l1k9EF" +
            "RkQgWHPjdaq3mhzZantRURCBM6GrhNOM//1AQFVEbSaJ5PJvq0DS0FEFUUlVF2nWnGHXXYHoXXn4I7NlJcy4ywxcLUiRb2BVxFvb" +
            "Ben1nopgU/5K0TYfK/WZY+Y6QpBTTYD3hkaZbIYVq9a2sR/P5KENI1kqLAueoLebNVsDBxJS1li9mY490krSg+DjaVkB7R3hTGuJ" +
            "blrLaFDmmGVrokJJdth2S6oQkDQyOy9ZoZnitSmmNHP40oac3oq+WPNswVnPrfU+U6PAtopbl0pu0diNI1SRKKrSHfF9GjxDwQwh" +
            "DpK+1NzgAP/9QEBFVXEkkaYbpqo4xJA9hZNZVlx5px5x96GCG5lx1dHjBb2JEQ/Svn1iyNCrYbMpskn65h+4fTvR1Y7xbh1NF2l6" +
            "mOvNEtKZs9Je1e2m4VpCE4UKS9Nti0fOcmZ0raDmiRHS5nEYy29B41UjS7BZ4Ig3uZu1nMrZXnrStOizPTuBVdicLvc4NeCtpoV6" +
            "uk9NdLzYgVuTZU8qxEV7Y+sMTQBofMRWcYOqyIK3ruN++cOfmbNTbru6Vr9vP4qmYqrBS9EpD66UHczKfTriQA///UBAVVRxpImq" +
            "mrqqOMNPVWVZccdhcgeghjHMC8OXE8M9nZmoifXPp2vHNX5smUrMbb2pEeGvdQbAzGFLcy2babmuPDFVikm2smRmPEnk95uLspy9" +
            "RvbA6GpNMRWaX3LtrSqzlWdPMZbwelHSIu7sBJsLWlapVaPHhJ4SNuzpHcY1UxlR7zmqLFDguKih0lYSGyepZ40PYQWKDqiN4lwI" +
            "ckhmlZLyi+liIoZNTSfIYXgRJ0QHdI4SDCIVlxCJdXLRuOSsK+FjjAQoyfF1QiAA" +
        "";

    static readonly int[] JointStereoReference =
    {
            0, 0, -2, -1, -24, -49, -71, -278, 137, -1291, 360, 976, 2212, 959, 1558, 621, 107, -1333, -1991, -933,
            -622, -432, -369, 1502, -1940, 1903, 1632, 826, -1076, -1302, 1105, -3440, 1167, -688, 2279, 1575, -255, 2398, -3551, 1096,
            -1980, -1039, 1000, -1880, 3694, -2377, 594, 2661, 12, 2936, -844, 1004, -1278, -3473, -269, -2920, 550, -429, 1278, 1514,
            -1073, 4076, -772, 44, 269, -2101, 771, -1763, 1038, 243, -484, 2082, -1676, 1181, -218, -1826, 544, -2041, 677, -666,
            574, 496, -1104, 2865, -1106, 1125, -618, -920, 892, -377, 2279, -651, -68, -2140, -2066, 180, 283, 2688, 1078, 1022,
            -10, -1132, -168, -1708, -40, 323, -1002, 450, -574, 2457, 823, 1626, 796, -1936, 348, -3268, 502, -1893, -52, 1731,
            -1996, 1908, -85, 846, 249, 224, 3113, 306, 1926, -1504, -2439, -1310, -1427, 1624, -296, 1204, 119, -1930, 1655, -537,
            1983, -1456, -364, 461, -2809, 1348, 352, 3879, 10, -147, 196, -685, 557, -2621, 1069, -3778, -1814, 1423, -1811, 4352,
            1488, 1322, 1329, -3322, 2597, -3730, -167, 62, -3937, 3980, -1721, 2890, 521, -333, 2405, -2900, 108, -1865, -297, -176,
            -268, 1028, 381, 534, -344, 56, -1181, 39, -105, 1100, 446, -1157, -405, -1192, 190, 1588, 109, 1235, 339, 1744,
            -981, -1838, -492, -4457, 1114, -1383, 499, 2839, -1120, 4318, -1466, 1752, 861, -1823, -431, -3276, -112, -1120, 3702, 1731,
            1110, 770, -2024, 393, -2807, 541, -2027, -979, 806, -934, 3405, 303, 2476, 1242, -2067, 133, -3457, 1376, -276, -1531,
            144, -3132, 1470, -1896, 2060, 1207, 733, 4077, -2558, 2025, -2914, -189, 1337, -4212, 2680, -3508, 1801, 1220, -1885, 2938,
            -902,
    };
}
