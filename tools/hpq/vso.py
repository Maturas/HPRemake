r"""HPQ PC front-end script objects ('JBOF' = FOBJ reversed, .vso, 110 files) - header/symbol survey.

Header (LE, 0x58 bytes):
  0x00 'JBOF'  0x04 u32 1  0x08 u32 CRC32-0 hash of the screen/script name (see flow.py for the hash)
  0x0C (u32 off, u32 size) code        - CFECK_VM bytecode (variable-length, stack machine; NOT decoded)
  0x14 (off, size) data               - initialised data: layer-object descriptors (reversed 4CC chunks
                                          'LLUN' NULL, 'TNVO' OVNT, 'TRPS' SPRT, 'TXET' TEXT, 'EZIS' SIZE, 'SOP' POS ...)
  0x1C (off, size) string literals    - debug/printf strings
  0x24 (u32 0, u32 size) bss
  0x2C (off, size) reloc table A {u32 offset, u32 4}   (fix-ups into code)
  0x34 (off, size) reloc table B {u32 offset, u32 4}
  0x3C u32 export table offset (0x58)   0x40 u32 import table offset   0x44 u32 symbol-name base   0x48 u32 names size
  0x4C u16 total symbols, u16 exports, 0x50 u16 imports, u16 relocA count, 0x54 u32 relocB count
Exports: {u32 nameOff, u32 nameHash, u32 value (offset in its section), u32 kind (0x440 = function, 0x810 = data)}
Imports: {u32 nameOff, u32 nameHash, u32 0}   - the native FECK library (DataStore_*, LayerObj_*, Memcard_*, General_* ...)
Name hash = zlib.crc32(name, 0xFFFFFFFF) ^ 0xFFFFFFFF (verified on every symbol by this tool).
Usage: python -I vso.py survey <ccd root> [out.tsv]     (names/counts only)
"""
import collections, os, re, struct, sys, zlib

M = 0xFFFFFFFF
H = lambda b: zlib.crc32(b, M) ^ M


def parse(d):
    assert d[:4] == b'JBOF'
    ver, nh = struct.unpack_from('<2I', d, 4)
    sec = {k: struct.unpack_from('<2I', d, o) for k, o in
           (('code', 0x0C), ('data', 0x14), ('str', 0x1C), ('bss', 0x24), ('relA', 0x2C), ('relB', 0x34))}
    eo, io, nb, ns = struct.unpack_from('<4I', d, 0x3C)
    tot, ne, ni, ra = struct.unpack_from('<4H', d, 0x4C)
    nm = lambda o: d[nb + o:d.index(b'\0', nb + o)].decode('latin1')
    exp = []
    for i in range(ne):
        no, hh, val, kind = struct.unpack_from('<4I', d, eo + 16 * i)
        assert H(nm(no).encode('latin1')) == hh
        exp.append((nm(no), val, kind))
    imp = []
    for i in range(ni):
        no, hh, z = struct.unpack_from('<3I', d, io + 12 * i)
        assert H(nm(no).encode('latin1')) == hh
        imp.append(nm(no))
    so, sz = sec['data']
    chunks = collections.Counter(m.group()[::-1].decode() for m in re.finditer(rb'(?:LLUN|TNVO|TRPS|TXET|EZIS|UNEM|TRAP|HSAH)', d[so:so + sz]))
    so, sz = sec['str']
    nstr = len([s for s in d[so:so + sz].split(b'\0') if s])
    return dict(hash=nh, sec=sec, exp=exp, imp=imp, chunks=chunks, nstr=nstr)


def main():
    root = sys.argv[2]; out = sys.argv[3] if len(sys.argv) > 3 else None
    rows = []; bad = 0; ex = collections.Counter(); imps = collections.Counter(); ch = collections.Counter(); impsets = set()
    for r, _, fs in os.walk(root):
        for f in sorted(fs):
            if not f.lower().endswith('.vso'): continue
            p = os.path.join(r, f)
            try:
                v = parse(open(p, 'rb').read())
            except Exception as e:
                bad += 1; print('FAIL', f, repr(e)); continue
            for n, _, k in v['exp']: ex[(n, k)] += 1
            imps[len(v['imp'])] += 1; impsets.add(tuple(v['imp'])); ch.update(v['chunks'])
            funcs = [n for n, _, k in v['exp'] if k == 0x440]
            rows.append('%s\t%s\t%d\t%d\t%d\t%s' % (os.path.relpath(p, root), '%08x' % v['hash'], v['sec']['code'][1],
                                                    v['sec']['data'][1], v['nstr'], ','.join(funcs)))
    print('vso', len(rows), 'failures', bad, 'import-table sizes', dict(imps), 'distinct import tables', len(impsets))
    print('exported functions (name: files):', ', '.join('%s:%d' % (n, c) for (n, k), c in ex.most_common() if k == 0x440))
    print('exported data:', ', '.join('%s:%d' % (n, c) for (n, k), c in ex.most_common() if k != 0x440))
    print('data chunks:', dict(ch))
    if out: open(out, 'w').write('file\tnamehash\tcode\tdata\tstrings\tfunctions\n' + '\n'.join(rows) + '\n')


if __name__ == '__main__':
    main()
