"""hog_census.py <disc_dir> - census across all WART3.00 HOGs: per-archive counts, extension totals, unique files."""
import os, sys
from collections import Counter, defaultdict
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from hog import Hog
root = sys.argv[1]
ext_n, ext_b, uniq, uext = Counter(), Counter(), {}, Counter()
tot_c = tot_u = 0
for dp, dn, fn in os.walk(root):
    for f in sorted(fn):
        if not f.upper().endswith('.HOG'): continue
        h = Hog(os.path.join(dp, f))
        c = sum(e.csize or e.usize for e in h.entries); u = sum(e.usize for e in h.entries)
        tot_c += c; tot_u += u
        dirs = Counter(e.name.split('/')[0] if '/' in e.name else '.' for e in h.entries)
        print('%-28s %6d entries  packed %10d  unpacked %10d  dirs %s' % (os.path.relpath(os.path.join(dp, f), root), len(h.entries), c, u, dict(dirs.most_common(6))))
        for e in h.entries:
            x = os.path.splitext(e.name)[1].lower(); ext_n[x] += 1; ext_b[x] += e.usize
            k = (e.name.lower(), e.usize, e.csize)
            if k not in uniq:
                uniq[k] = f; uext[x] += 1
print('TOTAL packed', tot_c, 'unpacked', tot_u, 'entries', sum(ext_n.values()), 'unique(name,size,csize)', len(uniq))
for x, k in ext_n.most_common(): print('  %-8s %7d %13d  unique %6d' % (x, k, ext_b[x], uext[x]))
