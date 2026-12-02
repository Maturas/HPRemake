"""Shared helpers for the HP1 asset extractors (tex2png.py, sounds.py, music.py, fonts.py).

Imports the shared reader tools/upkg/upkg.py (not modified). Adds:
  - package discovery under the HP1 data root and an import resolver (cross-package object refs)
  - property-value decoding for the tags upkg.read_prop_tags returns
  - UE1 Texture mip / Palette native readers, verified on HP1 bytes (see assets_summary.txt)
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import glob
import os
import re
import struct
import sys

sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg"))
import upkg  # noqa: E402

HP1_ROOT = os.path.join(HPREMAKE_ROOT, r"HP1")
WORK = os.path.join(HPREMAKE_ROOT, r"work\hp1")

PKG_GLOBS = ["Textures/*.utx", "Textures/*_utx", "Sounds/*.uax", "Sounds/*_uax", "Music/*.umx",
             "System/*.u", "Maps/*.unr"]


def all_package_files(root: str = HP1_ROOT) -> list[str]:
    out = []
    for g in PKG_GLOBS:
        out += glob.glob(os.path.join(root, g))
    return sorted(set(out))


def pkg_name_of(path: str) -> str:
    """Package (object) name of a file: 'MenuArt.eng_utx' -> 'MenuArt'."""
    base = os.path.basename(path)
    return base.split(".")[0]


_STEMS = None


def out_dir_name(path: str) -> str:
    """Output sub-folder name = file stem; localised variants keep their extension (MenuArt_eng_utx);
    stems shared by two files (Textures/Editor.utx vs System/Editor.u) get the extension appended (Editor_u)."""
    global _STEMS
    if _STEMS is None:
        import collections
        _STEMS = collections.Counter(os.path.splitext(os.path.basename(f))[0].lower()
                                     for f in all_package_files(os.path.dirname(os.path.dirname(path))))
    base = os.path.basename(path)
    stem, ext = os.path.splitext(base)
    if ext.lower() in (".utx", ".uax", ".umx", ".u", ".unr"):
        return stem if _STEMS[stem.lower()] <= 1 else f"{stem}_{ext[1:]}"
    return base.replace(".", "_")  # MenuArt.eng_utx -> MenuArt_eng_utx


class PackageCache:
    """Loads packages lazily; resolves import refs to (package, export) in other files."""

    def __init__(self, root: str = HP1_ROOT):
        self.root = root
        self.by_name: dict[str, str] = {}
        for f in all_package_files(root):
            n = pkg_name_of(f).lower()
            # prefer the non-localised file (Foo.utx over Foo.eng_utx) as the canonical package
            if n not in self.by_name or "_" in os.path.splitext(self.by_name[n])[1]:
                self.by_name[n] = f
        self.loaded: dict[str, upkg.Package] = {}

    def get(self, path: str) -> upkg.Package:
        if path not in self.loaded:
            self.loaded[path] = upkg.load(path)
        return self.loaded[path]

    def resolve(self, pkg: upkg.Package, ref: int):
        """Return (Package, Export) for an object ref, following imports into other files."""
        if ref > 0:
            return pkg, pkg.exports[ref - 1]
        if ref == 0:
            return None, None
        full = pkg.obj_path(ref)  # Outer.Group.Name
        parts = full.split(".")
        f = self.by_name.get(parts[0].lower())
        if not f:
            return None, None
        other = self.get(f)
        want = ".".join(parts[1:]).lower()
        cls = pkg.imports[-ref - 1].class_name
        for e in other.exports:
            if e.path.lower() == want and e.class_name == cls:
                return other, e
        for e in other.exports:  # fallback: by name and class only
            if e.name.lower() == parts[-1].lower() and e.class_name == cls:
                return other, e
        return other, None


# ---- property decoding ----------------------------------------------------------
def read_props(pkg: upkg.Package, e: upkg.Export):
    """Returns (props dict, native_offset). Props: name -> value (arrays: name[i])."""
    r = upkg.object_body_start(pkg, e)
    end = e.offset + e.size
    tags = upkg.read_prop_tags(pkg, r, end)
    props = {}
    for t in tags:
        key = t.name if t.array_index == 0 else f"{t.name}[{t.array_index}]"
        d = pkg.data
        o = t.value_offset
        if t.type == "Bool":
            v = bool(t.bool_value)
        elif t.type == "Byte":
            v = d[o]
        elif t.type == "Int":
            v = struct.unpack_from("<i", d, o)[0]
        elif t.type == "Float":
            v = struct.unpack_from("<f", d, o)[0]
        elif t.type in ("Object", "Class"):
            v = ("ref", upkg.Reader(d, o).index())
        elif t.type == "Name":
            v = pkg.name_at(upkg.Reader(d, o))
        elif t.type in ("String", "Str"):
            v = upkg.Reader(d, o).fstring()
        elif t.type == "Struct" and t.struct_name == "Color" and t.size == 4:
            v = tuple(d[o:o + 4])
        else:
            v = ("raw", t.type, t.struct_name, bytes(d[o:o + t.size]))
        props[key] = v
    return props, r.p


# ---- Texture / Palette native readers -------------------------------------------
TEXF = {0: "P8", 1: "RGBA7", 2: "RGB16", 3: "DXT1", 4: "RGB8", 5: "RGBA8"}


class Mip:
    __slots__ = ("data_off", "data_len", "usize", "vsize", "ubits", "vbits", "skip")

    def __repr__(self):
        return f"Mip({self.usize}x{self.vsize} len={self.data_len} @{self.data_off})"


def read_mips(pkg: upkg.Package, r: upkg.Reader, end: int) -> list[Mip]:
    """UE1 TArray<FMipmap>: count, then per mip [INT skip (ver>=63)] + TLazyArray<BYTE> + USize,VSize (INT) + UBits,VBits (BYTE)."""
    n = r.index()
    if n < 0 or n > 16:
        raise ValueError(f"bad mip count {n} @ {r.p}")
    mips = []
    for _ in range(n):
        m = Mip()
        m.skip = r.i32() if pkg.version >= 63 else None
        m.data_len = r.index()
        m.data_off = r.p
        r.p += m.data_len
        if m.skip is not None and m.skip != r.p:
            raise ValueError(f"mip skip offset {m.skip} != data end {r.p}")
        m.usize = r.i32()
        m.vsize = r.i32()
        m.ubits = r.u8()
        m.vbits = r.u8()
        if r.p > end:
            raise ValueError("mip overruns export")
        mips.append(m)
    return mips


def read_palette(pkg: upkg.Package, e: upkg.Export) -> list[tuple]:
    props, off = read_props(pkg, e)
    r = upkg.Reader(pkg.data, off)
    n = r.index()
    cols = []
    for _ in range(n):
        cols.append(tuple(pkg.data[r.p:r.p + 4]))
        r.p += 4
    return cols


def safe_name(s: str) -> str:
    return re.sub(r'[<>:"/\\|?*]', "_", s)


def decode_dxt1(data: bytes, w: int, h: int):
    import numpy as np
    out = np.zeros((max(h, 4), max(w, 4), 4), dtype=np.uint8)
    bw, bh = max(1, (w + 3) // 4), max(1, (h + 3) // 4)
    p = 0
    for by in range(bh):
        for bx in range(bw):
            c0, c1, bits = struct.unpack_from("<HHI", data, p)
            p += 8

            def rgb(c):
                return [((c >> 11) & 31) * 255 // 31, ((c >> 5) & 63) * 255 // 63, (c & 31) * 255 // 31, 255]
            a, b = rgb(c0), rgb(c1)
            if c0 > c1:
                pal = [a, b, [(2 * a[i] + b[i]) // 3 for i in range(3)] + [255],
                       [(a[i] + 2 * b[i]) // 3 for i in range(3)] + [255]]
            else:
                pal = [a, b, [(a[i] + b[i]) // 2 for i in range(3)] + [255], [0, 0, 0, 0]]
            for py in range(4):
                for px in range(4):
                    idx = (bits >> (2 * (py * 4 + px))) & 3
                    out[by * 4 + py, bx * 4 + px] = pal[idx]
    return out[:h, :w]


# ---- Sound / Music native readers -----------------------------------------------
def read_sound_native(pkg: upkg.Package, e: upkg.Export):
    """UE1 USound/UMusic native: FName Format, [INT skip (ver>=63)], TLazyArray<BYTE> payload, then
    (HP1 v76 Sound: 7 INTs, HP1 v75/v76 Music: 4 INTs) KnowWonder trailer. Returns dict."""
    props, off = read_props(pkg, e)
    r = upkg.Reader(pkg.data, off)
    end = e.offset + e.size
    fmt = pkg.name_at(r)
    skip = r.i32() if pkg.version >= 63 else None
    n = r.index()
    po = r.p
    r.p += n
    if skip is not None and skip != r.p:
        raise ValueError(f"skip {skip} != payload end {r.p}")
    tail = pkg.data[r.p:end]
    ints = list(struct.unpack_from(f"<{len(tail) // 4}i", tail)) if len(tail) % 4 == 0 else None
    return dict(props=props, format=fmt, payload_off=po, payload_len=n, tail=tail, tail_ints=ints)


_MP_BR = {  # (version_is_mpeg1, layer) -> kbps table
    (True, 2): [0, 32, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 384],
    (False, 2): [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
    (True, 3): [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320],
    (False, 3): [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160],
}
_MP_SR = {3: [44100, 48000, 32000], 2: [22050, 24000, 16000], 0: [11025, 12000, 8000]}
_MP_VER = {3: "MPEG-1", 2: "MPEG-2", 0: "MPEG-2.5"}
_MP_LAYER = {3: "I", 2: "II", 1: "III"}
_MP_MODE = {0: "stereo", 1: "joint", 2: "dual", 3: "mono"}


def walk_mpeg_audio(buf: bytes):
    """Walk MPEG audio frames (Layer II/III). Returns summary dict; 'end' = bytes consumed by whole frames."""
    p = 0
    frames = 0
    first = None
    brs = set()
    modes = set()
    n = len(buf)
    while p + 4 <= n:
        b0, b1, b2, b3 = buf[p], buf[p + 1], buf[p + 2], buf[p + 3]
        if b0 != 0xFF or (b1 & 0xE0) != 0xE0:
            break
        ver = (b1 >> 3) & 3
        layer = (b1 >> 1) & 3
        bri = b2 >> 4
        sri = (b2 >> 2) & 3
        pad = (b2 >> 1) & 1
        if ver == 1 or layer not in (2, 3) or bri in (0, 15) or sri == 3:
            break
        sr = _MP_SR[ver][sri]
        kbps = _MP_BR[(ver == 3, layer)][bri]
        spf = 1152 if (layer == 2 or ver == 3) else 576
        size = spf // 8 * kbps * 1000 // sr + pad
        if p + size > n:
            break
        if first is None:
            first = dict(version=_MP_VER[ver], layer=_MP_LAYER[layer], rate=sr, spf=spf,
                         crc=not (b1 & 1))
        brs.add(kbps)
        modes.add(_MP_MODE[b3 >> 6])
        frames += 1
        p += size
    if first is None:
        return None
    ch = 1 if modes == {"mono"} else 2
    first.update(frames=frames, end=p, trailing=n - p, kbps=sorted(brs), modes=sorted(modes), channels=ch,
                 samples=frames * first["spf"], seconds=frames * first["spf"] / first["rate"])
    return first


def parse_riff_wave(buf: bytes):
    if buf[:4] != b"RIFF" or buf[8:12] != b"WAVE":
        return None
    p = 12
    info = dict(riff_size=struct.unpack_from("<I", buf, 4)[0], chunks=[])
    while p + 8 <= len(buf):
        cid = buf[p:p + 4]
        sz = struct.unpack_from("<I", buf, p + 4)[0]
        info["chunks"].append(cid.decode("latin-1"))
        body = buf[p + 8:p + 8 + sz]
        if cid == b"fmt ":
            tag, ch, rate, _bps, align, bits = struct.unpack_from("<HHIIHH", body)
            info.update(tag=tag, channels=ch, rate=rate, bits=bits, align=align)
        elif cid == b"data":
            info["data_off"] = p + 8
            info["data_len"] = sz
        elif cid == b"smpl" and len(body) >= 36:
            nl = struct.unpack_from("<I", body, 28)[0]
            loops = []
            for i in range(nl):
                o = 36 + 24 * i
                if o + 24 <= len(body):
                    _id, typ, st, en, frac, cnt = struct.unpack_from("<IIIIII", body, o)
                    loops.append((typ, st, en, cnt))
            info["smpl_loops"] = loops
        elif cid == b"cue ":
            info["cues"] = struct.unpack_from("<I", body)[0] if sz >= 4 else 0
        p += 8 + sz + (sz & 1)
    return info
