"""Extract every Sound export from HP3 packages (.uax and any other package) and report formats.

USound body (verified on all 3 .uax files): tagged properties ('None'), FileType (name: 'bik' | 'wav'),
lazy byte array (i32 SkipPos absolute, compact count, bytes), then a KnowWonder trailer:
  - soundeffects.uax: 8 bytes (u32 0, u32 N)
  - alldialog.uax: ~2-12 KB (lip-sync / facial curve data, format partially decoded below)

Bink-audio payloads are BIK files ('BIKi') with a dummy 4x4 video track and one audio track.

Usage: python -I tools/hp3/sounds.py <HP3 root> <outdir> [--noextract]
Writes <outdir>/<Package>/<path>.<ext>, <outdir>/sounds_report.tsv
"""
import os
import struct
import sys
import collections

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402
import upkg  # noqa: E402


def bink_header(b: bytes):
    if b[:3] != b"BIK":
        return None
    sig = b[:4].decode("latin-1")
    size8, frames, largest, frames2, w, h, fpsn, fpsd, vflags, ntracks = struct.unpack_from("<10I", b, 4)
    info = dict(sig=sig, filesize=size8 + 8, frames=frames, largest_frame=largest, width=w, height=h,
                fps=f"{fpsn}/{fpsd}", fps_val=fpsn / fpsd if fpsd else 0, video_flags=vflags, audio_tracks=ntracks)
    p = 44
    tracks = []
    if ntracks:
        p += 4 * ntracks  # max decoded size per track
        for i in range(ntracks):
            rate, fl = struct.unpack_from("<HH", b, p + 4 * i)
            tracks.append(dict(rate=rate, flags=fl, stereo=bool(fl & 0x2000), bits16=bool(fl & 0x4000),
                               dct=bool(fl & 0x1000)))
    info["tracks"] = tracks
    info["duration"] = frames * fpsd / fpsn if fpsn else 0
    return info


def wav_info(b: bytes):
    if b[:4] != b"RIFF":
        return None
    p = 12
    fmt = None
    datalen = 0
    loop = None
    while p + 8 <= len(b):
        cid, ln = b[p:p + 4], struct.unpack_from("<I", b, p + 4)[0]
        if cid == b"fmt ":
            fmt = struct.unpack_from("<HHIIHH", b, p + 8)
        elif cid == b"data":
            datalen = ln
        elif cid == b"smpl":
            nloops = struct.unpack_from("<I", b, p + 8 + 28)[0]
            if nloops:
                loop = struct.unpack_from("<II", b, p + 8 + 36 + 8)
        p += 8 + ln + (ln & 1)
    if not fmt:
        return {}
    tag, ch, rate, bps, align, bits = fmt
    return dict(codec=tag, channels=ch, rate=rate, bits=bits,
                duration=datalen / (rate * align) if rate and align else 0, loop=loop)


def main(argv):
    root, outdir = argv[1], argv[2]
    extract = "--noextract" not in argv
    ps = hp3lib.PackageSet(root)
    os.makedirs(outdir, exist_ok=True)
    files = []
    for sd in ("sounds", "maps", "system", "Animations", "StaticMeshes", "textures"):
        d = os.path.join(root, sd)
        for f in sorted(os.listdir(d)):
            if os.path.splitext(f)[1].lower() in (".uax", ".unr", ".u", ".ukx", ".usx", ".utx"):
                files.append(os.path.join(d, f))
    rep = open(os.path.join(outdir, "sounds_report.tsv"), "w", encoding="utf-8")
    rep.write("package\tsound\tfiletype\tbytes\ttrailer\tcodec\trate\tchannels\tbits\tduration_s\textra\n")
    summary = collections.Counter()
    trailers = collections.Counter()
    for f in files:
        pn = os.path.splitext(os.path.basename(f))[0]
        pkg = ps.get(pn) or ps.load_path(f)
        n = 0
        for e in pkg.exports:
            if e.class_name != "Sound":
                continue
            n += 1
            r = hp3lib.obj_header(pkg, e)
            upkg.read_prop_tags(pkg, r, e.offset + e.size)
            ftype = pkg.name_at(r)
            skip = r.i32()
            cnt = r.index()
            data = pkg.data[r.p:r.p + cnt]
            tr = e.offset + e.size - (r.p + cnt)
            trailers[(pn, tr if tr < 16 else ">=16")] += 1
            extra = ""
            if data[:3] == b"BIK":
                h = bink_header(data)
                t = h["tracks"][0] if h["tracks"] else {}
                codec = f"bink-audio({h['sig']},{'DCT' if t.get('dct') else 'RDFT'})"
                row = (t.get("rate", 0), 2 if t.get("stereo") else 1, 16, f"{h['duration']:.3f}")
                extra = f"frames={h['frames']} fps={h['fps']} video={h['width']}x{h['height']}"
                ext = "bik"
            elif data[:4] == b"RIFF":
                w = wav_info(data)
                codec = f"wav(tag={w.get('codec')})"
                row = (w.get("rate"), w.get("channels"), w.get("bits"), f"{w.get('duration', 0):.3f}")
                extra = f"loop={w.get('loop')}" if w.get("loop") else ""
                ext = "wav"
            elif data[:4] == b"OggS":
                codec, row, ext = "ogg", ("", "", "", ""), "ogg"
            else:
                codec, row, ext = f"unknown({data[:4].hex()})", ("", "", "", ""), "bin"
            summary[(pn, codec)] += 1
            rep.write(f"{pn}\t{e.path}\t{ftype}\t{cnt}\t{tr}\t{codec}\t" + "\t".join(map(str, row)) + f"\t{extra}\n")
            if extract:
                od = os.path.join(outdir, pn)
                os.makedirs(od, exist_ok=True)
                safe = "".join(ch if ch.isalnum() or ch in "._-" else "_" for ch in e.path)
                with open(os.path.join(od, f"{safe}.{ext}"), "wb") as fo:
                    fo.write(data)
                if tr >= 16:
                    with open(os.path.join(od, f"{safe}.trailer"), "wb") as fo:
                        fo.write(pkg.data[r.p + cnt:e.offset + e.size])
        if pn.lower() not in ("core", "engine", "hgame", "kwgame"):
            ps.cache.pop(pn.lower(), None)
    rep.close()
    for k, v in sorted(summary.items()):
        print(f"{v:6d}  {k[0]:28s} {k[1]}")
    print("trailer sizes:", dict(trailers))


if __name__ == "__main__":
    main(sys.argv)
