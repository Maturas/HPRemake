"""HPQ PC '.fas' anim sets (decoder + survey).

Header (0x1C bytes, shared with .btf, see btf.py): magic 5F 78 CE D9, u16 0x0040, u16 0x0030, u32 5, u32 0x0C,
u32 0, u32 main_size, u32 pre_size.  Layout: header | pre block (key pool) | main block (anim directory).
All 'off' values below are byte offsets relative to the start of the pre block (file offset 0x1C).

Main block:
  u8 1, cstr set_name, u8 0, u32 anim_count, anim[anim_count], 12 zero bytes.
  anim:
    u8 1, cstr name
    u32 0, u32 frames (last key frame index), f32 fps (30, 24 or 60)
    bitset[6]: {u32 nbits (= skeleton bone count), u32 nwords, u32 last_word_mask, u32 words[nwords]}
       B0 rot bones, B1 = B0, B2 always empty (scale?), B3 trans bones, B4 byte-channel bones, B5 'list6' bones
    u32 0
    u8 streamed (0 = keys in this file, 1 = keys in the cut-scene .sfa stream)
    array B4: u32 n, [u32 off if n]   -> n x {u16 bone, u16 nsub(4), u32 off} -> nsub x {u16 sub, u16 nkeys, u32 off}
                                         -> nkeys x u8 value, then nkeys x u8 frame   (scalar channels; nsub
                                            is 4 for most bones, up to 19 for a face bone: blend/morph weights?)
                                         streamed: sub entry = {u16 sub, u16 stream_channel, u16 0, u16 frames+1}
                                            and the value is an f32 (0..1 seen) in the .sfa
    u8 0
    track[2] (0 = rotation, 1 = translation), 20 bytes each:
       u8 0, u8[7] descriptor (embedded 07 99 86 08 00 00 00 / streamed 3F F0 37 14 00 00 00; opaque),
       u32 nbones, u32 off_bonelist (nbones x u8 bone index, pad 4), u32 off_table
       embedded table: nbones x {u16 wide, u16 nkeys, u32 off} -> nkeys x s16[3] values, then nkeys frame
                       numbers (u8, or u16 when wide=1, which is set exactly when frames > 255), pad to 2
       streamed table: nbones x {u32 stream_channel, u16 12, u16 frames+1, f32[3] frame-0 value}
                       stream_channel 0 = constant (use value); else .sfa channel index stream_channel-1
    12 zero bytes
    f32 rot_scale, f32 1/rot_scale, f32 trans_scale, f32 1/trans_scale, f32 q3, f32 1/q3   (q3 unused here)
       value = s16 / scale (scale is a power of two picked per anim to fit the range).
       Rotation = 3 Euler angles in radians (pi appears as 12867/4096); translation = metres (bone local
       offset, matches .skl translations).  Angle sign: positive in the row-vector convention of the .skl
       matrices (verified with 13 left/right mirror anim pairs).  Axis order is NOT settled by the data
       (hinge and mirror tests differ by <3% between orders); this tool uses M = Rx*Ry*Rz, v' = v*M.
    array B5: u32 n, [u32 off if n] -> n x {u32 bone, u32 0}
    f32 bbox_min[3], f32 bbox_max[3]   (FLT_MAX/-FLT_MAX when empty)
    u32 0
Keys are sparse: frame bytes ascend from 0 to `frames`; values between keys are linearly interpolated
(interpolation mode not stored; linear assumed).  Bones not in a track keep their .skl bind value.
Usage: python -I fas.py list <file.fas>
       python -I fas.py dump <file.fas> <anim name|index> <out.json> [file.skl|-] [file.sfa]  (per-frame local rot/trans,
                                                    plus world positions when a skeleton is given)
       python -I fas.py survey <ccd root>"""
import os, sys, struct, json, math, collections
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

MAGIC = b'\x5f\x78\xce\xd9'


def cstr(d, o):
    e = d.index(b'\0', o)
    return d[o:e].decode('latin1'), e + 1


def bitset(d, o):
    nb, nw, lm = struct.unpack_from('<3I', d, o); o += 12
    w = struct.unpack_from('<%dI' % nw, d, o); o += 4 * nw
    v = sum(x << (32 * j) for j, x in enumerate(w))
    return nb, [b for b in range(nb) if v >> b & 1], o


def arr(d, o):
    n, = struct.unpack_from('<I', d, o); o += 4
    off = None
    if n:
        off, = struct.unpack_from('<I', d, o); o += 4
    return n, off, o


def parse(d):
    assert d[:4] == MAGIC
    kind, k2, ver, a, b, msz, psz = struct.unpack_from('<HHIIIII', d, 4)
    assert (kind, k2, ver, a, b) == (0x40, 0x30, 5, 0x0C, 0) and 0x1C + psz + msz == len(d), 'header'
    P = 0x1C
    o = P + psz
    assert d[o] == 1
    setname, o = cstr(d, o + 1)
    assert d[o] == 0; o += 1
    n, = struct.unpack_from('<I', d, o); o += 4
    anims = []
    for _ in range(n):
        assert d[o] == 1
        nm, o = cstr(d, o + 1)
        z0, frames, fps = struct.unpack_from('<IIf', d, o); o += 12
        sets = []
        for i in range(6):
            nb, s, o = bitset(d, o); sets.append(s)
        z1, = struct.unpack_from('<I', d, o); o += 4
        streamed = d[o]; o += 1
        n4, off4, o = arr(d, o)
        assert d[o] == 0; o += 1
        tracks = []
        for t in range(2):
            desc = d[o:o + 8]
            tn, tb, tt = struct.unpack_from('<III', d, o + 8); o += 20
            tracks.append(dict(desc=desc.hex(), n=tn, off_bones=tb, off_table=tt))
        assert d[o:o + 12] == bytes(12); o += 12
        sc = struct.unpack_from('<6f', d, o); o += 24
        n5, off5, o = arr(d, o)
        bb = struct.unpack_from('<6f', d, o); o += 24
        z2, = struct.unpack_from('<I', d, o); o += 4
        assert z0 == z1 == z2 == 0 and n4 == len(sets[4]) and n5 == len(sets[5])
        a = dict(name=nm, frames=frames, fps=fps, nbones=nb, sets=sets, streamed=streamed, scales=sc,
                 bbox=bb, off4=off4, n4=n4, off5=off5, n5=n5, tracks=tracks)
        # resolve key data
        for ti, t in enumerate(tracks):
            bones = list(d[P + t['off_bones']:P + t['off_bones'] + t['n']])
            t['bones'] = bones
            ch = []
            for i in range(t['n']):
                e = P + t['off_table'] + i * (20 if streamed else 8)
                if streamed:
                    chan, stride, cnt = struct.unpack_from('<IHH', d, e)
                    ch.append(dict(stream_channel=chan, stride=stride, count=cnt,
                                   value=struct.unpack_from('<3f', d, e + 8)))
                else:
                    fl, cnt, ko = struct.unpack_from('<HHI', d, e)
                    k = P + ko
                    vals = [struct.unpack_from('<3h', d, k + 6 * j) for j in range(cnt)]
                    if fl:  # frames > 255: u16 frame numbers
                        frs = list(struct.unpack_from('<%dH' % cnt, d, k + 6 * cnt))
                    else:
                        frs = list(d[k + 6 * cnt:k + 7 * cnt])
                    end = k + 6 * cnt + (2 if fl else 1) * cnt
                    ch.append(dict(flags=fl, frames=frs, values=vals, off=ko, end=end - P + (end & 1)))
            t['channels'] = ch
        bc = []
        for i in range(n4):
            bone, nsub, so = struct.unpack_from('<HHI', d, P + off4 + 8 * i)
            subs = []
            for j in range(nsub):
                if streamed:
                    sub, chan, z, cnt = struct.unpack_from('<4H', d, P + so + 8 * j)
                    subs.append(dict(sub=sub, stream_channel=chan, count=cnt))
                    continue
                sub, cnt, ko = struct.unpack_from('<HHI', d, P + so + 8 * j)
                k = P + ko
                subs.append(dict(sub=sub, values=list(d[k:k + cnt]), frames=list(d[k + cnt:k + 2 * cnt])))
            bc.append(dict(bone=bone, subs=subs))
        a['byte_channels'] = bc
        a['list5'] = [struct.unpack_from('<II', d, P + off5 + 8 * i) for i in range(n5)]
        anims.append(a)
    assert d[o:] == bytes(12), 'trailer'
    return setname, anims


def sample(frs, vals, f):
    """Linear interpolation of sparse keys at frame f."""
    if f <= frs[0]: return vals[0]
    for i in range(1, len(frs)):
        if f <= frs[i]:
            t = (f - frs[i - 1]) / max(1, frs[i] - frs[i - 1])
            return tuple(a + (b - a) * t for a, b in zip(vals[i - 1], vals[i]))
    return vals[-1]


def euler_m(r):
    """3x3 rotation, row-vector convention, M = Rx*Ry*Rz."""
    x, y, z = r
    cx, sx, cy, sy, cz, sz = math.cos(x), math.sin(x), math.cos(y), math.sin(y), math.cos(z), math.sin(z)
    Rx = [[1, 0, 0], [0, cx, sx], [0, -sx, cx]]
    Ry = [[cy, 0, -sy], [0, 1, 0], [sy, 0, cy]]
    Rz = [[cz, sz, 0], [-sz, cz, 0], [0, 0, 1]]
    return mm(mm(Rx, Ry), Rz)


def mm(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(len(b))) for j in range(len(b[0]))] for i in range(len(a))]


def load_skl(p):
    d = open(p, 'rb').read()
    assert d[:4] == b'skl1'
    n, = struct.unpack_from('<I', d, 4)
    recs = []
    offs = {16 + i * 88: i for i in range(n)}
    for i in range(n):
        o = 16 + i * 88
        idx, par, ch, sib = struct.unpack_from('<4I', d, o)
        m = struct.unpack_from('<16f', d, o + 16)
        no, fl = struct.unpack_from('<II', d, o + 80)
        nm = d[no:d.index(b'\0', no)].decode('latin1') if no < len(d) else ''
        recs.append(dict(index=idx, parent=offs.get(par, -1) if par else -1, matrix=m, name=nm, flags=fl))
    return recs


def anim_frames(a, skl=None, sfa=None):
    """Per-frame local {rot (euler rad), trans} for every bone; world positions when skl given."""
    rs, ts = 1 / a['scales'][0], 1 / a['scales'][2]
    nb = a['nbones']
    out = []
    rt, tt = a['tracks']
    if a['streamed']:
        if not sfa:
            raise ValueError('streamed anim: pass the cut-scene .sfa (keys live in the stream)')
        import sfa as S
        sd = open(sfa, 'rb').read(); sh = S.parse(sd)
        def get(c, f, scale):
            k = c['stream_channel'] - 1
            return list(c['value']) if k < 0 else list(S.value(sd, sh, k, min(f, sh['nframes'] - 1)))
    else:
        def get(c, f, scale):
            return [v * scale for v in sample(c['frames'], c['values'], f)]
    for f in range(a['frames'] + 1):
        rot = [None] * nb; tr = [None] * nb
        for b, c in zip(rt['bones'], rt['channels']):
            rot[b] = get(c, f, rs)
        for b, c in zip(tt['bones'], tt['channels']):
            tr[b] = get(c, f, ts)
        fr = dict(frame=f, rot=rot, trans=tr)
        if skl:
            W = []
            for i, s in enumerate(skl):
                m = s['matrix']
                R = euler_m(rot[i]) if rot[i] else [list(m[0:3]), list(m[4:7]), list(m[8:11])]
                T = tr[i] if tr[i] else list(m[12:15])
                if s['parent'] < 0:
                    W.append((R, T))
                else:
                    PR, PT = W[s['parent']]
                    W.append((mm(R, PR), [sum(T[k] * PR[k][j] for k in range(3)) + PT[j] for j in range(3)]))
            fr['world_pos'] = [[round(x, 5) for x in w[1]] for w in W]
        out.append(fr)
    return out


def main():
    mode = sys.argv[1]
    if mode == 'survey':
        root = sys.argv[2]; ok = 0; bad = []; C = collections.Counter(); na = nk = 0
        for r, ds, fs in os.walk(root):
            for f in fs:
                if not f.lower().endswith('.fas'): continue
                p = os.path.join(r, f)
                try:
                    s, an = parse(open(p, 'rb').read())
                except Exception as e:
                    bad.append((os.path.relpath(p, root), repr(e))); continue
                ok += 1
                for a in an:
                    na += 1
                    C['streamed' if a['streamed'] else 'embedded'] += 1
                    C['fps%g' % a['fps']] += 1
                    C['rot_scale %g' % a['scales'][0]] += 1; C['trans_scale %g' % a['scales'][2]] += 1
                    C['q3 %g' % a['scales'][4]] += 1
                    C['B2 nonempty'] += bool(a['sets'][2])
                    C['B0==track0 bones'] += a['sets'][0] == a['tracks'][0]['bones']
                    C['B3==track1 bones'] += a['sets'][3] == a['tracks'][1]['bones']
                    C['B0==B1'] += a['sets'][0] == a['sets'][1]
                    C['bytechan bones'] += a['n4']; C['list5 nonzero second'] += sum(1 for x in a['list5'] if x[1])
                    for t in a['tracks']:
                        chs = t['channels']
                        for i in range(1, len(chs)):
                            if 'end' in chs[i]: C['key blocks contiguous'] += chs[i - 1]['end'] == chs[i]['off']
                        for c in t['channels']:
                            if 'frames' in c:
                                C['frames ascending'] += c['frames'] == sorted(set(c['frames']))
                                nk += len(c['frames'])
                                C['flags%d' % c['flags']] += 1
                                if c['frames'] and (c['frames'][0] != 0 or c['frames'][-1] != a['frames']): C['key range odd'] += 1
                            else:
                                C['stream stride%d' % c['stride']] += 1
                                C['stream count==frames+1'] += c['count'] == a['frames'] + 1
                                C['stream const(chan0)'] += c['stream_channel'] == 0
        print('ok %d bad %d anims %d keys %d' % (ok, len(bad), na, nk))
        for k, v in sorted(C.items()): print('  %-28s %d' % (k, v))
        for b in bad[:20]: print('BAD', *b)
        return
    s, an = parse(open(sys.argv[2], 'rb').read())
    if mode == 'list':
        print('set', s, 'anims', len(an))
        for i, a in enumerate(an):
            print('%3d %-50s frames %4d fps %g bones %d rot %d trans %d byte %d streamed %d' % (
                i, a['name'], a['frames'], a['fps'], a['nbones'], a['tracks'][0]['n'], a['tracks'][1]['n'],
                a['n4'], a['streamed']))
    elif mode == 'dump':
        sel = sys.argv[3]
        a = an[int(sel)] if sel.isdigit() else [x for x in an if x['name'] == sel][0]
        skl = load_skl(sys.argv[5]) if len(sys.argv) > 5 and sys.argv[5] != '-' else None
        sf = sys.argv[6] if len(sys.argv) > 6 else None
        res = dict(set=s, name=a['name'], frames=a['frames'], fps=a['fps'], streamed=a['streamed'],
                   bones=[x['name'] for x in skl] if skl else None, data=anim_frames(a, skl, sf))
        open(sys.argv[4], 'w').write(json.dumps(res))
        print('wrote', sys.argv[4], len(res['data']), 'frames')


if __name__ == '__main__':
    main()
