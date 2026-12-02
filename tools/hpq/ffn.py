r"""HPQ PC bitmap font ('FntF', .ffn, frontend\Common\Fonts\<script>.ccd, 43 files) decoder.

Header (LE, 0x80 bytes, rest zero/unknown):
  0x00 'FntF'   0x04 u32 file size   0x08 u16 0x198 (version?)   0x0A u16 glyph count
  0x0C u16 flags (9 = plain, 11 = '_ds' drop-shadow / 'i' italic variants)   0x0E u16 13   0x10 u16 0
  0x12 u8 line height, 0x13 u8 baseline (uncertain: pairs like 14/4, 20/6, 41/12)
  0x14 u32 glyph table offset (0x80)   0x18 u32 kerning table offset (0 = none)   0x1C u32 texture offset
  0x20.. floats (1.0, 1/256 texel scale ...), not needed for drawing.
Glyph (16 bytes, sorted by code): u16 code (UCS-2), u8 w, u8 h, u16 x, u16 y (atlas texels),
  u8 page? (0), s8 xoff, s8 yoff (top of the cell to the glyph's top), u8 kernCount, u16 kernFirst, u8 advance, u8 0.
Variant: IMEFont.ffn (root\System.ccd, flags 8) has 12-byte glyphs {u16 code, u8 w, u8 h, u16 x, u16 y, 4 bytes ?}
  (stride = (kerning or texture offset - 0x80) / count) and a 0x2D palette section.
Kerning: u32 count, then count x {u16 left code, s8 adjust (px), u8 right code low byte}; the entries for a glyph as
  the RIGHT-hand character are kern[kernFirst : kernFirst + kernCount].
Texture at texture offset: an FSH section chain (same as SHPI entries): 0x79 = 4-bit indexed w x h (low nibble first),
  next 0x2A = 16-entry RGBA palette (white, alpha ramp), then 0x69 metadata ('EAGL64'). Some sizes use 0x7B (8-bit).
Usage: python -I ffn.py survey <fonts dir>
       python -I ffn.py dump <file.ffn> <out_prefix> [sample text]   -> <prefix>_atlas.png, _glyphs.json, _sample.png
"""
import json, os, struct, sys


def parse(d):
    assert d[:4] == b'FntF'
    size, ver, n, flags, u0, u1, lh, base, goff, koff, toff = struct.unpack_from('<IHHHHHBBIII', d, 4)
    glyphs = {}
    stride = ((koff or toff) - goff) // n
    for i in range(n):
        if stride == 12:  # root\System.ccd IMEFont.ffn only (flags 8): last 4 bytes not decoded
            code, w, h, x, y = struct.unpack_from('<HBBHH', d, goff + 12 * i)
            glyphs[code] = dict(w=w, h=h, x=x, y=y, page=0, xoff=0, yoff=0, kc=0, kf=0, adv=w + 1); continue
        code, w, h, x, y, pg, xo, yo, kc, kf, adv, _ = struct.unpack_from('<HBBHHBbbBHBB', d, goff + 16 * i)
        glyphs[code] = dict(w=w, h=h, x=x, y=y, page=pg, xoff=xo, yoff=yo, kc=kc, kf=kf, adv=adv)
    kern = []
    if koff:
        kn = struct.unpack_from('<I', d, koff)[0]
        kern = [struct.unpack_from('<HbB', d, koff + 4 + 4 * i) for i in range(kn)]
    secs = []; o = toff
    while True:
        t = d[o]; nxt = d[o + 1] | d[o + 2] << 8 | d[o + 3] << 16
        w, h = struct.unpack_from('<HH', d, o + 4)
        secs.append((t, o, w, h))
        if not nxt: break
        o += nxt
    return dict(size=size, ver=ver, flags=flags, lh=lh, base=base, glyphs=glyphs, kern=kern, secs=secs), d


def atlas(f, d):
    from PIL import Image
    t, o, w, h = f['secs'][0]
    pal = None
    for (pt, po, pw, ph) in f['secs'][1:]:
        if pt in (0x2A, 0x2D): pal = [tuple(d[po + 16 + 4 * k:po + 20 + 4 * k]) for k in range(pw)]
        if pt == 0x24: pal = [tuple(d[po + 16 + 3 * k:po + 19 + 3 * k]) + (255,) for k in range(pw)]
    if t == 0x79:
        raw = d[o + 16:o + 16 + w * h // 2]; px = []
        for b in raw: px += [b & 15, b >> 4]
    elif t == 0x7B:
        px = list(d[o + 16:o + 16 + w * h])
    else:
        raise ValueError('texture type %#x' % t)
    pal = pal or [(255, 255, 255, c * 17) for c in range(16)]
    img = Image.new('RGBA', (w, h)); img.putdata([pal[c] for c in px])
    return img


def sample(f, img, text):
    from PIL import Image
    g = f['glyphs']; W = sum(g[ord(c)]['adv'] for c in text if ord(c) in g) + 8
    out = Image.new('RGBA', (W, f['lh'] + 8), (40, 40, 80, 255)); x = 4; prev = None
    for c in text:
        q = g.get(ord(c))
        if not q: continue
        if prev is not None:
            for left, adj, _ in f['kern'][q['kf']:q['kf'] + q['kc']]:
                if left == prev: x += adj
        if q['w']:
            cell = img.crop((q['x'], q['y'], q['x'] + q['w'], q['y'] + q['h']))
            out.alpha_composite(cell, (x + q['xoff'], 4 + q['yoff']))
        x += q['adv']; prev = ord(c)
    return out


def main():
    if sys.argv[1] == 'survey':
        n = bad = 0; types = {}
        for r, _, fs in os.walk(sys.argv[2]):
            for fn in fs:
                if not fn.lower().endswith('.ffn'): continue
                n += 1
                try:
                    f, d = parse(open(os.path.join(r, fn), 'rb').read())
                    for q in f['glyphs'].values():
                        assert q['x'] + q['w'] <= f['secs'][0][2] and q['y'] + q['h'] <= f['secs'][0][3]
                    for q in f['glyphs'].values():
                        assert q['kf'] + q['kc'] <= max(1, len(f['kern'])) or not q['kc']
                    k = (hex(f['secs'][0][0]), f['secs'][0][2], f['secs'][0][3]); types[k] = types.get(k, 0) + 1
                except Exception as e:
                    bad += 1; print('FAIL', fn, repr(e))
        print('fonts', n, 'failures', bad, 'atlas types', types)
        return
    f, d = parse(open(sys.argv[2], 'rb').read())
    pre = sys.argv[3]; img = atlas(f, d); img.save(pre + '_atlas.png')
    json.dump(dict(lh=f['lh'], base=f['base'], flags=f['flags'], kern=len(f['kern']),
                   glyphs={str(k): v for k, v in f['glyphs'].items()}), open(pre + '_glyphs.json', 'w'))
    if len(sys.argv) > 4: sample(f, img, sys.argv[4]).save(pre + '_sample.png')
    print('glyphs', len(f['glyphs']), 'kern', len(f['kern']), 'atlas', [(hex(s[0]), s[2], s[3]) for s in f['secs']])


if __name__ == '__main__':
    main()
