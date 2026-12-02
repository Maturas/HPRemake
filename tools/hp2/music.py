"""HP2 music inventory: Ogg Vorbis headers of Music\\*.ogg (no decoding library needed).

python -I tools/hp2/music.py <music_dir> <out_csv>

Ogg page: "OggS", u8 version, u8 header_type, i64 granule_position, u32 serial, u32 sequence,
u32 crc, u8 segment_count, u8[segment_count] lacing -> packet bytes.
Vorbis identification packet (0x01 "vorbis"): u32 version, u8 channels, u32 rate, i32 br_max,
i32 br_nominal, i32 br_min, u8 blocksizes, u8 framing.
Comment packet (0x03 "vorbis"): u32 vendor_len, vendor, u32 count, count x (u32 len, "KEY=value").
Duration = granule position of the last page / rate. The CRC of every page is verified.
"""
from __future__ import annotations

import csv
import os
import struct
import sys


def _crc_table():
    t = []
    for i in range(256):
        r = i << 24
        for _ in range(8):
            r = ((r << 1) ^ 0x04C11DB7) if r & 0x80000000 else (r << 1)
        t.append(r & 0xFFFFFFFF)
    return t


CRC = _crc_table()


def ogg_crc(page: bytes) -> int:
    c = 0
    for b in page:
        c = ((c << 8) & 0xFFFFFFFF) ^ CRC[((c >> 24) & 0xFF) ^ b]
    return c


def parse_ogg(data: bytes, check_crc=True):
    p = 0
    pages = 0
    packets = []
    cur = b""
    last_granule = 0
    bad_crc = 0
    serials = set()
    while p < len(data):
        if data[p:p + 4] != b"OggS":
            raise ValueError(f"lost sync at {p:#x}")
        _ver, htype, gran, serial, _seq, crc, nseg = struct.unpack_from("<BBqIIIB", data, p + 4)
        lacing = data[p + 27:p + 27 + nseg]
        body = p + 27 + nseg
        size = sum(lacing)
        if check_crc and pages < 4 or check_crc and p + 27 + nseg + size >= len(data):
            pg = bytearray(data[p:body + size])
            pg[22:26] = b"\0\0\0\0"
            if ogg_crc(bytes(pg)) != crc:
                bad_crc += 1
        q = body
        for lv in lacing:
            cur += data[q:q + lv]
            q += lv
            if lv < 255:
                if len(packets) < 3:
                    packets.append(cur)
                cur = b""
        if gran != -1:
            last_granule = gran
        serials.add(serial)
        pages += 1
        p = body + size
    ident, comment = packets[0], packets[1]
    if ident[:7] != b"\x01vorbis" or comment[:7] != b"\x03vorbis":
        raise ValueError("not a Vorbis stream")
    _v, ch, rate, brmax, brnom, brmin = struct.unpack_from("<IBIiii", ident, 7)
    q = 7
    vlen = struct.unpack_from("<I", comment, q)[0]
    vendor = comment[q + 4:q + 4 + vlen].decode("utf-8", "replace")
    q += 4 + vlen
    n = struct.unpack_from("<I", comment, q)[0]
    q += 4
    tags = []
    for _ in range(n):
        ln = struct.unpack_from("<I", comment, q)[0]
        tags.append(comment[q + 4:q + 4 + ln].decode("utf-8", "replace"))
        q += 4 + ln
    return {"channels": ch, "rate": rate, "bitrate_nominal": brnom, "vendor": vendor, "tags": tags,
            "granule": last_granule, "seconds": round(last_granule / rate, 3), "pages": pages,
            "streams": len(serials), "bad_crc_checked_pages": bad_crc}


def main(argv):
    d, out = argv[1], argv[2]
    rows = []
    for fn in sorted(os.listdir(d)):
        if not fn.lower().endswith(".ogg"):
            continue
        data = open(os.path.join(d, fn), "rb").read()
        try:
            info = parse_ogg(data)
            info["status"] = "ok" if not info["bad_crc_checked_pages"] else "CRC MISMATCH"
        except Exception as ex:
            info = {"status": f"FAIL {ex}"}
        info["file"] = fn
        info["bytes"] = len(data)
        info["tags"] = " | ".join(info.get("tags", []))
        rows.append(info)
    cols = ["file", "bytes", "channels", "rate", "bitrate_nominal", "seconds", "granule", "pages", "streams",
            "vendor", "tags", "status"]
    with open(out, "w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, cols, extrasaction="ignore")
        w.writeheader()
        w.writerows(rows)
    ok = sum(1 for r in rows if r["status"] == "ok")
    print(f"ogg files {len(rows)} ok {ok}")
    for r in rows:
        if r["status"] != "ok":
            print("  ", r["file"], r["status"])


if __name__ == "__main__":
    main(sys.argv)
