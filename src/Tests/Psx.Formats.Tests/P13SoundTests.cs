using Psx.Formats.Audio;
using Psx.Formats.Strat;
using Psx.Formats.Wad;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>P1.3 (p1next): SPU ADSR envelope and signed channel gains (verified by levels, nothing played).</summary>
public class P13SoundTests
{
    readonly ITestOutputHelper _out;
    public P13SoundTests(ITestOutputHelper o) => _out = o;

    static int TicksTo(SpuAdsr e, SpuAdsr.Phase p, int max = 2_000_000)
    {
        for (int i = 1; i <= max; i++) { e.Tick(); if (e.State == p) return i; }
        return -1;
    }

    [Fact]
    public void StreamEnvelopeAttacksDecaysToSustainAndReleases()
    {
        // the stream words of !0x4995C: attack shift 7, step bits 3 -> +4 << 4 = 64 per tick, linear, decay shift 1 to sustain
        // level (0xF + 1) * 0x800 = 0x8000 -> full, sustain shift 0x1F, release shift 8 linear
        var e = new SpuAdsr(0x1F1F, 0x1FC8);
        int attack = TicksTo(e, SpuAdsr.Phase.Decay);
        _out.WriteLine($"attack {attack} ticks");
        Assert.InRange(attack, 0x7FFF / 64, 0x7FFF / 64 + 2);                // about 11.6 ms at 44.1 kHz
        Assert.Equal(0x7FFF, e.Level);
        e.Tick();
        Assert.Equal(SpuAdsr.Phase.Sustain, e.State);                       // sustain level is full: no decay
        for (int i = 0; i < 1000; i++) e.Tick();
        Assert.True(e.Level > 0x7000);
        e.KeyOff();
        int release = TicksTo(e, SpuAdsr.Phase.Off);
        _out.WriteLine($"release {release} ticks");
        Assert.InRange(release, 1, 0x8000 / 8 + 2);                          // linear -8 << 3 = 64 per tick at shift 8
    }

    [Fact]
    public void ExponentialDecayStopsAtTheSustainLevel()
    {
        // attack shift 0 (fastest), decay shift 4 exponential, sustain level 3 -> 0x2000, sustain flat (shift 0x1F)
        var e = new SpuAdsr((ushort)(0 << 10 | 4 << 4 | 3), 0x1F00);
        Assert.True(TicksTo(e, SpuAdsr.Phase.Decay) < 1000);
        Assert.True(TicksTo(e, SpuAdsr.Phase.Sustain) > 0);
        Assert.InRange(e.Level, 0x2000 - 0x200, 0x2000);
    }

    [Fact]
    public void BehindTheListenerKeepsTheInvertedSide()
    {
        // !0x4D0EC quadrant 1 (behind, right): the left volume is negated -> a phase-inverted left channel
        PsxSound.Pan(0, 0x500, 100, 200, out int l, out int r);
        Assert.True(l < 0);
        var (gl, gr) = PsxSound.ChannelGains(0x7F, l, r, surround: true);
        Assert.True(gl < 0 && gr >= 0);
        Assert.Equal(1f, System.Math.Abs(gl), 3);
        // P1.3 round 6: the default sound mode (1, stereo) plays both sides positive (!0x48A78)
        var (sl, sr) = PsxSound.ChannelGains(0x7F, l, r);
        Assert.True(sl > 0 && sr >= 0);
        Assert.Equal(1f, sl, 3);
        var (fl, fr) = PsxSound.ChannelGains(0x7F, 0x7F, 0x7F);
        Assert.Equal(1f, fl, 3); Assert.Equal(1f, fr, 3);
    }

    /// <summary>P1.3 (p1next): the low-detail distance of !0x42B78 and how many world models carry a low-detail model
    /// (+0x62) in a few maps; the eye !0x78994 is written by the camera view.</summary>
    [SkippableTheory]
    [InlineData(PsxGame.HP1, "T1L1M001.WAD")]
    [InlineData(PsxGame.HP1, "T1L2M001.WAD")]
    [InlineData(PsxGame.HP1, "T1L3M001.WAD")]
    [InlineData(PsxGame.HP2, "T1L4M001.WAD")]
    public void LowDetailDistanceAndModels(PsxGame g, string wad)
    {
        var vm = P12LevelRuns.Boot(g, wad, out var w);
        uint env = vm.Ram.U32(LevelReloc.EnvironmentRecord);
        int lowModels = 0;
        foreach (var wm in w.Level.WorldModels) if (vm.Ram.S16(vm.AddrOfWadOffset(wm.Header) + 0x62) != 0) lowModels++;
        for (int f = 0; f < 30; f++) { PsxPad.CameraView(vm, out _, out _, out _, out _, out _); PsxPad.Apply(vm, 0); vm.Frame(); }
        PsxPad.CameraView(vm, out int ex, out int ey, out int ez, out _, out _);
        _out.WriteLine($"{wad}: env {(env == 0 ? "none" : $"+0x50 {vm.Ram.S32(env + 0x50)}")} lod² {vm.Ram.U32(LevelReloc.LodDistSq)} (√ {Math.Sqrt(vm.Ram.U32(LevelReloc.LodDistSq)):F0}), world models with a low-detail model {lowModels}/{w.Level.WorldModels.Count}");
        Assert.Equal(ex, vm.Ram.S32(0x80078994));
        Assert.Equal(ez, vm.Ram.S32(0x8007899C));
        if (env != 0) Assert.NotEqual(0u, vm.Ram.U32(LevelReloc.LodDistSq));
    }

    /// <summary>Every bank sample record of the HP1 hub carries ADSR words the envelope accepts (attack reaches full).</summary>
    [SkippableFact]
    public void Hp1HubSampleEnvelopes()
    {
        var (_, dat) = PsxData.Require(PsxGame.HP1);
        var w = new WadFile("T1L1M001.WAD", dat.Read("T1L1M001.WAD"));
        int n = 0, full = 0;
        var seen = new HashSet<(ushort, ushort)>();
        foreach (var rec in w.Sounds.A.Concat(w.Sounds.B))
        {
            n++;
            seen.Add((rec.Adsr1, rec.Adsr2));
            var e = new SpuAdsr(rec.Adsr1, rec.Adsr2);
            if (TicksTo(e, SpuAdsr.Phase.Decay, 44100 * 10) > 0) full++;
        }
        _out.WriteLine($"{n} samples, {seen.Count} distinct ADSR pairs: {string.Join(" ", seen.Take(12).Select(p => $"{p.Item1:X4}/{p.Item2:X4}"))}; attack completes in 10 s for {full}");
        Assert.True(n > 10);
        Assert.True(full * 10 >= n * 9);
    }

    /// <summary>
    /// FB1119 P5 (music lagged and stretched): a stream whose record kind has bit 0 is stereo (!0x4B56C: voices =
    /// (kind &amp; 1) + 1), its channels interleaved in 0x400-byte chunks. Shown by the data: in every such HP1 stream the
    /// last two chunks each end on an ADPCM end flag (or both loop), one per channel; a mono walk stopped at the first
    /// (the left channel's) end and played the alternating chunks at half speed. Decoded, T1L1M005 stream 3 is 4736
    /// blocks per channel (6.0 s at 22050 Hz), not 9408 blocks (12 s). Levels only, nothing played.
    /// </summary>
    [SkippableFact]
    public void Hp1StereoStreamsHoldTwoInterleavedChannels()
    {
        var (_, dat) = PsxData.Require(PsxGame.HP1);
        int stereo = 0, paired = 0;
        foreach (var name in dat.LevelWads())
        {
            var w = new WadFile(name, dat.Read(name));
            if (w.Sounds == null) continue;
            foreach (var st in w.Sounds.Streams)
            {
                if ((st.Kind & 1) == 0 || st.Size < 0x800) continue;
                stereo++;
                int off = w.StreamOffset + w.Sounds.StreamBase + st.Offset, chunks = st.Size / 0x400;
                byte last = w.Data[off + chunks * 0x400 - 16 + 1], prev = w.Data[off + (chunks - 1) * 0x400 - 16 + 1];
                // kind 5 (bit 2 set too: the looping streams, every block "repeat" 2) have no end flag: even chunk count only
                bool ends = (last & 1) != 0 && (prev & 1) != 0, loops = (st.Kind & 4) != 0 && (last & 2) != 0 && (prev & 2) != 0;
                if (chunks % 2 == 0 && (ends || loops)) paired++;
            }
        }
        _out.WriteLine($"HP1 stereo streams {stereo}, both channels ending in the last two chunks {paired}");
        Assert.True(stereo > 100);
        Assert.True(paired * 10 >= stereo * 9);

        var vm = P12LevelRuns.Boot(PsxGame.HP1, "T1L1M005.WAD", out _);
        var r = new PsxSoundRef { Kind = 4, Index = 3 };
        Assert.Equal(2, vm.Sound.Channels(r));
        var pcm = vm.Sound.Pcm(r, out int rate, out _, out _);
        Assert.Equal(22050, rate);
        Assert.Equal(2 * 4736 * 28, pcm.Length);
        Assert.Equal(1, vm.Sound.Channels(new PsxSoundRef { Kind = 4, Index = 5 }));   // kind 6: mono
    }

    /// <summary>
    /// P1.3 round 6 (FB1119 P4): Harry's footsteps in the HP1 dungeon hub (bank A sample 0) are started by a play op
    /// with a negative script volume, which the native shifts unsigned and the driver clamps to 0x80 (!0x4BB2C). The
    /// VM's starts must carry that clamp (before it the voice volume was about 0xFE000: a gain of some 8000).
    /// </summary>
    [SkippableFact]
    public void FootstepVolumeIsTheDriversMaximum()
    {
        var vm = P13PlayTests.NewGame(PsxGame.HP1, "T1L3M001.WAD");
        for (int f = 1; f <= 300; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, 0, 0x80, f > 40 ? 0 : 0x80);   // stick forward: Harry walks
            vm.Frame();
        }
        var steps = vm.Sound.Log.Where(e => e.r.Kind == 1 && e.r.Index == 0).ToList();
        _out.WriteLine($"footstep starts {steps.Count}, volumes {string.Join(",", steps.Select(e => e.vol).Distinct())}");
        Assert.True(steps.Count >= 5);
        Assert.All(steps, e => Assert.InRange(e.vol, 0, 0x80));
        Assert.Contains(steps, e => e.vol == 0x80);
        Assert.All(vm.Sound.Log, e => Assert.InRange(e.vol, 0, 0x80));
    }
}
