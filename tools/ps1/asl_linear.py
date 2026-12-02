"""Linear-sweep disassembly of one strat block (covers code not reached from actor entries, e.g. debug/cheat
paths). A block starts with its string pool (name + debug text); code follows the pool. push_dataptr (op 0xB1)
operands are shown with the string they resolve to when one of the tried bases lands on a string in the block.

  python -I asl_linear.py <game dir> <WAD> <strat index>
"""
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import asl


def main(game_dir, wadname, index):
    d, x, base = asl.strat_blocks(os.path.join(game_dir, 'dat', wadname))
    p, n = x.lists[index]
    g = os.path.basename(os.path.normpath(game_dir))
    nops = 0x45 + (asl.TABLES[g][0] - asl.TABLES[g][1]) // 4
    blk = d[p:p + n * 4]
    last = 0
    for m in re.finditer(rb'[\x00]{0,3}[\x20-\x7e]{3,}\x00', blk):
        if m.start() > last + 8:
            break
        last = m.end()
    code_start = p + ((last + 3) // 4) * 4
    code_end = p + n * 4
    seen = {}
    q = code_start
    while q < code_end:
        if q not in seen:
            for k, v in asl.sweep(d, q, code_end, [q], nops=nops).items():
                seen.setdefault(k, v)
        if q in seen:
            q += 4 + 4 * len(seen[q][2])
            op = seen[q - 4 - 4 * len(seen.get(q, (0, 0, [], ''))[2])] if False else None
        else:
            q += 4
    print('; %s block %d @0x%X: string pool %d bytes, code 0x%X-0x%X, %d instructions' % (
        wadname, index, p, code_start - p, code_start, code_end, len(seen)))
    for off in sorted(seen):
        op, arg, ops, txt = seen[off]
        if op == 0xB1 and ops:
            for b, nm in ((p, 'block'), (base, 'xspd'), (off + 8, 'pc')):
                t = b + ops[0]
                if p <= t < p + n * 4:
                    mm = re.match(rb'[\x20-\x7e]{1,60}', d[t:t + 60])
                    if mm:
                        txt += '  "%s" (base %s)' % (mm.group().decode(), nm)
                        break
        print('%06X %03X  %s' % (off, op, txt))


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2], int(sys.argv[3]))
