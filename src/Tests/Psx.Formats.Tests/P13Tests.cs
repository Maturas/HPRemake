using Psx.Formats.Audio;
using Psx.Formats.Strat;
using Psx.Formats.Wad;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>P1.3: PS1 sound (SPU voice walk, loop points, decoded levels) and HP2 text codes.</summary>
public class P13Tests
{
    readonly ITestOutputHelper _out;
    public P13Tests(ITestOutputHelper o) => _out = o;

    static byte[] Block(byte shiftFilter, byte flags, byte fill)
    {
        var b = new byte[16];
        b[0] = shiftFilter; b[1] = flags;
        for (int i = 2; i < 16; i++) b[i] = fill;
        return b;
    }

    /// <summary>The voice walk stops at the end block and repeats from the last loop-start block.</summary>
    [Fact]
    public void VoiceDecodeStopsAtTheEndBlockAndRepeatsFromLoopStart()
    {
        var d = Block(0x0C, 0, 0x11).Concat(Block(0x0C, 4, 0x22)).Concat(Block(0x0C, 2, 0x33)).Concat(Block(0x0C, 3, 0x44))
            .Concat(Block(0x0C, 0, 0x55)).ToArray();
        var pcm = SpuAdpcm.DecodeVoice(d, 0, d.Length, out bool loops, out int loopStart);
        Assert.True(loops);
        Assert.Equal(28, loopStart);
        Assert.Equal(4 * 28, pcm.Length);   // the fifth block (after the end) is not played

        var reader = new SpuVoiceReader(pcm, loops, loopStart);
        var buf = new float[pcm.Length + 10];
        reader.Read(buf);
        for (int i = 0; i < 10; i++) Assert.Equal(pcm[loopStart + i] / 32768f, buf[pcm.Length + i]);

        // one-shot: end without repeat -> silence after the end
        var once = Block(0x0C, 0, 0x11).Concat(Block(0x0C, 1, 0x22)).ToArray();
        var p2 = SpuAdpcm.DecodeVoice(once, 0, once.Length, out bool l2, out _);
        Assert.False(l2);
        var r2 = new SpuVoiceReader(p2, l2, 0);
        var b2 = new float[p2.Length + 5];
        r2.Read(b2);
        Assert.True(r2.Finished);
        Assert.Equal(0f, b2[p2.Length + 4]);
    }

    /// <summary>Reserved shift values 13..15 decode like shift 9 (not as silence).</summary>
    [Fact]
    public void ReservedShiftDecodesLikeNine()
    {
        var a = SpuAdpcm.DecodeVoice(Block(0x0D, 1, 0x77), 0, 16, out _, out _);
        var b = SpuAdpcm.DecodeVoice(Block(0x09, 1, 0x77), 0, 16, out _, out _);
        Assert.Equal(b, a);
        Assert.NotEqual(0, a[0]);
    }

    /// <summary>
    /// Sound census over every level WAD: decodes every resident (A/B), bank and stream sample as the voice plays it,
    /// counts looping samples and those whose repeat point is not the start, and checks the decoded level (peak) is
    /// audible for nearly all of them. Prints the totals per game.
    /// </summary>
    [SkippableTheory]
    [InlineData(PsxGame.HP1)]
    [InlineData(PsxGame.HP2)]
    public void SoundCensus(PsxGame g)
    {
        var (_, dat) = PsxData.Require(g);
        int total = 0, looping = 0, loopInside = 0, silent = 0, wads = 0;
        double seconds = 0;
        foreach (var name in dat.LevelWads())
        {
            var w = new WadFile(name, dat.Read(name));
            if (!w.Has("XSPS")) continue;
            wads++;
            var vm = new StratVm(StratGame.For(g));
            vm.Sound.Load(w);
            var s = w.Sounds;
            var refs = new List<PsxSoundRef>();
            for (int i = 0; i < s.A.Count; i++) refs.Add(new PsxSoundRef { Kind = 1, Index = i });
            for (int i = 0; i < s.B.Count; i++) refs.Add(new PsxSoundRef { Kind = 2, Index = i });
            foreach (var bk in s.Banks) for (int i = 0; i < bk.Records.Count; i++) refs.Add(new PsxSoundRef { Kind = 3, Bank = bk.Bit, Index = i });
            for (int i = 0; i < s.Streams.Count; i++) refs.Add(new PsxSoundRef { Kind = 4, Index = i });
            foreach (var r in refs)
            {
                var pcm = vm.Sound.Pcm(r, out int rate, out bool loops, out int loopStart);
                if (pcm.Length == 0) continue;
                total++;
                if (rate > 0) seconds += pcm.Length / (double)rate;
                if (loops) looping++;
                if (loops && loopStart > 0) loopInside++;
                int peak = 0;
                foreach (var v in pcm) peak = Math.Max(peak, Math.Abs((int)v));
                if (peak < 64) silent++;
            }
        }
        _out.WriteLine($"{g}: {wads} WADs, {total} samples ({seconds / 60:F1} min), {looping} looping, {loopInside} repeat inside the sample, {silent} near-silent (peak < 64)");
        Assert.True(total > 1000);
        Assert.True(silent * 20 < total, "more than 5% of the samples decode near-silent");
    }

    /// <summary>
    /// The portal visibility (!0x555C8 / !0x1A7A4): in portal levels the walk starts in the camera strat's zone, reaches
    /// more zones through portals and draws a subset of the chunks; the chunks under the camera strat are drawn; a level
    /// without TROP is not affected.
    /// </summary>
    [SkippableTheory]
    [InlineData(PsxGame.HP1, "T1L1M001.WAD", 120, "walk")]      // castle hub: the walk crosses portals
    [InlineData(PsxGame.HP1, "T1L1M005.WAD", 120, "walk")]
    [InlineData(PsxGame.HP1, "T1L3M004.WAD", 120, "zone")]      // no portals: the camera strat's zone only
    [InlineData(PsxGame.HP2, "T1L4M001.WAD", 120, "zone")]
    [InlineData(PsxGame.HP2, "T1L1M009.WAD", 120, "grid")]      // camera pitched: the zone-grid fallback (one room)
    // p1next: with the collision pass (!0x35FA8) the camera strat no longer drifts out of the rooms (was "bypass")
    [InlineData(PsxGame.HP2, "T1L1M001.WAD", 120, "zone")]
    public void PortalVisibility(PsxGame g, string wad, int frames, string expect)
    {
        var vm = P12LevelRuns.Boot(g, wad, out var w);
        if (g == PsxGame.HP2) GameOps.EnterLevel(vm, wad[1] - '0', wad[3] - '0', int.Parse(wad.Substring(5, 3)));
        P12LevelRuns.RunFrames(vm, frames, 1000);
        var pt = new PsxPortals(vm);
        pt.Load(w, w.Level);
        Skip.IfNot(pt.Active, wad + " has no portals");
        PsxPad.CameraView(vm, out int ex, out int ey, out int ez, out int pitch, out int yaw);
        _out.WriteLine($"eye {ex},{ey},{ez} pitch {pitch} yaw {yaw}, camera strat {vm.Ram.S32(vm.ObjB + 0x34)},{vm.Ram.S32(vm.ObjB + 0x3C)}");
        pt.Trace = s => _out.WriteLine("  " + s);
        pt.Update(ex, ey, ez, pitch, yaw, vm.Ram.S32(StratVm.ProjH));
        pt.Trace = null;
        uint pl = vm.ObjA;
        if (pl != 0)
        {
            int plx = vm.Ram.S32(pl + 0x34), plz = vm.Ram.S32(pl + 0x3C);
            uint hdr = vm.Ram.U32(0x80078AE0), tbl = vm.Ram.U32(hdr + 0x48);
            int gw = vm.Ram.S32(hdr + 0x10);
            int pc = (plz >> 12) * gw + (plx >> 12);
            int cc = (vm.Ram.S32(vm.ObjB + 0x3C) >> 12) * gw + (vm.Ram.S32(vm.ObjB + 0x34) >> 12);
            _out.WriteLine($"grid {gw}x{vm.Ram.S32(hdr + 0x14)} cells {vm.Ram.U32(hdr + 12)}; player cell {pc} id {pt.ZoneIdAt(plx, plz)} zoneIdx {vm.Ram.S32(tbl + (uint)(pc * 4))} visible {pt.ObjectVisible(plx, plz)} stamped {pt.CellStamped[pc]}; camera strat cell {cc} id {pt.CameraZoneId} zoneIdx {vm.Ram.S32(tbl + (uint)(cc * 4))}");
        }
        int total = 0, seen = 0, zones = 0;
        foreach (int dy in new[] { 0, 1024, 2048, 3072 })
        {
            pt.Update(ex, ey, ez, pitch, yaw + dy & 0xFFF, vm.Ram.S32(StratVm.ProjH));
            int vis = pt.ChunkVisible.Count(b => b);
            _out.WriteLine($"{wad} yaw+{dy}: portals {pt.UsedPortals} bypassed {pt.Bypassed}, zones visited {pt.VisitedZones.Count} [{string.Join(",", pt.VisitedZones.Take(12))}], chunks {vis}/{pt.ChunkVisible.Length}, camera zone id {pt.CameraZoneId}");
            total += pt.ChunkVisible.Length; seen += vis; zones = Math.Max(zones, pt.VisitedZones.Count);
            Assert.Equal(expect == "bypass", pt.Bypassed);
            if (expect == "grid") Assert.False(pt.UsedPortals);
            if (expect == "walk" || expect == "zone") Assert.True(pt.UsedPortals);
        }
        if (expect == "bypass") { Assert.Equal(total, seen); return; }
        if (expect == "grid") return;
        pt.Update(ex, ey, ez, pitch, yaw, vm.Ram.S32(StratVm.ProjH));
        if (pl != 0) Assert.True(pt.ObjectVisible(vm.Ram.S32(pl + 0x34), vm.Ram.S32(pl + 0x3C)), "the player is culled");
        Assert.InRange(seen, 1, total - 1);
        if (expect == "walk") Assert.True(zones > 1, "the walk never left the start zone");
        else Assert.Equal(1, zones);
    }

    /// <summary>Diagnostics: world chunks without a drawable model and world faces with out-of-range indices, per level.</summary>
    [SkippableTheory]
    [InlineData(PsxGame.HP1)]
    [InlineData(PsxGame.HP2)]
    public void WorldChunkCensus(PsxGame g)
    {
        var (_, dat) = PsxData.Require(g);
        foreach (var name in dat.LevelWads())
        {
            var w = new WadFile(name, dat.Read(name));
            var x = w.Level;
            var m = x.Map;
            if (m == null || m.NChunks < 10) continue;
            int noModel = 0, badFaces = 0, faces = 0, emptyModel = 0;
            var flagBits = new Dictionary<int, int>();
            for (int ci = 0; ci < m.NChunks; ci++)
            {
                int cr = m.ChunkRec + ci * 24;
                int fl = Bin.U16(x.D, cr + 2) & ~0xC00;
                flagBits[fl] = flagBits.TryGetValue(fl, out int c) ? c + 1 : 1;
                int mi = Bin.S32(x.D, m.ChunkModel + ci * 4);
                if (mi < 0 || mi >= x.WorldModels.Count) { noModel++; continue; }
                var wm = x.WorldModels[mi];
                if (wm.NFaces == 0) emptyModel++;
                for (int i = 0; i < wm.NFaces; i++)
                {
                    int f = wm.Faces + i * 12;
                    faces++;
                    if (Bin.U16(x.D, f) >= wm.NVerts || Bin.U16(x.D, f + 2) >= wm.NVerts || Bin.U16(x.D, f + 4) >= wm.NVerts || Bin.U16(x.D, f + 6) >= wm.NVerts) badFaces++;
                }
            }
            _out.WriteLine($"{name}: chunks {m.NChunks} noModel {noModel} empty {emptyModel} faces {faces} badIdx {badFaces} chunkFlags {string.Join(",", flagBits.OrderByDescending(k => k.Value).Take(6).Select(k => $"{k.Key:X}x{k.Value}"))}");
        }
    }

    /// <summary>
    /// HP2 text: "$nnn" codes are 4 characters (HP2 !0x45A74 / !0x587D4 / !0x4593C). The lower castle hub's title
    /// ("$022Lower Hogwarts Castle") reads 22 and draws from 'L' (P1.2 drew "2Lower...").
    /// </summary>
    [SkippableFact]
    public void Hp2DollarCodesHaveThreeDigits()
    {
        var vm = P12LevelRuns.Boot(PsxGame.HP2, "T1L4M001.WAD", out _);
        int id = -1;
        for (int i = 0; i < vm.Text.TextCount; i++)
        {
            var c = vm.Text.Text(i);
            if (c != null && Psx.Formats.Text.PsxText.Glyphs(c).StartsWith("$022Lower Hogwarts Castle")) { id = i; break; }
        }
        Assert.True(id >= 0, "title text not found");
        uint p = vm.Text.TextPtr(id);
        Assert.Equal(22, vm.Text.DollarNumber(p));
        Assert.Equal('L', (char)vm.Ram.U16(p + vm.Text.DollarSkip));

        // the title as the hub draws it: the first line of glyphs starts with "Lower"
        string first = null;
        for (int f = 0; f < 400 && first == null; f++)
        {
            P12LevelRuns.RunFrames(vm, 1, 1000);
            if (vm.Text.Draws.Count < 10) continue;
            int y = vm.Text.Draws[0].Y;
            first = Psx.Formats.Text.PsxText.Glyphs(vm.Text.Draws.Where(d => d.Y == y).OrderBy(d => d.X).Select(d => (ushort)d.Code).ToArray());
        }
        _out.WriteLine("first drawn line: " + first);

        // a '$' inside HP2 text colours the next word (HP2 !0x1A574) and is not drawn
        var vm2 = P12LevelRuns.Boot(PsxGame.HP2, "T1L5M006.WAD", out _);
        int hit = -1;
        for (int i = 0; i < vm2.Text.TextCount && hit < 0; i++)
        {
            var c = vm2.Text.Text(i);
            if (c != null && Array.IndexOf(c, (ushort)0x24, 1) > 0) hit = i;
        }
        Assert.True(hit >= 0, "no text with an inline '$'");
        vm2.Text.Draws.Clear();
        vm2.Text.Line(vm2.Text.TextPtr(hit) + (vm2.Ram.U16(vm2.Text.TextPtr(hit)) == 0x24 ? vm2.Text.DollarSkip : 0u), 0, 100);
        Assert.DoesNotContain(vm2.Text.Draws, d => d.Code == 0x24);
        Assert.Contains(vm2.Text.Draws, d => d.R == 0x00 && d.G == 0x80 && d.B == 0x80);
        Assert.NotNull(first);
        Assert.StartsWith("Lower", first);
    }
}
