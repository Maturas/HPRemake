"""hp2_pmftables.py <elf> [minlen] - find arrays of GCC 2.9x pointer-to-member-function records
{s16 this-delta, s16 vtable index (-1 = non-virtual), u32 function} in .data/.rodata: these are how the script
VM's opcode table and the per-class script command tables are stored."""
import sys, struct, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mips
e = mips.Elf(sys.argv[1]); minlen = int(sys.argv[2]) if len(sys.argv) > 2 else 24
lo, hi = 0x100000, 0x50b960
for name, (va, sz) in (('.data', (0x513800, 0x797f0)), ('.rodata', (0x58d000, 0x3b070))):
    raw = e.read(va, sz); n = sz // 4
    ws = struct.unpack_from('<%dI' % n, raw)
    for phase in (0, 1):
        i = phase
        while i + 1 < n:
            j = i
            while j + 1 < n and (ws[j] >> 16) == 0xffff and lo <= ws[j + 1] < hi and ws[j + 1] & 3 == 0: j += 2
            if (j - i) // 2 >= minlen:
                fn = [ws[k + 1] for k in range(i, j, 2)]
                print('%s %08x entries %d distinct %d first %08x last %08x deltas %s' % (name, va + 4 * i, (j - i) // 2, len(set(fn)), fn[0], fn[-1], sorted(set(ws[k] & 0xffff for k in range(i, j, 2)))[:4]))
            i = max(j, i + 2)
