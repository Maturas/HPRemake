"""hp1_bmsh.py - HP1 PS2 .bmsh mesh -> Wavefront OBJ (geometry + UVs) and a wireframe preview PNG.

.bmsh = a relocatable header (ids, pointer fields, material/texture names such as "at_xxx.tga", bounding data)
followed by VIF command streams, one batch per VU1 call:
  STCYCL 1,1; UNPACK V4-32 x1 @0      GIF tag (NLOOP = index count, EOP)
  STCYCL 1,1; UNPACK V4-8 unsigned xN @1   strip index list: pairs of qwords (4 vertex offsets*4 | 4 flags),
                                           flag 1 = no drawing kick (strip (re)start), 0 = draw triangle
  STROW/STMASK; STCYCL 1,4 (wl 1, cl 4): UNPACK V3-32 @0x1B (position, float)
  STCYCL 1,4: UNPACK V4-8 @0x1C (normal, signed byte /127)  ; UNPACK S-8 @0x1D (masked; skin/aux)
  MSCAL 0x15 ; STROW/STMASK; UNPACK V2-32 @0x1E (UV, float) ; NOPs
CLI: hp1_bmsh.py <file.bmsh> <out.obj> [preview.png]
"""
import os, struct, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp2_vif as V


def batches(d):
    """Yield dict(pos, uv, idx, flags) for every VU batch in every VIF stream of the file."""
    p = 0
    while True:
        p = d.find(struct.pack('<II', 0x01000101, 0x6c018000), p)
        if p < 0 or p % 4:
            if p < 0: return
            p += 1; continue
        cur = {}; last = p
        for o, c, n, imm, pay, ln, t in V.walk(d, p, len(d)):
            last = o + 4 + ln
            if 'UNKNOWN' in t: break
            if c & 0x60 != 0x60: continue
            vn, vl = (c >> 2) & 3, c & 3; addr = imm & 0x3ff; n = n or 256
            if (vn, vl, addr) == (3, 0, 0) and cur.get('idx') is not None:
                yield cur; cur = {}
            if (vn, vl, addr) == (3, 2, 1):
                b = np.frombuffer(d, np.uint8, n * 4, pay).reshape(-1, 2, 4)
                cur['idx'] = (b[:, 0, :].ravel() // 4).astype(int); cur['flags'] = b[:, 1, :].ravel()
            elif (vn, vl) == (2, 0):                     # @0x1B in rigid meshes
                cur['pos'] = np.frombuffer(d, '<f4', n * 3, pay).reshape(n, 3)
            elif (vn, vl) == (1, 0):
                cur['uv'] = np.frombuffer(d, '<f4', n * 2, pay).reshape(n, 2)
        if cur.get('idx') is not None: yield cur
        p = max(last, p + 4)


def triangles(idx, flags):
    tris = []; run = 0
    for i, (v, f) in enumerate(zip(idx, flags)):
        if f and (i == 0 or not flags[i - 1]): run = 0      # first no-kick vertex after drawn ones = new strip
        run += 1
        if not f and run >= 3:
            a, b, c = idx[i - 2], idx[i - 1], v
            if (run % 2) == 0: a, b = b, a
            if len({a, b, c}) == 3: tris.append((a, b, c))
    return tris


def to_obj(d, out):
    vs, vts, fs = [], [], []; base = 0; nb = 0
    for b in batches(d):
        if 'idx' not in b or 'pos' not in b: continue
        pos = b['pos']; uv = b.get('uv', np.zeros((len(pos), 2), np.float32))
        vs += pos.tolist(); vts += uv.tolist()
        fs += [(a + base, c + base, e + base) for a, c, e in triangles(b['idx'], b['flags']) if max(a, c, e) < len(pos)]
        base += len(pos); nb += 1
    with open(out, 'w') as w:
        w.write('# %s batches %d\n' % (os.path.basename(out), nb))
        for x, y, z in vs: w.write('v %.5f %.5f %.5f\n' % (x, y, z))
        for u, v in vts: w.write('vt %.5f %.5f\n' % (u, 1 - v))
        for a, b, c in fs: w.write('f %d/%d %d/%d %d/%d\n' % (a + 1, a + 1, b + 1, b + 1, c + 1, c + 1))
    return np.array(vs), fs, nb


def preview(vs, fs, png, size=512):
    from PIL import Image, ImageDraw
    im = Image.new('RGB', (size * 2, size), 'white'); dr = ImageDraw.Draw(im)
    for k, (ax, ay) in enumerate(((0, 1), (2, 1))):            # front (x,y) and side (z,y)
        p = vs[:, [ax, ay]]; lo = p.min(0); sc = (size - 20) / max((p.max(0) - lo).max(), 1e-6)
        q = (p - lo) * sc + 10; q[:, 1] = size - q[:, 1]; q[:, 0] += k * size
        for a, b, c in fs:
            dr.polygon([tuple(q[a]), tuple(q[b]), tuple(q[c])], outline=(0, 0, 0))
    im.save(png)


if __name__ == '__main__' and sys.argv[1] != '--census':
    d = open(sys.argv[1], 'rb').read()
    vs, fs, nb = to_obj(d, sys.argv[2])
    print('batches', nb, 'vertices', len(vs), 'triangles', len(fs))
    if len(sys.argv) > 3 and len(vs): preview(vs, fs, sys.argv[3])


def census(root):
    """hp1_bmsh.py --census <disc-root>: classify every unique .bmsh in every HOG (rigid / skinned / no VIF)."""
    import hashlib
    from collections import Counter
    from hog import Hog
    seen = set(); c = Counter(); tris = 0; verts = 0
    for dp, dn, fn in os.walk(root):
        for f in sorted(fn):
            if not f.upper().endswith('.HOG'): continue
            h = Hog(os.path.join(dp, f))
            for e in h.entries:
                if not e.name.lower().endswith('.bmsh'): continue
                d = h.read(e); k = hashlib.sha1(d).digest()
                if k in seen: continue
                seen.add(k); bs = list(batches(d))
                if not bs: c['no VIF stream'] += 1; continue
                rig = [b for b in bs if 'pos' in b]
                c['rigid' if len(rig) == len(bs) else 'skinned' if not rig else 'mixed'] += 1
                for b in rig: verts += len(b['pos']); tris += len(triangles(b['idx'], b['flags']))
    print('unique bmsh', len(seen), dict(c), 'rigid vertices', verts, 'rigid triangles', tris)

if __name__ == '__main__' and sys.argv[1] == '--census':
    census(sys.argv[2])
