"""HPQ PC '.btf' anim event tracks (decoder + survey).

Common 0x1C-byte object header (shared with .fas, all LE):
  0x00 bytes 5F 78 CE D9  magic
  0x04 u16 kind (btf 0x0400, fas 0x0040)   0x06 u16 (btf 0x0010, fas 0x0030)
  0x08 u32 version (btf 1, fas 5)          0x0C u32 (btf 0, fas 0x0C)
  0x10 u32 0                               0x14 u32 main_size   0x18 u32 pre_size
  file size == 0x1C + pre_size + main_size; pre block follows the header, main block follows it.
btf (pre_size 0) main block:
  u32 anim_count; per anim: u8 1, cstr anim_name, u32 event_count;
    per event: u32 param (always 0 seen), u8 1, cstr event_name,
               float time_s, then {u8 1, float time_s}* repeated, u8 0 terminator.
  Events with several times fire at each (e.g. footstep foley). Anim names match .fas anim names.
Usage: python -I btf.py dump <file.btf> [out.json]
       python -I btf.py survey <ccd root>"""
import os, sys, struct, json, collections

MAGIC = b'\x5f\x78\xce\xd9'


def header(d):
    assert d[:4] == MAGIC, 'magic'
    kind, k2, ver, a, b, msz, psz = struct.unpack_from('<HHIIIII', d, 4)
    return dict(kind=kind, k2=k2, ver=ver, a=a, b=b, main=msz, pre=psz)


def cstr(d, o):
    e = d.index(b'\0', o)
    return d[o:e].decode('latin1'), e + 1


def parse(d):
    h = header(d)
    assert h['kind'] == 0x400 and 0x1C + h['pre'] + h['main'] == len(d), 'size'
    o = 0x1C + h['pre']
    n, = struct.unpack_from('<I', d, o); o += 4
    anims = []
    for _ in range(n):
        assert d[o] == 1; name, o = cstr(d, o + 1)
        ne, = struct.unpack_from('<I', d, o); o += 4
        evs = []
        for _ in range(ne):
            prm, = struct.unpack_from('<I', d, o); o += 4
            assert d[o] == 1; en, o = cstr(d, o + 1)
            t = [struct.unpack_from('<f', d, o)[0]]; o += 4
            while d[o] == 1:
                t.append(struct.unpack_from('<f', d, o + 1)[0]); o += 5
            assert d[o] == 0; o += 1
            evs.append(dict(name=en, times=[round(x, 5) for x in t], param=prm))
        anims.append(dict(name=name, events=evs))
    assert o == len(d), 'trailing %d' % (len(d) - o)
    return h, anims


def main():
    mode = sys.argv[1]
    if mode == 'dump':
        h, a = parse(open(sys.argv[2], 'rb').read())
        s = json.dumps(dict(header=h, anims=a), indent=1)
        if len(sys.argv) > 3: open(sys.argv[3], 'w').write(s)
        else: print(s)
        return
    root = sys.argv[2]; ok = 0; bad = []; hv = collections.Counter(); prm = collections.Counter()
    ev = collections.Counter(); nan = ne = multi = 0
    for r, ds, fs in os.walk(root):
        for f in fs:
            if not f.lower().endswith('.btf'): continue
            p = os.path.join(r, f)
            try:
                h, a = parse(open(p, 'rb').read())
            except Exception as e:
                bad.append((os.path.relpath(p, root), repr(e))); continue
            ok += 1; hv[(h['kind'], h['k2'], h['ver'], h['a'], h['b'], h['pre'])] += 1; nan += len(a)
            for x in a:
                for e in x['events']:
                    ne += 1; prm[e['param']] += 1; multi += len(e['times']) > 1
                    ev[e['name'].split('_')[0] + '_' + e['name'].split('_')[1] if '_' in e['name'] else e['name']] += 1
    print('ok %d bad %d anims %d events %d multi-time %d' % (ok, len(bad), nan, ne, multi))
    print('header variants', dict(hv)); print('param values', dict(prm))
    print('event prefixes', ev.most_common(20))
    for b in bad[:20]: print('BAD', *b)


if __name__ == '__main__':
    main()
