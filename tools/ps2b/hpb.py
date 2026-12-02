"""hpb.py - HP3 PS2 (SLES_524.40) script binary (.hpb) reader / disassembler.

Same record layout as HP2 PS2 (tools/ps2a/hp2_hpb.py, read-only reference), different opcode numbering:
the HP3 VM has 95 opcodes. Opcode table = GCC 2.9x pointer-to-member records {s16 delta, s16 vindex, u32 fn}
at SLES_524.40!0x493AF8 (95 entries, handlers 0x355468..0x357F40); operand counts below were read from the
handlers in work/hp3_ps2/script/vm_handlers.c (FUN_003553b0 = read next code word; FUN_003569a8 reads 3;
FUN_00355330 reads 1 = argument slot; FUN_00355370 reads 1 = argument count).

Runtime value classes (FUN_001800b8(k)): 0 bool, 1 colour?, 2 id, 3 float, 4 int, 5 3-float value, 6 vec3/obj?,
7 res, 8 str  (see docs/analysis/HP3_PS2.md section 4 for which are certain).

Script record: u32 name length (incl. NUL), name, u32 code word count, u16 code[], u16 ?, u16 constant count,
constants (u16 type + value: 0 bool u32, 1 colour 3f, 2 enum u32, 3 float, 4 int, 5 object u32, 6 vector 3f,
7/8 string u32 len + chars).

CLI:  hpb.py dis <file.hpb> [script] [--otidb binaryotidb.bin]
      hpb.py list <file.hpb>
      hpb.py census <dir> [--otidb ...]
      hpb.py calls <file|dir> <Command name part> [max] --otidb ...   calls with constant arguments
"""
import os, struct, sys
from collections import Counter

T = ['bool', 'c1', 'id', 'float', 'int', 'c6', 'res', 'str']      # result classes of the typed CALL families
OPS = {0x00: ('JMP', 1), 0x01: ('JZ', 1), 0x02: ('RUN_SCRIPT', 0), 0x03: ('END', 0), 0x04: ('WAIT', 0),
       0x05: ('WAIT_B', 0), 0x06: ('STR_CMD', 0),
       0x0f: ('CALL', 2), 0x10: ('CALL_c5', 2), 0x11: ('CREATE', 5), 0x1a: ('OCALL', 1), 0x1b: ('SCALL', 3),
       0x24: ('ARGS', 1), 0x2e: ('STORE_local', 1), 0x2f: ('COPY_CONST', 3),
       0x30: ('AND', 0), 0x32: ('BEQ', 0), 0x34: ('NOT', 0), 0x35: ('BNE', 0), 0x36: ('OR', 0),
       0x3b: ('FADD', 0), 0x3d: ('FDIV', 0), 0x3e: ('FEQ', 0), 0x40: ('FGT', 0), 0x41: ('FGE', 0), 0x42: ('FLT', 0),
       0x43: ('FLE', 0), 0x44: ('FMUL', 0), 0x45: ('FNE', 0), 0x46: ('FSUB', 0), 0x47: ('FNEG', 0),
       0x48: ('IADD', 0), 0x4a: ('IDIV', 0), 0x4b: ('IEQ', 0), 0x4d: ('IGT', 0), 0x4e: ('IGE', 0), 0x4f: ('ILT', 0),
       0x50: ('ILE', 0), 0x51: ('IMOD', 0), 0x52: ('INE', 0), 0x53: ('IMUL', 0), 0x54: ('ISUB', 0), 0x55: ('INEG', 0),
       0x58: ('NOP', 0), 0x5a: ('STORE_any', 2), 0x5c: ('OBJ_EQ', 0)}
for i, t in enumerate(['bool', 'c1', 'id', 'float', 'int', 'c6', 'res', 'str']):
    OPS[0x07 + i] = ('CALL_' + t, 2)            # system command (cmd, manager) returning <t>
    OPS[0x12 + i] = ('OCALL_' + t, 1)           # command on object popped from the stack
    OPS[0x1c + i] = ('SCALL_t%d' % i, 3)        # command on a stored object (cmd, scope, index); result type order not resolved
for i, t in enumerate(['bool', 'c1', 'id', 'float', 'int', 'any', 'vec3', 'str', 'str9']):
    OPS[0x25 + i] = ('ARG_' + t, 1)             # pop, bind to argument slot
for st, pu, t in ((0x31, 0x33, 'bool'), (0x37, 0x38, 'c1'), (0x39, 0x3a, 'id'), (0x3c, 0x3f, 'float'),
                  (0x49, 0x4c, 'int'), (0x56, 0x57, 'vec3'), (0x5d, 0x59, 'str'), (0x5a, 0x5b, 'c5')):
    if st != 0x5a: OPS[st] = ('STORE_' + t, 2)
    OPS[pu] = ('PUSH_' + t, 2)
OPS[0x5e] = ('PUSH_str2', 2)


def read_consts(d, p, nc):
    out = []
    for _ in range(nc):
        if p + 2 > len(d): return None
        t, = struct.unpack_from('<H', d, p); p += 2
        if t in (7, 8):
            if p + 4 > len(d): return None
            l, = struct.unpack_from('<I', d, p)
            if l == 0 or l > 8192 or p + 4 + l > len(d) or d[p + 4 + l - 1] != 0: return None
            out.append((t, d[p + 4:p + 4 + l - 1].decode('latin1'))); p += 4 + l
        elif t == 5:                                   # object reference: 2 x u32 in HP3 (HP2: 1 x u32)
            if p + 8 > len(d): return None
            out.append((t, struct.unpack_from('<2i', d, p))); p += 8
        elif t in (0, 2, 4):
            if p + 4 > len(d): return None
            out.append((t, struct.unpack_from('<i', d, p)[0])); p += 4
        elif t == 3:
            if p + 4 > len(d): return None
            out.append((t, struct.unpack_from('<f', d, p)[0])); p += 4
        elif t in (1, 6):
            if p + 12 > len(d): return None
            out.append((t, struct.unpack_from('<3f', d, p))); p += 12
        else: return None
    return out, p


def decode(code):
    out = []; i = 0
    while i < len(code):
        op = code[i]
        if op not in OPS: return None
        name, n = OPS[op]
        if i + 1 + n > len(code): return None
        out.append((i, op, name, code[i + 1:i + 1 + n])); i += 1 + n
    return out


def try_script(d, p):
    if p + 12 > len(d): return None
    ln, = struct.unpack_from('<I', d, p)
    if not 2 <= ln <= 96 or p + 4 + ln + 4 > len(d) or d[p + 4 + ln - 1] != 0: return None
    nb = d[p + 4:p + 4 + ln - 1]
    if not all(32 <= c < 127 for c in nb) or not (nb[:1].isalpha() or nb[:1] == b'_'): return None
    q = p + 4 + ln
    nw, = struct.unpack_from('<I', d, q); q += 4
    if nw > 200000 or q + nw * 2 + 4 > len(d): return None
    code = struct.unpack_from('<%dH' % nw, d, q); q += nw * 2
    ins = decode(code)
    if ins is None: return None
    a, nc = struct.unpack_from('<HH', d, q); q += 4
    r = read_consts(d, q, nc)
    if r is None: return None
    consts, q = r
    return dict(off=p, name=nb.decode('latin1'), words=nw, ins=ins, a=a, consts=consts, end=q)


def scripts(d):
    out = []; p = 0; n = len(d)
    while p < n - 12:
        if d[p + 1] == 0 and d[p + 2] == 0 and d[p + 3] == 0 and 2 <= d[p] <= 96:
            s = try_script(d, p)
            if s: out.append(s); p = s['end']; continue
        p += 1
    return out


NAMES = None; KIDS = {}
def load_otidb(path):
    """names via tools/ps2a/hp2_otidb.py (read-only reuse: the HP2 parser reads HP3's database to the last byte)"""
    global NAMES
    import subprocess
    tool = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'ps2a', 'hp2_otidb.py')
    txt = subprocess.run([sys.executable, '-X', 'utf8', '-I', tool, path, 'dump'], capture_output=True, text=True, encoding='utf8').stdout
    top = []; cur = None
    for line in txt.splitlines():
        if line.startswith('== '):
            nm = line[3:].split(' (')[0]; cur = []
            if ' : ' not in nm: top.append((nm, cur))
            else: KIDS.setdefault(nm.split(' : ')[1], []).append(nm.split(' : ')[0])
        elif cur is not None and line.startswith('  '):
            cur.append(line.strip().split(' ', 1)[1])
    NAMES = top


def call_name(cmd, target):
    if NAMES and target < len(NAMES) and cmd < len(NAMES[target][1]): return '%s.%s' % (NAMES[target][0], NAMES[target][1][cmd])
    return ''


def class_name(target, k):
    if NAMES and target < len(NAMES):
        ks = KIDS.get(NAMES[target][0], [])
        if k < len(ks): return ks[k]
    return ''


def fmt(s):
    lines = ['script %s  @0x%x  %d words, %d constants' % (s['name'], s['off'], s['words'], len(s['consts']))]
    c = s['consts']
    for i, op, name, args in s['ins']:
        note = ''
        if name.startswith('PUSH_') and args[0] == 1 and args[1] < len(c): note = '   ; const %r' % (c[args[1]][1],)
        elif name.startswith(('PUSH_', 'STORE_')) and len(args) == 2: note = '   ; scope %d var %d' % tuple(args)
        elif name in ('JZ', 'JMP'): note = '   ; operand %d' % args[0]
        elif name.startswith('CALL') and call_name(args[0], args[1]): note = '   ; ' + call_name(args[0], args[1])
        elif name == 'CREATE' and class_name(args[0], args[4]): note = '   ; create (scope %d, index %d/%d) of class %s' % (args[1], args[2], args[3], class_name(args[0], args[4]))
        lines.append('  %04d  %02x %-12s %s%s' % (i, op, name, ' '.join('%d' % a for a in args), note))
    return '\n'.join(lines)


def main(a):
    if '--otidb' in a: i = a.index('--otidb'); load_otidb(a[i + 1]); del a[i:i + 2]
    if a[0] in ('dis', 'list'):
        d = open(a[1], 'rb').read(); ss = scripts(d)
        cov = sum(s['end'] - s['off'] for s in ss)
        print('# %s: %d bytes, %d scripts, %d bytes (%.1f%%) inside script records' % (os.path.basename(a[1]), len(d), len(ss), cov, 100.0 * cov / max(1, len(d))))
        for s in ss:
            if a[0] == 'list': print('%06x %-48s %6d words %4d consts' % (s['off'], s['name'], s['words'], len(s['consts'])))
            elif len(a) < 3 or s['name'] == a[2]: print(fmt(s))
    elif a[0] == 'census':
        ops = Counter(); calls = Counter(); created = Counter(); c = Counter(); ctype = Counter(); gaps = 0; tot = 0; jmp = Counter()
        for r, _, fs in os.walk(a[1]):
            for f in sorted(fs):
                if not f.endswith('.hpb'): continue
                d = open(os.path.join(r, f), 'rb').read(); ss = scripts(d)
                c['files'] += 1; c['scripts'] += len(ss); c['files without scripts'] += not ss
                tot += len(d); gaps += len(d) - sum(s['end'] - s['off'] for s in ss)
                for s in ss:
                    c['code words'] += s['words']; c['constants'] += len(s['consts'])
                    starts = set(i for i, *_ in s['ins']) | {s['words']}
                    for t, v in s['consts']: ctype[t] += 1
                    for i, op, name, args in s['ins']:
                        ops[(op, name)] += 1
                        if name in ('JMP', 'JZ'):
                            jmp['abs ok'] += args[0] in starts; jmp['rel ok'] += (i + 1 + args[0]) in starts; jmp['n'] += 1
                            jmp['abs-1 ok'] += (args[0] + 1) in starts
                        if name.startswith('CALL'): calls[(args[0], args[1])] += 1
                        elif name == 'CREATE': created[class_name(args[0], args[4]) or (args[0], args[3])] += 1
        for k, v in sorted(c.items()): print('%-26s %d' % (k, v))
        print('bytes total %d, outside script records %d (%.2f%%)' % (tot, gaps, 100.0 * gaps / max(1, tot)))
        print('constant types:', dict(ctype)); print('jump target check:', dict(jmp))
        print('opcodes used: %d of %d' % (len(ops), len(OPS)))
        for (op, name), v in sorted(ops.items()): print('   %02x %-12s %d' % (op, name, v))
        print('distinct system commands:', len(calls))
        print('top system commands:', [(call_name(*k).split('(')[0] or k, v) for k, v in calls.most_common(30)])
        print('objects created:', sum(created.values()), created.most_common(40))




def calls(path_or_dir, want, lim=40):
    """print calls of <Manager.Command> (or of any command whose name contains <want>) with constant arguments"""
    paths = [path_or_dir] if os.path.isfile(path_or_dir) else [os.path.join(r, f) for r, _, fs in os.walk(path_or_dir) for f in sorted(fs) if f.endswith('.hpb')]
    shown = total = 0
    for path in paths:
        d = open(path, 'rb').read()
        for sc in scripts(d):
            st = []; bound = {}; c = sc['consts']
            for i, op, name, args in sc['ins']:
                if name == 'ARGS': bound = {}
                elif name.startswith('PUSH_'): st.append(c[args[1]][1] if args[0] == 1 and args[1] < len(c) else 'var(%d,%d)' % tuple(args))
                elif name in ('FNEG', 'INEG') and st and isinstance(st[-1], (int, float)): st[-1] = -st[-1]
                elif name.startswith('ARG_') and st: bound[args[0]] = st.pop()
                elif name.startswith(('CALL', 'OCALL', 'SCALL')):
                    nm = call_name(args[0], args[1]) if name.startswith('CALL') else ''
                    if nm and want in nm.split('(')[0]:
                        total += 1
                        if shown < lim:
                            pn = [q.split(':')[0].strip() for q in nm.split('(', 1)[1].rsplit(')', 1)[0].split(',')]
                            print('%s:%s@%04d %s(%s)' % (os.path.basename(path), sc['name'], i, nm.split('(')[0], ', '.join('%s=%r' % (pn[k] if k < len(pn) else k, round(v, 4) if isinstance(v, float) else v) for k, v in sorted(bound.items()))))
                            shown += 1
                    st = []; bound = {}
    print('total', total)


if __name__ == '__main__':
    a = sys.argv[1:]
    if a[0] == 'calls':
        if '--otidb' in a: i = a.index('--otidb'); load_otidb(a[i + 1]); del a[i:i + 2]
        calls(a[1], a[2], int(a[3]) if len(a) > 3 else 40)
    else: main(a)
