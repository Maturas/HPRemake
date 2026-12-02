"""EA audio containers used by HP3 PS2, read in place from the ISO/BIGs.
  *.sdt (sfx)      'BNKl' v5 sound bank, 'PT' patch headers, PS ADPCM (VAG frames, 16 bytes -> 28 samples)
  *.sdt (speech)   index {u32 count, count x (u32 offset, u32 duration_ms)} + SCHl/SCCl/SCDl/SCEl streams, EA-XA ADPCM
  *.mus (music)    SCHl('GSTR') streams, EA-XA stereo 44.1 kHz, block fields big-endian; segment map in *.mpf (PathFinder)
  *.mpc (movie)    'MPCh'/'MPCd' chunks carrying an MPEG-2 video elementary stream, interleaved with SCHl audio
Usage:
  python -I eaaudio.py survey <iso> <outdir>            -> audio_banks.tsv, audio_streams.tsv, music.tsv, movies.tsv
  python -I eaaudio.py decode <iso> <outdir> [per_bank] -> sample WAVs (first N sounds of every bank / speech file / music file)
"""
import struct, sys, os, wave, glob
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from iso import Iso
from big import Big

XA = [0, 240, 460, 392, 0, 0, -208, -220]
VAGF = [(0, 0), (60, 0), (115, -52), (98, -55), (122, -60)]

def parse_pt(d, o):
    """EA 'PT' / GSTR tag list. Returns (tags dict, end offset). Tags: 0x82 channels, 0x84 rate, 0x85 samples,
    0x88 data offset, 0xA0 codec, 0x80 version, 0x86/0x87 loop start/end."""
    tags = {}
    while o < len(d):
        t = d[o]; o += 1
        if t == 0xFF: break
        if t in (0xFC, 0xFD, 0xFE): continue
        ln = d[o]; o += 1
        tags[t] = int.from_bytes(d[o:o + ln], "big"); o += ln
    return tags, o

def clamp(v): return -32768 if v < -32768 else 32767 if v > 32767 else v

def dec_eaxa_chan(d, o, nsamp, st):
    """EA-XA v2 mono channel; st = [hist1, hist2]. Returns (list of samples, new offset)."""
    out = []; h1, h2 = st
    while len(out) < nsamp:
        fi = d[o]
        if fi == 0xEE:
            h1, h2 = struct.unpack_from(">hh", d, o + 1)
            out += struct.unpack_from(">28h", d, o + 5); o += 61
        else:
            c1 = XA[fi >> 4]; c2 = XA[(fi >> 4) + 4]; sh = (fi & 15) + 8
            for i in range(14):
                b = d[o + 1 + i]
                for nib in (b >> 4, b & 15):
                    s = ((nib << 28) - (1 << 32 if nib & 8 else 0)) >> sh
                    s = clamp((s + h1 * c1 + h2 * c2 + 0x80) >> 8)
                    h2 = h1; h1 = s; out.append(s)
            o += 15
    st[0], st[1] = h1, h2
    return out[:nsamp], o

def dec_vag(d, o, nframes):
    out = []; h1 = h2 = 0
    for f in range(nframes):
        p = d[o]; fl = d[o + 1]
        sh = p & 15; fi = min(p >> 4, 4); c1, c2 = VAGF[fi]
        for i in range(14):
            b = d[o + 2 + i]
            for nib in (b & 15, b >> 4):
                s = nib - 16 if nib & 8 else nib
                s = clamp(((s << 12) >> sh) + ((h1 * c1 + h2 * c2) >> 6))
                h2 = h1; h1 = s; out.append(s)
        o += 16
        if fl & 1: break
    return out

def write_wav(fn, chans, rate):
    os.makedirs(os.path.dirname(fn), exist_ok=True)
    n = min(len(c) for c in chans)
    w = wave.open(fn, "wb"); w.setnchannels(len(chans)); w.setsampwidth(2); w.setframerate(rate)
    if len(chans) == 1: w.writeframes(struct.pack("<%dh" % n, *chans[0][:n]))
    else:
        inter = [0] * (n * len(chans))
        for i, c in enumerate(chans): inter[i::len(chans)] = c[:n]
        w.writeframes(struct.pack("<%dh" % len(inter), *inter))
    w.close()

def bnk_sounds(d):
    """BNKl: u16 version, u16 count, u32 first data offset, u32 bank size, u32 ?, then count x u32 self-relative
    offsets to PT headers (0 = empty slot)."""
    assert d[:4] == b"BNKl"
    ver, cnt, hsz, bsz = struct.unpack_from("<HHII", d, 4)
    res = []
    for i in range(cnt):
        p = 0x14 + i * 4; rel = struct.unpack_from("<I", d, p)[0]
        if rel == 0: res.append(None); continue
        assert d[p + rel:p + rel + 2] == b"PT", "no PT at %x" % (p + rel)
        tags, _ = parse_pt(d, p + rel + 4)
        res.append(tags)
    return ver, res

def schl_walk(read, start, limit):
    """Walk SC?l blocks from start. Yields (tag, offset, size, first 32 body bytes)."""
    o = start
    while o + 8 <= limit:
        h = read(o, 8); tag = h[:4]
        if tag[:2] != b"SC" or tag[3:] != b"l": return
        size = struct.unpack_from("<I", h, 4)[0]
        if size < 8: return
        yield tag, o, size
        o += size
        if tag == b"SCEl": return

def stream_info(read, start, limit):
    """Header info + block list of one SCHl stream."""
    hdr = None; blocks = []; end = start
    for tag, o, size in schl_walk(read, start, limit):
        if tag == b"SCHl":
            b = read(o + 8, size - 8)
            kind = b[:2] if b[:2] == b"PT" else b[:4]
            tags, _ = parse_pt(b, 4 if b[:2] == b"PT" else 8)
            hdr = {"kind": kind.decode("latin1"), "tags": tags}
        elif tag == b"SCDl": blocks.append((o, size))
        end = o + size
    return hdr, blocks, end

def decode_stream(read, hdr, blocks, maxblocks=None):
    ch = hdr["tags"].get(0x82, 1); be = hdr["kind"] == "GSTR"
    states = [[0, 0] for _ in range(ch)]; chans = [[] for _ in range(ch)]
    for o, size in blocks[:maxblocks]:
        b = read(o + 8, size - 8)
        ns = struct.unpack_from(">I" if be else "<I", b, 0)[0]
        offs = struct.unpack_from((">%dI" if be else "<%dI") % ch, b, 4)
        base = 4 + 4 * ch
        for c in range(ch):
            s, _ = dec_eaxa_chan(b, base + offs[c], ns, states[c]); chans[c] += s
    return chans

def main():
    cmd = sys.argv[1]; iso = Iso(sys.argv[2]); od = sys.argv[3]; os.makedirs(od, exist_ok=True)
    per = int(sys.argv[4]) if len(sys.argv) > 4 else 1
    bigs = [e.path for e in iso.entries() if e.path.upper().endswith(".BIG")]
    if cmd == "survey":
        fb = open(os.path.join(od, "audio_banks.tsv"), "w"); fb.write("big\tfile\tversion\tsounds\tempty\tsamples\tseconds\trates\tcodecs\n")
        fs = open(os.path.join(od, "audio_streams.tsv"), "w"); fs.write("big\tfile\tindex\toffset\tindex_ms\thdr\tchannels\trate\tsamples\tcodec\tblocks\n")
        fm = open(os.path.join(od, "music.tsv"), "w"); fm.write("big\tfile\tsize\tstreams\tsamples\tseconds\tchannels\trate\n")
        fv = open(os.path.join(od, "movies.tsv"), "w"); fv.write("big\tfile\tsize\twidth\theight\taspect\tframe_rate_code\tfirst_chunk\taudio\n")
        tot = {"bnk": 0, "snd": 0, "sndsec": 0.0, "spf": 0, "spl": 0, "spsec": 0.0}
        for bp in bigs:
            b = Big(iso, bp)
            for f in b.files:
                ext = os.path.splitext(f[0])[1].lower()
                if ext == ".sdt":
                    head = b.read(f, 0, 4)
                    if head == b"BNKl":
                        d = b.read(f)
                        ver, snds = bnk_sounds(d)
                        real = [s for s in snds if s]
                        smp = sum(s.get(0x85, 0) for s in real)
                        sec = sum(s.get(0x85, 0) / s.get(0x84, 22050) for s in real)
                        fb.write("%s\t%s\t%d\t%d\t%d\t%d\t%.2f\t%s\t%s\n" % (bp, f[0], ver, len(real), len(snds) - len(real), smp, sec,
                                 sorted(set(s.get(0x84, 0) for s in real)), sorted(set(s.get(0xA0, -1) for s in real))))
                        tot["bnk"] += 1; tot["snd"] += len(real); tot["sndsec"] += sec
                    else:
                        cnt = struct.unpack("<I", head)[0]
                        idx = b.read(f, 4, cnt * 8); tot["spf"] += 1
                        rd = lambda o, n, f=f, b=b: b.read(f, o, n)
                        for i in range(cnt):
                            off, ms = struct.unpack_from("<II", idx, i * 8)
                            hdr, blocks, end = stream_info(rd, off, f[2])
                            t = hdr["tags"] if hdr else {}
                            fs.write("%s\t%s\t%d\t0x%X\t%d\t%s\t%d\t%d\t%d\t%d\t%d\n" % (bp, f[0], i, off, ms, hdr["kind"] if hdr else "?", t.get(0x82, 1), t.get(0x84, 0), t.get(0x85, 0), t.get(0xA0, -1), len(blocks)))
                            tot["spl"] += 1; tot["spsec"] += ms / 1000.0
                elif ext == ".mus":
                    rd = lambda o, n, f=f, b=b: b.read(f, o, n)
                    o = 0; ns = 0; smp = 0; ch = rate = 0
                    while o < f[2]:
                        h = rd(o, 4)
                        if h != b"SCHl":
                            o = (o // 0x80 + 1) * 0x80 if o % 0x80 else o + 0x80
                            continue
                        hdr, blocks, end = stream_info(rd, o, f[2])
                        ns += 1; smp += hdr["tags"].get(0x85, 0); ch = hdr["tags"].get(0x82, 1); rate = hdr["tags"].get(0x84, 0)
                        o = end
                        if o % 0x80: o = (o // 0x80 + 1) * 0x80
                    fm.write("%s\t%s\t%d\t%d\t%d\t%.1f\t%d\t%d\n" % (bp, f[0], f[2], ns, smp, smp / max(rate, 1), ch, rate)); fm.flush()
                elif ext == ".mpc":
                    d = b.read(f, 0, 0x4000)
                    csz = struct.unpack_from("<I", d, 4)[0]
                    w = (d[12] << 4) | (d[13] >> 4); h = ((d[13] & 15) << 8) | d[14]
                    fv.write("%s\t%s\t%d\t%d\t%d\t%d\t%d\t0x%X\t%s\n" % (bp, f[0], f[2], w, h, d[15] >> 4, d[15] & 15, csz, "SCHl" if b"SCHl" in d else "-"))
        print(tot)
    elif cmd == "decode":
        n = 0
        for bp in bigs:
            b = Big(iso, bp)
            if "ENGLISH" not in bp and "AUDIO" not in bp: continue
            for f in b.files:
                ext = os.path.splitext(f[0])[1].lower(); base = os.path.join(od, os.path.basename(bp), f[0].replace("\\", "/"))
                if ext == ".sdt":
                    if b.read(f, 0, 4) == b"BNKl":
                        d = b.read(f); ver, snds = bnk_sounds(d); k = 0
                        for i, s in enumerate(snds):
                            if not s or k >= per: continue
                            if s.get(0xA0) == 10:                                                          # EA-XA bank sound
                                try: pcm, _ = dec_eaxa_chan(d, s[0x88] + (16 if s.get(0x8C) == 256 else 0), s[0x85], [0, 0])   # tag 0x8C=256: 16-byte prefix (found by trial, see report)
                                except IndexError: print('EA-XA decode failed', f[0], i); continue
                            else: pcm = dec_vag(d, s[0x88], (s[0x85] + 27) // 28)                        # PS ADPCM
                            write_wav("%s_%03d.wav" % (base, i), [pcm[:s[0x85]]], s.get(0x84, 22050)); k += 1; n += 1
                    else:
                        cnt = struct.unpack("<I", b.read(f, 0, 4))[0]; idx = b.read(f, 4, cnt * 8)
                        rd = lambda o, nn, f=f, b=b: b.read(f, o, nn)
                        for i in range(min(cnt, per)):
                            off, ms = struct.unpack_from("<II", idx, i * 8)
                            hdr, blocks, end = stream_info(rd, off, f[2])
                            ch = decode_stream(rd, hdr, blocks)
                            write_wav("%s_%03d.wav" % (base, i), ch, hdr["tags"].get(0x84, 22050)); n += 1
                elif ext == ".mus":
                    rd = lambda o, nn, f=f, b=b: b.read(f, o, nn)
                    hdr, blocks, end = stream_info(rd, 0, f[2])
                    ch = decode_stream(rd, hdr, blocks, 60)
                    write_wav(base + "_000.wav", ch, hdr["tags"].get(0x84, 22050)); n += 1
        print("wavs", n)

if __name__ == "__main__":
    main()
