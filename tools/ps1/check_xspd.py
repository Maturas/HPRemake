"""Validate the XSPD walker on every level WAD: the walk must end exactly at the chunk end.
python -I check_xspd.py <datdir> [-v]"""
import glob
import os
import struct
import sys
from collections import Counter

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import wad
import xspd

ok = bad = 0
fl = Counter()
tot = Counter()
for f in sorted(glob.glob(os.path.join(sys.argv[1], 'T*.WAD'))):
    d = open(f, 'rb').read()
    ch = wad.chunks(d)
    o, sz = ch['XSPD']
    sf = struct.unpack_from('<I', d, ch['XSPS'][0])[0]
    x = None
    try:
        x = xspd.Xspd(d, o, sz, sf)
        good = x.end == o + sz
    except Exception as e:
        good = False
        print(os.path.basename(f), 'EXC', repr(e)[:100])
    if good:
        ok += 1
        tot['models'] += len(x.models)
        tot['anims'] += len(x.anims)
        tot['wmodels'] += len(x.wmodels)
        if x.map:
            tot['chunks'] += x.map['nchunks']
            tot['actors'] += x.map['nactors']
        if '-v' in sys.argv:
            m = x.map or {}
            print(os.path.basename(f), hex(x.flags), 'models', len(x.models), 'anims', len(x.anims), 'wmodels',
                  len(x.wmodels), 'chunks', m.get('nchunks'), 'actors', m.get('nactors'), 'grid', m.get('gw'), m.get('gh'))
    else:
        bad += 1
        if x:
            print(os.path.basename(f), hex(x.flags), 'end', hex(x.end), 'chunk end', hex(o + sz), 'diff', o + sz - x.end)
    if x:
        fl[hex(x.flags)] += 1
print('ok', ok, 'bad', bad, dict(fl))
print(dict(tot))
