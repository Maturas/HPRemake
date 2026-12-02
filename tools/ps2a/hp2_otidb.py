"""hp2_otidb.py <binaryotidb.bin> [enums|types|type <name>|probe] - HP2 PS2 script 'Object Type Info DB'
(generateddata/binaryotidb.bin): the enum tables and the script-visible object types with their commands and
parameters; gives names to the (target, method) ids used by the CALL/OCALL opcodes in .hpb files."""
import struct, sys
d = open(sys.argv[1], 'rb').read()
def s(p):
    n, = struct.unpack_from('<I', d, p); return d[p + 4:p + 4 + n - 1].decode('latin1'), p + 4 + n
def u32(p): return struct.unpack_from('<I', d, p)[0], p + 4
p = 0; ne, p = u32(p); enums = []
for i in range(ne):
    name, p = s(p); a, p = u32(p); n, p = u32(p); vals = []
    for k in range(n): v, p = s(p); vals.append(v)
    enums.append((name, a, vals))
cmd = sys.argv[2] if len(sys.argv) > 2 else 'enums'
if cmd == 'enums':
    print('enums', ne, 'total values', sum(len(e[2]) for e in enums), 'end offset 0x%x of 0x%x' % (p, len(d)))
    for name, a, vals in enums: print('%-34s %3d  %s' % (name, len(vals), ', '.join(vals[:6]) + (' ...' if len(vals) > 6 else '')))
elif cmd == 'probe':
    print('enum end 0x%x' % p)
    for i in range(p, p + 0x400, 16):
        b = d[i:i + 16]; print('%06x  %-48s %s' % (i, b.hex(' '), ''.join(chr(x) if 32 <= x < 127 else '.' for x in b)))
# ---- type hierarchy: u32 top-level count; each: name, u32 child count, children (name, u32 flag)
nt, p = u32(p); tree = []
for i in range(nt):
    name, p = s(p); nc, p = u32(p); kids = []
    for k in range(nc): kn, p = s(p); fl, p = u32(p); kids.append((kn, fl))
    tree.append((name, kids))
tree_end = p
if cmd == 'tree':
    print('top-level types', nt, 'children', sum(len(k) for _, k in tree), 'end 0x%x' % p)
    for name, kids in tree: print('%-26s %s' % (name, ', '.join('%s%s' % (k, '*' if f else '') for k, f in kids)))
elif cmd == 'probe2':
    for i in range(p, p + 0x500, 16):
        b = d[i:i + 16]; print('%06x  %-48s %s' % (i, b.hex(' '), ''.join(chr(x) if 32 <= x < 127 else '.' for x in b)))
# ---- per-type command tables. type record: u32 ?, u32 command count; command: name, comment, u32 ?, u32 return
# type (9 = none), u32 parameter count; parameter: name, comment, u32 type, [u32 enum index if type 2],
# then default / minimum / maximum, each u32 present-flag + value of that type
# value types: 0 bool, 1 colour (3 floats), 2 enum, 3 float, 4 int, 6 vector (3 floats), 8 string
def param(p):
    name, p = s(p); com, p = s(p); t, p = u32(p); en = None; vals = []
    if t in (2, 5): en, p = u32(p)          # 2: enum index, 5: object type index
    for k in range(3):                      # default, minimum, maximum: u32 present flag + value
        has, p = u32(p); v = None
        if t == 5 and k == 0: v, p = u32(p)          # object reference: value field always present
        elif has:
            if t in (7, 8): v, p = s(p)
            elif t in (1, 6): v = struct.unpack_from('<3f', d, p); p += 12
            elif t == 3: v = struct.unpack_from('<f', d, p)[0]; p += 4
            else: v, p = u32(p)
        vals.append(v)
    return (name, com, t, en, vals[0], vals[1], vals[2]), p
types = []; p = tree_end; TRACE = []
def cmds_at(p):
    nc, p = u32(p); cmds = []
    for ci in range(nc):
        p0 = p; cn, p = s(p); cc, p = s(p); x, p = u32(p); rt, p = u32(p); npar, p = u32(p); ps = []
        TRACE.append('%x %s x=%d ret=%d npar=%d' % (p0, cn, x, rt, npar))
        for k in range(npar): p1 = p; pr, p = param(p); ps.append(pr); TRACE.append('    %x %s t=%d en=%s %r' % (p1, pr[0], pr[2], pr[3], pr[4:]))
        cmds.append((cn, cc, x, rt, ps))
    return cmds, p
try:
    n2, p = u32(p)
    for name, kids in tree:
        nk, p = u32(p)
        for k in range(nk):
            z, p = s(p); c, p = cmds_at(p); types.append((kids[k][0] if k < len(kids) else 'kid %d' % k, name, c))
        c, p = cmds_at(p); types.append((name, None, c))
except Exception as ex:
    print('PARSE STOPPED at 0x%x after %d types: %r' % (p, len(types), ex)); print(chr(10).join(TRACE[-6:])[:1500])
if cmd == 'types':
    print('types parsed', len(types), 'commands', sum(len(t[2]) for t in types), 'end 0x%x of 0x%x' % (p, len(d)))
    for i, (name, a, cmds) in enumerate(types): print('%3d %-30s parent %-14s commands %d  %s' % (i, name, a, len(cmds), ', '.join(c[0] for c in cmds[:4])))
elif cmd == 'type':
    for i, (name, a, cmds) in enumerate(types):
        if name == sys.argv[3]:
            for k, (cn, cc, x, rt, ps) in enumerate(cmds):
                print('%3d %s(%s) -> %d' % (k, cn, ', '.join('%s:%d%s' % (q[0], q[2], '=%r' % (q[4],) if q[4] is not None else '') for q in ps), rt))

def tables():
    """-> (enums, top-level list [(name, commands)], object classes {name: commands}) for other tools"""
    top = [(n, c) for n, par, c in types if par is None]
    return enums, top, {n: c for n, par, c in types if par is not None}
if cmd == 'dump':
    for i, (name, par, cmds) in enumerate(types):
        print('== %s%s (%d commands)' % (name, ' : ' + par if par else '', len(cmds)))
        for k, (cn, cc, x, rt, ps) in enumerate(cmds):
            print('  %3d %s(%s) -> %d' % (k, cn, ', '.join('%s:%d' % (q[0], q[2]) for q in ps), rt))
