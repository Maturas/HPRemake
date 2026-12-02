"""hp2_snd.py - HP2 PS2 audio: EA 'BNKl' sample banks (.sdt, some .mus) and EA 'SCHl' block streams (.mus).

Both carry MPEG-2 (LSF) Audio Layer II frames, 22050 Hz (codec tag 0xA0 = 0x0F in the 'PT' header).

BNKl:  'BNKl', u16 version (5), u16 sound count, u32 total size, u32 0, u32 0, then count * u32 offsets, each
       relative to its own position (0 = empty slot) -> 'PT' header.
PT:    'PT', u16 platform (5 = PS2), then tag bytes: 0xFC/0xFD/0xFE markers without value, 0xFF end, otherwise
       tag, u8 length, big-endian value. Used tags: 0x80 version, 0x82 channels, 0x84 sample rate, 0x85 sample
       count, 0x86 loop start, 0x87 loop end, 0x88 data offset (bank), 0xA0 codec, 0x06/0x0B/0x8A/0x8C unknown.
SCHl:  'SCHl' u32 size + PT header; 'SCCl' u32 size, u32 block count; 'SCDl' u32 size, u32 samples in block,
       u32 0, u32 0, MPEG frames; 'SCLl' loop block; 'SCEl' end. A .mus holds many such streams, each padded
       to a 0x800 sector; the .mpf (PathFinder) file indexes them.

CLI:  hp2_snd.py info <file>                       list sounds / stream sections
      hp2_snd.py all <SOUND dir> <out dir> [--wav]  extract every sound to .mp2 (and .wav through ffmpeg when
                                                    --wav is given; ffmpeg must be on PATH), print a census
"""
import os, struct, subprocess, sys
from collections import Counter

BITR_L2_LSF = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160]
SR_LSF = [22050, 24000, 16000]


def pt_header(d, p):
    assert d[p:p + 2] == b'PT', d[p:p + 4]
    plat, = struct.unpack_from('<H', d, p + 2); p += 4
    tags = {'platform': plat}
    while True:
        t = d[p]; p += 1
        if t == 0xFF: break
        if t in (0xFC, 0xFD, 0xFE): continue
        n = d[p]; p += 1
        tags[t] = int.from_bytes(d[p:p + n], 'big'); p += n
    return tags, p


def mpeg_frames(d, p, end):
    """walk MPEG audio frames from p; -> (n frames, bytes used, (layer, lsf, sr, ch, set of bitrates))"""
    n = 0; info = None; br = set(); start = p
    while p + 4 <= end:
        h = int.from_bytes(d[p:p + 4], 'big')
        if h >> 21 != 0x7ff: break
        ver = (h >> 19) & 3; layer = 4 - ((h >> 17) & 3); bi = (h >> 12) & 15; si = (h >> 10) & 3; pad = (h >> 9) & 1
        mode = (h >> 6) & 3
        if ver != 2 or layer != 2 or bi in (0, 15) or si == 3: break
        size = 144 * BITR_L2_LSF[bi] * 1000 // SR_LSF[si] + pad
        info = (layer, ver, SR_LSF[si], 1 if mode == 3 else 2); br.add(BITR_L2_LSF[bi])
        p += size; n += 1
    return n, min(p, end) - start, info, br


def bank(d):
    assert d[:4] == b'BNKl'
    ver, cnt = struct.unpack_from('<HH', d, 4)
    out = []
    for i in range(cnt):
        o, = struct.unpack_from('<I', d, 0x14 + i * 4)
        if o == 0: out.append(None); continue
        tags, _ = pt_header(d, 0x14 + i * 4 + o)
        out.append(tags)
    offs = sorted(t[0x88] for t in out if t and 0x88 in t) + [len(d)]
    res = []
    for i, t in enumerate(out):
        if not t or 0x88 not in t: res.append((i, t, b'')); continue
        a = t[0x88]; b = offs[offs.index(a) + 1]
        if t.get(0xA0) != 15:          # no codec tag = PS ADPCM in SPU RAM; 8 = 16-bit LE PCM
            t['frames'] = 0; t['mpeg'] = None; t['kbps'] = []; res.append((i, t, d[a:b])); continue
        n, used, info, br = mpeg_frames(d, a, b)
        t['frames'] = n; t['mpeg'] = info; t['kbps'] = sorted(br)
        res.append((i, t, d[a:a + used]))
    return res


def streams(d):
    """-> list of (offset, tags, payload bytes, samples, has_loop)"""
    out = []; p = 0
    while True:
        p = d.find(b'SCHl', p)
        if p < 0: break
        size, = struct.unpack_from('<I', d, p + 4)
        tags, _ = pt_header(d, p + 8)
        q = p + size; pay = bytearray(); samples = 0; loop = False
        while q + 8 <= len(d):
            tag = d[q:q + 4]; sz, = struct.unpack_from('<I', d, q + 4)
            if tag == b'SCDl':
                samples += struct.unpack_from('<I', d, q + 8)[0]
                n, used, _, _ = mpeg_frames(d, q + 20, q + sz); pay += d[q + 20:q + 20 + used]   # drop block padding
            elif tag == b'SCLl': loop = True
            elif tag == b'SCCl': pass
            else: break
            q += sz
        out.append((p, tags, bytes(pay), samples, loop)); p = q if q > p else p + 4
    return out


VAG_F = ((0, 0), (60, 0), (115, -52), (98, -55), (122, -60))


def vag_decode(d, nsamples):
    """PS ADPCM (SPU 'VAG' frames: u8 shift|filter<<4, u8 flags, 14 bytes = 28 nibbles) -> list of s16."""
    out = []; s1 = s2 = 0
    for p in range(0, len(d) - 15, 16):
        if len(out) >= nsamples: break
        sh = d[p] & 15; fi = min(d[p] >> 4, 4); f0, f1 = VAG_F[fi]
        for i in range(28):
            b = d[p + 2 + i // 2]; nib = (b >> 4) if i & 1 else (b & 15)
            v = (nib << 12); v = v - 0x10000 if v & 0x8000 else v
            smp = (v >> sh) + ((s1 * f0 + s2 * f1 + 32) >> 6)
            smp = max(-32768, min(32767, smp)); out.append(smp); s2 = s1; s1 = smp
    return out[:nsamples]


def write_wav(path, pcm_bytes, rate, ch):
    import wave
    with wave.open(path, 'wb') as w:
        w.setnchannels(ch); w.setsampwidth(2); w.setframerate(rate); w.writeframes(pcm_bytes)


def to_wav(mp2, wav):
    r = subprocess.run(['ffmpeg', '-v', 'error', '-nostdin', '-y', '-f', 'mp3', '-i', mp2, '-c:a', 'pcm_s16le', wav],
                       capture_output=True, text=True)
    return r.returncode == 0 and os.path.exists(wav) and os.path.getsize(wav) > 44, r.stderr.strip()[:200]


def main(a):
    if a[0] == 'info':
        d = open(a[1], 'rb').read()
        if d[:4] == b'BNKl':
            for i, t, pay in bank(d): print(i, t, len(pay))
        else:
            for off, t, pay, smp, loop in streams(d):
                print('%08x samples %7d (hdr %s) bytes %7d loop %s tags %s' % (off, smp, t.get(0x85), len(pay), loop, {('%02x' % k if isinstance(k, int) else k): v for k, v in t.items()}))
    elif a[0] == 'all':
        src, dst = a[1], a[2]; wav = '--wav' in a
        c = Counter(); nomp = Counter(); mism = []; secs = 0.0; codecs = Counter(); chans = Counter(); chans2 = Counter(); rates = Counter(); kb = Counter()
        for f in sorted(os.listdir(src)):
            ext = os.path.splitext(f)[1].lower()
            if ext not in ('.sdt', '.mus'): continue
            d = open(os.path.join(src, f), 'rb').read()
            od = os.path.join(dst, f); os.makedirs(od, exist_ok=True)
            items = []
            if d[:4] == b'BNKl':
                c['bank files'] += 1
                for i, t, pay in bank(d):
                    if not t: c['empty bank slots'] += 1; continue
                    items.append(('%03d' % i, t, pay, t.get(0x85, 0)))
            elif d[:4] == b'SCHl':
                c['stream files'] += 1
                for off, t, pay, smp, loop in streams(d):
                    items.append(('%08x' % off, t, pay, smp)); c['stream sections'] += 1; c['stream sections with SCLl'] += loop
            elif d[:4] == b'BIGF':            # streamed speech / ambience pack: header.txt + named .MP2 files
                c['BIGF speech/ambience packs'] += 1
                cnt, hs = struct.unpack_from('>II', d, 8); q = 16
                for _ in range(cnt):
                    o, sz = struct.unpack_from('>II', d, q); q += 8
                    e = d.index(bytes(1), q); nm = d[q:e].decode('latin1'); q = e + 1
                    if nm.lower().endswith('.mp2'):
                        items.append((os.path.splitext(nm)[0], {0xA0: 15, 'packed': 1}, d[o:o + sz], None)); c['pack MP2 entries'] += 1
                    else:
                        c['pack other entries (' + nm + ')'] += 1
                        with open(os.path.join(od, nm), 'wb') as w: w.write(d[o:o + sz])
            else:
                c['unknown magic ' + repr(d[:4])] += 1; continue
            for name, t, pay, smp in items:
                c['sounds'] += 1; codecs[t.get(0xA0)] += 1; chans[t.get(0x82, 1)] += 1; rates['default' if 0x84 not in t else 'explicit'] += 1
                n, used, info, br = mpeg_frames(pay, 0, len(pay))
                for b in br: kb[b] += 1
                if info is None:
                    c['non-MPEG sounds'] += 1; nomp[f] += 1
                    if t.get(0xA0) is None and smp:
                        need = (smp + 27) // 28 * 16; c['PS ADPCM sounds'] += 1; secs += smp / 22050
                        if len(pay) < need: c['PS ADPCM short data'] += 1
                        if wav:
                            import array
                            write_wav(os.path.join(od, name + '.wav'), array.array('h', vag_decode(pay, smp)).tobytes(), t.get(0x84, 22050), t.get(0x82, 1))
                            c['wav ok (own PS ADPCM decoder)'] += 1
                    elif t.get(0xA0) == 8 and smp:
                        c['PCM16 sounds'] += 1
                        if wav: write_wav(os.path.join(od, name + '.wav'), pay[:smp * 2 * t.get(0x82, 1)], t.get(0x84, 22050), t.get(0x82, 1)); c['wav ok (PCM copy)'] += 1
                    else: c['undecoded'] += 1
                    continue
                secs += n * 1152 / info[2]
                chans2[info[3]] += 1
                if smp is not None and abs(n * 1152 - smp) > 1152 * 2: mism.append((f, name, n * 1152, smp))
                p = os.path.join(od, name + '.mp2')
                with open(p, 'wb') as w: w.write(pay[:used])
                c['mp2 written'] += 1
                if wav:
                    ok, err = to_wav(p, p[:-4] + '.wav')
                    c['wav ok' if ok else 'wav FAILED'] += 1
                    if not ok: print('FAIL', p, err)
        for k, v in sorted(c.items()): print('%-28s %d' % (k, v))
        print('codec tag 0xA0:', dict(codecs), ' channels:', dict(chans), ' rate tag 0x84:', dict(rates))
        print('bitrates kbit/s (sounds using):', sorted(kb.items()))
        print('MPEG channel count:', dict(chans2)); print('files with non-MPEG sounds:', len(nomp))
        print('total duration %.1f s (%.2f h)' % (secs, secs / 3600))
        print('frame-count vs header sample-count mismatches (> 2 frames):', len(mism))
        for m in mism[:15]: print('  ', m)


if __name__ == '__main__':
    main(sys.argv[1:])
