"""hp2_jumptables.py <elf> [minlen] - find runs of consecutive .text pointers in .data/.rodata (switch tables,
vtables, handler tables) and the code that references them (lui/addiu xref via mips.Elf.xrefs)."""
import sys, struct, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import mips
e = mips.Elf(sys.argv[1]); minlen = int(sys.argv[2]) if len(sys.argv) > 2 else 48
lo, hi = 0x100000, 0x50b960
for name, (va, sz) in (('.data', (0x513800, 0x797f0)), ('.rodata', (0x58d000, 0x3b070))):
    raw = e.read(va, sz); n = sz // 4
    ws = struct.unpack_from('<%dI' % n, raw)
    i = 0
    while i < n:
        j = i
        while j < n and lo <= ws[j] < hi and ws[j] & 3 == 0: j += 1
        if j - i >= minlen:
            a = va + 4 * i
            print('%s %08x len %d distinct %d first %08x xrefs %s' % (name, a, j - i, len(set(ws[i:j])), ws[i],
                  ' '.join('%08x' % x for x in e.xrefs(a))))
        i = max(j, i + 1)
