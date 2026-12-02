"""Export everything decodable from one level WAD (HP1/HP2 PS1).

  python -I wad_export.py <file.WAD> <outdir> [--tex] [--snd] [--streams] [--world] [--models] [--preview]

  --tex      texture pages (vram.png) + packed RGBA atlas (atlas.png) + atlas.tsv (id, x, y, w, h, depth, abr)
  --snd      SPU samples (bank A, bank B, switchable banks)  -> snd/*.wav
  --streams  streamed ADPCM (speech / music / ambience)      -> streams/*.wav
  --world    level geometry -> world.obj + world.mtl (uses atlas.png), vertex colours as 'v x y z r g b'
  --models   object models  -> models/mNNN.obj
  --preview  orthographic top-down and side renders of the world -> preview_top.png, preview_side.png
Prints a one-line census (also returned by export() for the batch driver).
"""
import os
import struct
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import psadpcm
import wad
import xspd


def pitch_rate(pitch):
    return int(round(pitch * 44100 / 4096))


def load(path):
    d = open(path, 'rb').read()
    ch = wad.chunks(d)
    return d, ch


def build_atlas(xt):
    """Pack every texture record into one RGBA atlas. Returns (image, rects[i] = (x, y, w, h), infos)."""
    tiles = []
    for i in range(xt.ntex):
        try:
            im, info = xt.texture(i)
        except Exception:
            im, info = np.zeros((1, 1, 4), np.uint8), dict(w=1, h=1, depth=0, abr=0)
        tiles.append((im, info))
    order = sorted(range(len(tiles)), key=lambda i: -tiles[i][0].shape[0])
    W = 2048
    x = y = rowh = 0
    rects = [None] * len(tiles)
    for i in order:
        h, w = tiles[i][0].shape[:2]
        if x + w + 1 > W:
            x = 0
            y += rowh + 1
            rowh = 0
        rects[i] = (x, y, w, h)
        x += w + 1
        rowh = max(rowh, h)
    H = y + rowh + 1
    atlas = np.zeros((H, W, 4), np.uint8)
    for i, (im, info) in enumerate(tiles):
        x, y, w, h = rects[i]
        atlas[y:y + h, x:x + w] = im
    return Image.fromarray(atlas), rects, [t[1] for t in tiles]


def face_uvs(xt, rects, atlas_size, tex):
    """4 (u, v) pairs in OBJ convention for texture record `tex`."""
    u0, v0, clut, u1, v1, tpage, u2, v2, u3, v3 = xt.tex[tex]
    us = (u0, u1, u2, u3)
    vs = (v0, v1, v2, v3)
    x, y, w, h = rects[tex]
    mu, mv = min(us), min(vs)
    W, H = atlas_size
    return [((x + (u - mu) + 0.5) / W, 1.0 - (y + (v - mv) + 0.5) / H) for u, v in zip(us, vs)]


def quad_order(P):
    """PS1 quads are strips (0,1,2)+(1,3,2); as a polygon that is 0,1,3,2.
    Face flag 0x0800 = quad; without it the face is a triangle and the 4th index is unused."""
    return (0, 1, 3, 2)


def export(path, out, opts):
    d, ch = load(path)
    os.makedirs(out, exist_ok=True)
    census = dict(file=os.path.basename(path))
    o, sz = ch['XSPT']
    xt = wad.Xspt(d, o, sz)
    census.update(name=xt.name, level_id=xt.level_id, textures=xt.ntex, pages=xt.npages)
    atlas = rects = None
    if opts & {'tex', 'world', 'models'}:
        atlas, rects, infos = build_atlas(xt)
    if 'tex' in opts:
        Image.fromarray(wad.c15(xt.vram[:, 512:])).save(os.path.join(out, 'vram.png'))
        atlas.save(os.path.join(out, 'atlas.png'))
        with open(os.path.join(out, 'atlas.tsv'), 'w') as f:
            f.write('id\tx\ty\tw\th\tdepth\tabr\n')
            for i, (r, inf) in enumerate(zip(rects, infos)):
                f.write('%d\t%d\t%d\t%d\t%d\t%d\t%d\n' % (i, r[0], r[1], r[2], r[3], inf['depth'], inf['abr']))
    # ---- sound
    so, ssz = ch['XSPS']
    s = wad.xsps(d, so, ssz)
    census.update(samples=len(s['a']) + len(s['b']), bank_samples=sum(len(b['recs']) for b in s['banks']),
                  streams=len(s['streams']))
    sbase = ch['_stream'][0]
    if 'snd' in opts:
        sd = os.path.join(out, 'snd')
        os.makedirs(sd, exist_ok=True)
        for key in ('a', 'b'):
            if not s[key]:
                continue
            p = s[key + '_data'][0]
            for i, r in enumerate(s[key]):
                pcm, _, fl = psadpcm.decode(d[p:p + r['size']])
                psadpcm.write_wav(os.path.join(sd, '%s%03d_%dHz%s.wav' % (key, i, r['rate'], '_loop' if any(f & 2 for f in fl) else '')), pcm, r['rate'])
                p += r['size']
        for b in s['banks']:
            p = sbase + b['stream_off']
            for i, r in enumerate(b['recs']):
                pcm, _, fl = psadpcm.decode(d[p:p + r['size']])
                psadpcm.write_wav(os.path.join(sd, 'bank%02d_%03d_%dHz.wav' % (b['bit'], i, r['rate'])), pcm, r['rate'])
                p += r['size']
    if 'streams' in opts:
        sd = os.path.join(out, 'streams')
        os.makedirs(sd, exist_ok=True)
        secs = 0.0
        for i, (so_, pitch, kind, size) in enumerate(s['streams']):
            p = sbase + s['stream_base'] + so_
            pcm, _, fl = psadpcm.decode(d[p:p + size])
            rate = pitch_rate(pitch)
            secs += len(pcm) / rate
            psadpcm.write_wav(os.path.join(sd, 's%04d_k%d_%dHz.wav' % (i, kind, rate)), pcm, rate)
        census['stream_seconds'] = round(secs, 1)
    # ---- level data
    o, sz = ch['XSPD']
    xd = xspd.Xspd(d, o, sz, s['flags'])
    census.update(models=len(xd.models), anims=len(xd.anims), strats=len(xd.lists), wmodels=len(xd.wmodels),
                  chunks=xd.map['nchunks'] if xd.map else 0, actors=xd.map['nactors'] if xd.map else 0,
                  lights=xd.recs32[1], xspd_ok=int(xd.end == o + sz))
    if 'models' in opts:
        md = os.path.join(out, 'models')
        os.makedirs(md, exist_ok=True)
        for mi, m in enumerate(xd.models):
            with open(os.path.join(md, 'm%03d.obj' % mi), 'w') as f:
                f.write('mtllib ../world.mtl\nusemtl atlas\n')
                for i in range(m['nverts']):
                    x, y, z, _ = struct.unpack_from('<hhhH', d, m['verts'] + i * 8)
                    f.write('v %d %d %d\n' % (x, -y, -z))
                for i in range(m['nverts']):
                    x, y, z, _ = struct.unpack_from('<hhhH', d, m['normals'] + i * 8)
                    f.write('vn %.4f %.4f %.4f\n' % (x / 4096, -y / 4096, -z / 4096))
                nvt = 0
                for i in range(m['nfaces']):
                    nx, ny, nz, k, a, b, c, e, tex, fl = struct.unpack_from('<hhhH4HHH', d, m['faces'] + i * 20)
                    idx = (a, b, c, e)
                    uv = face_uvs(xt, rects, atlas.size, tex) if tex < xt.ntex else [(0, 0)] * 4
                    for u, v in uv:
                        f.write('vt %.5f %.5f\n' % (u, v))
                    order = quad_order(None) if fl & 0x800 else (0, 1, 2)
                    f.write('f ' + ' '.join('%d/%d/%d' % (idx[k] + 1, nvt + k + 1, idx[k] + 1) for k in order) + '\n')
                    nvt += 4
    polys = []
    if opts & {'world', 'preview'} and xd.map:
        m = xd.map
        vcol = {i: (p, v, nv) for i, p, v, nv in m.get('vcol', [])}
        lines = ['mtllib world.mtl', 'usemtl atlas']
        flines = []
        vbase = 0
        nvt = 0
        for ci in range(m['nchunks']):
            rec = m['chunkrec'] + ci * 24
            quarter_turns = xd.H(rec + 2) >> 10 & 3
            cx, cy, cz = struct.unpack_from('<3i', d, rec + 8)
            wm = xd.wmodels[struct.unpack_from('<I', d, m['chunkmodel'] + ci * 4)[0]]
            pts = []
            for i in range(wm['nverts']):
                x, y, z, _ = struct.unpack_from('<hhhH', d, wm['verts'] + i * 8)
                x, z = ((x, z), (z, -x), (-x, -z), (-z, x))[quarter_turns]
                col = (128, 128, 128)
                if ci in vcol:
                    r, g, b, _ = struct.unpack_from('<4B', d, vcol[ci][0] + i * 4)
                    col = (r, g, b)
                P = (cx + x, cy + y, cz + z)
                pts.append((P, col))
                lines.append('v %d %d %d %.3f %.3f %.3f' % (P[0], -P[1], -P[2], col[0] / 255, col[1] / 255, col[2] / 255))
            for i in range(wm['nfaces']):
                a, b, c, e, tex, ffl = struct.unpack_from('<4HHH', d, wm['faces'] + i * 12)
                idx = (a, b, c, e)
                if max(idx) >= wm['nverts']:
                    continue
                uv = face_uvs(xt, rects, atlas.size, tex) if atlas and tex < xt.ntex else [(0, 0)] * 4
                for u, v in uv:
                    flines.append('vt %.5f %.5f' % (u, v))
                order = quad_order(None) if ffl & 0x800 else (0, 1, 2)
                flines.append('f ' + ' '.join('%d/%d' % (vbase + idx[k] + 1, nvt + k + 1) for k in order))
                nvt += 4
                polys.append(([pts[idx[k]][0] for k in order], tex, [pts[idx[k]][1] for k in order]))
            vbase += wm['nverts']
        census['world_faces'] = len(polys)
        if 'world' in opts:
            with open(os.path.join(out, 'world.obj'), 'w') as f:
                f.write('\n'.join(lines) + '\n' + '\n'.join(flines) + '\n')
            with open(os.path.join(out, 'world.mtl'), 'w') as f:
                f.write('newmtl atlas\nKd 1 1 1\nmap_Kd atlas.png\n')
    if 'preview' in opts and polys:
        from PIL import ImageDraw
        tavg = {}
        if atlas is not None:
            A = np.asarray(atlas)
        def tcol(tex, vc):
            if atlas is None or tex >= xt.ntex:
                base = np.array([160, 160, 160.0])
            else:
                if tex not in tavg:
                    x, y, w, h = rects[tex]
                    px = A[y:y + h, x:x + w].reshape(-1, 4)
                    px = px[px[:, 3] > 0]
                    tavg[tex] = px[:, :3].mean(0) if len(px) else np.array([0, 0, 0.0])
                base = tavg[tex]
            l = np.mean(vc, 0) / 128.0
            return tuple(int(min(255, v)) for v in base * l)
        allp = np.array([p for poly, _, _ in polys for p in poly], float)
        mn, mx = allp.min(0), allp.max(0)
        for name, ax, ay, depth, sign in (('top', 0, 2, 1, -1), ('side', 0, 1, 2, 1)):
            span = max(mx[ax] - mn[ax], mx[ay] - mn[ay], 1)
            S = 1400 / span
            img = Image.new('RGB', (int((mx[ax] - mn[ax]) * S) + 2, int((mx[ay] - mn[ay]) * S) + 2), (20, 0, 30))
            dr = ImageDraw.Draw(img)
            # painter: draw far first. top view looks down (-Y is up on PS1, so larger Y = lower = draw first)
            for poly, tex, vc in sorted(polys, key=lambda t: sign * np.mean([p[depth] for p in t[0]])):
                dr.polygon([((p[ax] - mn[ax]) * S, (p[ay] - mn[ay]) * S) for p in poly], fill=tcol(tex, vc))
            img.save(os.path.join(out, 'preview_%s.png' % name))
    return census


if __name__ == '__main__':
    opts = {a[2:] for a in sys.argv[3:]}
    print(export(sys.argv[1], sys.argv[2], opts))
