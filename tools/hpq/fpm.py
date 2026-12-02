r"""HPQ PC model (.fpm, magic 'FPM1') decoder.

Format (little-endian, all offsets absolute file offsets unless noted):

Header (0x90 bytes)
  0x00 char[4] 'FPM1'
  0x04 u32     file size
  0x08 u32     32 (header/version marker, constant)
  0x0C u32     geomBase: start of the geometry block area
  0x10 u32[4]  0
  0x20 f32[16] model matrix (identity in every file)
  0x60 f32[4]  bbox min (x,y,z,1)
  0x70 f32[4]  bbox max (x,y,z,1)
  0x80 u32     rootNodeCount
  0x84 u32     rootNodeOff
  0x88 u32     materialCount
  0x8C u32     materialOff (0x90, or 0 when no materials)

Material record (12 bytes, at materialOff)
  +0 u32 nameOff   -> NUL-terminated texture name (= .fsh entry name without extension)
  +4 u32 ?         (float/hash-like value, meaning unknown)
  +8 u32 flags     (e.g. 0x00030E00; render-state bits, unknown)

Node record (48 bytes)
  +0x00 f32[4] bbox min, +0x10 f32[4] bbox max
  +0x20 u32 count
  +0x24 u32 childNodeOff  (count child Nodes there) or 0
  +0x28 u32 batchOff      (count Batch records there) or 0
  +0x2C u32 0
  Tree is always root nodes -> child nodes -> batches (depth 2). In player models
  the child index is the LOD level (child 0 = full detail); the parts of one LOD
  (body, broom tail, hands, head, hair) are spread over the roots (roots 2-5 =
  hand/head/hair meshes). Interpretation of roots is uncertain.

Batch record (48 bytes)
  +0x00 f32[4] bbox min, +0x10 f32[4] bbox max
  +0x20 u32 blockOff     -> Geometry block (absolute)
  +0x24 u32 extraOff     0, or -> 8-byte record {u16 ?, u16 meshFlags, u32 dataOff};
                         meshFlags match the .skl *Mesh bone flags (4 tail/hands, 19 head,
                         7 hair); the data it points to is undecoded (morph/attach data?)
  +0x28 u32 paletteOff   -> u8 n, u8 boneIndex[n] (bone palette, indices into the .skl)
  +0x2C u16 materialIndex
  +0x2E u16 batchFlags   (0x20 seen; unknown)

Geometry block (48-byte header + vertices + indices)
  +0x00 u32 vertexRel    vertices at geomBase + 0x10 + vertexRel (= block + 0x30; block = geomBase - 0x20 + vertexRel)
  +0x04 u32 indexRel     indices  at geomBase + indexRel (= vertices end, 16-aligned)
  +0x08 u32 fvf          D3D FVF 0x112 (XYZ|NORMAL|TEX1) | 0x10000000 (extra bone dword)
  +0x0C u16 0, u16 primitiveCount
  +0x10 u16 0, u16 indexCount
  +0x14 u8 stride (36), u8 D3D primitive type (5 = TRIANGLESTRIP), u16 vertexCount
  +0x18 u32 ? (0xF2A3FF80 seen), +0x1C u32 0, +0x20 u32 1, +0x24 u32[3] 0
  vertex: f32 pos[3]; [f32 normal[3] if FVF&0x10]; [u32 ARGB if FVF&0x40]; f32 uv[2];
          [u32 bone if FVF&0x10000000: low byte = index into the batch bone palette,
           upper 24 bits 0xC0ADDE]. Strides seen: 36 (0x10000112), 32 (0x112),
          24 (0x142), 20 (0x102). Positions are bone-local: multiply (row vector) by the
          bind-pose world matrix of palette[bone] (palette[0] if no bone dword) from the
          matching .skl (players: root\Anims.ccd med_common.skl / sma_common.skl).
  indices: u16[indexCount], one triangle strip with degenerate joins.

Usage:
  python -I fpm.py survey <ccd root>
  python -I fpm.py obj <file.fpm> <out.obj> [--skl <file.skl>] [--roots 0,1] [--child N]
  python -I fpm.py png <file.fpm> <out.png> [same options]   (PIL quick render: front/side/top)
  --skl applies the bind-pose bone world matrices (vertices are stored bone-local);
  --child N keeps only child node N under each root (LOD/variant selection).
"""
import collections, os, struct, sys


def cstr(d, o):
    return d[o:d.index(b'\0', o)].decode('latin1')


class FPM:
    def __init__(self, d):
        self.d = d
        magic, size, ver, self.geom = struct.unpack_from('<4s3I', d, 0)
        assert magic == b'FPM1', magic
        assert size == len(d), (size, len(d))
        self.ver = ver
        self.bbox = struct.unpack_from('<4f', d, 0x60)[:3], struct.unpack_from('<4f', d, 0x70)[:3]
        nn, no, mn, mo = struct.unpack_from('<4I', d, 0x80)
        self.materials = []
        for i in range(mn):
            no_, v, fl = struct.unpack_from('<3I', d, mo + 12 * i)
            self.materials.append((cstr(d, no_), v, fl))
        self.roots = [self.node(no + 48 * i) for i in range(nn)]

    def node(self, o):
        cnt, co, bo, z = struct.unpack_from('<4I', self.d, o + 32)
        assert not (co and bo), hex(o)
        n = {'off': o, 'children': [], 'batches': [], 'pad': z}
        if co:
            n['children'] = [self.node(co + 48 * i) for i in range(cnt)]
        if bo:
            n['batches'] = [self.batch(bo + 48 * i) for i in range(cnt)]
        return n

    def batch(self, o):
        d = self.d
        blk, extra, pal, mat, fl = struct.unpack_from('<3I2H', d, o + 32)
        np_ = d[pal]
        palette = list(d[pal + 1:pal + 1 + np_])
        vrel, irel, fvf, _, prims, _, nidx, stride, ptype, nv = struct.unpack_from('<3I4H2BH', d, blk)
        vo = self.geom + 0x10 + vrel
        io = self.geom + irel
        assert vo == blk + 0x30, (hex(vo), hex(blk))
        assert io == (vo + stride * nv + 15) & ~15, (hex(io), hex(vo + stride * nv))
        # FVF: 0x002 XYZ, 0x010 NORMAL, 0x040 DIFFUSE (u32 ARGB), 0x100 TEX1, 0x10000000 bone dword
        has_n, has_c, has_b = fvf & 0x10, fvf & 0x40, fvf & 0x10000000
        assert fvf & ~0x10000050 == 0x102, hex(fvf)
        assert stride == 20 + 12 * bool(has_n) + 4 * bool(has_c) + 4 * bool(has_b), (hex(fvf), stride)
        verts = []
        for i in range(nv):
            o2 = vo + stride * i
            p = struct.unpack_from('<3f', d, o2); o2 += 12
            nr = struct.unpack_from('<3f', d, o2) if has_n else None; o2 += 12 if has_n else 0
            col = struct.unpack_from('<I', d, o2)[0] if has_c else None; o2 += 4 if has_c else 0
            uv = struct.unpack_from('<2f', d, o2); o2 += 8
            bone = struct.unpack_from('<I', d, o2)[0] if has_b else None
            verts.append((p, nr, uv, bone, col))
        idx = struct.unpack_from('<%dH' % nidx, d, io)
        return {'off': o, 'block': blk, 'extra': extra, 'palette': palette, 'mat': mat, 'flags': fl,
                'fvf': fvf, 'stride': stride, 'ptype': ptype, 'prims': prims, 'verts': verts,
                'idx': idx, 'tail': struct.unpack_from('<I', d, blk + 0x18)[0]}

    def all_batches(self, roots=None, child=None):
        """Yield (rootIndex, batch); child selects one child node index under every root."""
        def walk(n, top):
            for b in n['batches']:
                yield b
            for ci, c in enumerate(n['children']):
                if not top or child is None or ci == child:
                    yield from walk(c, False)
        for i, r in enumerate(self.roots):
            if roots is None or i in roots:
                for b in walk(r, True):
                    yield i, b


def load_skl(path):
    """Bind-pose world matrices (row-major, row-vector convention) of a 'skl1' skeleton."""
    d = open(path, 'rb').read()
    _, cnt, _, _ = struct.unpack_from('<4sIII', d)
    loc, par = [], []
    for i in range(cnt):
        o = 16 + 88 * i
        p = struct.unpack_from('<I', d, o + 4)[0]
        par.append((p - 16) // 88 if p else -1)
        loc.append(struct.unpack_from('<16f', d, o + 16))
    world = [None] * cnt
    def mul(a, b):
        return tuple(sum(a[r * 4 + k] * b[k * 4 + c] for k in range(4)) for r in range(4) for c in range(4))
    def w(i):
        if world[i] is None:
            world[i] = loc[i] if par[i] < 0 else mul(loc[i], w(par[i]))
        return world[i]
    return [w(i) for i in range(cnt)]


def pose(b, worlds):
    """Vertex positions of a batch, transformed by their palette bone's bind world matrix if worlds given."""
    out = []
    for p, _, _, bone, _ in b['verts']:
        if worlds is None or not b['palette']:
            out.append(p); continue
        m = worlds[b['palette'][(bone & 0xFF) if bone is not None else 0]]
        out.append(tuple(p[0] * m[c] + p[1] * m[4 + c] + p[2] * m[8 + c] + m[12 + c] for c in range(3)))
    return out


def strip_tris(b):
    idx = b['idx']
    if b['ptype'] == 4:
        return [idx[i:i + 3] for i in range(0, len(idx) - 2, 3)]
    out = []
    for i in range(len(idx) - 2):
        a, c, e = idx[i:i + 3]
        if a == c or c == e or a == e:
            continue
        out.append((a, c, e) if i % 2 == 0 else (c, a, e))
    return out


def survey(root):
    c = collections.Counter(); fails = []; n = 0
    for dp, _, fs in os.walk(root):
        for f in fs:
            if not f.lower().endswith('.fpm'):
                continue
            n += 1
            p = os.path.join(dp, f)
            try:
                m = FPM(open(p, 'rb').read())
                depth = lambda nd: 1 + max([depth(x) for x in nd['children']] or [0])
                c['roots=%d' % len(m.roots)] += 1
                c['depth=%d' % max([depth(r) for r in m.roots] or [0])] += 1
                for _, b in m.all_batches():
                    c['fvf=%#x stride=%d ptype=%d' % (b['fvf'], b['stride'], b['ptype'])] += 1
                    c['batchFlags=%#x' % b['flags']] += 1
                    c['extraOff!=0'] += bool(b['extra'])
                    c['tail=%#x' % b['tail']] += 1
                    if b['fvf'] & 0x10000000:
                        c['bone: marker 0xC0ADDE ok'] += all(v[3] >> 8 == 0xC0ADDE for v in b['verts'])
                        c['bone: index<palette ok'] += all((v[3] & 0xFF) < len(b['palette']) for v in b['verts'])
                    c['palette n=%s' % ('0' if not b['palette'] else '1' if len(b['palette']) == 1 else '>1')] += 1
                    c['prims==len(idx)-2'] += b['prims'] == len(b['idx']) - 2
                    c['batches'] += 1
                    assert all(i < len(b['verts']) for i in b['idx'])
                    assert b['mat'] < max(1, len(m.materials))
                for mt in m.materials:
                    c['matflags=%#x' % mt[2]] += 1
            except Exception as e:
                fails.append((p, repr(e)))
    print('files', n, 'failures', len(fails))
    for k, v in sorted(c.items()):
        print('  %-40s %d' % (k, v))
    for f in fails[:20]:
        print('FAIL', *f)


def export_obj(path, out, roots=None, child=None, worlds=None):
    m = FPM(open(path, 'rb').read())
    mtl = os.path.splitext(out)[0] + '.mtl'
    with open(mtl, 'w') as f:
        for name, _, _ in m.materials:
            f.write('newmtl %s\nKd 1 1 1\nmap_Kd %s.png\n' % (name, name))
    base = 1; nt = 0
    with open(out, 'w') as f:
        f.write('mtllib %s\n' % os.path.basename(mtl))
        for ri, b in m.all_batches(roots, child):
            f.write('g root%d_batch%x\n' % (ri, b['off']))
            if m.materials:
                f.write('usemtl %s\n' % m.materials[b['mat']][0])
            for p, (_, nr, uv, _, _) in zip(pose(b, worlds), b['verts']):
                f.write('v %f %f %f\nvt %f %f\n' % (*p, uv[0], 1 - uv[1]))
                f.write('vn %f %f %f\n' % (nr or (0, 0, 1)))
            for t in strip_tris(b):
                f.write('f %s\n' % ' '.join('%d/%d/%d' % ((base + i,) * 3) for i in t)); nt += 1
            base += len(b['verts'])
    print('verts', base - 1, 'tris', nt, 'materials', [x[0] for x in m.materials])


def render_png(path, out, roots=None, child=None, worlds=None):
    from PIL import Image, ImageDraw
    m = FPM(open(path, 'rb').read())
    tris = []
    for _, b in m.all_batches(roots, child):
        v = pose(b, worlds)
        for t in strip_tris(b):
            tris.append([v[i] for i in t])
    W = 512; img = Image.new('RGB', (W * 3, W), (40, 40, 40)); dr = ImageDraw.Draw(img)
    pts = [p for t in tris for p in t] or [(0, 0, 0)]
    lo = [min(p[k] for p in pts) for k in range(3)]; hi = [max(p[k] for p in pts) for k in range(3)]
    s = 0.9 * W / max(1e-6, max(h - l for h, l in zip(hi, lo)))
    for vi, (ax, ay, az) in enumerate(((0, 1, 2), (2, 1, 0), (0, 2, 1))):  # Y up: front XY, side ZY, top XZ
        def pr(p):
            return (vi * W + W / 2 + (p[ax] - (lo[ax] + hi[ax]) / 2) * s, W / 2 - (p[ay] - (lo[ay] + hi[ay]) / 2) * s)
        for t in sorted(tris, key=lambda t: sum(p[az] for p in t)):
            e1 = [t[1][k] - t[0][k] for k in range(3)]; e2 = [t[2][k] - t[0][k] for k in range(3)]
            nz = e1[ax] * e2[ay] - e1[ay] * e2[ax]
            n = sum((e1[(k + 1) % 3] * e2[(k + 2) % 3] - e1[(k + 2) % 3] * e2[(k + 1) % 3]) ** 2 for k in range(3)) ** .5
            sh = int(60 + 180 * abs(nz) / n) if n else 60
            dr.polygon([pr(p) for p in t], fill=(sh, sh, sh))
    img.save(out); print('tris', len(tris), 'bbox', lo, hi)


if __name__ == '__main__':
    a = sys.argv[1:]
    opt = {}
    while len(a) > 1 and a[-2].startswith('--'):
        opt[a[-2][2:]] = a[-1]; a = a[:-2]
    roots = {int(x) for x in opt['roots'].split(',')} if 'roots' in opt else None
    child = int(opt['child']) if 'child' in opt else None
    worlds = load_skl(opt['skl']) if 'skl' in opt else None
    if a[0] == 'survey':
        survey(a[1])
    elif a[0] == 'obj':
        export_obj(a[1], a[2], roots, child, worlds)
    elif a[0] == 'png':
        render_png(a[1], a[2], roots, child, worlds)
