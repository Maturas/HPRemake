"""HP2 texture exporter: every Texture-derived export in every package -> PNG (mip 0).

python -I tools/hp2/tex2png.py <install_root> <outdir> [--survey]

Serialisation (verified on HP2 packages v61/68/69/76/79, licensee 0; see docs/analysis/HP2.md):
  UObject header (no state frame for textures) + tagged properties up to 'None'
  (Format, Palette, UBits, VBits, USize, VSize, UClamp, VClamp, MipZero, MaxColor, InternalTime[2], flags...)
  then UTexture native data:
    compact  mip_count
    per mip:
      v >= 63: i32 skip_offset  = absolute file offset just past this mip's data block
      compact  data_size
      u8[data_size] data
      i32 USize, i32 VSize, u8 UBits, u8 VBits
    if bHasComp: same array again (CompMips) in CompFormat  (none seen in HP2)
  Procedural subclasses (FireTexture, WetTexture, IceTexture, WaveTexture, ScriptedTexture) append
  their own native data after the mip array; the base mip 0 is still stored and exported here.

Formats: Bitmap.uc (Engine.u source survives) declares ETextureFormat
  0 TEXF_P8, 1 TEXF_RGB32, 2 TEXF_RGB64, 3 TEXF_DXT1, 4 TEXF_RGB24
P8: index -> Palette export (compact count + count*RGBA bytes); bMasked -> index 0 transparent.
"""
from __future__ import annotations

import csv
import os
import struct
import sys
import zlib

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fork_a_common import upkg, decode_props, iter_packages, safe_name  # noqa: E402

TEX_CLASSES = {"Texture", "FireTexture", "WetTexture", "IceTexture", "WaveTexture", "WaterTexture",
               "FractalTexture", "ScriptedTexture"}
FORMATS = {0: "P8", 1: "RGB32", 2: "RGB64", 3: "DXT1", 4: "RGB24"}


def read_mips(pkg, r, end):
    mips = []
    n = r.index()
    if n < 0 or n > 16:
        raise ValueError(f"bad mip count {n}")
    for _ in range(n):
        skip = r.i32() if pkg.version >= 63 else None
        size = r.index()
        if size < 0 or r.p + size > end:
            raise ValueError(f"bad mip size {size}")
        start = r.p
        r.p += size
        if skip is not None and skip != r.p:
            raise ValueError(f"skip offset {skip:#x} != data end {r.p:#x}")
        u, v = r.i32(), r.i32()
        ub, vb = r.u8(), r.u8()
        mips.append({"offset": start, "size": size, "u": u, "v": v, "ubits": ub, "vbits": vb})
    return mips


def read_palette(pkg, ref, cache):
    if ref in cache:
        return cache[ref]
    if ref <= 0:
        cache[ref] = None  # import: palette lives in another package (resolved by caller)
        return None
    e = pkg.exports[ref - 1]
    props, r = decode_props(pkg, e)
    n = r.index()
    raw = pkg.data[r.p:r.p + 4 * n]
    pal = np.frombuffer(raw, dtype=np.uint8).reshape(n, 4).copy()
    cache[ref] = pal
    return pal


def decode_dxt1(data: bytes, w: int, h: int) -> np.ndarray:
    bw, bh = max(1, (w + 3) // 4), max(1, (h + 3) // 4)
    blocks = np.frombuffer(data[:bw * bh * 8], dtype=np.uint8).reshape(bh, bw, 8)
    c0 = blocks[..., 0].astype(np.uint32) | (blocks[..., 1].astype(np.uint32) << 8)
    c1 = blocks[..., 2].astype(np.uint32) | (blocks[..., 3].astype(np.uint32) << 8)
    bits = (blocks[..., 4].astype(np.uint32) | (blocks[..., 5].astype(np.uint32) << 8) |
            (blocks[..., 6].astype(np.uint32) << 16) | (blocks[..., 7].astype(np.uint32) << 24))

    def rgb(c):
        r = ((c >> 11) & 31) * 255 // 31
        g = ((c >> 5) & 63) * 255 // 63
        b = (c & 31) * 255 // 31
        return np.stack([r, g, b], -1).astype(np.int32)
    p0, p1 = rgb(c0), rgb(c1)
    four = (c0 > c1)[..., None]
    p2 = np.where(four, (2 * p0 + p1) // 3, (p0 + p1) // 2)
    p3 = np.where(four, (p0 + 2 * p1) // 3, 0)
    pal = np.stack([p0, p1, p2, p3], -2)  # bh,bw,4,3
    alpha = np.ones((bh, bw, 4), np.int32) * 255
    alpha[..., 3] = np.where(c0 > c1, 255, 0)
    out = np.zeros((bh * 4, bw * 4, 4), np.uint8)
    for py in range(4):
        for px in range(4):
            idx = (bits >> (2 * (py * 4 + px))) & 3
            col = np.take_along_axis(pal, idx[..., None, None].repeat(3, -1), axis=2)[..., 0, :]
            a = np.take_along_axis(alpha, idx[..., None], axis=2)[..., 0]
            out[py::4, px::4, :3] = col
            out[py::4, px::4, 3] = a
    return out[:h, :w]


def write_png(path: str, rgba: np.ndarray):
    """Minimal RGBA8 PNG writer (zlib only) so the C# port needs no image library."""
    h, w = rgba.shape[:2]
    raw = b"".join(b"\0" + rgba[y].tobytes() for y in range(h))

    def chunk(t, d):
        c = struct.pack(">I", len(d)) + t + d
        return c + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    png = b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) + \
        chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b"")
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "wb") as f:
        f.write(png)


def palette_from_import(ref, pkg, root_index):
    """Resolve an imported palette (Package.Group.Name) via the package index (other packages)."""
    imp = pkg.imports[-ref - 1]
    path = pkg.obj_path(ref)
    top = path.split(".")[0].lower()
    target = root_index.get(top)
    if not target:
        return None, f"import {path}: package not found"
    other = upkg.load(target) if isinstance(target, str) else target
    root_index[top] = other
    sub = ".".join(path.split(".")[1:]).lower()
    for e in other.exports:
        if e.path.lower() == sub and e.class_name == "Palette":
            return read_palette(other, e.index + 1, {}), None
    return None, f"import {path}: not found"


def resolve_palette(pkg, pref, pal_cache, root_index):
    if pref > 0:
        return read_palette(pkg, pref, pal_cache)
    if pref < 0:
        pal, err = palette_from_import(pref, pkg, root_index)
        if pal is None:
            raise ValueError(err)
        return pal
    raise ValueError("P8 without palette")


def decode_texture(pkg, e, pal_cache, root_index, row, depth=0):
    """Return RGBA mip 0 of a Texture export. Procedural textures (bParametric, mip size 0):
    Wet/Ice/Scripted -> their SourceTexture's pixels through the procedural's own palette;
    Fire/Wave -> a 256x16 palette ramp (pixels exist only at run time)."""
    props, r = decode_props(pkg, e)
    end = e.offset + e.size
    fmt = props.get("Format", 0)
    row.setdefault("format", FORMATS.get(fmt, f"?{fmt}"))
    row.setdefault("masked", int(bool(props.get("bMasked"))))
    mips = read_mips(pkg, r, end)
    if props.get("bHasComp"):
        row["compmips"] = len(read_mips(pkg, r, end))
    if e.class_name == "FireTexture":
        nsparks = r.index()
        r.p += 8 * nsparks  # FSpark: Type, Heat, X, Y, ByteA..ByteD (8 bytes)
        row["sparks"] = nsparks
    row.setdefault("mips", len(mips))
    row.setdefault("trailing", end - r.p)
    if not mips:
        raise ValueError("no mips")
    m = mips[0]
    w, h = m["u"], m["v"]
    row.setdefault("size", f"{w}x{h}")
    data = pkg.data[m["offset"]:m["offset"] + m["size"]]
    if fmt == 0:
        pref = props.get("Palette", 0)
        row.setdefault("palette", pkg.obj_path(pref) if pref else "")
        pal = resolve_palette(pkg, pref, pal_cache, root_index)
        if m["size"] == 0 and props.get("bParametric"):
            src = props.get("SourceTexture", 0)
            if src > 0 and depth == 0:
                se = pkg.exports[src - 1]
                srow = {}
                base = decode_texture(pkg, se, pal_cache, root_index, srow, depth + 1)
                row["procedural"] = f"source={se.path}"
                # base image = SourceTexture decoded with its own palette (run-time effect not simulated)
                return base
            ramp = np.repeat(pal[None, :, :], 16, axis=0).copy()
            ramp[..., 3] = 255
            row["procedural"] = "palette-ramp (pixels generated at run time)"
            return ramp
        if len(data) < w * h:
            raise ValueError(f"P8 data {len(data)} < {w * h}")
        idx = np.frombuffer(data[:w * h], np.uint8).reshape(h, w)
        rgba = pal[idx].copy()
        rgba[..., 3] = 255
        if row["masked"]:
            rgba[idx == 0, 3] = 0
        return rgba
    if fmt == 3:
        return decode_dxt1(data, w, h)
    if fmt == 1:  # RGB32: BGRA in memory
        a = np.frombuffer(data[:w * h * 4], np.uint8).reshape(h, w, 4)
        return a[..., [2, 1, 0, 3]].copy()
    if fmt == 4:
        a = np.frombuffer(data[:w * h * 3], np.uint8).reshape(h, w, 3)
        return np.dstack([a[..., [2, 1, 0]], np.full((h, w), 255, np.uint8)])
    raise ValueError(f"unsupported format {fmt}")


def main(argv):
    root, outdir = argv[1], argv[2]
    survey = "--survey" in argv
    os.makedirs(outdir, exist_ok=True)
    pkgs = list(iter_packages(root))
    root_index = {}
    for p in pkgs:
        base = os.path.basename(p).split(".")[0].lower()
        root_index.setdefault(base, p)
    rows = []
    stats = {}
    for path in pkgs:
        pkg = upkg.load(path)
        rel_pkg = os.path.relpath(path, root).replace("\\", "/")
        pal_cache = {}
        for e in pkg.exports:
            if e.class_name not in TEX_CLASSES:
                continue
            row = {"package": rel_pkg, "version": pkg.version, "path": e.path, "class": e.class_name}
            try:
                rgba = decode_texture(pkg, e, pal_cache, root_index, row)
                if not survey:
                    out = os.path.join(outdir, safe_name(rel_pkg.replace("/", "_")),
                                       *[safe_name(x) for x in e.path.split(".")]) + ".png"
                    write_png(out, rgba)
                row["status"] = "ok"
            except Exception as ex:
                row["status"] = f"FAIL {ex}"
            rows.append(row)
            k = (e.class_name, row.get("format"), row["status"][:4], pkg.version, row.get("trailing", -1))
            stats[k] = stats.get(k, 0) + 1
    with open(os.path.join(outdir, "textures_manifest.csv"), "w", newline="") as f:
        cols = ["package", "version", "path", "class", "format", "size", "mips", "masked", "palette",
                "trailing", "compmips", "sparks", "procedural", "status"]
        w = csv.DictWriter(f, cols, extrasaction="ignore")
        w.writeheader()
        w.writerows(rows)
    for k, v in sorted(stats.items(), key=lambda kv: str(kv[0])):
        print(v, k)
    ok = sum(1 for r in rows if r["status"] == "ok")
    print(f"textures {len(rows)} ok {ok} failed {len(rows) - ok}")
    for r in rows:
        if r["status"] != "ok":
            print("  ", r["package"], r["path"], r["status"])


if __name__ == "__main__":
    main(sys.argv)
