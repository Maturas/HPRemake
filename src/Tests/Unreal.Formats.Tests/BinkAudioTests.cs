using System.Globalization;
using Unreal.Formats.Audio;
using Unreal.Formats.Core;
using Xunit.Abstractions;

namespace Unreal.Formats.Tests;

/// <summary>
/// H3.6: own Bink audio decoder (Audio/BinkAudio.cs) on HP3's sound packages. No audio is ever played: the checks are
/// bit consumption, sample counts, lengths against the game's own data, levels, cross-fade coherence and spectra.
/// docs/milestones/H3.6.md.
/// </summary>
public class BinkAudioTests
{
    readonly ITestOutputHelper _out;
    public BinkAudioTests(ITestOutputHelper output) { _out = output; }

    static readonly string[] SoundPackages = { "soundeffects", "alldialog", "execdemo" };

    static List<Sound> Hp3Sounds(GameData game, string package)
    {
        var pkg = game.Packages.Get(package);
        Assert.NotNull(pkg);
        return pkg.ExportsOfClass("Sound").Where(e => e.SerialSize > 0).Select(e => Sound.Read(pkg, e)).ToList();
    }

    static ulong Fnv(short[] s)
    {
        ulong h = 1469598103934665603UL;
        foreach (var v in s) { h ^= (ushort)v; h *= 1099511628211UL; }
        return h;
    }

    // ---------------------------------------------------------------- synthetic (no game data)

    [Fact]
    public void Dct_matches_the_direct_sum()
    {
        var rng = new Random(7);
        foreach (int bits in new[] { 9, 10, 11 })
        {
            int n = 1 << bits;
            var a = Enumerable.Range(0, n).Select(_ => rng.NextDouble() * 2 - 1).ToArray();
            var b = (double[])a.Clone();
            new BinkAudioDecoder.Dct3(bits).Transform(a);
            BinkAudioDecoder.Dct3.Naive(b);
            for (int i = 0; i < n; i++) Assert.True(Math.Abs(a[i] - b[i]) < 1e-9, $"N={n} i={i}: {a[i]} vs {b[i]}");
        }
    }

    /// <summary>LSB-first bit writer (the Bink audio bit order).</summary>
    sealed class BitWriter
    {
        readonly List<byte> _b = new();
        int _bit;
        public void Put(uint v, int n)
        {
            for (int i = 0; i < n; i++, _bit++)
            {
                if ((_bit & 7) == 0) _b.Add(0);
                if (((v >> i) & 1) != 0) _b[^1] |= (byte)(1 << (_bit & 7));
            }
        }
        public void Align32() { while ((_bit & 31) != 0) Put(0, 1); }
        public byte[] Bytes => _b.ToArray();
    }

    /// <summary>
    /// A hand-encoded block (format as described in BinkAudio.cs): DC float 3200, quantiser 10 in band 5,
    /// coefficient 50 = −300 in a 9-bit run. Expected samples: round((3200 − 300·10^(10·0.0664)·cos(π·50(n+½)/1024)) ·
    /// 2/√1024). Checks the bit order, float, band/quantiser mapping, run coding and the transform's scale and type.
    /// </summary>
    [Fact]
    public void Hand_encoded_block_decodes_to_the_expected_cosine()
    {
        const int n = 1024, frames = n - n / 16;
        var w = new BitWriter();
        w.Put(0, 2);                               // DCT: 2 bits skipped
        w.Put(23 | (3200u << 5), 29);             // c0 = 3200 · 2^0, sign 0
        w.Put(0, 29);                              // c1 = 0
        for (int b = 0; b < 23; b++) w.Put(b == 5 ? 10u : 0u, 8);
        for (int pos = 2; pos < n; pos += 8)
        {
            w.Put(0, 1);                           // run of 8
            if (pos != 50) { w.Put(0, 4); continue; }
            w.Put(9, 4);                           // width 9
            w.Put(300, 9); w.Put(1, 1);            // coefficient 50 = -300
            for (int i = 1; i < 8; i++) w.Put(0, 9);
        }
        w.Align32();
        var body = w.Bytes;
        var packet = new byte[4 + body.Length];
        BitConverter.GetBytes(frames * 2).CopyTo(packet, 0);
        body.CopyTo(packet, 4);

        var dec = new BinkAudioDecoder(22050, 1, true);
        Assert.Equal(23, dec.BandCount);
        var outp = new List<short>();
        Assert.Equal(frames * 2, dec.DecodePacket(packet, 0, packet.Length, outp));
        Assert.Equal(frames, outp.Count);
        Assert.Equal(0, dec.Overruns);
        Assert.Equal(0, dec.UnreadBytes);
        float q = (float)Math.Pow(10.0, 10 * (double)0.0664f);
        for (int i = 0; i < frames; i++)
        {
            double y = (3200 - 300.0 * q * Math.Cos(Math.PI * 50 * (i + 0.5) / n)) * (2.0 / 32.0);
            Assert.True(Math.Abs(outp[i] - y) <= 0.5 + 1e-6, $"sample {i}: {outp[i]} vs {y:F3}");
        }
    }

    [Fact]
    public void Cross_fade_is_linear_over_the_overlap_with_unsigned_division()
    {
        // Two blocks: DC +3200 then DC −3200 (y = ±200): the overlap of the second ramps from +200 to −200.
        const int n = 1024, ov = n / 16, frames = n - ov;
        byte[] Block(bool negative)
        {
            var w = new BitWriter();
            w.Put(0, 2);
            w.Put(23 | (3200u << 5) | (negative ? 1u << 28 : 0), 29);
            w.Put(0, 29);
            for (int b = 0; b < 23; b++) w.Put(0, 8);
            for (int pos = 2; pos < n; pos += 8) { w.Put(0, 1); w.Put(0, 4); }
            w.Align32();
            return w.Bytes;
        }
        var a = Block(false); var b = Block(true);
        var packet = new byte[4 + a.Length + b.Length];
        BitConverter.GetBytes(2 * frames * 2).CopyTo(packet, 0);
        a.CopyTo(packet, 4); b.CopyTo(packet, 4 + a.Length);
        var dec = new BinkAudioDecoder(22050, 1, true);
        var outp = new List<short>();
        dec.DecodePacket(packet, 0, packet.Length, outp);
        Assert.Equal(2 * frames, outp.Count);
        Assert.All(outp.Take(frames), s => Assert.Equal(200, s));
        for (int i = 0; i < ov; i++)
            Assert.Equal((short)((uint)(200 * (ov - i) + -200 * i) / (uint)ov), outp[frames + i]);
        Assert.Equal(200, outp[frames]);
        Assert.Equal(-194, outp[frames + ov - 1]); // (200·1 − 200·63) / 64 = −193.75: the unsigned division floors
        Assert.All(outp.Skip(frames + ov), s => Assert.Equal(-200, s));
    }

    // ---------------------------------------------------------------- HP3 data

    /// <summary>The binkw32.dll the game ships holds the tables BinkAudio.cs uses (file offsets in the BINKDATA section).</summary>
    [SkippableFact]
    public void Tables_match_the_games_binkw32()
    {
        TestData.RequireHP3();
        var d = File.ReadAllBytes(Path.Combine(TestData.HP3Root, "system", "binkw32.dll"));
        Assert.Equal(new byte[] { 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 14, 15, 16, 32, 64 }, d.Skip(0x44C40).Take(16).ToArray());
        var hz = Enumerable.Range(0, 25).Select(i => BitConverter.ToInt32(d, 0x44C50 + 4 * i)).ToArray();
        Assert.Equal(new[] { 0, 100, 200, 300, 400, 510, 630, 770, 920, 1080, 1270, 1480, 1720, 2000, 2320, 2700, 3150,
            3700, 4400, 5300, 6400, 7700, 9500, 12000, 15500 }, hz);
        for (int x = 0; x < 32; x++)
            Assert.Equal(x < 24 ? Math.Pow(2, x - 23) : 0.0, BitConverter.ToDouble(d, 0x44CB8 + 8 * x));
    }

    /// <summary>
    /// All 3,797 HP3 sounds: 3,722 Bink (every one decodes) + 75 WAV. For every packet the blocks end exactly at the
    /// packet's last byte (no overrun, nothing unread) — the strongest check that the bitstream is parsed right; the
    /// decoded length equals the frames' declared byte counts (= Bink frames / fps); no NaN; the cross-fade halves
    /// agree (energy ratio of their difference ≪ 1); clipping is rare.
    /// </summary>
    [SkippableFact]
    public void All_hp3_bink_sounds_decode_exactly_to_their_packets()
    {
        var game = TestData.RequireHP3();
        int total = 0, binkN = 0, wav = 0, stereo = 0, rate44 = 0;
        double diff = 0, energy = 0;
        long clipped = 0, samples = 0, overruns = 0, unread = 0;
        foreach (var p in SoundPackages)
            foreach (var s in Hp3Sounds(game, p))
            {
                total++;
                if (s.Codec == SoundCodec.RiffWave) { wav++; continue; }
                Assert.Equal(SoundCodec.Bink, s.Codec);
                binkN++;
                Assert.Equal('i', s.Bink.Revision);
                Assert.Single(s.Bink.Tracks);
                Assert.True(s.Bink.Tracks[0].Dct && s.Bink.Tracks[0].Bits16, s.Path);
                if (s.Channels == 2) stereo++;
                if (s.SampleRate == 44100) rate44++;
                var pcm = BinkAudioDecoder.Decode(s.Bink, 0, out var dec);
                Assert.Equal(s.Bink.Seconds, pcm.Duration, 6);
                diff += dec.OverlapDiffEnergy; energy += dec.OverlapEnergy;
                clipped += dec.Clipped; samples += pcm.Samples.Length;
                overruns += dec.Overruns; unread += dec.UnreadBytes;
            }
        double ratio = diff / energy;
        _out.WriteLine($"sounds {total} (+6 WAV in AmbientCreatures/Decorations), Bink {binkN} (stereo {stereo}, 44.1 kHz {rate44}), WAV {wav}; " +
                       $"overlap mismatch ratio {ratio:F4}, clipped {clipped} of {samples} samples, overruns {overruns}, unread bytes {unread}");
        Assert.Equal(3722, binkN);
        Assert.Equal(3722 + 69, total);
        Assert.Equal(65, stereo);
        Assert.Equal(20, rate44);
        Assert.Equal(0, overruns);
        Assert.Equal(0, unread);
        Assert.True(ratio < 0.1, $"cross-fade halves disagree: {ratio}");
        Assert.True(clipped < samples / 2000, $"clipping {clipped} of {samples}");
    }

    /// <summary>
    /// Lengths against the game's own data: the USound+0x70 target (USound::Decompress pads / cuts to it) is always
    /// shorter than the Bink frames, and for the dialogue it agrees with ScriptTimes.int (the line lengths the
    /// cut scenes use) to a millisecond for all but a handful of lines.
    /// </summary>
    [SkippableFact]
    public void Lengths_match_the_usound_target_and_scripttimes()
    {
        var game = TestData.RequireHP3();
        var st = new IniFile(Path.Combine(TestData.HP3Root, "system", "ScriptTimes.int"));
        int targets = 0, lines = 0, within1ms = 0;
        foreach (var p in new[] { "soundeffects", "alldialog" })
            foreach (var s in Hp3Sounds(game, p).Where(s => s.Codec == SoundCodec.Bink))
            {
                if (p == "alldialog") Assert.Equal(2, s.Hp3LipSyncKind);
                else Assert.Equal(0, s.Hp3LipSyncKind);
                if (s.Hp3DecodedLength is not int t || t == -1) continue;
                targets++;
                var raw = BinkAudioDecoder.Decode(s.Bink, 0, out _);
                Assert.True(raw.Samples.Length * 2 > t, s.Path);
                var pcm = s.Decode();
                Assert.Equal(t / 2, pcm.Samples.Length);
                Assert.Equal(raw.Samples.Take(t / 2), pcm.Samples);
                Assert.Equal((float)pcm.Duration, (float)s.StoredDuration, 4);
                if (p != "alldialog") continue;
                string v = st.Get("All", s.Name);
                if (v == null) continue;
                lines++;
                if (Math.Abs(float.Parse(v, CultureInfo.InvariantCulture) - s.StoredDuration) <= 0.001) within1ms++;
            }
        _out.WriteLine($"targets {targets}; ScriptTimes lines {lines}, within 1 ms {within1ms}");
        Assert.Equal(3313, targets);
        Assert.True(lines > 2500 && within1ms > lines * 98 / 100, $"{within1ms} of {lines}");
    }

    /// <summary>Decoding is deterministic, and pinned hashes guard against regressions.</summary>
    [SkippableFact]
    public void Decoding_is_deterministic_with_pinned_hashes()
    {
        var game = TestData.RequireHP3();
        var all = Hp3Sounds(game, "alldialog").Concat(Hp3Sounds(game, "soundeffects")).Where(s => s.Codec == SoundCodec.Bink).ToList();
        for (int i = 0; i < all.Count; i += 97)
            Assert.Equal(Fnv(all[i].Decode().Samples), Fnv(all[i].Decode().Samples));
        foreach (var (name, hash) in Pinned)
        {
            var s = all.First(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            var h = Fnv(s.Decode().Samples);
            _out.WriteLine($"(\"{s.Name}\", 0x{h:X16}UL),");
            if (hash != 0) Assert.Equal(hash, h);
        }
    }

    static readonly (string name, ulong hash)[] Pinned =
    {
        ("pc_cra_ADV1Passenger2_0", 0xBAF1401B103AFE4FUL),
        ("pc_dra_ADV1Draco_0", 0x57B2458607327FA2UL),
    };

    /// <summary>
    /// Spectral sanity on 200 dialogue lines (no listening): speech level (RMS −45..−6 dBFS, peak below full scale for
    /// most), most energy below 4 kHz and a spectral centroid in the voice range. A wrong transform, scale or
    /// band mapping would move the energy into the high bands or change the level by large factors.
    /// </summary>
    [SkippableFact]
    public void Dialogue_lines_have_speech_levels_and_spectra()
    {
        var game = TestData.RequireHP3();
        var lines = Hp3Sounds(game, "alldialog").Where(s => s.Codec == SoundCodec.Bink).ToList();
        int checkedN = 0, voiceBand = 0, fullScale = 0;
        var centroids = new List<double>();
        for (int i = 0; i < lines.Count; i += Math.Max(1, lines.Count / 200))
        {
            var pcm = lines[i].Decode();
            var x = pcm.ChannelToFloat(0);
            double rms = Math.Sqrt(x.Select(v => (double)v * v).Average());
            double db = 20 * Math.Log10(rms + 1e-12);
            Assert.True(db > -45 && db < -6, $"{lines[i].Name}: RMS {db:F1} dBFS");
            if (x.Max(Math.Abs) >= 0.999f) fullScale++;
            var (low, centroid) = Spectrum(x, pcm.SampleRate);
            if (low > 0.8) voiceBand++;
            centroids.Add(centroid);
            checkedN++;
        }
        centroids.Sort();
        double med = centroids[centroids.Count / 2];
        _out.WriteLine($"{checkedN} lines: {voiceBand} with >80% energy below 4 kHz, median centroid {med:F0} Hz, {fullScale} touching full scale");
        Assert.True(voiceBand > checkedN * 9 / 10);
        Assert.InRange(med, 300, 2500);
        Assert.True(fullScale < checkedN / 3);
    }

    /// <summary>
    /// soundeffects.test_tone, the developers' own calibration tone, is a reference signal: a steady sine whose
    /// decoded frequency and level must come out right (a wrong transform scale or type would not give a clean
    /// full-scale sine at one frequency).
    /// </summary>
    [SkippableFact]
    public void Test_tone_is_a_clean_full_scale_sine()
    {
        var game = TestData.RequireHP3();
        var s = Hp3Sounds(game, "soundeffects").First(x => x.Name.Equals("test_tone", StringComparison.OrdinalIgnoreCase));
        var pcm = s.Decode();
        var x = pcm.ChannelToFloat(0);
        int a = x.Length / 4, b = x.Length * 3 / 4;   // steady middle half
        int crossings = 0;
        for (int i = a + 1; i < b; i++) if (x[i - 1] < 0 && x[i] >= 0) crossings++;
        double freq = crossings * (double)pcm.SampleRate / (b - a);
        double rms = Math.Sqrt(x.Skip(a).Take(b - a).Select(v => (double)v * v).Average());
        double peak = x.Skip(a).Take(b - a).Max(v => Math.Abs(v));
        // Purity: share of the energy within ±60 Hz of the tone (8192-point Hann spectrum of the middle).
        const int n = 8192;
        var re = new double[n]; var im = new double[n];
        int st = (x.Length - n) / 2;
        for (int i = 0; i < n; i++) re[i] = x[st + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n));
        Fft(re, im);
        double inTone = 0, all = 0, bestE = 0; int best = 0;
        for (int k = 1; k < n / 2; k++)
        {
            double e = re[k] * re[k] + im[k] * im[k];
            all += e;
            if (e > bestE) { bestE = e; best = k; }
        }
        for (int k = 1; k < n / 2; k++)
            if (Math.Abs(k - best) * (double)pcm.SampleRate / n <= 60) inTone += re[k] * re[k] + im[k] * im[k];
        double peakHz = best * (double)pcm.SampleRate / n, purity = inTone / all;
        _out.WriteLine($"test_tone: {pcm.Channels} ch {pcm.SampleRate} Hz {pcm.Duration:F3} s, zero crossings {freq:F1} Hz, spectral peak {peakHz:F1} Hz, " +
                       $"{purity * 100:F2}% of the energy within ±60 Hz, RMS {rms:F4} (full-scale sine 0.7071), peak {peak:F4}");
        Assert.InRange(freq, 990, 1010);
        Assert.InRange(peakHz, 990, 1010);
        Assert.InRange(rms, 0.6, 0.75);
        Assert.InRange(peak, 0.9, 1.0);
        // 98 % (−17 dB rest): the encoded sine overshoots full scale and clips (as in binkw32, which clamps the same way).
        Assert.True(purity > 0.97, $"purity {purity}");
    }

    /// <summary>Energy fraction below 4 kHz and the spectral centroid (Hz) over 512-sample Hann frames.</summary>
    static (double low, double centroid) Spectrum(float[] x, int rate)
    {
        const int n = 512;
        double lowE = 0, allE = 0, wsum = 0;
        var re = new double[n]; var im = new double[n];
        for (int start = 0; start + n <= x.Length; start += n)
        {
            for (int i = 0; i < n; i++) { re[i] = x[start + i] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / n)); im[i] = 0; }
            Fft(re, im);
            for (int k = 1; k < n / 2; k++)
            {
                double e = re[k] * re[k] + im[k] * im[k];
                double f = (double)k * rate / n;
                allE += e; wsum += e * f;
                if (f < 4000) lowE += e;
            }
        }
        return allE > 0 ? (lowE / allE, wsum / allE) : (1, 0);
    }

    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double a = -2 * Math.PI / len;
            for (int i = 0; i < n; i += len)
                for (int k = 0; k < len / 2; k++)
                {
                    double wr = Math.Cos(a * k), wi = Math.Sin(a * k);
                    int u = i + k, v = u + len / 2;
                    double tr = re[v] * wr - im[v] * wi, ti = re[v] * wi + im[v] * wr;
                    re[v] = re[u] - tr; im[v] = im[u] - ti; re[u] += tr; im[u] += ti;
                }
        }
    }
}
