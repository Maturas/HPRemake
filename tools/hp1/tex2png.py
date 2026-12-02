"""Convert every HP1 Texture (and Texture subclass) export to PNG (mip 0).

Usage: python -I tools/hp1/tex2png.py [HP1_ROOT] [OUT_ROOT]
Writes  OUT_ROOT/textures/<PackageFile>/<Group.>Name.png
        OUT_ROOT/textures_manifest.csv
        OUT_ROOT/textures_census.txt
Masking rule applied: if the texture has bMasked=True, palette index 0 -> alpha 0; otherwise alpha 255
(palette alpha bytes are recorded in the census but not used; see assets_summary.txt).
"""
from __future__ import annotations

import collections
import csv
import os
import sys
import traceback

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assetlib as A  # noqa: E402

TEX_CLASSES = {"Texture", "FireTexture", "WetTexture", "IceTexture", "WaveTexture", "WaterTexture",
               "FractalTexture", "ScriptedTexture"}


def palette_rgba(cache, pkg, ref):
    ppkg, pe = cache.resolve(pkg, ref)
    if pe is None:
        return None, pkg.obj_path(ref) + " (UNRESOLVED)"
    cols = A.read_palette(ppkg, pe)
    where = pe.path if ppkg is pkg else f"{A.pkg_name_of(ppkg.path)}.{pe.path}"
    return cols, where


def convert(cache, pkg, e, outdir, census, used_names):
    props, off = A.read_props(pkg, e)
    end = e.offset + e.size
    r = A.upkg.Reader(pkg.data, off)
    mips = A.read_mips(pkg, r, end)
    comp = []
    if props.get("bHasComp"):  # CompMips (format = CompFormat property) follow the P8 mips
        comp = A.read_mips(pkg, r, end)
    sparks = None
    if e.class_name == "FireTexture" and r.p < end:  # TArray<FSpark>, 8 bytes per spark
        sparks = r.index()
        r.p += 8 * sparks
    native_left = end - r.p
    fmt = props.get("Format", 0)
    fmtn = A.TEXF.get(fmt, f"?{fmt}")
    flags = sorted(k for k, v in props.items() if isinstance(v, bool) and v)
    row = dict(package=os.path.basename(pkg.path), path=e.path, cls=e.class_name, format=fmtn,
               usize=props.get("USize", ""), vsize=props.get("VSize", ""), mips=len(mips),
               palette="", flags=" ".join(flags), extra="", native_tail=native_left, png="", result="")
    refs = []
    for k in ("SourceTexture", "GlassTexture", "DetailTexture", "MacroTexture", "BumpMap", "AnimNext"):
        if k in props and isinstance(props[k], tuple) and props[k][0] == "ref" and props[k][1]:
            refs.append(f"{k}={pkg.obj_path(props[k][1])}")
    if comp:
        refs.append(f"CompMips={len(comp)}x{A.TEXF.get(props.get('CompFormat'), props.get('CompFormat'))}")
    if sparks is not None:
        refs.append(f"Sparks={sparks}")
    row["extra"] = "; ".join(refs)
    census["format"][fmtn] += 1
    census["class"][e.class_name] += 1
    for f in flags:
        census["flag"][f] += 1
    if not mips or mips[0].data_len == 0:
        row["result"] = "empty-mip (procedural, generated at runtime)" if e.class_name != "Texture" else "empty-mip"
        census["result"][row["result"]] += 1
        # still dump the palette of a procedural texture as a 256x16 strip for reference
        if "Palette" in props:
            cols, where = palette_rgba(cache, pkg, props["Palette"][1])
            row["palette"] = where
            if cols:
                strip = np.array([[c[0], c[1], c[2], 255] for c in cols], dtype=np.uint8)[None].repeat(16, 0)
                fn = os.path.join(outdir, A.safe_name(e.path) + ".palette.png")
                Image.fromarray(strip).save(fn)
                row["png"] = os.path.relpath(fn, A.WORK)
        return row
    m = mips[0]
    w, h = m.usize, m.vsize
    raw = pkg.data[m.data_off:m.data_off + m.data_len]
    if fmtn == "P8":
        if len(raw) != w * h:
            raise ValueError(f"P8 size mismatch {len(raw)} != {w}x{h}")
        cols, where = palette_rgba(cache, pkg, props["Palette"][1]) if "Palette" in props else (None, "NONE")
        row["palette"] = where
        if not cols:
            raise ValueError(f"palette missing: {where}")
        pal = np.array([list(c) for c in cols] + [[0, 0, 0, 0]] * (256 - len(cols)), dtype=np.uint8)
        alphas = set(pal[:len(cols), 3].tolist())
        census["palalpha"]["all255" if alphas == {255} else f"other:{sorted(alphas)[:4]}"] += 1
        pal[:, 3] = 255
        if props.get("bMasked"):
            pal[0, 3] = 0
        img = pal[np.frombuffer(raw, dtype=np.uint8)].reshape(h, w, 4)
    elif fmtn == "DXT1":
        img = A.decode_dxt1(raw, w, h)
    elif fmtn in ("RGBA8", "RGB8"):
        bpp = 4 if fmtn == "RGBA8" else 3
        a = np.frombuffer(raw, dtype=np.uint8).reshape(h, w, bpp)
        img = np.zeros((h, w, 4), np.uint8)
        img[..., 0], img[..., 1], img[..., 2] = a[..., 2], a[..., 1], a[..., 0]  # BGRA in memory
        img[..., 3] = a[..., 3] if bpp == 4 else 255
    else:
        raise ValueError(f"unsupported format {fmtn}")
    name = A.safe_name(e.path)
    key = name.lower()
    if key in used_names:  # case-insensitive filesystem collision
        used_names[key] += 1
        name = f"{name}__{used_names[key]}"
    else:
        used_names[key] = 0
    fn = os.path.join(outdir, name + ".png")
    Image.fromarray(img).save(fn)
    row["png"] = os.path.relpath(fn, A.WORK)
    row["result"] = "ok"
    if comp and A.TEXF.get(props.get("CompFormat")) == "DXT1" and comp[0].data_len:
        c0 = comp[0]
        cimg = A.decode_dxt1(pkg.data[c0.data_off:c0.data_off + c0.data_len], c0.usize, c0.vsize)
        Image.fromarray(cimg).save(os.path.join(outdir, name + ".dxt1.png"))
        census["compmips"]["DXT1 decoded"] += 1
    census["result"]["ok"] += 1
    census["size"][f"{w}x{h}"] += 1
    return row


def main(argv):
    root = argv[1] if len(argv) > 1 else A.HP1_ROOT
    out = argv[2] if len(argv) > 2 else A.WORK
    cache = A.PackageCache(root)
    census = collections.defaultdict(collections.Counter)
    rows = []
    pkgs_with = 0
    for f in A.all_package_files(root):
        pkg = cache.get(f)
        texs = [e for e in pkg.exports if e.class_name in TEX_CLASSES and e.size > 0]
        if not texs:
            cache.loaded.pop(f, None)
            continue
        pkgs_with += 1
        census["pkgver"][f"v{pkg.version}"] += 1
        outdir = os.path.join(out, "textures", A.out_dir_name(f))
        os.makedirs(outdir, exist_ok=True)
        used = {}
        for e in texs:
            try:
                rows.append(convert(cache, pkg, e, outdir, census, used))
            except Exception as ex:
                census["result"]["FAIL"] += 1
                rows.append(dict(package=os.path.basename(f), path=e.path, cls=e.class_name, result=f"FAIL: {ex}"))
                traceback.print_exc()
    fields = ["package", "path", "cls", "format", "usize", "vsize", "mips", "palette", "flags", "extra",
              "native_tail", "png", "result"]
    with open(os.path.join(out, "textures_manifest.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=fields)
        w.writeheader()
        for r in rows:
            w.writerow(r)
    with open(os.path.join(out, "textures_census.txt"), "w", encoding="utf-8") as fh:
        fh.write(f"packages with textures: {pkgs_with}\ntexture exports: {len(rows)}\n")
        for k, c in census.items():
            fh.write(f"\n[{k}]\n")
            for n, v in c.most_common():
                fh.write(f"  {v:6d}  {n}\n")
    print(open(os.path.join(out, "textures_census.txt"), encoding="utf-8").read())
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
