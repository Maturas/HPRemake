"""Decode every HP1 Font export: page textures + glyph rectangles (+ KnowWonder TTF-fallback fields).

Usage: python -I tools/hp1/fonts.py [HP1_ROOT] [OUT_ROOT]
Writes OUT_ROOT/fonts/<PackageFile>/<Font>.json, <Font>.sample.png (test string rendered from the glyph
pages, white-on-dark), OUT_ROOT/fonts_manifest.csv.

UFont native layout (verified against Engine.dll UFont::Serialize RVA 0x942f0 and the bytes):
  TArray<FFontPage> Pages            FFontPage = compact Texture ref + TArray<FFontCharacter>
                                     FFontCharacter = INT StartU, StartV, USize, VSize
  INT CharactersPerPage              (asserted power of two)
  v>=69: TMap<WORD,WORD> CharRemap   (compact pair count + 2x WORD per pair -- always 0 pairs in HP1)
         INT bIsRemapped
  if Pages.Num()==0 && CharactersPerPage==0 (KnowWonder extension, v76):
         FString FontName, INT Height  (system/TrueType font drawn at runtime: Batang / Tahoma / system)
Glyph lookup: char c -> Pages[c / CharactersPerPage].Characters[c % CharactersPerPage].
"""
from __future__ import annotations

import csv
import json
import os
import struct
import sys

import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import assetlib as A  # noqa: E402
import tex2png  # noqa: E402

SAMPLE = "Harry Potter and the Philosopher's Stone 0123456789 !?"


def decode_font(cache, pkg, e):
    props, off = A.read_props(pkg, e)
    r = A.upkg.Reader(pkg.data, off)
    end = e.offset + e.size
    pages = []
    for _ in range(r.index()):
        tref = r.index()
        chars = []
        for _ in range(r.index()):
            chars.append(struct.unpack_from("<4i", pkg.data, r.p))
            r.p += 16
        pages.append(dict(texture_ref=tref, texture=pkg.obj_path(tref), chars=chars))
    cpp = r.i32()
    info = dict(package=os.path.basename(pkg.path), font=e.path, version=pkg.version, props=repr(props),
                characters_per_page=cpp, pages=pages)
    if pkg.version >= 69:
        npairs = r.index()
        remap = []
        for _ in range(npairs):
            remap.append(struct.unpack_from("<HH", pkg.data, r.p))
            r.p += 4
        info["char_remap"] = remap
        info["bIsRemapped"] = r.i32()
    if not pages and cpp == 0 and r.p < end:
        info["ttf_font_name"] = r.fstring()
        info["ttf_height"] = r.i32()
    info["native_left"] = end - r.p
    return info


def page_image(cache, pkg, tref):
    tp, te = cache.resolve(pkg, tref)
    props, off = A.read_props(tp, te)
    rr = A.upkg.Reader(tp.data, off)
    m = A.read_mips(tp, rr, te.offset + te.size)[0]
    idx = np.frombuffer(tp.data[m.data_off:m.data_off + m.data_len], np.uint8).reshape(m.vsize, m.usize)
    cols, _ = tex2png.palette_rgba(cache, tp, props["Palette"][1])
    pal = np.array([list(c) for c in cols] + [[0, 0, 0, 0]] * (256 - len(cols)), np.uint8)
    pal[:, 3] = 255
    pal[0, 3] = 0  # font pages are bMasked: index 0 transparent
    return pal[idx]


def render_sample(cache, pkg, info, fn):
    cpp = info["characters_per_page"]
    imgs = {}
    glyphs = []
    for ch in SAMPLE:
        c = ord(ch)
        pi, ci = divmod(c, cpp)
        if pi >= len(info["pages"]) or ci >= len(info["pages"][pi]["chars"]):
            continue
        u, v, us, vs = info["pages"][pi]["chars"][ci]
        if pi not in imgs:
            imgs[pi] = page_image(cache, pkg, info["pages"][pi]["texture_ref"])
        glyphs.append(imgs[pi][v:v + vs, u:u + us])
    if not glyphs:
        return False
    h = max(g.shape[0] for g in glyphs)
    w = sum(g.shape[1] for g in glyphs)
    canvas = np.zeros((h + 8, w + 8, 4), np.uint8)
    canvas[..., :3] = (40, 30, 60)
    canvas[..., 3] = 255
    x = 4
    for g in glyphs:
        a = g[..., 3:4].astype(np.float32) / 255
        region = canvas[4:4 + g.shape[0], x:x + g.shape[1], :3]
        region[:] = (g[..., :3] * a + region * (1 - a)).astype(np.uint8)
        x += g.shape[1]
    Image.fromarray(canvas).save(fn)
    return True


def main(argv):
    root = argv[1] if len(argv) > 1 else A.HP1_ROOT
    out = argv[2] if len(argv) > 2 else A.WORK
    cache = A.PackageCache(root)
    rows = []
    for f in A.all_package_files(root):
        pkg = cache.get(f)
        fonts = [e for e in pkg.exports if e.class_name == "Font" and e.size > 0]
        if not fonts:
            cache.loaded.pop(f, None)
            continue
        od = os.path.join(out, "fonts", A.out_dir_name(f))
        os.makedirs(od, exist_ok=True)
        for e in fonts:
            row = dict(package=os.path.basename(f), font=e.path, version=pkg.version)
            try:
                info = decode_font(cache, pkg, e)
                with open(os.path.join(od, A.safe_name(e.path) + ".json"), "w", encoding="utf-8") as fh:
                    json.dump(info, fh, indent=1)
                nchars = sum(len(p["chars"]) for p in info["pages"])
                nonempty = sum(1 for p in info["pages"] for c in p["chars"] if c[2] > 0 and c[3] > 0)
                hts = sorted({c[3] for p in info["pages"] for c in p["chars"] if c[3] > 0})
                row.update(pages=len(info["pages"]), chars_per_page=info["characters_per_page"], chars=nchars,
                           nonempty_glyphs=nonempty, glyph_heights=" ".join(map(str, hts[:6])),
                           page_textures=" ".join(sorted({p["texture"] for p in info["pages"]}))[:200],
                           ttf=f"{info.get('ttf_font_name')} {info.get('ttf_height')}" if "ttf_font_name" in info else "",
                           remap_pairs=len(info.get("char_remap", [])), native_left=info["native_left"])
                sample = ""
                if info["pages"]:
                    sfn = os.path.join(od, A.safe_name(e.path) + ".sample.png")
                    if render_sample(cache, pkg, info, sfn):
                        sample = os.path.relpath(sfn, A.WORK)
                row["sample"] = sample
                row["result"] = "ok" if info["native_left"] == 0 else f"ok, {info['native_left']} bytes unparsed"
            except Exception as ex:
                row["result"] = f"FAIL: {ex}"
            rows.append(row)
            print(row)
    fields = ["package", "font", "version", "pages", "chars_per_page", "chars", "nonempty_glyphs", "glyph_heights",
              "page_textures", "ttf", "remap_pairs", "native_left", "sample", "result"]
    with open(os.path.join(out, "fonts_manifest.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=fields)
        w.writeheader()
        w.writerows(rows)
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
