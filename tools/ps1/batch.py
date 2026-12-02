"""Run wad_export over every level WAD of one game and write a census.

  python -I batch.py <game dir: work/hpN_ps1> [--streams-for T1L1M001.WAD] [--light]

Outputs work/<game>/wad/<WAD name>/... (atlas.png, vram.png, world.obj, models/, snd/, preview_*.png)
and work/<game>/census.tsv (one row per WAD) + census_failures.txt.
--light skips sound decoding (pure-Python ADPCM is slow) and model OBJs.
"""
import glob
import os
import sys
import time
import traceback

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import wad_export

game = sys.argv[1]
streams_for = sys.argv[sys.argv.index('--streams-for') + 1] if '--streams-for' in sys.argv else None
light = '--light' in sys.argv
rows = []
fails = []
t0 = time.time()
for f in sorted(glob.glob(os.path.join(game, 'dat', 'T*.WAD'))):
    name = os.path.basename(f)[:-4]
    opts = {'tex', 'world', 'preview'}
    if not light:
        opts |= {'snd', 'models'}
    if streams_for and os.path.basename(f) == streams_for:
        opts.add('streams')
    try:
        c = wad_export.export(f, os.path.join(game, 'wad', name), opts)
        rows.append(c)
    except Exception:
        fails.append(name + '\n' + traceback.format_exc())
    print(name, round(time.time() - t0), 's', flush=True)
keys = []
for r in rows:
    for k in r:
        if k not in keys:
            keys.append(k)
with open(os.path.join(game, 'census.tsv'), 'w') as fo:
    fo.write('\t'.join(keys) + '\n')
    for r in rows:
        fo.write('\t'.join(str(r.get(k, '')) for k in keys) + '\n')
with open(os.path.join(game, 'census_failures.txt'), 'w') as fo:
    fo.write('\n'.join(fails))
print('done', len(rows), 'ok', len(fails), 'failed')
