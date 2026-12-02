"""Argonaut strat VM ("ASL") used by HP1/HP2 PS1: opcode table extraction and a disassembler.

The interpreter (HP1 EURO1.GAM!0x00036EC4, HP2 EURO1.GAM!0x0003C1B0) fetches one 32-bit word per instruction:
  op = word & 0xFFFF, arg = (s32)word >> 16
  op <  0x45 -> base table  [op](strat, arg)
  op >= 0x45 -> extended table [op - 0x45](strat)
Strat struct: +0x00 pc, +0x04 sp (grows up, 32-bit cells), +0x08 locals, +0x9C/+0xA0 flag words,
+0xA8 trigger table (16 bytes each), +0xAC (s16) wait counter, +0xD8 parent strat.
All script values are 20.12 fixed point (op 0x47 "inc" adds 0x1000, op 0x4B multiplies and shifts right 12).

  python -I asl.py optable <game dir: work/hpN_ps1>            -> <game>/asl_opcodes.tsv + summary
  python -I asl.py dis <game dir> <WAD> <strat index> [maxlines]  -> disassembly of one strat block (stdout)
  python -I asl.py census <game dir>                           -> opcode usage over all WADs (asl_usage.tsv)
"""
import glob
import os
import re
import struct
import sys
from collections import Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import wad
import xspd

TABLES = {  # game dir name -> (base table addr, ext table addr), load base 0x10000, file offset = addr - 0xF800
    'hp1_ps1': (0x6b7fc, 0x6b0ec),
    'hp2_ps1': (0x707b8, 0x70080),
}

BASE_NAMES = {
    0x00: 'nop', 0x01: 'flag9c_1000000', 0x02: 'decl', 0x03: 'decl2', 0x04: 'push_local', 0x05: 'push_pcrel',
    0x06: 'push_global', 0x07: 'push_var', 0x08: 'addr_local', 0x09: 'addr_pcrel', 0x0A: 'addr_global',
    0x0B: 'addr_var', 0x0C: 'trigger_set', 0x0D: 'trigger_clear', 0x0E: 'trigger_hold', 0x0F: 'trigger_release',
    0x10: 'call_yield', 0x11: 'call', 0x12: 'jz_yield', 0x13: 'jnz_yield', 0x14: 'jz', 0x15: 'jnz', 0x16: 'jmp',
    0x17: 'switch', 0x18: 'push_parent_local', 0x19: 'addr_parent_local', 0x1A: 'push_parent_var',
    0x1B: 'addr_parent_var', 0x1C: 'push_objA_var', 0x1D: 'addr_objA_var', 0x1E: 'push_objB_var',
    0x1F: 'addr_objB_var', 0x20: 'push_objC_var', 0x21: 'addr_objC_var', 0x22: 'push_refE0_var',
    0x23: 'addr_refE0_var', 0x24: 'push_refDC_var', 0x25: 'addr_refDC_var', 0x26: 'push_objD_var',
    0x27: 'addr_objD_var', 0x28: 'push_objE_var', 0x29: 'addr_objE_var', 0x2A: 'flag9c_20', 0x2B: 'jmp_yield',
    0x2E: 'flag9c_10000000', 0x2F: 'flaga0_10000', 0x30: 'flaga0_4000_needA', 0x31: 'flaga0_2',
    0x32: 'flag9c_80000000', 0x33: 'flaga0_100', 0x34: 'flaga0_200000',
    0x37: 'pop_objA_var', 0x38: 'pop_objB_var', 0x39: 'pop_objC_var', 0x3A: 'pop_refDC_var', 0x3B: 'pop_objE_var',
    0x3C: 'pop_refE0_var', 0x3D: 'pop_objD_var', 0x3E: 'pop_parent_local', 0x3F: 'pop_parent_var',
    0x40: 'pop_var', 0x41: 'pop_local', 0x42: 'pop_pcrel', 0x43: 'pop_global', 0x44: 'push_imm',
}
EXT_NAMES = {
    0x45: 'push_word', 0x46: 'neg', 0x47: 'inc', 0x48: 'dec', 0x49: 'add', 0x4A: 'sub', 0x4B: 'mul',
    0xA4: 'flags_or', 0xA5: 'flags_andnot', 0xB1: 'push_dataptr', 0xB2: 'ret', 0xCF: 'entry', 0xD2: 'push_word2',
    0xE2: 'marker', 0x93: 'spawn_93', 0x94: 'spawn_94', 0xD9: 'spawn', 0x1E8: 'spawn_1E8', 0x204: 'spawn_204',
    0x4E: 'eq', 0x8A: 'wait_frames', 0x8D: 'end', 0xB3: 'end2', 0x1BB: 'player_in_zone',
}
# inline operand words (beyond the opcode word) for extended ops, read from the handlers (HP1 numbering)
EXT_INLINE = {0x45: 1, 0xA4: 1, 0xA5: 1, 0xB0: 1, 0xB1: 1, 0xCF: 2, 0xD2: 1, 0xD5: 1, 0xE8: 1, 0xF2: 1, 0x107: 1,
              0x10B: 1, 0x137: 1, 0x13A: 1, 0x14B: 1, 0x150: 1, 0x15E: 1, 0x1B3: 1, 0x1C2: 1, 0x1EE: 1, 0x1EF: 1,
              0x206: 1,
              # spawn family: helper HP1 0x0003E230 / HP2 0x0004359C reads 5 inline words
              0x93: 5, 0x94: 5, 0xD9: 5, 0x1E8: 5, 0x204: 5}


def exe(game_dir):
    return open(os.path.join(game_dir, 'disc', 'EURO1.GAM'), 'rb').read()


def handler_body(game_dir, addr):
    f = glob.glob(os.path.join(game_dir, 'ghidra', 'decomp', 'EURO1', '%08x_*.c' % addr))
    if not f:
        return None
    s = open(f[0]).read()
    return s[s.index('{'):]


def norm(body):
    """address-independent signature of a handler body."""
    s = re.sub(r'(FUN|DAT|PTR_FUN|PTR_DAT|LAB|PTR_LAB|s_\w+?)_[0-9a-f]{8}', r'\1', body)
    s = re.sub(r'_gp_\w+', 'GP', s)
    return re.sub(r'\s+', ' ', s)


def optable(game_dir):
    g = os.path.basename(os.path.normpath(game_dir))
    base_t, ext_t = TABLES[g]
    d = exe(game_dir)
    n_ext = (base_t - ext_t) // 4
    rows = []
    for op in range(0x45 + n_ext):
        a = struct.unpack_from('<I', d, (base_t + op * 4 if op < 0x45 else ext_t + (op - 0x45) * 4) - 0xF800)[0]
        b = handler_body(game_dir, a) or ''
        pops = len(re.findall(r'\+ -4\b|\+ -8\b|\+ -0xc\b', b))
        inline = bool(re.search(r'\*param_1 = \(int\)\(\(\w+ \*\)\*param_1 \+ 1\)|\*param_1 = \*param_1 \+ 4|\*param_1 = iVar1 \+ 8', b))
        calls = sorted(set(re.findall(r'FUN_[0-9a-f]{8}', b)))
        dbg = re.findall(r's_+(st\w+?)_[0-9a-f]{8}', b)
        name = BASE_NAMES.get(op, '') if op < 0x45 else ''
        rows.append(dict(op=op, addr=a, size=len(b), pops=pops, inline=int(inline), calls=calls, dbg=dbg, name=name,
                         sig=norm(b), empty=int(re.sub(r'\s+', '', b) in ('{return;}', ''))))
    return rows


def write_optable(game_dir):
    rows = optable(game_dir)
    out = os.path.join(game_dir, 'asl_opcodes.tsv')
    with open(out, 'w') as f:
        f.write('op\thandler\tbody_chars\tpop_refs\tinline\tempty\tname\tcallees\n')
        for r in rows:
            f.write('0x%03X\t0x%06X\t%d\t%d\t%d\t%d\t%s\t%s\n' % (r['op'], r['addr'], r['size'], r['pops'], r['inline'],
                    r['empty'], r['name'] or ','.join(r['dbg']), ' '.join(r['calls'][:8])))
    print(out, len(rows), 'opcodes;', sum(r['empty'] for r in rows), 'empty handlers;',
          len({r['addr'] for r in rows}), 'distinct handlers;', sum(r['inline'] for r in rows if r['op'] >= 0x45),
          'extended ops with inline operands')
    return rows


def strat_blocks(wadpath):
    d = open(wadpath, 'rb').read()
    ch = wad.chunks(d)
    o, sz = ch['XSPD']
    x = xspd.Xspd(d, o, sz, struct.unpack_from('<I', d, ch['XSPS'][0])[0])
    return d, x, o


def entries(d, x, base):
    """entry offsets (absolute) from the actor records (+0x18) of the map."""
    out = []
    if x.map:
        for i in range(x.map['nactors']):
            out.append(struct.unpack_from('<I', d, x.map['actors'] + i * 0x40 + 0x18)[0] + base)
    return out


def sweep(d, lo, hi, starts, inline=EXT_INLINE, nops=0x45 + 452):
    """Recursive-traversal disassembly of the word range [lo, hi). Returns {offset: (op, arg, operands, text)}."""
    W = lambda p: struct.unpack_from('<I', d, p)[0]
    S = lambda p: struct.unpack_from('<i', d, p)[0]
    seen = {}
    work = list(starts)
    while work:
        p = work.pop()
        while lo <= p < hi and p not in seen:
            w = W(p)
            op = w & 0xffff
            arg = S(p) >> 16
            if op >= nops:
                seen[p] = (op, arg, [], '?? 0x%08X' % w)
                break
            nxt = p + 4
            ops = []
            name = BASE_NAMES.get(op) if op < 0x45 else EXT_NAMES.get(op)
            name = name or 'op_%03X' % op
            txt = name
            stop = False
            if op < 0x45:
                if op in (0x02, 0x03):
                    n = W(nxt)
                    nxt += 4
                    for k in range(n):
                        e = W(nxt) & 0xffff
                        nxt += 4
                        if e in (0x45, 0xE2):
                            nxt += 4
                    txt += ' n=%d' % n
                elif op == 0x0C:
                    rel, slot = S(nxt), S(nxt + 4)
                    rec = nxt + 4 + rel * 4
                    nxt += 8
                    if lo <= rec < hi - 8:
                        typ, val, hrel = W(rec), W(rec + 4), S(rec + 8)
                        tgt = nxt + hrel * 4 - 4
                        txt += ' slot=%d type=0x%X value=0x%X handler=%06X' % (slot, typ, val, tgt)
                        work.append(tgt)
                    else:
                        txt += ' slot=%d rec=%06X' % (slot, rec)
                elif op in (0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x2B):
                    tgt = nxt + arg * 4
                    txt += ' %06X' % tgt
                    work.append(tgt)
                    if op in (0x16, 0x2B):
                        stop = True
                elif op == 0x17:
                    t = nxt + arg * 4
                    cnt = W(t + 4)
                    q = t + 8
                    cases = []
                    for k in range(min(cnt, 64)):
                        if (W(q) & 0xffff) == 0x44:
                            val = S(q) >> 16
                            q += 4
                        else:
                            val = W(q + 4)
                            q += 8
                        tgt = nxt + W(q) * 4
                        q += 4
                        cases.append('%d->%06X' % (val, tgt))
                        work.append(tgt)
                    txt += ' table=%06X %s' % (t, ' '.join(cases))
                else:
                    txt += ' %d' % arg
            else:
                k = inline.get(op, 0)
                ops = [W(nxt + 4 * i) for i in range(k)]
                nxt += 4 * k
                if op == 0xB2:
                    stop = True
                if op == 0xCF:
                    txt += ' marker=0x%X data=%06X' % (ops[0], nxt + struct.unpack('<i', struct.pack('<I', ops[1]))[0])
                elif ops:
                    txt += ' ' + ' '.join('0x%X' % v for v in ops)
            seen[p] = (op, arg, ops, txt)
            if stop:
                break
            p = nxt
    return seen


def block_strings(d, p, nwords):
    """printable NUL-terminated strings embedded in a strat block (names / debug text)."""
    raw = d[p:p + nwords * 4]
    return [m.group().decode('latin1') for m in re.finditer(rb'[\x20-\x7e]{4,}', raw)]


def dis(game_dir, wadname, index, maxlines=200):
    d, x, base = strat_blocks(os.path.join(game_dir, 'dat', wadname))
    p, n = x.lists[index]
    ent = [e for e in entries(d, x, base) if p <= e < p + n * 4]
    n_ops = 0x45 + (TABLES[os.path.basename(os.path.normpath(game_dir))][0] - TABLES[os.path.basename(os.path.normpath(game_dir))][1]) // 4
    seen = sweep(d, p, p + n * 4, sorted(set(ent)), nops=n_ops)
    print('; %s strat block %d: %s@0x%X, %d words, %d actor entry points, %d instructions reached' % (
        wadname, index, wadname, p, n, len(set(ent)), len(seen)))
    print('; embedded strings: %d' % len(block_strings(d, p, n)))
    for k, off in enumerate(sorted(seen)):
        if k >= maxlines:
            print('; ...')
            break
        op, arg, ops, txt = seen[off]
        print('%06X%s %03X  %s' % (off, '*' if off in ent else ' ', op, txt))


def census(game_dir):
    n_ops = 0x45 + (TABLES[os.path.basename(os.path.normpath(game_dir))][0] - TABLES[os.path.basename(os.path.normpath(game_dir))][1]) // 4
    use = Counter()
    tot = Counter()
    names = Counter()
    for f in sorted(glob.glob(os.path.join(game_dir, 'dat', 'T*.WAD'))):
        d, x, base = strat_blocks(f)
        ent = entries(d, x, base)
        tot['wads'] += 1
        tot['blocks'] += len(x.lists)
        tot['words'] += sum(c for _, c in x.lists)
        for p, n in x.lists:
            e = sorted({v for v in ent if p <= v < p + n * 4})
            s = block_strings(d, p, n)
            if s:
                names[s[0]] += 1
            if not e:
                tot['blocks_without_actor_entry'] += 1
                continue
            seen = sweep(d, p, p + n * 4, e, nops=n_ops)
            tot['instructions'] += len(seen)
            for op, arg, ops, txt in seen.values():
                use[op] += 1
                if txt.startswith('??'):
                    tot['bad'] += 1
    with open(os.path.join(game_dir, 'asl_usage.tsv'), 'w') as f:
        f.write('op\tcount\n')
        for op, c in sorted(use.items()):
            f.write('0x%03X\t%d\n' % (op, c))
    with open(os.path.join(game_dir, 'asl_block_names.tsv'), 'w') as f:
        f.write('first_string\tblocks\n')
        for s, c in names.most_common():
            f.write('%s\t%d\n' % (s, c))
    print(dict(tot), 'distinct ops used', len(use), 'of', n_ops, 'distinct first-strings', len(names))
    print('top ops', [('%03X' % o, c) for o, c in use.most_common(25)])


if __name__ == '__main__':
    cmd = sys.argv[1]
    if cmd == 'optable':
        write_optable(sys.argv[2])
    elif cmd == 'dis':
        dis(sys.argv[2], sys.argv[3], int(sys.argv[4]), int(sys.argv[5]) if len(sys.argv) > 5 else 200)
    elif cmd == 'census':
        census(sys.argv[2])
