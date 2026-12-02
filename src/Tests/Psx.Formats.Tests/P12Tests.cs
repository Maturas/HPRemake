using Psx.Formats.Disc;
using Psx.Formats.Strat;
using Psx.Formats.Wad;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>P1.2: worklists and level runs over every HP1 (and HP2) PS1 level.</summary>
public class P12Tests
{
    readonly ITestOutputHelper _out;
    public P12Tests(ITestOutputHelper o) => _out = o;

    [Theory]
    [InlineData(4096, 0, 0, 0, 0f, 0f, 0f, 1f)]
    [InlineData(1000, 2000, 3000, 4000, -0.365148f, -0.547723f, -0.730297f, 0.182574f)]
    public void SegmentPoseDecodesTheScalarFirstKeyAndConjugatesIt(short w, short x, short y, short z,
        float qx, float qy, float qz, float qw)
    {
        var vm = new StratVm(StratGame.For(PsxGame.HP1));
        const uint anim = 0x80100000, keys = anim + 0x30, key = keys + 4;
        vm.Ram.W32(anim + 0x20, 1);
        vm.Ram.W32(anim + 0x24, keys);
        vm.Ram.W32(keys, key);
        vm.Ram.W16(key, w);
        vm.Ram.W16(key + 2, x);
        vm.Ram.W16(key + 4, y);
        vm.Ram.W16(key + 6, z);

        Assert.True(AnimSampler.SegmentPose(vm, anim, 0, 0, out var a, out var b, out var c, out var d, out _, out _, out _));
        Assert.Equal(qx, a, 5);
        Assert.Equal(qy, b, 5);
        Assert.Equal(qz, c, 5);
        Assert.Equal(qw, d, 5);
    }

    /// <summary>
    /// Static worklist: every opcode in every strat block of every level WAD that has no handler in the VM.
    /// Prints, per WAD, the unported ops; asserts nothing (the P1.2 doc records the result).
    /// </summary>
    [SkippableTheory]
    [InlineData(PsxGame.HP1)]
    [InlineData(PsxGame.HP2)]
    public void StaticWorklist(PsxGame g)
    {
        var (disc, dat) = PsxData.Require(g);
        var vm = new StratVm(StratGame.For(g), disc.ReadFile(disc.Find("/EURO1.GAM")));
        var total = new Dictionary<int, int>();
        foreach (var name in dat.LevelWads())
        {
            var w = new WadFile(name, dat.Read(name));
            var x = w.Level;
            var missing = new SortedSet<int>();
            foreach (var (off, words) in x.Strats)
            {
                var ins = StratDisassembler.Sweep(x.D, off, off + words * 4, new[] { off }, StratGame.For(g).OpCount);
                foreach (var i in ins.Values)
                {
                    if (i.Bad) continue;
                    bool has = i.Op < Opcodes.ExtFirst ? vm.Base[i.Op] != null : vm.Ext[i.Op - Opcodes.ExtFirst] != null;
                    if (!has) missing.Add(i.Op);
                }
            }
            foreach (var m in missing) total[m] = total.GetValueOrDefault(m) + 1;
            _out.WriteLine($"{name} {x.LevelId}: {missing.Count} unported: " + string.Join(" ", missing.Select(o => o.ToString("X3"))));
        }
        _out.WriteLine("by WAD count: " + string.Join(" ", total.OrderByDescending(k => k.Value).Select(k => $"{k.Key:X3}:{k.Value}")));
    }
}

public class P12LevelRuns
{
    readonly ITestOutputHelper _out;
    public P12LevelRuns(ITestOutputHelper o) => _out = o;

    internal static StratVm Boot(PsxGame g, string wad, out WadFile w)
    {
        var (disc, dat) = PsxData.Require(g);
        var vm = new StratVm(StratGame.For(g), disc.ReadFile(disc.Find("/EURO1.GAM")));
        w = new WadFile(wad, dat.Read(wad));
        vm.LoadLevel(w.Level);
        vm.LoadLevelExtras(w, dat.Read("ENGLISH.BIN"));
        int t = wad[1] - '0', l = wad[3] - '0', m = int.Parse(wad.Substring(5, 3));
        if (g == PsxGame.HP1) GameOps.EnterLevel(vm, t, l, m);
        vm.SpawnMapActors();
        return vm;
    }

    [SkippableTheory]
    [InlineData(PsxGame.HP1, "T1L1M003.WAD", "T1L1M001.WAD", 120)]
    [InlineData(PsxGame.HP2, "T1L1M002.WAD", "T1L4M001.WAD", 128)]
    public void OutdoorBackdropUsesTheSelectedEnvironmentModel(PsxGame game, string outdoor, string indoor, int faces)
    {
        var (_, archive) = PsxData.Require(game);
        var vm = new StratVm(StratGame.For(game));
        var wad = new WadFile(outdoor, archive.Read(outdoor));
        vm.LoadLevel(wad.Level);
        uint environment = vm.Ram.U32(LevelReloc.EnvironmentRecord);
        Assert.NotEqual(0u, environment);
        int model = wad.Level.Models.FindIndex(m => vm.AddrOfWadOffset(m.Header) == vm.Ram.U32(environment + 0x24));
        Assert.True(model >= 0);
        Assert.Equal(faces, PsxMesh.BuildBackdrop(wad.Level, model, wad.Textures).FaceCount);
        Assert.Equal(125 << 12, vm.Ram.S32(LevelReloc.BackdropRed));
        Assert.Equal(125 << 12, vm.Ram.S32(LevelReloc.BackdropGreen));
        Assert.Equal(125 << 12, vm.Ram.S32(LevelReloc.BackdropBlue));

        vm.LoadLevel(new WadFile(indoor, archive.Read(indoor)).Level);
        environment = vm.Ram.U32(LevelReloc.EnvironmentRecord);
        Assert.True(environment == 0 || vm.Ram.U32(environment + 0x24) == 0);
    }

    /// <summary>Level text, font and the UI table land in VM RAM (castle hub).</summary>
    [SkippableFact]
    public void Hp1TextAndFontLoad()
    {
        var vm = Boot(PsxGame.HP1, "T1L1M001.WAD", out var w);
        Assert.True(vm.Text.TextCount > 10);
        int nonEmpty = 0;
        for (int i = 0; i < vm.Text.TextCount; i++) if (vm.Text.Text(i)?.Length > 0) nonEmpty++;
        Assert.True(nonEmpty > 10);
        Assert.InRange(vm.Text.Width('A'), 3, 30);
        Assert.NotEqual(0u, vm.Text.UiPtr(0));
        var f = w["FINU"];
        var font = new Psx.Formats.Text.PsxFont(w.Data, f.Offset, f.Size);
        Assert.True(font.Glyphs.ContainsKey('A'));
        _out.WriteLine($"{vm.Text.TextCount} texts, font height {font.Height}, {font.Count} glyphs, first texts: " +
            string.Join(" | ", Enumerable.Range(0, 6).Select(i => Psx.Formats.Text.PsxText.Glyphs(vm.Text.Text(i) ?? Array.Empty<ushort>()))));
    }

    internal static (int boxes, int textFrames) RunFrames(StratVm vm, int frames, int upFrom = 100)
    {
        int boxes = 0, glyphFrames = 0;
        bool wasOpen = false;
        for (int f = 0; f < frames; f++)
        {
            PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
            vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
            PsxPad.Apply(vm, f >= upFrom ? PadBit.Up : 0);
            vm.Frame();
            bool open = vm.Ram.U8(PsxTextSystem.BoxMain) != 0 || vm.Ram.U8(PsxTextSystem.BoxAlt) != 0;
            if (open && !wasOpen) boxes++;
            wasOpen = open;
            if (vm.Text.Draws.Count > 0) glyphFrames++;
        }
        return (boxes, glyphFrames);
    }

    /// <summary>
    /// HP2 PS1 on the VM (Hp2Layout): the lower castle hub (T1L4M001) and the Storyteller room run 400 frames with no
    /// unported op; the HarryPotter strat registers as the player in the hub.
    /// </summary>
    [SkippableTheory]
    [InlineData("T1L4M001.WAD", true)]
    [InlineData("T1L1M007.WAD", false)]
    public void Hp2LevelsRun(string wad, bool hasPlayer)
    {
        var vm = Boot(PsxGame.HP2, wad, out var w);
        var (boxes, frames) = RunFrames(vm, 400);
        uint p = vm.ObjA;
        _out.WriteLine($"{wad}: {vm.LiveStrats().Count()} live, unported [{string.Join(" ", vm.Missing.Select(k => $"{k.Key:X3}:{k.Value}"))}] where {string.Join("; ", vm.MissingWhere.Select(k => $"{k.Key:X3} {k.Value}"))}, " +
            $"vars [{string.Join(" ", vm.MissingVars.Keys.Select(k => k.ToString("X")))}], sounds {vm.Sound.Log.Count}, boxes {boxes}, texts {vm.Text.TextCount}, " +
            $"player {(p == 0 ? "none" : $"actor {vm.ActorOf(p)} at {vm.Ram.S32(p + 0x34)},{vm.Ram.S32(p + 0x38)},{vm.Ram.S32(p + 0x3C)}")}, request {PsxLevelFlow.Pending(vm, out _, out _, out _) ?? "-"}");
        Assert.Empty(vm.Missing);
        if (hasPlayer) Assert.NotEqual(0u, p);
    }

    /// <summary>Diagnostics: the voices the Storyteller room starts in its first 50 frames.</summary>
    [SkippableFact]
    public void Hp1StorytellerVoices()
    {
        var vm = Boot(PsxGame.HP1, "T1L1M007.WAD", out var w);
        RunFrames(vm, 50, 1000);
        var s = w.Sounds;
        _out.WriteLine($"streams {s.Streams.Count}, A {s.A.Count}, B {s.B.Count}, banks {s.Banks.Count}");
        int li = 0;
        foreach (var (tick, r, vol, pitch) in vm.Sound.Log.Take(6))
        {
            var (actor, pc) = vm.Sound.Starters[li++];
            _out.WriteLine($"  started by actor {actor} at 0x{pc:X}: " + string.Join(" ; ", StratDisassembler.Sweep(w.Data, pc - 48, pc + 8, new[] { pc - 48 }, StratGame.HP1.OpCount, true).OrderBy(k => k.Key).Select(k => $"{k.Key:X}:{k.Value.Text}")));
            var (off, size, rate) = vm.Sound.Locate(r);
            string extra = r.Kind == 4 ? $" kind {s.Streams[r.Index].Kind}" : "";
            _out.WriteLine($"t{tick} {r} vol {vol} pitch {pitch} size {size} rate {rate} = {(rate > 0 ? size / 16 * 28.0 / rate : 0):F2}s{extra}");
        }
    }

    /// <summary>
    /// New game (T1L1M007, !0x25F70): follow level changes (op 0x201 -> <see cref="PsxLevelFlow"/>) with a scripted pad
    /// (Cross tapped twice a second to page dialogue, Up held in between) for up to 8 levels / 2500 frames each.
    /// Prints the chain and the dialogue texts seen.
    /// </summary>
    [SkippableFact]
    public void Hp1StoryChainFromNewGame()
    {
        var (_, dat) = PsxData.Require(PsxGame.HP1);
        string wad = "T1L1M007.WAD";
        byte[] carry = null;
        var chain = new List<string> { wad };
        for (int hop = 0; hop < 8; hop++)
        {
            var (disc, _) = PsxData.Require(PsxGame.HP1);
            var vm = new StratVm(StratGame.HP1, disc.ReadFile(disc.Find("/EURO1.GAM")));
            var w = new WadFile(wad, dat.Read(wad));
            vm.LoadLevel(w.Level);
            vm.LoadLevelExtras(w, dat.Read("ENGLISH.BIN"));
            PsxLevelFlow.Restore(vm, carry);
            GameOps.EnterLevel(vm, wad[1] - '0', wad[3] - '0', int.Parse(wad.Substring(5, 3)));
            vm.SpawnMapActors();
            string next = null;
            var seen = new List<string>();
            uint lastBox = 0;
            int f;
            for (f = 0; f < 2500 && next == null; f++)
            {
                PsxPad.CameraView(vm, out _, out _, out _, out _, out _);
                vm.Ram.W32(0x80078E14, vm.Ram.U32(0x80078E10));
                uint pad = f % 12 < 2 ? PadBit.Cross : f > 200 ? PadBit.Up : 0;
                PsxPad.Apply(vm, pad);
                vm.Frame();
                uint open = vm.Ram.U8(PsxTextSystem.BoxMain) != 0 ? vm.Ram.U32(PsxTextSystem.BoxMain + 0x5CC) ^ vm.Ram.U16(PsxTextSystem.BoxMain + 4) : 0;
                if (open != 0 && open != lastBox)
                    seen.Add(Psx.Formats.Text.PsxText.Glyphs(vm.Text.Codes(PsxTextSystem.BoxMain + 4)));
                lastBox = open;
                next = PsxLevelFlow.Pending(vm, out _, out _, out _);
            }
            _out.WriteLine($"{wad}: {f} frames, sounds {vm.Sound.Log.Count}, unported [{string.Join(" ", vm.Missing.Keys.Select(k => k.ToString("X3")))}], next {next ?? "-"}; texts: {string.Join(" / ", seen.Take(6))}");
            if (next == null) break;
            carry = PsxLevelFlow.Carry(vm);
            wad = next;
            chain.Add(wad);
            if (!dat.LevelWads().Contains(wad)) { _out.WriteLine("  (not on disc)"); break; }
        }
        _out.WriteLine("chain: " + string.Join(" -> ", chain));
    }

    /// <summary>
    /// Every HP1 level: 400 frames (16 s) with Up held from frame 100. Reports halts, unported ops, sounds started,
    /// dialogue boxes shown and the level-change request; asserts no strat halts on an unported op.
    /// </summary>
    [SkippableFact]
    public void Hp1AllLevelsRun()
    {
        var (_, dat) = PsxData.Require(PsxGame.HP1);
        int bad = 0;
        foreach (var name in dat.LevelWads())
        {
            if (name.StartsWith("T0") || name.Contains("I0")) continue;
            var vm = Boot(PsxGame.HP1, name, out var w);
            if (vm.Level.Map == null) continue;
            var (boxes, glyphFrames) = RunFrames(vm, 400);
            uint req = vm.Ram.U32(MiscOps4.ModeRequest);
            int halted = vm.Strats.Count(s => (vm.Flags(s) & StratField.FHalted) != 0 && vm.LiveStrats().Contains(s) == false && vm.Ram.U32(s + 0xC) != 0);
            if (vm.Missing.Count > 0) bad++;
            _out.WriteLine($"{name}: {vm.LiveStrats().Count()} live, unported [{string.Join(" ", vm.Missing.Keys.Select(k => k.ToString("X3")))}], " +
                $"sounds {vm.Sound.Log.Count} (streams {vm.Sound.Log.Count(l => l.r.Kind == 4)}), boxes {boxes}, text frames {glyphFrames}, mode req {req}, player {(vm.ObjA != 0 ? vm.ActorOf(vm.ObjA).ToString() : "-")}");
        }
        Assert.Equal(0, bad);
    }
}
