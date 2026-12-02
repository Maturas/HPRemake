"""POTTER.DIR / POTTER.DAT archive (HP1 + HP2 PS1).
DIR: u32 count; count x { char name[12] (NUL padded); u32 size; u32 offset (into POTTER.DAT, 2048-aligned) }.
python -I potter_dir.py list|extract <discdir> [outdir]"""
import os, struct, sys
from collections import Counter

def entries(dirpath):
    d = open(dirpath, 'rb').read()
    n = struct.unpack_from('<I', d, 0)[0]
    assert 4 + n * 20 == len(d), (n, len(d))
    out = []
    for i in range(n):
        name, size, off = struct.unpack_from('<12sII', d, 4 + i * 20)
        out.append((name.split(b'\0')[0].decode('ascii'), size, off))
    return out

def main():
    cmd, disc = sys.argv[1], sys.argv[2]
    ents = entries(os.path.join(disc, 'POTTER.DIR'))
    datsize = os.path.getsize(os.path.join(disc, 'POTTER.DAT'))
    if cmd == 'list':
        ext = Counter(); extsz = Counter()
        for n, s, o in ents:
            e = n.rsplit('.', 1)[-1] if '.' in n else ''
            ext[e] += 1; extsz[e] += s
            if len(sys.argv) > 3: print('%-14s %9d @%09X' % (n, s, o))
        print(len(ents), 'entries; DAT size', datsize, 'sum sizes', sum(s for _, s, _ in ents))
        for e, c in sorted(ext.items(), key=lambda x: -extsz[x[0]]):
            print('  .%-4s %5d files %11d bytes' % (e, c, extsz[e]))
        # alignment / ordering / gaps
        srt = sorted(ents, key=lambda x: x[2])
        print('  all offsets %2048==0:', all(o % 2048 == 0 for _, _, o in ents), ' sorted by name:', [e[0] for e in ents] == sorted(e[0] for e in ents),
              ' sorted by offset:', ents == srt)
        gap = 0
        for a, b in zip(srt, srt[1:]):
            end = (a[2] + a[1] + 2047) // 2048 * 2048
            if end != b[2]: gap += 1
        print('  non-contiguous neighbours:', gap, ' last end', srt[-1][2] + srt[-1][1])
    else:
        out = sys.argv[3]; os.makedirs(out, exist_ok=True)
        with open(os.path.join(disc, 'POTTER.DAT'), 'rb') as f:
            for n, s, o in ents:
                f.seek(o)
                open(os.path.join(out, n), 'wb').write(f.read(s))
        print('extracted', len(ents))

main()
