"""bigf.py - EA "BIGF" archive reader (HP2 PS2: BIG/DATA.BIG, LOCALE.BIG, MOVIE.BIG, SOUND.BIG).

Layout (verified on all four archives):
  0x00 char[4] 'BIGF'
  0x04 u32 LE  archive size
  0x08 u32 BE  entry count
  0x0C u32 BE  header size (offset of first file data, approx.)
  0x10 entries: u32 BE offset, u32 BE size, char name[] NUL-terminated (backslash paths)
  then 'L228' + 4 zero bytes tag after the last entry.
Module: entries(path) -> [(name, offset, size)]; read(path, name); CLI: ls | extract <outdir> | census
"""
import os, struct, sys
from collections import Counter

def entries(path):
    with open(path, 'rb') as f:
        hd = f.read(16)
        assert hd[:4] == b'BIGF', hd[:4]
        size_le, = struct.unpack_from('<I', hd, 4)
        count, hsize = struct.unpack_from('>II', hd, 8)
        f.seek(0); d = f.read(hsize + 64)
    out, p = [], 16
    for _ in range(count):
        off, sz = struct.unpack_from('>II', d, p); p += 8
        e = d.index(b'\0', p)
        out.append((d[p:e].decode('latin1'), off, sz)); p = e + 1
    return out

def read(path, name):
    for n, o, s in entries(path):
        if n.lower() == name.lower():
            with open(path, 'rb') as f:
                f.seek(o); return f.read(s)
    raise KeyError(name)

def main(a):
    path, cmd = a[0], a[1]
    es = entries(path)
    if cmd == 'ls':
        for n, o, s in es: print('%10d %10d %s' % (o, s, n))
    elif cmd == 'census':
        c, b = Counter(), Counter()
        for n, o, s in es:
            ext = os.path.splitext(n)[1].lower(); c[ext] += 1; b[ext] += s
        print(os.path.basename(path), 'entries', len(es), 'bytes', sum(b.values()))
        for e, k in c.most_common(): print('  %-8s %6d %12d' % (e, k, b[e]))
    elif cmd == 'extract':
        with open(path, 'rb') as f:
            for n, o, s in es:
                dst = os.path.join(a[2], *n.replace(chr(92), '/').split('/'))
                os.makedirs(os.path.dirname(dst), exist_ok=True)
                f.seek(o)
                with open(dst, 'wb') as w: w.write(f.read(s))
        print('extracted', len(es))

if __name__ == '__main__':
    main(sys.argv[1:])
