using Psx.Formats.Strat;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

/// <summary>
/// P1.3 (p1spell): the HP2 handlers whose shape differs from HP1's (work\hp2_ps1\opdiff.tsv, "changed") and that change
/// what strats see: 0x203, 0x7D, 0x107 / 0x167 and 0x201. Each op runs on a live strat of a booted level.
/// </summary>
public class P13Hp2OpsTests
{
    readonly ITestOutputHelper _out;
    public P13Hp2OpsTests(ITestOutputHelper o) => _out = o;

    static (StratVm vm, uint s) Level(PsxGame g, string wad)
    {
        var vm = P12LevelRuns.Boot(g, wad, out _);
        for (int f = 0; f < 3; f++) { PsxPad.Apply(vm, 0); vm.Frame(); }
        return (vm, vm.ObjA != 0 ? vm.ObjA : vm.LiveStrats().First());
    }

    static void Run(StratVm vm, uint s, int op, params int[] args)
    {
        foreach (int a in args) vm.Push(s, a);
        vm.Ext[op - 0x45](vm, s);
    }

    [SkippableFact]
    public void Op203ClosesTheStoryPageInBothGames()
    {
        foreach (var (g, wad) in new[] { (PsxGame.HP1, "T1L1M001.WAD"), (PsxGame.HP2, "T1L4M001.WAD") })
        {
            var (vm, s) = Level(g, wad);
            Assert.NotNull(vm.Ext[0x203 - 0x45]);
            uint sp = vm.Ram.U32(s + 4);
            Run(vm, s, 0x203, 0x3000);
            Assert.Equal(sp, vm.Ram.U32(s + 4));   // its argument taken, nothing pushed
        }
    }

    [SkippableFact]
    public void Hp2SetAnimZeroClearsTheAnim()
    {
        var (vm, s) = Level(PsxGame.HP2, "T1L4M001.WAD");
        Assert.NotEqual(0u, vm.Ram.U32(s + 0x138));
        Run(vm, s, 0x7D, 0);
        Assert.Equal(0u, vm.Ram.U32(s + 0x138));
        var (vm1, s1) = Level(PsxGame.HP1, "T1L1M001.WAD");
        uint a = vm1.Ram.U32(s1 + 0x138);
        Run(vm1, s1, 0x7D, 0);
        Assert.Equal(a, vm1.Ram.U32(s1 + 0x138));   // HP1 !0x3BF78 ignores a null anim
    }

    [SkippableFact]
    public void Hp2QuestionDefaultComesFromGlobal240()
    {
        var (vm, s) = Level(PsxGame.HP2, "T1L4M001.WAD");
        vm.SetGlobal(240, 0x1000);
        Run(vm, s, 0x167, 0x1000);
        Assert.Equal(1, vm.Ram.U8(PsxTextSystem.BoxMain + 0x5C8));
        Assert.Equal(0, vm.Global(240));
        vm.Text.Close(PsxTextSystem.BoxMain);
        Run(vm, s, 0x167, 0x1000);
        Assert.Equal(0, vm.Ram.U8(PsxTextSystem.BoxMain + 0x5C8));
    }

    [SkippableFact]
    public void Hp2LevelChangeAlwaysAsksForALevelLoad()
    {
        var (vm, s) = Level(PsxGame.HP2, "T1L4M001.WAD");
        vm.Ram.W8(0x80082421, 1); vm.Ram.W8(0x80082422, 9); vm.Ram.W16(0x80082424, 1);   // previous level T1 L9: HP1 posts 10
        Run(vm, s, 0x201, 181 << 12);
        Assert.Equal(7u, vm.Ram.U32(MiscOps4.ModeRequest));
        Assert.Equal(8, vm.Ram.U8(0x80082422));
        Assert.Equal(1, vm.Ram.U16(0x80082424));
        vm.Ram.W32(MiscOps4.ModeRequest, 0);
        Run(vm, s, 0x201, 1 << 12);   // n == 1: the front end (not a VM mode: no level change; U1: the host's marker)
        Assert.Equal(PsxLevelFlow.FrontEnd, vm.Ram.U32(MiscOps4.ModeRequest));
        Assert.Null(PsxLevelFlow.Pending(vm, out _, out _, out _));
    }
}
