using Psx.Formats.Strat;
using Psx.Formats.Wad;
using Psx.Vm;
using Xunit.Abstractions;

namespace Psx.Formats.Tests;

public class VmTests
{
    readonly ITestOutputHelper _out;
    public VmTests(ITestOutputHelper o) => _out = o;

    static uint W(int op, int arg = 0) => (uint)(arg << 16) | (uint)op;

    /// <summary>Puts words at a scratch code address and spawns one strat on them.</summary>
    static (StratVm vm, uint s, uint code) Prog(params uint[] words)
    {
        var vm = new StratVm(StratGame.HP1);
        uint code = 0x800F0000;
        for (int i = 0; i < words.Length; i++) vm.Ram.W32(code + (uint)(i * 4), words[i]);
        return (vm, vm.Spawn(code), code);
    }

    [Fact]
    public void ArithmeticGlobalsAndYield()
    {
        // g7 = (2 + 3) * 1.5 (20.12); yield via jmp_yield back to the start
        var (vm, s, _) = Prog(
            W(0x44, 0x2000 >> 0), W(0x44, 0x3000), W(0x49), // push_imm 0x2000, 0x3000; add -> 0x5000
            W(0x45), 0x1800, W(0x4B),                         // push_word 1.5; mul -> 0x7800
            W(0x43, 7),                                      // pop_global 7
            W(0x2B, -8));                                     // jmp_yield to start
        vm.TickAll();
        Assert.Equal(0x7800, vm.Global(7));
        Assert.Equal(7, vm.Executed.Values.Sum());
        Assert.Empty(vm.Missing);
        vm.TickAll();
        Assert.Equal(14, vm.Executed.Values.Sum());
    }

    [Fact]
    public void WaitCounterSkipsTicks()
    {
        // wait 3 frames (3.0), then set g1 = 1
        var (vm, s, _) = Prog(W(0x45), 0x3000, W(0x8A), W(0x44, 1), W(0x43, 1), W(0x8D));
        vm.TickAll();                      // runs to wait, counter = 3
        Assert.Equal(3, vm.Ram.S16(s + StratField.Wait));
        for (int i = 0; i < 3; i++) { vm.TickAll(); Assert.Equal(0, vm.Global(1)); }
        vm.TickAll();                      // counter reached 0: resumes
        Assert.Equal(1, vm.Global(1));
        Assert.False(vm.IsLive(s));        // end sets yield + end (flags | 6)
    }

    [Fact]
    public void CallRetJzAndLocals()
    {
        var (vm, s, _) = Prog(
            W(0x44, 5), W(0x41, 0),            // local0 = 5
            W(0x11, 3),                        // call +3 words -> sub (word 6); ret pops the return pc, so results go through vars
            W(0x8D), 0, 0,                     // end ; padding
            // sub: if (local0) g2 = 9; ret
            W(0x04, 0), W(0x14, 2), W(0x44, 9), W(0x43, 2), W(0xB2));
        vm.TickAll();
        Assert.Equal(9, vm.Global(2));
        Assert.Empty(vm.Missing);
        Assert.False(vm.IsLive(s));
    }

    [Fact]
    public void PushDataPtrRewritesItselfOnFirstUse()
    {
        var (vm, s, code) = Prog(W(0xB1), 0x100, W(0x43, 3), W(0x16, -4));
        vm.Ram.W32(StratGame.HP1.DataBaseVar | PsxRam.Kseg0, 0x80200000);
        vm.Ram.W32(code + 12, W(0x2B, -4));    // loop with yield
        vm.TickAll();
        Assert.Equal(0x80200100u, (uint)vm.Global(3));
        Assert.Equal(0x45u, vm.Ram.U32(code));               // opcode word patched to push_word
        Assert.Equal(0x80200100u, vm.Ram.U32(code + 4));     // operand relocated once
        Assert.Single(vm.SelfModified);
        vm.TickAll();                                         // second run: plain push_word, no double relocation
        Assert.Equal(0x80200100u, (uint)vm.Global(3));
        Assert.Single(vm.SelfModified);
    }

    [Fact]
    public void UnportedOpcodeHaltsAndIsCounted()
    {
        int op = 0x45 + Array.FindIndex(new StratVm(StratGame.HP1).Ext, h => h == null);   // first still-unported ext op
        var (vm, s, _) = Prog(W(0x44, 1), W(op));
        vm.TickAll();
        Assert.Equal(1, vm.Missing[op]);
        Assert.False(vm.IsLive(s));
    }

    [Fact]
    public void ClockIs25HzWithTwoTickCatchUpCap()
    {
        var c = new VmClock();
        Assert.Equal(0, c.Advance(1 / 60.0));
        Assert.Equal(1, c.Advance(1 / 40.0));            // 1/60 + 1/40 = 1/24 >= 1/25
        Assert.Equal(2, c.Advance(1.0));                  // a 1 s stall runs only 2 ticks
        int ticks = 0;
        for (int i = 0; i < 600; i++) ticks += c.Advance(1 / 60.0);
        Assert.InRange(ticks, 249, 251);                  // 10 s at 60 fps -> 250 ticks
    }

    /// <summary>
    /// Smoke run of real bytecode: HP1 castle hub / HP2 lower castle, every actor's strat spawned at its entry,
    /// 50 ticks (2 s). Reports executed instructions and the unported-opcode worklist; asserts nothing crashes.
    /// </summary>
    [SkippableTheory]
    [InlineData(PsxGame.HP1, "T1L1M001.WAD")]
    [InlineData(PsxGame.HP2, "T1L4M001.WAD")]
    public void RealLevelStratsRunUntilUnportedOps(PsxGame g, string wadName)
    {
        var (disc, dat) = PsxData.Require(g);
        var exe = disc.ReadFile(disc.Find("/EURO1.GAM"));
        var vm = new StratVm(StratGame.For(g), exe);
        var w = new WadFile(wadName, dat.Read(wadName));
        vm.LoadLevel(w.Level);
        // the sin table came in with the executable: sin(0) = 0, sin(quarter turn) = 1.0
        Assert.Equal(0, vm.Ram.S16(g == PsxGame.HP1 ? 0x8006C940u : 0x800718FCu));
        Assert.Equal(4096, vm.Ram.S16((g == PsxGame.HP1 ? 0x8006C940u : 0x800718FCu) + 0x400 * 2));
        if (g == PsxGame.HP1) GameOps.EnterLevel(vm, 1, 1, 1);
        vm.SpawnMapActors();
        for (int t = 0; t < 50; t++) vm.TickAll();
        long exec = vm.Executed.Values.Sum();
        int live = vm.Strats.Count(vm.IsLive);
        _out.WriteLine($"{g} {wadName}: {vm.Strats.Count} strats, {exec} instructions in 50 ticks, {live} still live, {vm.SelfModified.Count} push_dataptr rewrites");
        _out.WriteLine("unported opcodes (op: hits): " + string.Join(", ", vm.Missing.OrderByDescending(k => k.Value).Take(25).Select(k => $"{k.Key:X3}:{k.Value}")));
        _out.WriteLine("unported vars: " + string.Join(", ", vm.MissingVars.OrderByDescending(k => k.Value).Take(15).Select(k => $"{k.Key:X}:{k.Value}")));
        Assert.True(exec > 500);
        Assert.NotEmpty(vm.SelfModified);
    }

    /// <summary>
    /// P1.1: the HP1 castle hub's strats run on the ported opcodes. After 200 ticks (8 s) the HarryPotter actor has
    /// registered itself as the player (objA, op 0xB4) and the camera as objB; the ground probe (op 0xC0) put the
    /// player on a floor (sub-struct +6 bit 1) and characters stand at floor heights (no "no floor" -0x10000).
    /// </summary>
    [SkippableFact]
    public void Hp1HubStratsRunWithPlayerAndGround()
    {
        var (disc, dat) = PsxData.Require(PsxGame.HP1);
        var vm = new StratVm(StratGame.HP1, disc.ReadFile(disc.Find("/EURO1.GAM")));
        var w = new WadFile("T1L1M001.WAD", dat.Read("T1L1M001.WAD"));
        vm.LoadLevel(w.Level);
        GameOps.EnterLevel(vm, 1, 1, 1);
        vm.SpawnMapActors();
        for (int t = 0; t < 200; t++) vm.TickAll();
        uint p = vm.ObjA;
        Assert.NotEqual(0u, p);
        Assert.Equal(13, vm.ActorOf(p));                       // actor 13 = HarryPotter
        Assert.NotEqual(0u, vm.ObjB);
        uint e4 = vm.Ram.U32(p + StratField.Sub);
        Assert.NotEqual(0, vm.Ram.U16(e4 + 6) & 1);             // standing on a world floor
        Assert.InRange(vm.Ram.S32(p + StratField.PosY), 0, 2000);
        int noFloor = vm.LiveStrats().Count(s => vm.Ram.S32(s + StratField.PosY) == -0x10000);
        Assert.Equal(0, noFloor);
        _out.WriteLine($"{vm.Executed.Values.Sum()} instructions, {vm.LiveStrats().Count()} strats, unported: " +
            string.Join(", ", vm.Missing.Select(k => $"{k.Key:X3}:{k.Value}")));
    }
}
