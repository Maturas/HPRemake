"""EA 'SHPS' (.SSH, PS2 shape file, dir version G358/G359) -> PNG.
Used for every texture of HP3 PS2: PLFS '<textures>*.tga' / '<effecttextures>*.tga' and the level asset types
STEX (textures), SLMP (lightmaps), SBMP (bump maps), SSMP (specular maps).

Layout (verified on all files):
  0x00 'SHPS', u32 file size, u32 shape count, 4cc dir version; then count x {4cc name, u32 offset}; 'Buy ERTS' filler.
  shape = chain of sections; section header 16 bytes:
      u8 type, u24 offset to next section (0 = last), u16 width, u16 height, u16 cx, u16 cy, u16 flags, u16 flags2
      type 1 = 4-bit indexed, 2 = 8-bit indexed, 5 = 32-bit RGBA, 0x21 = 32-bit RGBA palette (alpha 0..0x80),
      0x69 = metadata/long name, 0x6F/0x70.. = text.   flags & 0x2000 = pixel data swizzled (PS2 PSMT8/PSMT4 block order).
  8-bit palettes are stored in GS CSM1 order (entries 8..15 <-> 16..23 of every 32 swapped) when flags of the palette
  section say so (see pal_swap below; decided per file from the section flags).
Usage:
  python -I textures.py survey <dir> [...]        section-type census
  python -I textures.py convert <src dir> <out dir> [limit]
"""
import struct, sys, os, collections
import numpy as np
from PIL import Image

def sections(d, off):
    o = off
    while True:
        t = d[o]; nxt = d[o + 1] | (d[o + 2] << 8) | (d[o + 3] << 16)
        w, h, cx, cy, f1, f2 = struct.unpack_from("<6H", d, o + 4)
        yield t, o, nxt, w, h, f1, f2
        if nxt == 0: break
        o += nxt

def shapes(d):
    assert d[:4] == b"SHPS"
    size, cnt = struct.unpack_from("<II", d, 4)
    for i in range(cnt):
        name = d[16 + i * 8:20 + i * 8].decode("latin1"); off = struct.unpack_from("<I", d, 20 + i * 8)[0]
        yield name, off

_sw8 = {}
def unswizzle8(buf, w, h):
    key = (w, h)
    if key not in _sw8:
        y, x = np.mgrid[0:h, 0:w]
        block = (y & ~0xF) * w + (x & ~0xF) * 2
        swap = (((y + 2) >> 2) & 1) * 4
        posy = (((y & ~3) >> 1) + (y & 1)) & 7
        col = posy * w * 2 + ((x + swap) & 7) * 4
        byte = ((y >> 1) & 1) + ((x >> 2) & 2)
        _sw8[key] = (block + col + byte).ravel()
    idx = _sw8[key]
    a = np.frombuffer(buf, np.uint8)
    if idx.max() >= len(a): return a[:w * h].reshape(h, w)
    return a[idx].reshape(h, w)

def unswizzle4(buf, w, h):
    """PSMT4: expand nibbles to bytes, de-swizzle with the PSMT4 column tables."""
    a = np.frombuffer(buf, np.uint8)
    y, x = np.mgrid[0:h, 0:w]
    pageX = x & ~0x7F; pageY = y & ~0x7F
    pages_horz = (w + 127) // 128; pages_vert = (h + 127) // 128
    page_number = (pageY // 128) * pages_horz + (pageX // 128)
    page32Y = (page_number // pages_vert) * 32
    page32X = (page_number % pages_vert) * 64
    page_location = page32Y * h * 2 + page32X * 4
    locX = x & 0x7F; locY = y & 0x7F
    block_location = ((locX & ~0x1F) >> 1) * h + (locY & ~0xF) * 2
    swap_selector = (((y + 2) >> 2) & 1) * 4
    posY = (((y & ~3) >> 1) + (y & 1)) & 7
    column_location = posY * h * 2 + ((x + swap_selector) & 7) * 4
    byte_num = (x >> 3) & 3
    bits_set = (y >> 1) & 1
    pos = page_location + block_location + column_location + byte_num
    pos = np.clip(pos, 0, len(a) - 1)
    v = a[pos]
    return np.where(bits_set == 1, v >> 4, v & 15).astype(np.uint8)

def decode(d, off):
    """Return (PIL image, info string) for the shape at off."""
    pix = None; pal = None; info = []
    for t, o, nxt, w, h, f1, f2 in sections(d, off):
        info.append("%02x:%dx%d:%04x:%04x" % (t, w, h, f1, f2))
        body = d[o + 16:(o + nxt) if nxt else len(d)]
        if t in (1, 2, 3, 4, 5) and pix is None: pix = (t, w, h, f1, body)
        elif t == 0x21 and pal is None: pal = (w, h, f1, f2, body)
    if pix is None: return None, " ".join(info)
    t, w, h, f1, body = pix
    if t == 5:
        a = np.frombuffer(body[:w * h * 4], np.uint8).reshape(h, w, 4).copy()
    elif t == 4:
        rgb = np.frombuffer(body[:w * h * 3], np.uint8).reshape(h, w, 3)
        a = np.concatenate([rgb, np.full((h, w, 1), 128, np.uint8)], axis=2)
    elif t == 3:
        v = np.frombuffer(body[:w * h * 2], "<u2").reshape(h, w)
        a = np.stack([(v & 31) << 3, ((v >> 5) & 31) << 3, ((v >> 10) & 31) << 3, np.where(v >> 15, 128, 0)], axis=2).astype(np.uint8)
    else:
        if t == 2:
            ind = unswizzle8(body, w, h) if f1 & 0x2000 else np.frombuffer(body[:w * h], np.uint8).reshape(h, w)
        else:
            if f1 & 0x2000: ind = unswizzle4(body, w, h)
            else:
                b = np.frombuffer(body[:(w * h + 1) // 2], np.uint8)
                ind = np.stack([b & 15, b >> 4], axis=1).ravel()[:w * h].reshape(h, w)
        if pal is None: return None, " ".join(info) + " nopal"
        pw, ph, pf1, pf2, pb = pal
        n = pw * ph
        p = np.frombuffer(pb[:n * 4], np.uint8).reshape(n, 4).copy()
        if n == 256 and (pf1 & 0x2000):
            q = p.copy()
            for i in range(0, 256, 32):
                q[i + 8:i + 16] = p[i + 16:i + 24]; q[i + 16:i + 24] = p[i + 8:i + 16]
            p = q
        if n < 256: p = np.concatenate([p, np.zeros((256 - n, 4), np.uint8)])
        a = p[ind]
    a = a.copy()
    a[..., 3] = np.minimum(a[..., 3].astype(np.uint16) * 255 // 128, 255).astype(np.uint8)
    return Image.fromarray(a, "RGBA"), " ".join(info)

def walk(src):
    for dp, dn, fn in os.walk(src):
        for f in fn: yield os.path.join(dp, f)

def main():
    cmd = sys.argv[1]
    if cmd == "survey":
        c = collections.Counter(); ex = {}
        for src in sys.argv[2:]:
            for p in walk(src):
                d = open(p, "rb").read()
                if d[:4] != b"SHPS": c[("not SHPS",)] += 1; continue
                for name, off in shapes(d):
                    k = tuple("%02x f%04x/%04x %s" % (t, f1, f2, "mip" if (t in (1, 2) and nxt and nxt - 16 > (w * h if t == 2 else w * h // 2)) else "") for t, o, nxt, w, h, f1, f2 in sections(d, off))
                    k = (d[12:16].decode(),) + k
                    c[k] += 1; ex.setdefault(k, p)
        for k, v in c.most_common(): print(v, k, ex.get(k, "")[-70:])
    elif cmd == "convert":
        src, out = sys.argv[2], sys.argv[3]; lim = int(sys.argv[4]) if len(sys.argv) > 4 else 1 << 30
        ok = bad = 0; rep = open(out.rstrip("/\\") + "_report.tsv", "w") if not os.makedirs(out, exist_ok=True) else None
        for p in walk(src):
            if ok + bad >= lim: break
            d = open(p, "rb").read()
            if d[:4] != b"SHPS": continue
            rel = os.path.relpath(p, src)
            for i, (name, off) in enumerate(shapes(d)):
                try:
                    im, info = decode(d, off)
                    if im is None: raise ValueError("no image: " + info)
                    q = os.path.join(out, rel + ("" if i == 0 else "_%d" % i) + ".png")
                    os.makedirs(os.path.dirname(q), exist_ok=True); im.save(q); ok += 1
                    rep.write("%s\t%d\t%dx%d\t%s\n" % (rel, i, im.width, im.height, info))
                except Exception as e:
                    bad += 1; rep.write("%s\t%d\tFAIL\t%s\n" % (rel, i, e))
        print("converted", ok, "failed", bad)

if __name__ == "__main__":
    main()
