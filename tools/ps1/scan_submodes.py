"""Scan every sector's XA subheader in a file extent (or whole disc) and print runs of equal (submode&0x6E, form) class.
python -I scan_submodes.py <image.bin> [/PATH]"""
import sys
sys.path.insert(0, __import__('os').path.dirname(__file__))
from psxdisc import Disc, SECTOR
d = Disc(sys.argv[1])
if len(sys.argv) > 2:
    e = d.find(sys.argv[2]); lo, hi = e['lba'], e['lba'] + d.nsectors(e)
else:
    lo, hi = 0, d.nsec
d.f.seek(lo * SECTOR)
runs = []; cur = None; start = lo
from collections import Counter
cnt = Counter()
for lba in range(lo, hi):
    s = d.f.read(SECTOR)
    sh = s[16:20]
    cls = ('F2' if sh[2] & 0x20 else 'F1') + ('A' if sh[2] & 4 else '') + ('V' if sh[2] & 2 else '') + ('D' if sh[2] & 8 else '')
    cnt[(cls, sh[0], sh[1], sh[3])] += 1
    if cls != cur:
        if cur is not None: runs.append((start, lba - start, cur))
        cur = cls; start = lba
runs.append((start, hi - start, cur))
print('runs:', len(runs))
for r in runs[:60]: print(r)
print('classes (form/flags, file, channel, coding):')
for k, v in sorted(cnt.items(), key=lambda x: -x[1])[:40]: print(k, v)
