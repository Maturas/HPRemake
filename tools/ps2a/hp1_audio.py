"""hp1_audio.py - HP1 PS2 .bwav (sound effects / short speech) and .mic (streamed music / speech / cut-scene
audio) -> WAV, reading entries in place from every .HOG, de-duplicated by content.

.bwav (0x44-byte header, mono PS-ADPCM):
  0x00 u32 id  0x04 u32 2  0x08 u32 id2  0x0C u32 1  0x10 u32 0x20  0x14 u32 0x20  0x18 u32 ?
  0x1C u32 ADPCM bytes (also 0x20, 0x3C, 0x40)  0x30 u32 sample count  0x34 u16 rate, 0x36 u16 rate
  0x38 u32 1 (channels)  0x44 ADPCM data (16-byte SPU frames, 28 samples each)
.mic (0x40-byte header, interleaved PS-ADPCM stream):
  0x00 u32 0x40 header size  0x04 u32 (low byte 0x20/0x24, upper bits = bytes used in the last block)
  0x08 u32 channels (1 speech, 2 music / cut-scene)  0x0C u32 sample rate  0x10 u32 interleave per channel
  0x14 u32 block count   0x40 data = blocks x channels x interleave
Decoding: the ADPCM is wrapped in an in-memory Sony "SShd/SSbd" (.ads) header and decoded by the ffmpeg on
PATH (adpcm_psx), per the lead's ruling.  CLI: hp1_audio.py <disc-root> <out-dir> [workers]
"""
import hashlib, os, struct, subprocess, sys
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from hog import Hog

NOWIN = 0x08000000 if os.name == 'nt' else 0   # CREATE_NO_WINDOW


def ads(adpcm, rate, ch, interleave):
    return (b'SShd' + struct.pack('<7I', 0x18, 0x10, rate, ch, interleave, 0xffffffff, 0xffffffff)
            + b'SSbd' + struct.pack('<I', len(adpcm)) + adpcm)


def parse(name, d):
    if name.endswith('.bwav'):
        n, = struct.unpack_from('<I', d, 0x1C); rate, = struct.unpack_from('<H', d, 0x34)
        return d[0x44:0x44 + n], rate, 1, 0x10
    hs, _, ch, rate, il, nb = struct.unpack_from('<6I', d, 0)
    return d[hs:hs + nb * ch * il], rate, ch, il


def convert(job):
    src, dst = job
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    r = subprocess.run(['ffmpeg', '-v', 'error', '-y', '-f', 'ads', '-i', 'pipe:0', dst], input=src,
                       capture_output=True, creationflags=NOWIN)
    return r.returncode == 0 and os.path.getsize(dst) > 44, r.stderr[-200:]


def main(a):
    root, out = a[0], a[1]; workers = int(a[2]) if len(a) > 2 else 4
    seen = {}; jobs = []; man = []; info = Counter(); secs = Counter(); ok = bad = 0
    for dp, dn, fn in os.walk(root):
        for f in sorted(fn):
            if not f.upper().endswith('.HOG'): continue
            hp = os.path.join(dp, f); rel = os.path.relpath(hp, root).replace('\\', '/')
            h = Hog(hp)
            for e in h.entries:
                x = e.name.lower()
                if not (x.endswith('.bwav') or x.endswith('.mic')): continue
                d = h.read(e); k = hashlib.sha1(d).hexdigest()[:16]
                if k not in seen:
                    adpcm, rate, ch, il = parse(x, d)
                    dst = os.path.join(out, rel[:-4], *e.name.split('/')) + '.wav'
                    seen[k] = os.path.relpath(dst, out).replace('\\', '/')
                    jobs.append((ads(adpcm, rate, ch, il), dst))
                    kind = x.rsplit('.', 1)[1]
                    info[(kind, ch, rate)] += 1; secs[kind] += len(adpcm) / ch / 16 * 28 / rate
                man.append('%s:%s\t%s' % (rel, e.name, seen[k]))
            with ThreadPoolExecutor(workers) as ex:     # convert per HOG to bound memory
                for (good, err), (_, dst) in zip(ex.map(convert, jobs), jobs):
                    if good: ok += 1
                    else: bad += 1; print('FAIL', dst, err)
            jobs = []
            print(rel, 'unique so far', len(seen), 'ok', ok, 'fail', bad, flush=True)
    with open(os.path.join(out, 'manifest.tsv'), 'w') as w: w.write('\n'.join(man) + '\n')
    print('entries', len(man), 'unique', len(seen), 'wav ok', ok, 'fail', bad)
    for k, v in sorted(info.items()): print('  %s ch=%d rate=%d: %d' % (k + (v,)))
    for k, v in secs.items(): print('  %s total %.1f h' % (k, v / 3600))

if __name__ == '__main__':
    main(sys.argv[1:])
