"""hp1_btga.py - HP1 PS2 .btga texture -> PNG (all HOGs, de-duplicated by content).

.btga layout (all 22,164 files on the disc follow it; field meanings from consistency across files):
  0x00 u32 id/hash            0x04 u32 1           0x08 u32 second hash/id   0x0C u32 3
  0x10 u32 size - 0x20         0x14 u32 0x80 = offset of pixel data
  0x18 u32 pixel bytes         0x1C u32 CLUT bytes (0x40 / 0x80 / 0x400)
  0x20 u64 GS TEX0 register (TBW, PSM 0x13 PSMT8 / 0x14 PSMT4, TW, TH, TCC, CPSM=CT32, CSM1, CLD)
  0x48 u16,u16 pixel upload rect, 0x4C u16 upload DBW, 0x4E u16 upload PSM (0 = PSMCT32 = swizzled), 0x50 u32 pixel QWC
  0x54 u16,u16 CLUT upload rect, 0x58 u32 CLUT DBW, 0x5C u32 CLUT QWC ; 0x60.. 0xAF padding/misc
  0xA0 pixels (PSMCT32-swizzled), then CLUT (RGBA8888, alpha 0x80 = opaque, CSM1 order for 256 colours)
CLI: hp1_btga.py <hog-root-dir> <out-dir>      (walks every .HOG under the root, reads entries in place)
     hp1_btga.py --file <x.btga> <out.png>
"""
import hashlib, os, struct, sys
import numpy as np
from PIL import Image
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import gsmem


def csm1(pal):
    pal = pal.copy()
    for b in range(0, len(pal) - 23, 32):
        t = pal[b + 8:b + 16].copy(); pal[b + 8:b + 16] = pal[b + 16:b + 24]; pal[b + 16:b + 24] = t
    return pal


def alpha(rgba):
    rgba = rgba.copy()
    if rgba[..., 3].max() == 0: rgba[..., 3] = 255     # alpha unused -> opaque
    else: rgba[..., 3] = np.minimum(rgba[..., 3].astype(np.int32) * 2, 255)   # GS alpha 0x80 = 1.0
    return rgba


def decode(d):
    ver, = struct.unpack_from('<I', d, 0x0C)
    if ver == 2:            # 1 file: no CLUT field, TEX0 at 0x1C, PSMCT32 pixels at 0x9C (linear upload)
        t0, t1 = struct.unpack_from('<II', d, 0x1C)
        w = 1 << ((t0 >> 26) & 0xf); h = 1 << ((t0 >> 30) | ((t1 & 3) << 2))
        px = np.frombuffer(d, np.uint8, w * h * 4, 0x9C).reshape(h, w, 4)
        return Image.fromarray(alpha(px)), dict(psm=(t0 >> 20) & 0x3f, w=w, h=h)
    if ver != 3 or struct.unpack_from('<I', d, 0x14)[0] != 0x80: raise ValueError('bad header')
    poff, psz, csz = struct.unpack_from('<III', d, 0x14)
    t0, t1 = struct.unpack_from('<II', d, 0x20)
    psm = (t0 >> 20) & 0x3f; tbw = (t0 >> 14) & 0x3f
    w = 1 << ((t0 >> 26) & 0xf); h = 1 << ((t0 >> 30) | ((t1 & 3) << 2))
    uw, uh, dbw, upsm = struct.unpack_from('<HHHH', d, 0x48)
    poff += 0x20                      # 0x80 + 0x20: pixel data starts at 0xA0
    if upsm == psm:                   # uploaded in its own format: linear, not swizzled (1 file)
        idx = np.zeros((h, w), np.uint8)
        idx[:uh, :uw] = np.frombuffer(d, np.uint8, uw * uh, poff).reshape(uh, uw)
    else:
        idx = gsmem.ct32_to_index(d[poff:poff + psz], uw, uh, dbw, psm, w, h, tbw)
    n = 256 if psm == 0x13 else 16
    pal = np.frombuffer(d, np.uint8, n * 4, poff + psz).reshape(n, 4)
    if n == 256: pal = csm1(pal)
    return Image.fromarray(alpha(pal)[idx]), dict(psm=psm, w=w, h=h)


def main(a):
    if a[0] == '--file':
        im, info = decode(open(a[1], 'rb').read()); im.save(a[2]); print(info); return
    from hog import Hog
    root, out = a
    seen = {}; ok = bad = 0; man = []
    from collections import Counter
    kinds = Counter()
    for dp, dn, fn in os.walk(root):
        for f in sorted(fn):
            if not f.upper().endswith('.HOG'): continue
            hp = os.path.join(dp, f); rel = os.path.relpath(hp, root).replace('\\', '/')
            h = Hog(hp)
            for e in h.entries:
                if not e.name.lower().endswith('.btga'): continue
                d = h.read(e); k = hashlib.sha1(d).hexdigest()[:16]
                if k not in seen:
                    dst = os.path.join(out, rel[:-4], *e.name[:-5].split('/')) + '.png'
                    try:
                        im, info = decode(d)
                        os.makedirs(os.path.dirname(dst), exist_ok=True); im.save(dst)
                        seen[k] = os.path.relpath(dst, out).replace('\\', '/'); ok += 1
                        kinds[(info['psm'], info['w'], info['h'])] += 1
                    except Exception as ex:
                        seen[k] = 'FAIL ' + str(ex); bad += 1
                man.append('%s:%s\t%s' % (rel, e.name, seen[k]))
            print(rel, 'unique so far', len(seen), flush=True)
    with open(os.path.join(out, 'manifest.tsv'), 'w') as w: w.write('\n'.join(man) + '\n')
    print('entries', len(man), 'unique', len(seen), 'png', ok, 'fail', bad)
    for k, v in sorted(kinds.items()): print('  psm %#x %dx%d: %d' % (k + (v,)))

if __name__ == '__main__':
    main(sys.argv[1:])
