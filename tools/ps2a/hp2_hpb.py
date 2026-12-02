"""hp2_hpb.py - HP2 PS2 script binary (.hpb) reader / disassembler.

The game logic scripts are compiled to a stack-VM bytecode of 16-bit little-endian words. The opcode table
(80 entries, GCC pointer-to-member records {s16 delta, s16 vindex, u32 function}) is at SLES_511.92!0x544DB0;
operand counts and meanings below were read from the 80 handlers (0x239EE0..0x23D380).

Script record inside an .hpb:
    u32 name length (incl. NUL), char name[], u32 code word count, u16 code[], u16 ?, u16 constant count,
    constants: u16 type + value  (0 bool u32, 1 colour 3 floats, 2 enum u32, 3 float, 4 int, 5 object ref u32,
               6 vector 3 floats, 8 string = u32 length + chars)   [same type ids as binaryotidb.bin]
A script-group file (<chapter>_initialisechapter / _conversations / _navigation / _doorminicutscene) starts with
u32 0, u16 script count. A room file (<chapter>_<room>.hpb) starts with u16 variable count, u16 ?, the typed
room-variable table (u16 type + initial value) and object tables before its scripts; this tool finds the script
records by scanning and validates each one by decoding it completely (code + constant pool).

CLI:  (add --otidb <binaryotidb.bin> to name the commands)
      hp2_hpb.py dis <file.hpb> [script name]     disassemble
      hp2_hpb.py list <file.hpb>                  script names, word counts
      hp2_hpb.py census <dir>                     all .hpb: scripts, words, opcode histogram, call targets
"""
import os, struct, sys
from collections import Counter

T = ['bool', 'colour', 'id', 'float', 'int', 'vec3', 'res', 'str']   # run-time value classes (ids differ from the file type ids)
OPS = {0x00: ('JMP', 1), 0x01: ('JZ', 1), 0x02: ('RUN_SCRIPT', 0), 0x03: ('YIELD', 0), 0x04: ('WAIT', 0),
       0x05: ('WAIT_B', 0), 0x06: ('STR_CMD', 0), 0x0f: ('CALL', 2), 0x10: ('CALL5', 5), 0x19: ('OCALL', 3),
       0x1a: ('ARGS', 1),
       0x24: ('AND', 0), 0x26: ('BEQ', 0), 0x28: ('NOT', 0), 0x29: ('BNE', 0), 0x2a: ('OR', 0),
       0x2f: ('FADD', 0), 0x31: ('FDIV', 0), 0x32: ('FEQ', 0), 0x34: ('FGT', 0), 0x35: ('FGE', 0), 0x36: ('FLT', 0),
       0x37: ('FLE', 0), 0x38: ('FMUL', 0), 0x39: ('FNE', 0), 0x3a: ('FSUB', 0), 0x3b: ('FNEG', 0),
       0x3c: ('IADD', 0), 0x3e: ('IDIV', 0), 0x3f: ('IEQ', 0), 0x41: ('IGT', 0), 0x42: ('IGE', 0), 0x43: ('ILT', 0),
       0x44: ('ILE', 0), 0x45: ('IMOD', 0), 0x46: ('INE', 0), 0x47: ('IMUL', 0), 0x48: ('ISUB', 0), 0x49: ('INEG', 0)}
for i, t in enumerate(T):
    OPS[0x07 + i] = ('CALL_' + t, 2)          # command on a system target, returns <t>
    OPS[0x11 + i] = ('OCALL_' + t, 3)         # command on a script object, returns <t>
for i, t in enumerate(['bool', 'colour', 'id', 'float', 'int', 'obj', 'vec3', 'res', 'str']):
    OPS[0x1b + i] = ('ARG_' + t, 1)           # pop value, bind as argument <slot>
for st, pu, t in ((0x25, 0x27, 'bool'), (0x2b, 0x2c, 'colour'), (0x2d, 0x2e, 'id'), (0x30, 0x33, 'float'), (0x3d, 0x40, 'int'),
                  (0x4a, 0x4b, 'vec3'), (0x4c, 0x4d, 'res'), (0x4e, 0x4f, 'str')):
    OPS[st] = ('STORE_' + t, 2); OPS[pu] = ('PUSH_' + t, 2)   # operands: scope (0 = this script's constants), index


def read_consts(d, p, nc):
    out = []
    for _ in range(nc):
        if p + 2 > len(d): return None
        t, = struct.unpack_from('<H', d, p); p += 2
        if t == 8 or t == 7:
            if p + 4 > len(d): return None
            l, = struct.unpack_from('<I', d, p)
            if l == 0 or l > 512 or p + 4 + l > len(d) or d[p + 4 + l - 1] != 0: return None
            out.append((t, d[p + 4:p + 4 + l - 1].decode('latin1'))); p += 4 + l
        elif t in (0, 2, 4, 5): out.append((t, struct.unpack_from('<i', d, p)[0])); p += 4
        elif t == 3: out.append((t, struct.unpack_from('<f', d, p)[0])); p += 4
        elif t in (1, 6): out.append((t, struct.unpack_from('<3f', d, p))); p += 12
        else: return None
    return out, p


def decode(code):
    """-> list of (word index, opcode, name, operands) or None if the stream does not decode exactly"""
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
    if not all(48 <= c < 127 or c in b'_ :' for c in nb) or not (nb[:1].isalpha() or nb[:1] == b'_'): return None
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
    global NAMES
    import subprocess, re
    here = os.path.dirname(os.path.abspath(__file__))
    txt = subprocess.run([sys.executable, '-X', 'utf8', '-I', os.path.join(here, 'hp2_otidb.py'), path, 'dump'], capture_output=True, text=True, encoding='utf8').stdout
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
        if name.startswith('PUSH_') and args[0] == 0 and args[1] < len(c): note = '   ; const %r' % (c[args[1]][1],)
        elif name.startswith(('PUSH_', 'STORE_')): note = '   ; %s var %d' % ({0: 'local', 1: 'room/group', 2: 'chapter/global'}.get(args[0], 'scope %d' % args[0]), args[1])
        elif name in ('JZ', 'JMP'): note = '   ; -> %04d' % (i + 1 + args[0])
        elif name.startswith('CALL') and name != 'CALL5' and call_name(args[0], args[1]): note = '   ; ' + call_name(args[0], args[1])
        elif name == 'CALL5' and class_name(args[0], args[3]): note = '   ; create object (scope %d, index %d) of class %s' % (args[1], args[2], class_name(args[0], args[3]))
        elif name.startswith('OCALL'): note = '   ; command %d on object (scope %d, index %d)' % tuple(args)
        lines.append('  %04d  %02x %-12s %s%s' % (i, op, name, ' '.join('%d' % a for a in args), note))
    return '\n'.join(lines)


def main(a):
    if '--otidb' in a: i = a.index('--otidb'); load_otidb(a[i + 1]); del a[i:i + 2]
    if a[0] in ('dis', 'list'):
        d = open(a[1], 'rb').read(); ss = scripts(d)
        cov = sum(s['end'] - s['off'] for s in ss)
        print('# %s: %d bytes, %d scripts, %d bytes (%.1f%%) inside script records, first at 0x%x' % (os.path.basename(a[1]), len(d), len(ss), cov, 100.0 * cov / max(1, len(d)), ss[0]['off'] if ss else 0))
        for s in ss:
            if a[0] == 'list': print('%06x %-48s %6d words %4d consts' % (s['off'], s['name'], s['words'], len(s['consts'])))
            elif len(a) < 3 or s['name'] == a[2]: print(fmt(s))
    elif a[0] == 'calls':
        # hp2_hpb.py calls <file or dir> <Manager.Command> [max] : list calls with their constant arguments
        want = a[2]; lim = int(a[3]) if len(a) > 3 else 40; shown = 0; total = 0
        paths = [a[1]] if os.path.isfile(a[1]) else [os.path.join(r, f) for r, _, fs in os.walk(a[1]) for f in sorted(fs) if f.endswith('.hpb')]
        for path in paths:
            d = open(path, 'rb').read()
            for sc in scripts(d):
                st = []; bound = {}
                for i, op, name, args in sc['ins']:
                    if name == 'ARGS': st = []; bound = {}
                    elif name.startswith('PUSH_'):
                        st.append(sc['consts'][args[1]][1] if args[0] == 0 and args[1] < len(sc['consts']) else 'var(%d,%d)' % tuple(args))
                    elif name in ('FNEG', 'INEG') and st and isinstance(st[-1], (int, float)): st[-1] = -st[-1]
                    elif name.startswith('ARG_'):
                        k = 3 if name in ('ARG_vec3', 'ARG_colour') else (2 if name == 'ARG_obj' else 1)
                        v = st[-k:]; del st[-k:]
                        bound[args[0]] = v[0] if k == 1 and v else tuple(v)
                    elif name.startswith('CALL') and name != 'CALL5':
                        nm = call_name(args[0], args[1])
                        if nm.split('(')[0] == want:
                            total += 1
                            if shown < lim:
                                pn = [q.split(':')[0].strip() for q in nm.split('(', 1)[1].rsplit(')', 1)[0].split(',')] if '(' in nm else []
                                print('%s:%s  %s' % (os.path.basename(path), sc['name'], ', '.join('%s=%r' % (pn[k] if k < len(pn) else k, (round(v, 4) if isinstance(v, float) else v)) for k, v in sorted(bound.items()))))
                                shown += 1
                        st = []; bound = {}
        print('total calls of %s: %d' % (want, total))
    elif a[0] == 'census':
        created = Counter(); ops = Counter(); calls = Counter(); ocalls = Counter(); c = Counter(); run = Counter(); ctype = Counter(); gaps = 0; tot = 0
        for r, _, fs in os.walk(a[1]):
            for f in sorted(fs):
                if not f.endswith('.hpb'): continue
                d = open(os.path.join(r, f), 'rb').read(); ss = scripts(d)
                c['files'] += 1; c['scripts'] += len(ss); c['files without scripts'] += not ss
                tot += len(d); gaps += len(d) - sum(s['end'] - s['off'] for s in ss)
                for s in ss:
                    c['code words'] += s['words']; c['constants'] += len(s['consts'])
                    for t, v in s['consts']: ctype[t] += 1
                    prev = None
                    for i, op, name, args in s['ins']:
                        ops[(op, name)] += 1
                        if name.startswith('CALL') and name != 'CALL5': calls[(args[0], args[1])] += 1
                        elif name.startswith('OCALL'): ocalls[args[2]] += 1
                        elif name == 'CALL5': created[class_name(args[0], args[3]) or (args[0], args[3])] += 1
                        if name == 'RUN_SCRIPT' and prev and prev[2] == 'PUSH_str' and prev[3][0] == 0 and prev[3][1] < len(s['consts']): run[s['consts'][prev[3][1]][1]] += 1
                        prev = (i, op, name, args)
        for k, v in sorted(c.items()): print('%-26s %d' % (k, v))
        print('bytes total %d, outside script records (headers, variable/object tables) %d' % (tot, gaps))
        print('constant types:', dict(ctype))
        print('opcodes used: %d of %d' % (len(ops), len(OPS)))
        for (op, name), v in sorted(ops.items()): print('   %02x %-12s %d' % (op, name, v))
        print('distinct system commands (target, method) called:', len(calls), ' targets:', sorted(set(k[0] for k in calls)))
        print('top system commands:', [(k, v, call_name(*k).split('(')[0]) for k, v in calls.most_common(40)])
        print('objects created (CALL5):', sum(created.values()), created.most_common(100))
        print('distinct object method ids:', len(ocalls), 'top:', ocalls.most_common(15))
        print('most-run scripts by name:', run.most_common(15))


if __name__ == '__main__':
    main(sys.argv[1:])
