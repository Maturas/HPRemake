"""Loose *.IMG files in POTTER.DAT -> PNG. The files are headerless; the layout is chosen by file size
(dimensions live in the executable's callers). Layouts:
  raw15 : w*h u16 A1B5G5R5
  pal8  : 256 x u16 CLUT, then w*h u8
  pal4  : 16 x u16 CLUT, then w*h/2 bytes (low nibble first)
python -I img2png.py <datdir> <outdir>
Unknown sizes are reported, not guessed."""
import os, sys, struct
import numpy as np
from PIL import Image

LAYOUT = {
    262144: ('raw15', 512, 256),   # LOADn, LEGAL, GAMEOVER, QUID*, MAG, HOGWARTS
    229376: ('raw15', 448, 256),   # HP1 BADGES
    215040: ('raw15', 448, 240),   # HP2 BADGES
    123392: ('pal8', 512, 240),    # STORYn, FE5_TTL1/2
    131584: ('pal8', 512, 256),    # SKY, SKY2, STORY2nn, SYNOPSIS
    131840: ('pal8', 512, 256),    # HP1 SKY.IMG (256 trailing bytes ignored)
    49664: ('pal8', 128, 384),     # FLAG1/2, FE6_FLn
    25088: ('pal8', 128, 192),     # FLAG3
    72192: ('pal8', 448, 160),     # xx_TEXT (HP1 localised title)
    31232: ('pal8', 320, 96),      # FE7_xx (HP2 localised title)
    20992: ('pal8', 256, 80),      # PLAYGAME, PLAYQUID
    6656: ('pal8', 96, 64),        # CARDn and wizard-card portraits
    9728: ('pal8', 96, 96),        # FE5_SAVE
    4128: ('pal4', 64, 128),       # REFLECT.DAT / FE0_REFL
    2080: ('pal4', 128, 32),       # WIZPAGE
    832: ('pal4', 40, 40),         # GLOW
    608: ('pal4', 48, 24),         # INVn, cups, shields
    336: ('pal4', 32, 19),         # FE2_LBAR
    288: ('pal4', 32, 16),         # GRADEx, TINYWIZ
    128: ('pal4', 16, 12),         # KEEP
}

def c15(a):
    a = a.astype(np.uint32)
    r = (a & 31) * 255 // 31; g = ((a >> 5) & 31) * 255 // 31; b = ((a >> 10) & 31) * 255 // 31
    al = np.where(a == 0, 0, 255)
    return np.stack([r, g, b, al], -1).astype(np.uint8)

def convert(data, mode, w, h):
    if mode == 'raw15':
        return Image.fromarray(c15(np.frombuffer(data, '<u2', w * h).reshape(h, w)))
    if mode == 'pal8':
        pal = c15(np.frombuffer(data, '<u2', 256))
        return Image.fromarray(pal[np.frombuffer(data, 'u1', w * h, 512).reshape(h, w)])
    if mode == 'pal4':
        pal = c15(np.frombuffer(data, '<u2', 16))
        b = np.frombuffer(data, 'u1', w * h // 2, 32)
        idx = np.stack([b & 15, b >> 4], -1).reshape(h, w)
        return Image.fromarray(pal[idx])

def main():
    src, out = sys.argv[1], sys.argv[2]
    os.makedirs(out, exist_ok=True)
    ok = 0; bad = []
    for f in sorted(os.listdir(src)):
        if not (f.endswith('.IMG') or f == 'REFLECT.DAT'): continue
        d = open(os.path.join(src, f), 'rb').read()
        L = LAYOUT.get(len(d))
        if not L or not L[1]:
            bad.append((f, len(d))); continue
        convert(d, *L).save(os.path.join(out, f[:-4] + '.png')); ok += 1
    print('converted', ok, 'unknown', bad)

if __name__ == '__main__':
    main()
