"""HPQ PC 'FKNL' (.ccd) container survey. Reuses tools/ps2b/pkg.py refpack (read-only import).
Header (LE): 'FKNL', u32 ver(2), u32 data_off, u32 usize, u32 csize, u32 count, u32 flags, 4 bytes;
@0x20: u32 names_off, u32 0x28, u32 entries_off, u32 names_off, u32 count, u32 0; entries {u32 name_ofs, u32 off, u32 size, u32 size2}
Body at data_off: RefPack (0x15FB / BE size) when csize != usize, else raw.
Usage: python -I fknl.py <app root> <out tsv> [extract_dir]"""
import os, sys, struct, collections
sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'ps2b'))
from pkg import refpack


def parse(d):
    assert d[:4] == b'FKNL'
    ver, doff, usz, csz, cnt, fl = struct.unpack_from('<6I', d, 4)
    noff, _, eoff = struct.unpack_from('<3I', d, 0x20)
    body = d[doff:doff + csz]
    if csz != usz:
        body, s = refpack(body)
    ents = []
    for i in range(cnt):
        no, off, sz, sz2 = struct.unpack_from('<4I', d, eoff + 16 * i)
        nm = d[no:d.index(b'\0', no)].decode('latin1')
        ents.append((nm, off, sz, sz2))
    return ver, usz, csz, body, ents


def main():
    root, tsv = sys.argv[1:3]
    ex = sys.argv[3] if len(sys.argv) > 3 else None
    ext = collections.defaultdict(lambda: [0, 0, collections.Counter()])
    rows = []; bad = []
    for r, ds, fs in os.walk(root):
        for f in fs:
            if not f.lower().endswith('.ccd'): continue
            p = os.path.join(r, f); rel = os.path.relpath(p, root)
            d = open(p, 'rb').read()
            try:
                ver, usz, csz, body, ents = parse(d)
            except Exception as e:
                bad.append((rel, repr(e))); continue
            if len(body) != usz: bad.append((rel, 'size %d/%d' % (len(body), usz)))
            for nm, off, sz, sz2 in ents:
                blob = body[off:off + sz]
                e = os.path.splitext(nm)[1].lower()
                ext[e][0] += 1; ext[e][1] += sz; ext[e][2][blob[:4]] += 1
                rows.append('%s\t%s\t%d\t%d\t%s' % (rel, nm, sz, sz2, blob[:4].hex()))
                if ex:
                    q = os.path.join(ex, rel, nm.replace(':', '_'))
                    os.makedirs(os.path.dirname(q), exist_ok=True)
                    open(q, 'wb').write(blob)
    open(tsv, 'w').write('\n'.join(rows))
    print('entries', len(rows), 'bad', len(bad), bad[:5])
    for e, (n, s, m) in sorted(ext.items(), key=lambda x: -x[1][1]):
        print('%-8s %5d %8.1f MB  %s' % (e, n, s / 1e6, [(k, v) for k, v in m.most_common(3)]))


main()
