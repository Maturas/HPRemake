"""Inventory the .ogg music: Vorbis identification header (channels, rate), comment tags (loop points?),
granule-based duration, and which music names are referenced by scripts/maps.

Usage: python -I tools/hp3/music.py <HP3 root> <outdir>
Writes <outdir>/music_report.tsv
"""
import os
import struct
import sys


def ogg_pages(b):
    p = 0
    while p + 27 <= len(b):
        if b[p:p + 4] != b"OggS":
            nxt = b.find(b"OggS", p + 1)
            if nxt < 0:
                return
            p = nxt
            continue
        hdr_type = b[p + 5]
        gran = struct.unpack_from("<q", b, p + 6)[0]
        serial = struct.unpack_from("<I", b, p + 14)[0]
        nseg = b[p + 26]
        segs = b[p + 27:p + 27 + nseg]
        body = p + 27 + nseg
        yield hdr_type, gran, serial, segs, b[body:body + sum(segs)]
        p = body + sum(segs)


def vorbis_info(b):
    packets = []
    cur = b""
    last_gran = 0
    serials = set()
    pages = 0
    for ht, gran, serial, segs, body in ogg_pages(b):
        pages += 1
        serials.add(serial)
        if gran > 0:
            last_gran = gran
        if len(packets) < 2:
            q = 0
            for s in segs:
                cur += body[q:q + s]
                q += s
                if s < 255:
                    packets.append(cur)
                    cur = b""
                    if len(packets) >= 2:
                        break
    if not packets or packets[0][1:7] != b"vorbis":
        return None
    ch = packets[0][11]
    rate = struct.unpack_from("<I", packets[0], 12)[0]
    nominal = struct.unpack_from("<i", packets[0], 20)[0]
    tags = {}
    vendor = ""
    if len(packets) > 1 and packets[1][1:7] == b"vorbis":
        c = packets[1]
        q = 7
        vl = struct.unpack_from("<I", c, q)[0]
        vendor = c[q + 4:q + 4 + vl].decode("utf-8", "replace")
        q += 4 + vl
        n = struct.unpack_from("<I", c, q)[0]
        q += 4
        for _ in range(n):
            ln = struct.unpack_from("<I", c, q)[0]
            kv = c[q + 4:q + 4 + ln].decode("utf-8", "replace")
            q += 4 + ln
            k, _, v = kv.partition("=")
            tags[k.upper()] = v
    return dict(channels=ch, rate=rate, nominal=nominal, vendor=vendor, tags=tags,
                duration=last_gran / rate if rate else 0, pages=pages, streams=len(serials))


def main(argv):
    root, outdir = argv[1], argv[2]
    os.makedirs(outdir, exist_ok=True)
    md = os.path.join(root, "music")
    # gather strings referenced by scripts/maps to see which tracks are used
    blobs = []
    for sd in ("system", "maps"):
        for f in os.listdir(os.path.join(root, sd)):
            if f.lower().endswith((".u", ".unr")):
                blobs.append(open(os.path.join(root, sd, f), "rb").read().lower())
    rows = []
    for f in sorted(os.listdir(md)):
        p = os.path.join(md, f)
        b = open(p, "rb").read()
        info = vorbis_info(b) if f.lower().endswith(".ogg") else None
        stem = os.path.splitext(f)[0].lower().encode("latin-1")
        refs = sum(1 for bl in blobs if stem in bl)
        if info:
            rows.append((f, len(b), info["channels"], info["rate"], f"{info['duration']:.2f}", info["nominal"],
                         info["vendor"], ";".join(f"{k}={v}" for k, v in info["tags"].items()), refs))
        else:
            rows.append((f, len(b), "", "", "", "", "not ogg/vorbis", "", refs))
    with open(os.path.join(outdir, "music_report.tsv"), "w", encoding="utf-8") as fo:
        fo.write("file\tbytes\tchannels\trate\tduration_s\tnominal_bps\tvendor\ttags\treferenced_by_n_packages\n")
        for r in rows:
            fo.write("\t".join(map(str, r)) + "\n")
    print(len(rows), "files")


if __name__ == "__main__":
    main(sys.argv)
