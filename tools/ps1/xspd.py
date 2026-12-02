"""XSPD (level data) chunk of the Argonaut WAD, parsed exactly as the loader walks it
(HP1 EURO1.GAM!0x00017754, 'XSPD' branch; HP2 EURO1.GAM!0x00017644).
All stored offsets are absolute file offsets into the WAD.
"""
import struct


class Xspd:
    def __init__(self, d, off, size, sflags=0):
        """sflags = flags word of the XSPS chunk (decides whether an ambience block is present)."""
        self.d = d
        self.off = off
        self.size = size
        W = lambda p: struct.unpack_from('<I', d, p)[0]
        H = lambda p: struct.unpack_from('<H', d, p)[0]
        self.W = W
        self.H = H
        self.flags = fl = W(off)
        self.level_id = W(off + 4)
        p = off + 8 + 0x800
        n = W(p)
        p += 4
        # --- object (actor) models: 0x68 header, verts 8B, normals 8B, faces 20B, extra 32B
        self.models = []
        for i in range(n):
            h = p
            nv = W(h + 0x48)
            nf = W(h + 0x54)
            v = h + 0x68
            nrm = v + nv * 8
            f = nrm + nv * 8
            x = f + nf * 20
            nx = H(h + 0x5c) + H(h + 0x5e) + H(h + 0x60)
            self.models.append(dict(hdr=h, nverts=nv, nfaces=nf, verts=v, normals=nrm, faces=f, extra=x, nextra=nx))
            p = x + nx * 32
        # --- animations
        n = W(p)
        p += 4
        self.anims = []
        for i in range(n):
            h = p
            a = dict(hdr=h, n0=W(h), nframes=W(h + 8), w3=W(h + 12), w4=W(h + 16), w6=W(h + 24), w8=W(h + 32))
            p = h + 0x30 + a['n0'] * 4
            if a['w3'] != 1:
                a['t3'] = p
                p += a['nframes'] * 8
            if a['w4']:
                a['t5'] = p
                p += a['nframes'] * 4
            a['t7'] = p
            p += a['nframes'] * 4
            if a['w8']:
                a['t9'] = p
                p += a['w8'] * 4
            a['frames'] = []
            for k in range(a['nframes']):
                fr = {}
                if a['w4']:
                    fr['q'] = p
                    if k == 0:
                        p += a['w4'] * 8
                    else:
                        p += (a['w4'] + (a['w4'] & 1)) * 2
                if a['w8'] == 0:
                    fr['m'] = p
                    p += a['w6'] * 24
                a['frames'].append(fr)
            if a['w8']:
                a['keys'] = p
                p += a['w8'] * a['w6'] * 16
            a['end'] = p
            self.anims.append(a)
        if fl & 0x40000:
            n = W(p) & 0xffff
            p += 4
            self.blk40000 = (p, n)
            p += n * 0xC00
        n = W(p)
        p += 4
        self.lists = []
        for i in range(n):
            c = W(p)
            self.lists.append((p + 4, c))
            p += 4 + c * 4
        # --- world models: array of 0x68 headers, then bodies: verts 8B, faces 12B, extra 32B
        n = W(p)
        p += 4
        self.wmodels = []
        hdrs = p
        p += n * 0x68
        for i in range(n):
            h = hdrs + i * 0x68
            nv = W(h + 0x48)
            nf = W(h + 0x54)
            v = p
            f = v + nv * 8
            x = f + nf * 12
            nx = H(h + 0x5c) + H(h + 0x5e) + H(h + 0x60)
            self.wmodels.append(dict(hdr=h, nverts=nv, nfaces=nf, verts=v, faces=f, extra=x, nextra=nx))
            p = x + nx * 32
        self.w_flag4 = 8
        if fl & 4:
            self.w_flag4 = W(p)
            p += 4
        self.w_flag10 = 200
        if fl & 0x10:
            self.w_flag10 = W(p)
            p += 4
        self.map = None
        has = W(p)
        q = p + 4
        if has:
            nA = W(p + 4)
            m = dict(blockA=(p + 8, nA))
            hdr = p + 8 + nA * 4
            m['hdr'] = hdr
            m['nchunks'] = nc = W(hdr)
            m['nactors'] = H(hdr + 4)
            m['n3'] = n3 = W(hdr + 12)
            m['gw'] = W(hdr + 16)
            m['gh'] = W(hdr + 20)
            m['n6'] = H(hdr + 24)
            m['n6b'] = H(hdr + 26)
            m['n8'] = W(hdr + 32)
            t = hdr + 0x98
            m['t10'] = t
            m['t11'] = t + n3 * 4
            p = t + n3 * 4 + nc * 8
            if not fl & 0x1000:
                m['t12'] = p
                p += nc * 8
            else:
                nn = W(p + 0x100)
                m['blk1000'] = p
                m['t12'] = p + 0x104
                p += 0x104 + nn * 4
            if W(p) == 0x777666:
                m['grid'] = p + 4
                p += 4 + (m['gw'] * m['gh'] >> 1) * 4
            m['chunkrec'] = p
            p += nc * 24
            m['chunkmodel'] = p
            p += nc * 4
            m['t7'] = p
            p += m['n6'] * 0x54
            m['t9'] = p
            p += m['n8'] * 0x24
            m['actors'] = p
            p += m['nactors'] * 0x40
            if not fl & 0x800000:
                m['chunk40'] = p
                p += nc * 0x40
            if fl & 0x200000:
                n = W(p)
                p += 4
                arr = p
                p2 = p + n * 8
                cnts = [W(arr + i * 8) for i in range(n)]
                p2 += sum(cnts) * 8
                m['paths'] = []
                for c in cnts:
                    for k in range(c):
                        start = p2
                        if W(p2 + 4) != 0:
                            while True:
                                p2 += 28
                                if W(p2 + 4) == 0:
                                    break
                        p2 += 28
                        m['paths'].append((start, p2))
                p = p2
            if fl & 0x10000:
                m['t14'] = p
                p += m['n6b'] * 24
            self.map = m
            q = p
        n = W(q)
        self.recs32 = (q + 4, n)
        p = q + 4 + n * 32
        m = self.map
        if fl & 0x8000 and m:
            tbl = p
            n = m['nchunks'] + (m['n6b'] if fl & 0x10000000 else 0)
            p += n * 4
            m['vcol'] = []
            for i in range(m['nchunks']):
                v = W(tbl + i * 4)
                if v:
                    nv = self.wmodels[W(m['chunkmodel'] + i * 4)]['nverts']
                    m['vcol'].append((i, p, v, nv))
                    p += nv * v * 4
            if fl & 0x10000000:
                for j in range(m['n6b']):
                    v = W(tbl + (m['nchunks'] + j) * 4)
                    if v:
                        nv = self.wmodels[W(m['t14'] + j * 24 + 16)]['nverts']
                        p += nv * v * 4
        if fl & 8 and m:
            for k in range(2):
                p += m['nchunks'] * 4
                for i in range(m['nchunks']):
                    p += self.wmodels[W(m['chunkmodel'] + i * 4)]['nfaces'] * 0x34
        if sflags & 1:
            q = p + 4 + (4 if sflags & 0x12 else 0)
            self.ambience = (p, W(p))
            q += W(p)
            if fl & 0x200:
                q += W(q) * 40 + 4
            p = q
        if fl & 0x8000000:
            p += 8
        if fl & 0x100000:
            n = 7 if fl & 0x1000000 else (10 if fl & 0x2000000 else 6)
            self.blk100000 = (p, n)
            p += n * 0xC00
        if fl & 0x40000000:
            p += 4
        self.end = p
