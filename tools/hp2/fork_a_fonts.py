"""HP2 Font exports -> JSON (page textures + glyph rectangles).

python -I tools/hp2/fork_a_fonts.py <install_root> <outdir>

UFont native data after the tagged properties (none are set in HP2 fonts, i.e. the 'None' tag
comes first):
  compact page_count
  per page: compact texture_ref (object ref), compact char_count,
            char_count x { i32 StartU, i32 StartV, i32 USize, i32 VSize }
  i32 CharactersPerPage
  v79 only: compact 0, i32 0 (always zero, meaning uncertain); if page_count == 0:
            FString TrueType face name ("Tahoma", "system", "PMingLiU", "Gulim") + i32 height
Glyph index = page * CharactersPerPage + char. Page textures are ordinary P8 textures (exported
as PNG by tex2png.py at textures/<package>/<path>.png).
"""
from __future__ import annotations

import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fork_a_common import upkg, decode_props, iter_packages, safe_name  # noqa: E402


def read_font(pkg, e):
    props, r = decode_props(pkg, e)
    end = e.offset + e.size
    pages = []
    for _ in range(r.index()):
        tref = r.index()
        chars = []
        for _ in range(r.index()):
            chars.append([r.i32(), r.i32(), r.i32(), r.i32()])
        pages.append({"texture": pkg.obj_path(tref), "texture_ref": tref, "chars": chars})
    cpp = r.i32() if r.p + 4 <= end else None
    extra = {}
    if pkg.version >= 79 and r.p < end:
        # v79 (HP2) addition, not in v68 UWindowFonts.utx: 5 bytes that are always zero in
        # every HP2 font (read here as compact 0 + i32 0; meaning uncertain), followed - only
        # for page-less fonts - by FString face name + i32 pixel height: a Windows TrueType font
        # rendered at run time (Thai/Japanese/Asian/System fonts in hgame.u).
        extra["unknown_compact"] = r.index()
        extra["unknown_int"] = r.i32()
        if not pages and r.p < end:
            extra["face_name"] = r.fstring()
            extra["height"] = r.i32()
    return {"name": e.path, "props": {k: v for k, v in props.items() if not isinstance(v, bytes)},
            "characters_per_page": cpp, "pages": pages, "v79_extra": extra, "trailing_bytes": end - r.p}


def main(argv):
    root, outdir = argv[1], argv[2]
    os.makedirs(outdir, exist_ok=True)
    n = bad = 0
    for path in iter_packages(root):
        pkg = upkg.load(path)
        rel = os.path.relpath(path, root).replace("\\", "/")
        for e in pkg.exports:
            if e.class_name != "Font":
                continue
            n += 1
            try:
                f = read_font(pkg, e)
                f["package"] = rel
                if f["trailing_bytes"] != 0:
                    raise ValueError(f"{f['trailing_bytes']} trailing bytes")
                out = os.path.join(outdir, safe_name(rel.replace("/", "_")), safe_name(e.path) + ".json")
                os.makedirs(os.path.dirname(out), exist_ok=True)
                with open(out, "w", encoding="utf-8") as fh:
                    json.dump(f, fh, indent=1)
                glyphs = sum(len(p["chars"]) for p in f["pages"])
                hmax = max((c[3] for p in f["pages"] for c in p["chars"]), default=0)
                print(f"ok   {rel:40s} {e.path:28s} pages={len(f['pages'])} cpp={f['characters_per_page']} "
                      f"glyphs={glyphs} maxh={hmax} {f['v79_extra'].get('face_name', '')} {f['v79_extra'].get('height', '')}")
            except Exception as ex:
                bad += 1
                print(f"FAIL {rel} {e.path}: {ex}")
    print(f"fonts {n} failed {bad}")


if __name__ == "__main__":
    main(sys.argv)
