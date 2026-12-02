"""Argonaut WAD container used by HP1/HP2 PS1 (T?L?M???.WAD etc. inside POTTER.DAT).
Layout (read from EURO1.GAM!0x00017754, the WAD loader):
  u32 total (= file size + 0x800); then chunks { char magic[4]; u32 size; u8 data[size] }:
  'XSPT' textures, 'XSPS' sounds, 'FINU' font, 'XSPL' strat table, 'XSPD' level data, 'TROP' portals,
  ' DNE' end marker whose size field is the length of the sector-aligned stream area that follows.
"""
import struct, os
import numpy as np

def chunks(d):
    """-> dict magic -> (data offset, size); '_stream' -> (offset, size) of the trailing stream area."""
    o = 4; out = {}
    while o + 8 <= len(d):
        m = d[o:o + 4].decode('latin1'); sz = struct.unpack_from('<I', d, o + 4)[0]
        out[m] = (o + 8, sz)
        o += 8 + sz
        if m == ' DNE':
            out[m] = (o - sz, sz)
            start = (o - sz + 2047) // 2048 * 2048
            out['_stream'] = (start, len(d) - start)
            break
    return out

# ---------------------------------------------------------------- XSPT
PAGE_RECTS = [(512, 0), (512, 256), (768, 0), (768, 256)]   # EURO1.GAM@0x7797C (HP1), 4 x RECT{x,y,256,256}

def rle16(buf, off, nwords):
    """EURO1.GAM!0x0001764C: s16 n; n<0 -> repeat next word -n times; n>=0 -> n literal words."""
    out = np.zeros(nwords, '<u2'); k = 0
    while k < nwords - 1:
        n = struct.unpack_from('<h', buf, off)[0]; off += 2
        if n < 0:
            out[k:k - n] = struct.unpack_from('<H', buf, off)[0]; off += 2; k -= n
        else:
            out[k:k + n] = np.frombuffer(buf, '<u2', n, off); off += 2 * n; k += n
    return out, off

class Xspt:
    def __init__(self, d, off, size):
        self.base = off
        p = off
        self.flags = struct.unpack_from('<I', d, p)[0]; p += 4
        self.name = ''; self.level_id = None
        if self.flags & 0x14:
            nlen = 32 if self.flags & 4 else 64
            self.name = d[p:p + nlen].split(b'\0')[0].decode('latin1'); p += nlen
            self.level_id = struct.unpack_from('<I', d, p)[0]; p += 4
            self.table_off = p; p += 0x800
        self.ntex, self.npages = struct.unpack_from('<II', d, p); p += 8
        self.tex_off = p
        self.tex = [struct.unpack_from('<BBHBBHBBBB', d, p + i * 12) for i in range(self.ntex)]
        p += self.ntex * 12
        nwords, self.anim_count = struct.unpack_from('<II', d, p); p += 8
        self.anim_off = p; self.anim_words = nwords; p += nwords * 4
        self.pal_off = None
        if self.flags & 8:
            self.pal_off = p; p += 5 * 0xC00
        self.pix_off = p
        if self.flags & 2:
            words, p = rle16(d, p, self.npages * 0x10000)
        else:
            words = np.frombuffer(d, '<u2', self.npages * 0x10000, p).copy(); p += self.npages * 0x20000
        self.end = p
        self.vram = np.zeros((512, 1024), '<u2')
        for i in range(self.npages):
            x, y = PAGE_RECTS[i]
            self.vram[y:y + 256, x:x + 256] = words[i * 0x10000:(i + 1) * 0x10000].reshape(256, 256)

    def texture(self, i):
        """-> (RGBA uint8 array h,w,4), info dict. Uses the bounding box of the 4 UVs."""
        u0, v0, clut, u1, v1, tpage, u2, v2, u3, v3 = self.tex[i]
        us = (u0, u1, u2, u3); vs = (v0, v1, v2, v3)
        x0, x1, y0, y1 = min(us), max(us), min(vs), max(vs)
        tx = (tpage & 15) * 64; ty = ((tpage >> 4) & 1) * 256; depth = (tpage >> 7) & 3
        cx = (clut & 63) * 16; cy = (clut >> 6) & 511
        w = x1 - x0 + 1; h = y1 - y0 + 1
        V = self.vram
        ys = np.arange(y0, y1 + 1)[:, None] + ty; xs = np.arange(x0, x1 + 1)[None, :]
        if depth == 0:
            wds = V[ys, tx + xs // 4]; idx = (wds >> ((xs % 4) * 4)) & 15
            px = V[cy, cx:cx + 16][idx]
        elif depth == 1:
            wds = V[ys, tx + xs // 2]; idx = (wds >> ((xs % 2) * 8)) & 255
            px = V[cy, cx:cx + 256][idx] if cx + 256 <= 1024 else np.zeros_like(idx)
        else:
            px = V[ys, tx + xs]
        return c15(px), dict(w=w, h=h, depth=(4, 8, 15, 15)[depth], abr=(tpage >> 5) & 3, tpage=tpage, clut=clut)

def c15(a):
    a = a.astype(np.uint32)
    r = (a & 31) * 255 // 31; g = ((a >> 5) & 31) * 255 // 31; b = ((a >> 10) & 31) * 255 // 31
    al = np.where(a == 0, 0, 255)
    return np.stack([r, g, b, al], -1).astype(np.uint8)

# ---------------------------------------------------------------- XSPS
def xsps(d, off, size):
    """Sound chunk (EURO1.GAM!0x00017754 'XSPS' branch). Returns dict:
    flags, a (list of sample records + data slices), b (second bank), banks (switchable sample banks that
    live in the stream area), streams (list of (offset, pitch, kind, size) relative to stream base)."""
    U = lambda p, n=1: struct.unpack_from('<%dI' % n, d, p)
    rec = lambda p: dict(zip(('rate', 'pitch', 'vol', 'flags', 'adsr1', 'adsr2', 'size'), struct.unpack_from('<IHHIHHI', d, p)))
    flags, nA = U(off, 2)
    out = dict(flags=flags, a=[rec(off + 8 + i * 20) for i in range(nA)], b=[], banks=[], streams=[], stream_base=0, bank_sounds=0)
    q = off + 8 + nA * 20
    if flags & 1:
        nb = U(q)[0]; recB = q + 4; q = recB + nb
        nB = nb // 20 if flags & 0x10 else nb
        out['b'] = [rec(recB + i * 20) for i in range(nB)]
        if flags & 2: q += 4
    if flags & 8:
        N = U(q)[0]
        if N:
            sz, mask = U(q + 4, 2)
            out['bank_sounds'] = N
            p = q + 4 + 0xc
            for bit in range(1, 16):
                if mask & (1 << bit):
                    eoff, cnt, soff, ssize = U(p, 4); p += 16
                    eo = q + 4 + eoff + N * 16 + 0xc
                    out['banks'].append(dict(bit=bit, stream_off=soff, size=ssize, recs=[rec(eo + i * 20) for i in range(cnt)]))
            out['bank_map_off'] = p
            q = q + sz + 8
        else:
            q += 4
    if flags & 4:
        n = U(q)[0]
        if n:
            out['stream_base'] = U(q + 4)[0]
            for i in range(n):
                so, pk, z, ss = U(q + 8 + i * 16, 4)
                out['streams'].append((so, pk & 0xffff, pk >> 16, ss))
            q += n * 16 + 8
    sizeA = U(q)[0]; out['a_data'] = (q + 4, sizeA); q += 4 + sizeA
    if flags & 1:
        sizeB = U(q)[0]; out['b_data'] = (q + 4, sizeB); q += 4 + sizeB
    out['end'] = q
    return out
