"""unbig_all.py <BIG file> <outdir> - HP2 PS2: extract a BIGF archive, RefPack-decompress each entry, and
recurse into nested BIGF archives (.tpk texture packs) -> <outdir>/<name>.tpk.d/...  Prints a census."""
import os, struct, sys
from collections import Counter
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import refpack

def parse_big(d):
    # nested packs use the same header but both 'BIGF' (BE counts) variants are handled
    count, hsize = struct.unpack_from('>II', d, 8)
    p = 16; out = []
    for _ in range(count):
        off, sz = struct.unpack_from('>II', d, p); p += 8
        e = d.index(b'\0', p); out.append((d[p:e].decode('latin1'), off, sz)); p = e + 1
    return out

stats = Counter(); packed = Counter(); magic = {}
def emit(name, data, outdir, depth=0):
    raw = data
    data = refpack.unpack(data)
    ext = os.path.splitext(name)[1].lower()
    stats[(depth, ext)] += 1
    if raw is not data: packed[(depth, ext)] += 1
    magic.setdefault((depth, ext), Counter())[bytes(data[:4])] += 1
    dst = os.path.join(outdir, *name.replace(chr(92), '/').replace('<', '_').replace('>', '_').split('/'))
    if data[:4] == b'BIGF':
        for n, o, s in parse_big(data): emit(n, data[o:o + s], dst + '.d', depth + 1)
        return
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    with open(dst, 'wb') as w: w.write(data)

d = open(sys.argv[1], 'rb').read()
for n, o, s in parse_big(d): emit(n, d[o:o + s], sys.argv[2])
for (dep, ext), k in sorted(stats.items()):
    print('depth %d %-6s %6d  refpacked %6d  magics %s' % (dep, ext, k, packed[(dep, ext)], dict(magic[(dep, ext)].most_common(4))))
