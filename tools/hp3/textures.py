"""Convert every texture in HP3 packages to PNG (mip 0) and report formats/failures.

UE2 texture body (verified on v99..v129 packages here): tagged properties (Format, USize, VSize,
Palette, ...), then TArray<FMipmap>: compact count, per mip: i32 SkipPos (absolute file offset of the
end of the data), compact byte count, bytes, i32 USize, i32 VSize, u8 UBits, u8 VBits.

Usage: python -I tools/hp3/textures.py <HP3 root> <outdir> [package-file ...]
Writes PNGs to <outdir>/<Package>/<Group.Name>.png and <outdir>/textures_report.tsv
"""
import os
import sys
import collections

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp3lib  # noqa: E402
import upkg  # noqa: E402

FORMATS = {0: "P8", 1: "RGBA7", 2: "RGB16", 3: "DXT1", 4: "RGB8", 5: "RGBA8", 6: "NODATA", 7: "DXT3", 8: "DXT5",
           9: "L8", 10: "G16", 11: "RRRGGGBBB", 12: "CxV8U8"}
TEX_CLASSES = {"Texture", "FireTexture", "WetTexture", "IceTexture", "WaveTexture", "WaterTexture", "FluidTexture",
               "Cubemap", "ShadowBitmapMaterial", "ScriptedTexture"}


def rgb565(c):
    r = ((c >> 11) & 31).astype(np.uint32)
    g = ((c >> 5) & 63).astype(np.uint32)
    b = (c & 31).astype(np.uint32)
    return np.stack([(r << 3) | (r >> 2), (g << 2) | (g >> 4), (b << 3) | (b >> 2)], -1).astype(np.int32)


def dxt_color(blocks, dxt1):
    """blocks: (N, 8) uint8 color blocks -> (N, 16, 4) RGBA"""
    c0 = blocks[:, 0].astype(np.uint16) | (blocks[:, 1].astype(np.uint16) << 8)
    c1 = blocks[:, 2].astype(np.uint16) | (blocks[:, 3].astype(np.uint16) << 8)
    idx = blocks[:, 4:8].astype(np.uint32)
    bits = idx[:, 0] | (idx[:, 1] << 8) | (idx[:, 2] << 16) | (idx[:, 3] << 24)
    p0, p1 = rgb565(c0), rgb565(c1)
    n = len(blocks)
    pal = np.zeros((n, 4, 4), np.int32)
    pal[:, 0, :3], pal[:, 1, :3] = p0, p1
    pal[:, :, 3] = 255
    four = (c0 > c1) | (not dxt1)
    four = np.broadcast_to(four, (n,)) if np.ndim(four) == 0 else four
    pal[:, 2, :3] = np.where(four[:, None], (2 * p0 + p1) // 3, (p0 + p1) // 2)
    pal[:, 3, :3] = np.where(four[:, None], (p0 + 2 * p1) // 3, 0)
    if dxt1:
        pal[:, 3, 3] = np.where(four, 255, 0)
    sel = np.stack([(bits >> (2 * i)) & 3 for i in range(16)], -1)
    out = np.take_along_axis(pal, sel[:, :, None].astype(np.int64).repeat(4, -1), 1)
    return out


def dxt_decode(data, w, h, fmt):
    bw, bh = max(1, (w + 3) // 4), max(1, (h + 3) // 4)
    bs = 8 if fmt == "DXT1" else 16
    n = bw * bh
    raw = np.frombuffer(data[:n * bs], np.uint8)
    if len(raw) < n * bs:
        raise ValueError(f"short DXT data {len(raw)} < {n * bs}")
    raw = raw.reshape(n, bs)
    if fmt == "DXT1":
        px = dxt_color(raw, True)
    else:
        px = dxt_color(raw[:, 8:16], False)
        if fmt == "DXT3":
            a = raw[:, :8]
            al = np.stack([(a[:, i // 2] >> (4 * (i % 2))) & 15 for i in range(16)], -1).astype(np.int32)
            px[:, :, 3] = al * 17
        else:
            a0 = raw[:, 0].astype(np.int32)
            a1 = raw[:, 1].astype(np.int32)
            ab = np.zeros(n, np.uint64)
            for i in range(6):
                ab |= raw[:, 2 + i].astype(np.uint64) << np.uint64(8 * i)
            sel = np.stack([((ab >> np.uint64(3 * i)) & np.uint64(7)).astype(np.int32) for i in range(16)], -1)
            pal = np.zeros((n, 8), np.int32)
            pal[:, 0], pal[:, 1] = a0, a1
            big = a0 > a1
            for i in range(1, 7):
                pal[:, i + 1] = np.where(big, ((7 - i) * a0 + i * a1) // 7, 0)
            for i in range(1, 5):
                pal[:, i + 1] = np.where(big, pal[:, i + 1], ((5 - i) * a0 + i * a1) // 5)
            pal[:, 6] = np.where(big, pal[:, 6], 0)
            pal[:, 7] = np.where(big, pal[:, 7], 255)
            px[:, :, 3] = np.take_along_axis(pal, sel, 1)
    img = px.reshape(bh, bw, 4, 4, 4).transpose(0, 2, 1, 3, 4).reshape(bh * 4, bw * 4, 4)
    return img[:h, :w].astype(np.uint8)


def read_palette(pkg, e):
    r = hp3lib.obj_header(pkg, e)
    upkg.read_prop_tags(pkg, r, e.offset + e.size)
    n = r.index()
    raw = np.frombuffer(pkg.data[r.p:r.p + 4 * n], np.uint8).reshape(n, 4).copy()
    return raw  # R,G,B,A


class TexReader:
    def __init__(self, ps):
        self.ps = ps
        self.cm = hp3lib.ClassModel(ps)
        self.td = hp3lib.TagDecoder(ps, self.cm)

    def read(self, pkg, e):
        r = hp3lib.obj_header(pkg, e)
        items = self.td.decode(pkg, r, e.offset + e.size, None)
        props = {}
        for name, aidx, val, typ, sname in items:
            props[name if not aidx else f"{name}[{aidx}]"] = val
        raw_items = {}
        # re-read raw for the palette reference
        rr = hp3lib.obj_header(pkg, e)
        for t in upkg.read_prop_tags(pkg, rr, e.offset + e.size):
            raw_items[t.name] = t
        pal_ref = None
        if "Palette" in raw_items:
            pal_ref = upkg.Reader(pkg.data, raw_items["Palette"].value_offset).index()
        fmt = int(props.get("Format", "0")) if props.get("Format", "0").isdigit() else 0
        mips = []
        n = r.index()
        for _ in range(n):
            skip = r.i32()
            cnt = r.index()
            start = r.p
            r.p += cnt
            if skip and skip != r.p:
                raise ValueError(f"lazy array skip mismatch {skip} != {r.p}")
            usz, vsz = r.i32(), r.i32()
            ub, vb = r.u8(), r.u8()
            mips.append((start, cnt, usz, vsz))
        return props, fmt, pal_ref, mips, r.p

    def to_image(self, pkg, e):
        props, fmt, pal_ref, mips, endp = self.read(pkg, e)
        fname = FORMATS.get(fmt, str(fmt))
        if not mips:
            return None, fname, props, "no mips"
        start, cnt, w, h = mips[0]
        if cnt == 0:
            return None, fname, props, ("procedural, pixels generated at runtime" if e.class_name != "Texture"
                                        else "empty mip data")
        data = pkg.data[start:start + cnt]
        if fname == "P8":
            if not pal_ref:
                return None, fname, props, "P8 without palette"
            pp, pe = self.ps.resolve(pkg, pal_ref)
            if pe is None:
                return None, fname, props, "palette unresolved"
            pal = read_palette(pp, pe)
            idx = np.frombuffer(data[:w * h], np.uint8).reshape(h, w)
            img = pal[idx]
            masked = props.get("bMasked") == "True"
            alpha = props.get("bAlphaTexture") == "True"
            if not alpha:
                img[:, :, 3] = 255
            if masked:
                img[idx == 0, 3] = 0
            return Image.fromarray(img), fname, props, ""
        if fname in ("DXT1", "DXT3", "DXT5"):
            return Image.fromarray(dxt_decode(data, w, h, fname)), fname, props, ""
        if fname == "RGBA8":
            a = np.frombuffer(data[:w * h * 4], np.uint8).reshape(h, w, 4)[:, :, [2, 1, 0, 3]]
            return Image.fromarray(a.copy()), fname, props, ""
        if fname == "RGB8":
            a = np.frombuffer(data[:w * h * 3], np.uint8).reshape(h, w, 3)[:, :, [2, 1, 0]]
            return Image.fromarray(a.copy()), fname, props, ""
        if fname == "L8":
            a = np.frombuffer(data[:w * h], np.uint8).reshape(h, w)
            return Image.fromarray(a.copy()), fname, props, ""
        if fname == "G16":
            a = np.frombuffer(data[:w * h * 2], np.uint16).reshape(h, w)
            return Image.fromarray((a >> 8).astype(np.uint8)), fname, props, ""
        return None, fname, props, f"unsupported format {fname}"


def main(argv):
    root, outdir = argv[1], argv[2]
    files = argv[3:]
    ps = hp3lib.PackageSet(root)
    if not files:
        for sd in ("textures", "system", "StaticMeshes", "Animations", "maps"):
            d = os.path.join(root, sd)
            for f in sorted(os.listdir(d)):
                if os.path.splitext(f)[1].lower() in (".utx", ".u", ".usx", ".ukx", ".unr"):
                    files.append(os.path.join(d, f))
    tr = TexReader(ps)
    rep = open(os.path.join(outdir, "textures_report.tsv"), "w", encoding="utf-8") \
        if os.makedirs(outdir, exist_ok=True) is None else None
    rep.write("package\ttexture\tclass\tformat\twidth\theight\tmips\tstatus\n")
    fmt_count = collections.Counter()
    status = collections.Counter()
    for f in files:
        pn = os.path.splitext(os.path.basename(f))[0]
        pkg = ps.get(pn) or ps.load_path(f)
        od = os.path.join(outdir, pn)
        for e in pkg.exports:
            if e.class_name not in TEX_CLASSES:
                continue
            try:
                img, fname, props, err = tr.to_image(pkg, e)
                _, _, _, mips, _ = tr.read(pkg, e)
                w, h = (mips[0][2], mips[0][3]) if mips else (0, 0)
                if img is not None:
                    os.makedirs(od, exist_ok=True)
                    safe = "".join(ch if ch.isalnum() or ch in "._-" else "_" for ch in e.path)
                    img.save(os.path.join(od, safe + ".png"))
                    st = "ok"
                else:
                    st = err
            except Exception as ex:
                fname, w, h, mips, st = "?", 0, 0, [], f"error {ex}"
            fmt_count[(e.class_name, fname)] += 1
            status["ok" if st == "ok" else st.split(" ")[0] if st.startswith("error") else st] += 1
            rep.write(f"{pn}\t{e.path}\t{e.class_name}\t{fname}\t{w}\t{h}\t{len(mips)}\t{st}\n")
        if pn.lower() not in ("core", "engine", "hgame", "kwgame", "gui", "gameplay", "fire"):
            ps.cache.pop(pn.lower(), None)  # keep memory bounded
    rep.close()
    print("formats:", dict(fmt_count))
    print("status:", dict(status))


if __name__ == "__main__":
    main(sys.argv)
