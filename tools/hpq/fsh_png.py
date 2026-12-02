"""HPQ PC SHPI (.fsh, G357) -> PNG probe. Types: 0x7B 8-bit indexed + palette 0x24 (RGB888) / 0x2A (RGBA8888);
0x79 = ? ; 0x7D = ARGB8888. Usage: python -I fsh_png.py <in.fsh> <out_prefix>"""
import struct, sys
from PIL import Image
d = open(sys.argv[1], 'rb').read()
cnt = struct.unpack_from('<I', d, 8)[0]
for i in range(cnt):
    nm, o = struct.unpack_from('<4sI', d, 16 + 8 * i)
    secs = []
    while True:
        t = d[o]; nxt = d[o + 1] | d[o + 2] << 8 | d[o + 3] << 16
        w, h = struct.unpack_from('<HH', d, o + 4)
        secs.append((t, o, w, h, nxt))
        if not nxt: break
        o += nxt
    t, o, w, h, _ = secs[0]
    pal = None
    for (pt, po, pw, ph, _) in secs[1:]:
        if pt == 0x24: pal = [tuple(d[po + 16 + 3 * k:po + 19 + 3 * k]) + (255,) for k in range(pw)]
        if pt == 0x2A: pal = [tuple(d[po + 16 + 4 * k:po + 20 + 4 * k]) for k in range(pw)]
    if t == 0x7B and pal:
        px = d[o + 16:o + 16 + w * h]
        img = Image.new('RGBA', (w, h)); img.putdata([pal[c] for c in px])
    elif t == 0x7D:
        img = Image.frombytes('RGBA', (w, h), d[o + 16:o + 16 + 4 * w * h], 'raw', 'BGRA')
    else:
        print('unhandled', hex(t), w, h, [hex(s[0]) for s in secs]); continue
    img.save('%s_%d.png' % (sys.argv[2], i)); print('ok', hex(t), w, h)
