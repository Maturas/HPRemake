"""HPQ PC '.sfa' cut-scene animation streams (Root\\CSStream\\*.sfa, magic 'SFA0'), decoder + survey.

Uncompressed frame-major float stream (all LE):
  0x00 'SFA0'
  0x04 u32 0x10            header size (channel offset table follows)
  0x08 u16 nchan           0x0A u16 nframes (= .fas anim frames + 1)
  0x0C u16 data_off        (= 0x10 + 2*nchan)   0x0E u16 frame_size (bytes per frame)
  0x10 u16 chan_off[nchan] byte offset of each channel inside a frame (ascending; size = next - this)
  data_off: nframes x frame_size bytes; channel c of frame f at data_off + f*frame_size + chan_off[c].
  Channel sizes: 12 = f32[3] (bone Euler rotation or translation), 4 = f32 scalar (blend weight, 0..1).
Relation to .fas: a cut-scene .txt (STREAMING_ANIMS_FILE + *_SKELETON_ANIM_SET) names one .sfa and its .fas
sets; anims there have streamed=1.  A streamed rot/trans entry {u32 k, u16 12, u16 nframes, f32[3] v} reads
.sfa channel k-1 (k=0: constant v); v equals the channel's frame-0 value.  Streamed scalar sub-channels
{u16 sub, u16 k, u16 0, u16 nframes} read 4-byte channel k-1.  All characters/cameras of one cut-scene share
one stream (one frame = every channel of every role), so all its anims have the same frame count.
Usage: python -I sfa.py info <file.sfa>
       python -I sfa.py dump <file.sfa> <channel> [out.csv]
       python -I sfa.py survey <CSSTREAM dir> [<ccd root> (cross-check against the .txt/.fas)]"""
import os, sys, struct, re, collections

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))


def parse(d):
    assert d[:4] == b'SFA0', 'magic'
    hs, nch, nfr, doff, fsz = struct.unpack_from('<IHHHH', d, 4)
    assert hs == 0x10 and doff == 0x10 + 2 * nch, 'header'
    offs = list(struct.unpack_from('<%dH' % nch, d, 0x10))
    sizes = [(offs[i + 1] if i + 1 < nch else fsz) - offs[i] for i in range(nch)]
    assert offs[0] == 0 and all(s in (4, 12) for s in sizes), 'chan sizes'
    assert len(d) == doff + nfr * fsz, 'size %d vs %d' % (len(d), doff + nfr * fsz)
    return dict(nchan=nch, nframes=nfr, data_off=doff, frame_size=fsz, offs=offs, sizes=sizes)


def value(d, h, c, f):
    o = h['data_off'] + f * h['frame_size'] + h['offs'][c]
    return struct.unpack_from('<%df' % (h['sizes'][c] // 4), d, o)


def crosscheck(sfadir, ccd, C, bad):
    import fas
    files = {f.lower(): os.path.join(sfadir, f) for f in os.listdir(sfadir)}
    for r, ds, fs in os.walk(ccd):
        for f in fs:
            if not f.lower().endswith('.txt'): continue
            t = open(os.path.join(r, f), 'r', encoding='latin1').read()
            m = re.search(r'^\s*STREAMING_ANIMS_FILE\s*=\s*"([^"]+)"', t, re.M)
            if not m: continue
            sp = files.get(m.group(1).split('\\')[-1].lower())
            if not sp: bad.append((f, 'sfa missing')); continue
            d = open(sp, 'rb').read(); h = parse(d)
            local = {x.lower(): os.path.join(r, x) for x in os.listdir(r)}
            used = collections.Counter()
            for s in re.findall(r'^\s*\w+_SKELETON_ANIM_SET\s*=\s*"([^"]+)"', t, re.M):
                fp = local.get(s.lower())
                if not fp: C['anim set missing'] += 1; continue
                _, an = fas.parse(open(fp, 'rb').read())
                for a in an:
                    C['anims'] += 1
                    if not a['streamed']: C['anim not streamed'] += 1; continue
                    C['anim frames+1 == sfa frames'] += a['frames'] + 1 == h['nframes']
                    for t_ in a['tracks']:
                        for c in t_['channels']:
                            k = c['stream_channel'] - 1
                            if k < 0: C['const channels'] += 1; continue
                            used[k] += 1
                            ok = h['sizes'][k] == 12 and all(abs(x - y) < 1e-4 for x, y in zip(value(d, h, k, 0), c['value']))
                            C['vec channel frame0 match' if ok else 'vec channel MISMATCH'] += 1
                    for bc in a['byte_channels']:
                        for s_ in bc['subs']:
                            k = s_['stream_channel'] - 1
                            if k < 0: C['const scalar'] += 1; continue
                            used[k] += 1; C['scalar channel size4' if h['sizes'][k] == 4 else 'scalar SIZE MISMATCH'] += 1
            C['sfa channels referenced once'] += sum(1 for k in range(h['nchan']) if used[k] == 1)
            C['sfa channels unreferenced'] += sum(1 for k in range(h['nchan']) if used[k] == 0)
            C['sfa channels multi-ref'] += sum(1 for k in range(h['nchan']) if used[k] > 1)
            C['cut-scenes cross-checked'] += 1


def main():
    mode = sys.argv[1]
    if mode == 'survey':
        root = sys.argv[2]; ok = 0; bad = []; C = collections.Counter(); tot = [0, 0]
        for f in sorted(os.listdir(root)):
            if not f.lower().endswith('.sfa'): continue
            try:
                h = parse(open(os.path.join(root, f), 'rb').read())
            except Exception as e:
                bad.append((f, repr(e))); continue
            ok += 1; tot[0] += h['nchan']; tot[1] += h['nframes']
            C['chan12'] += h['sizes'].count(12); C['chan4'] += h['sizes'].count(4)
        print('ok %d bad %d channels %d frames %d' % (ok, len(bad), tot[0], tot[1]))
        if len(sys.argv) > 3: crosscheck(root, sys.argv[3], C, bad)
        for k, v in sorted(C.items()): print('  %-32s %d' % (k, v))
        for b in bad: print('BAD', *b)
        return
    d = open(sys.argv[2], 'rb').read(); h = parse(d)
    if mode == 'info':
        print('channels %d frames %d frame_size %d' % (h['nchan'], h['nframes'], h['frame_size']))
        print('sizes', ''.join('v' if s == 12 else 's' for s in h['sizes']), '(v = f32[3], s = f32)')
    elif mode == 'dump':
        c = int(sys.argv[3])
        rows = ['frame,' + ','.join('v%d' % i for i in range(h['sizes'][c] // 4))]
        rows += ['%d,%s' % (f, ','.join('%.6g' % x for x in value(d, h, c, f))) for f in range(h['nframes'])]
        if len(sys.argv) > 4: open(sys.argv[4], 'w').write('\n'.join(rows) + '\n')
        else: print('\n'.join(rows))


if __name__ == '__main__':
    main()
