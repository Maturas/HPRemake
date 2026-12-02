"""hp2_hpm.py - HP2 PS2 'HPML' model (.hpm) reader -> Wavefront OBJ.

Header (16 bytes): 'HPML', u16 version (0x011D), u16 node count, u16 material count, u16 mesh count,
                   u32 offset of the table area (= end of the geometry area that starts at 0x10).
Geometry area: PS2 VIF1 code streams, ready to be DMA'd to VU1. One draw batch (max 62 vertices) is
    UNPACK V3-32  addr 1+TOPS       n * float xyz
    STMASK 0x3f3f3f3f, UNPACK S-8 masked addr 0+TOPS, n+1 bytes: [0] = 0x80|n batch header, [1..n] go to the W
                                    field of the position rows: 0x80 = do not draw the triangle that ends at
                                    this vertex (strip restart), 0x00 / 0x20 = draw (0x20 = other winding)
    STMASK 0x60606060, UNPACK V2-16 masked addr 1+n+TOPS    n * (u, v) s16, 4096 = 1.0 (z,w come from STCOL/STROW)
    UNPACK V3-8  addr 1+2n+TOPS     n * signed normal (127 = 1.0)       [props / characters]
    UNPACK V4-8 unsigned            n * RGBA vertex colour (0x80 = 1.0)  [rooms]
    UNPACK V4-16 unsigned addr 1+3n n * skin data (characters)
    MSCAL 2                         run the VU1 program
Rooms keep the normal/colour arrays in separate blocks that a DMA chain stitches in.
Table area: material records (colour floats + source texture path string), mesh records (name, bbox, vertex
remap lists) and node records (4x4 float matrix, parent index, bbox, name).

CLI: hp2_hpm.py info <file.hpm>
     hp2_hpm.py obj <file.hpm> <out.obj>
     hp2_hpm.py census <dir>            every .hpm: batches / vertices / triangles, failures
"""
import os, re, struct, sys
from collections import Counter
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp2_vif


def header(d):
    magic, ver, nodes, mats, meshes, tab = struct.unpack_from('<4sHHHHI', d, 0)
    assert magic == b'HPML'
    return dict(version=ver, nodes=nodes, materials=mats, meshes=meshes, table=tab)


def batches(d, end):
    """scan the geometry area for position unpacks and collect the arrays that follow up to MSCAL"""
    out = []; p = 0x10
    while p + 4 <= end:
        w, = struct.unpack_from('<I', d, p)
        if (w & 0xff00ffff) != 0x68008001: p += 4; continue
        n = (w >> 16) & 0xff
        if n == 0 or p + 4 + n * 12 > end: p += 4; continue
        pos = np.frombuffer(d, '<f4', n * 3, p + 4).reshape(n, 3)
        if not np.isfinite(pos).all() or np.abs(pos).max() > 1e6: p += 4; continue
        b = dict(off=p, n=n, pos=pos, flags=None, uv=None, nrm=None, col=None, skin=None)
        last = p + 4 + n * 12
        for o, cmd, num, imm, pay, ln, txt in hp2_vif.walk(d, p + 4 + n * 12, end):
            last = pay + ln
            if cmd == 0x14 or 'UNKNOWN' in txt: break
            if cmd & 0x60 != 0x60: continue
            vn = (cmd >> 2) & 3; vl = cmd & 3; num = num or 256
            if (vn, vl) == (2, 0): last = o; break                       # next batch without MSCAL
            if (vn, vl) == (0, 2) and num == n + 1: b['flags'] = np.frombuffer(d, 'u1', n, pay + 1); b['hdr'] = d[pay]
            elif (vn, vl) == (1, 1) and num == n: b['uv'] = np.frombuffer(d, '<i2', n * 2, pay).reshape(n, 2) / 4096.0
            elif (vn, vl) == (2, 2) and num == n: b['nrm'] = np.frombuffer(d, 'i1', n * 3, pay).reshape(n, 3) / 127.0
            elif (vn, vl) == (3, 2) and num == n: b['col'] = np.frombuffer(d, 'u1', n * 4, pay).reshape(n, 4)
            elif (vn, vl) == (3, 1) and num == n: b['skin'] = np.frombuffer(d, '<u2', n * 4, pay).reshape(n, 4)
        out.append(b); p = max(last, p + 4) & ~3
    return out


def strings(d, start):
    return [m.group().decode('latin1') for m in re.finditer(rb'[\x20-\x7e]{4,}', d[start:])]


def tris(b):
    f = b['flags']; out = []
    if f is None: return out
    for i in range(2, b['n']):
        if f[i] & 0x80: continue
        a, c, e = i - 2, i - 1, i
        if ((i & 1) != 0) ^ bool(f[i] & 0x20): a, c = c, a
        out.append((a, c, e))
    return out


def to_obj(d, path):
    h = header(d); bs = batches(d, h['table'])
    nv = nt = 0
    with open(path, 'w') as w:
        w.write('# HPML v%d nodes %d materials %d meshes %d\n' % (h['version'], h['nodes'], h['materials'], h['meshes']))
        base = 1
        for k, b in enumerate(bs):
            w.write('g batch_%04d_%06x\n' % (k, b['off']))
            for x, y, z in b['pos']: w.write('v %.5f %.5f %.5f\n' % (x, y, z))
            uv = b['uv'] if b['uv'] is not None else np.zeros((b['n'], 2))
            for u, v in uv: w.write('vt %.5f %.5f\n' % (u, 1.0 - v))
            for a, c, e in tris(b):
                # drop degenerate stitches
                pa, pc, pe = b['pos'][a], b['pos'][c], b['pos'][e]
                if (pa == pc).all() or (pc == pe).all() or (pa == pe).all(): continue
                w.write('f %d/%d %d/%d %d/%d\n' % (base + a, base + a, base + c, base + c, base + e, base + e)); nt += 1
            base += b['n']; nv += b['n']
    return h, len(bs), nv, nt, bs


def main(a):
    if a[0] == 'info':
        d = open(a[1], 'rb').read(); h = header(d); bs = batches(d, h['table'])
        print(h, 'file size', len(d))
        allp = np.concatenate([b['pos'] for b in bs]) if bs else np.zeros((1, 3))
        print('batches', len(bs), 'strip vertices', sum(b['n'] for b in bs), 'triangles', sum(len(tris(b)) for b in bs))
        print('bbox min', allp.min(0), 'max', allp.max(0))
        print('arrays: flags %d uv %d normals %d colours %d skin %d' % tuple(sum(b[k] is not None for b in bs) for k in ('flags', 'uv', 'nrm', 'col', 'skin')))
        fl = Counter(); [fl.update(b['flags'].tolist()) for b in bs if b['flags'] is not None]; print('flag values', dict(fl))
        if any(b['uv'] is not None for b in bs):
            u = np.concatenate([b['uv'] for b in bs if b['uv'] is not None]); print('uv range', u.min(0), u.max(0))
        sk = [b['skin'] for b in bs if b['skin'] is not None]
        if sk: s = np.concatenate(sk); print('skin columns min', s.min(0), 'max', s.max(0), 'sample', s[:4].tolist())
        ss = strings(d, h['table']); print('table strings (%d):' % len(ss)); [print('   ', s) for s in ss[:int(a[2]) if len(a) > 2 else 40]]
    elif a[0] == 'obj':
        d = open(a[1], 'rb').read(); h, nb, nv, nt, _ = to_obj(d, a[2]); print(h, 'batches', nb, 'verts', nv, 'tris', nt)
    elif a[0] == 'census':
        tot = Counter(); bad = []
        for f in sorted(os.listdir(a[1])):
            if not f.endswith('.hpm'): continue
            d = open(os.path.join(a[1], f), 'rb').read()
            try:
                h = header(d); bs = batches(d, h['table'])
                tot['files'] += 1; tot['batches'] += len(bs); tot['strip vertices'] += sum(b['n'] for b in bs)
                tot['triangles'] += sum(len(tris(b)) for b in bs); tot['version %#x' % h['version']] += 1
                tot['files with skin data'] += any(b['skin'] is not None for b in bs)
                tot['files with vertex colours'] += any(b['col'] is not None for b in bs)
                tot['files with normals in batch'] += any(b['nrm'] is not None for b in bs)
                tot['batches without flags'] += sum(b['flags'] is None for b in bs)
                tot['batches without uv'] += sum(b['uv'] is None for b in bs)
                if not bs: bad.append(f)
            except Exception as e: bad.append((f, repr(e)))
        for k, v in sorted(tot.items()): print('%-30s %d' % (k, v))
        print('files with no geometry found:', len(bad), bad[:20])


if __name__ == '__main__':
    main(sys.argv[1:])
