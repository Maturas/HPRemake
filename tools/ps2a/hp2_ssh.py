"""hp2_ssh.py - EA "SHPS" (.ssh, PS2 shape file) decoder for HP2 PS2.

File:   'SHPS', u32 LE file size, u32 LE shape count, char[4] version ('G352' etc),
        directory: count * (char[4] tag, u32 LE offset), then a 'Buy ERTS' filler up to the first shape.
Shape = chain of records; each record starts  u8 type, u24 LE offset-to-next-record (0 = last).
  type 0x01  4-bit CLUT image   } header 16 bytes: u8 type,u24 next,u16 w,u16 h,u16 cx,u16 cy,u16 fx,u16 fy
  type 0x02  8-bit CLUT image   } fx bit 0x2000 = pixels are PS2-swizzled; fy>>12 = number of extra mip levels
  type 0x04  24-bit RGB image   } (each level half the size, stored straight after level 0)
  type 0x21  palette: w entries of RGBA8888 (alpha 0x80 = opaque); fx bit 0x2000 = CSM1 order
             (entries 8..15 and 16..23 of every 32 swapped)
  type 0x69  16-byte "metal bin" attachment, 0x70 = text name, 0x7c = hot-spot table (ignored here)

CLI:  hp2_ssh.py probe <dir> [n]         measure which swizzle/palette interpretation is the smooth one
      hp2_ssh.py all <srcdir> <outdir>   convert every .ssh below srcdir to PNG (level 0; --mips adds the mips)
      hp2_ssh.py one <file.ssh> <out.png>
"""
import os, struct, sys
from collections import Counter
import numpy as np
from PIL import Image


def unswizzle8(buf, w, h):
    """PS2 GS PSMT8 block de-interleave (16x4 pixel columns)."""
    src = np.frombuffer(buf, np.uint8)[:w * h]
    out = np.zeros(w * h, np.uint8)
    ys, xs = np.mgrid[0:h, 0:w]
    block = (ys & ~0xf) * w + (xs & ~0xf) * 2
    swap_sel = (((ys + 2) >> 2) & 1) * 4
    posy = (((ys & ~3) >> 1) + (ys & 1)) & 7
    col = posy * w * 2 + ((xs + swap_sel) & 7) * 4
    byte = ((ys >> 1) & 1) + ((xs >> 2) & 2)
    idx = block + col + byte
    ok = idx < src.size
    out_flat = np.zeros(w * h, np.uint8)
    out_flat[(ys * w + xs)[ok]] = src[idx[ok]]
    return out_flat.tobytes()


def csm1(pal):
    pal = pal.copy()
    for b in range(0, len(pal), 32):
        if b + 24 <= len(pal):
            t = pal[b + 8:b + 16].copy(); pal[b + 8:b + 16] = pal[b + 16:b + 24]; pal[b + 16:b + 24] = t
    return pal


def records(d, off):
    while True:
        t = d[off]; nxt = struct.unpack_from('<I', d, off)[0] >> 8
        yield off, t, nxt
        if nxt == 0: return
        off += nxt


def shapes(d):
    assert d[:4] == b'SHPS'
    cnt, = struct.unpack_from('<I', d, 8)
    for i in range(cnt):
        yield d[16 + i * 8:20 + i * 8], struct.unpack_from('<I', d, 20 + i * 8)[0]


def decode_shape(d, off, pix_swz=None, pal_swz=None, want_mips=False):
    """-> (list of PIL images [level0, mips...], info dict)"""
    img = None; pal = None; info = {}
    for o, t, nxt in records(d, off):
        if t in (1, 2, 4, 5):
            w, h, cx, cy, fx, fy = struct.unpack_from('<6H', d, o + 4)
            img = (t, o + 16, w, h, fx, fy)
            info.update(type=t, w=w, h=h, swz=bool(fx & 0x2000), mips=fy >> 12)
        elif t == 0x21:
            n, hh, n2, z, fx, fy = struct.unpack_from('<6H', d, o + 4)
            pal = np.frombuffer(d, np.uint8, n * 4, o + 16).reshape(n, 4).copy()
            info.update(pal_n=n, pal_swz=bool(fx & 0x2000))
            if (info['pal_swz'] if pal_swz is None else pal_swz): pal = csm1(pal)
        elif t == 0x70:
            info['name'] = d[o + 4:d.index(b'\0', o + 4)].decode('latin1')
    if img is None: raise ValueError('no image record')
    t, p, w, h, fx, fy = img
    out = []
    levels = 1 + (info['mips'] if want_mips else 0)
    for lv in range(levels):
        if w == 0 or h == 0: break
        if t == 4:
            a = np.frombuffer(d, np.uint8, w * h * 3, p).reshape(h, w, 3); p += w * h * 3
            out.append(Image.fromarray(a))
        elif t == 5:
            a = np.frombuffer(d, np.uint8, w * h * 4, p).reshape(h, w, 4).copy(); p += w * h * 4
            a[..., 3] = np.minimum(a[..., 3].astype(np.uint16) * 255 // 128, 255)
            out.append(Image.fromarray(a))
        else:
            if t == 2:
                raw = d[p:p + w * h]; p += w * h
                if (info['swz'] if pix_swz is None else pix_swz) and w >= 16 and h >= 4:
                    raw = unswizzle8(raw, w, h)
                idx = np.frombuffer(raw, np.uint8).reshape(h, w)
            else:
                n = (w * h + 1) // 2
                b = np.frombuffer(d, np.uint8, n, p); p += n
                idx = np.empty(n * 2, np.uint8); idx[0::2] = b & 15; idx[1::2] = b >> 4
                idx = idx[:w * h].reshape(h, w)
            if pal is None: raise ValueError('no palette')
            if idx.max() >= len(pal):
                info['idx_over'] = int(idx.max()); pal2 = np.zeros((256, 4), np.uint8); pal2[:len(pal)] = pal
            else: pal2 = pal
            rgba = pal2[idx].copy()
            rgba[..., 3] = np.minimum(rgba[..., 3].astype(np.uint16) * 255 // 128, 255)
            out.append(Image.fromarray(rgba))
        w >>= 1; h >>= 1
    return out, info


def rough(im):
    a = np.asarray(im.convert('RGB'), np.int16)
    return float(np.abs(np.diff(a, axis=0)).mean() + np.abs(np.diff(a, axis=1)).mean())


def walk(src):
    for r, _, fs in os.walk(src):
        for f in sorted(fs):
            if f.lower().endswith('.ssh'): yield os.path.join(r, f)


def main(a):
    if a[0] == 'one':
        d = open(a[1], 'rb').read()
        for tag, off in shapes(d):
            ims, info = decode_shape(d, off); ims[0].save(a[2]); print(info)
    elif a[0] == 'probe':
        lim = int(a[2]) if len(a) > 2 else 400
        win = Counter(); n = 0
        for p in walk(a[1]):
            d = open(p, 'rb').read()
            for tag, off in shapes(d):
                try:
                    _, info = decode_shape(d, off)
                    if info['type'] != 2 or info['w'] < 32 or info['h'] < 32: continue
                    sc = {}
                    for ps in (False, True):
                        for qs in (False, True):
                            ims, _ = decode_shape(d, off, ps, qs); sc[(ps, qs)] = rough(ims[0])
                    best = min(sc, key=sc.get)
                    win[(info['swz'], info.get('pal_swz'), 'best pix_swz=%s pal_swz=%s' % best)] += 1; n += 1
                except Exception as e:
                    win['ERR ' + str(e)] += 1
            if n >= lim: break
        for k, v in sorted(win.items(), key=str): print(v, k)
    elif a[0] == 'all':
        src, dst = a[1], a[2]; mips = '--mips' in a
        ok = fail = 0; paln = Counter(); kinds = Counter(); errs = []; mipc = Counter(); sizes = Counter(); alpha = Counter()
        for p in walk(src):
            d = open(p, 'rb').read()
            rel = os.path.relpath(p, src)
            try:
                for i, (tag, off) in enumerate(shapes(d)):
                    ims, info = decode_shape(d, off, want_mips=mips)
                    base = os.path.join(dst, os.path.splitext(rel)[0] + ('' if i == 0 else '_%d' % i))
                    os.makedirs(os.path.dirname(base), exist_ok=True)
                    for lv, im in enumerate(ims): im.save(base + ('' if lv == 0 else '.mip%d' % lv) + '.png')
                    kinds[(info['type'], info['swz'], info.get('pal_swz'))] += 1; paln[info.get('pal_n')] += 1
                    mipc[info['mips']] += 1; sizes[(info['w'], info['h'])] += 1
                    if ims[0].mode == 'RGBA':
                        lo, hi = ims[0].getchannel('A').getextrema()
                        alpha['opaque' if lo == 255 else ('1-bit' if set(np.unique(np.asarray(ims[0].getchannel('A')))) <= {0, 255} else 'translucent')] += 1
                    if 'idx_over' in info: kinds['index>palette'] += 1
                    ok += 1
            except Exception as e:
                fail += 1; errs.append((rel, repr(e)))
        print('ok', ok, 'failed', fail)
        print('kinds (type, pixel swizzle, palette CSM1):'); print('palette entry counts: 16:%d 256:%d other:%d none:%d' % (paln[16], paln[256], sum(v for k, v in paln.items() if k not in (16, 256, None)), paln[None]))
        for k, v in sorted(kinds.items(), key=str): print('  ', k, v)
        print('mip levels:', sorted(mipc.items())); print('alpha:', dict(alpha))
        print('top sizes:', sizes.most_common(25))
        for e in errs[:30]: print('ERR', e)


if __name__ == '__main__':
    main(sys.argv[1:])
