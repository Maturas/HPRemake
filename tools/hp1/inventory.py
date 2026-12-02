"""HP1 data inventory: files per folder/type, every Unreal package (version, licensee, size, counts, deps),
export-class census across all packages, and PE info of executables/DLLs.

Usage: python -I tools/hp1/inventory.py [HP1_ROOT] [OUT_DIR]
Writes OUT_DIR/inventory_files.csv, packages.csv, class_census.csv, class_census_by_package.csv,
pe_info.txt, inventory_summary.txt
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import collections
import csv
import datetime
import hashlib
import os
import struct
import sys

sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg"))
import upkg  # noqa: E402

ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")

# Classes defined by stock Epic UE1 (Core/Engine/Fire/IpDrv/UWindow...) native or common object classes.
STOCK_OBJECT_CLASSES = {
    "Class", "Function", "State", "Const", "Enum", "Struct", "TextBuffer", "Package",
    "ByteProperty", "IntProperty", "BoolProperty", "FloatProperty", "ObjectProperty", "NameProperty",
    "StrProperty", "StringProperty", "ClassProperty", "ArrayProperty", "StructProperty", "FixedArrayProperty",
    "MapProperty", "Texture", "Palette", "Sound", "Music", "Font", "Mesh", "LodMesh", "Model", "Polys",
    "Level", "LevelSummary", "Brush", "Mover", "FireTexture", "WaterTexture", "WaveTexture", "WetTexture",
    "IceTexture", "FractalTexture", "ScriptedTexture", "Camera", "Player", "Viewport", "System",
    "TextBufferFactory", "Console", "Canvas", "Field",
}


def is_package(path: str) -> bool:
    try:
        with open(path, "rb") as f:
            return struct.unpack("<I", f.read(4))[0] == upkg.PACKAGE_TAG
    except Exception:
        return False


def pe_info(path: str) -> dict:
    import pefile
    pe = pefile.PE(path, fast_load=False)
    ts = pe.FILE_HEADER.TimeDateStamp
    info = {
        "file": os.path.relpath(path, ROOT),
        "size": os.path.getsize(path),
        "machine": hex(pe.FILE_HEADER.Machine),
        "timestamp": ts,
        "timestamp_utc": datetime.datetime.fromtimestamp(ts, datetime.UTC).strftime("%Y-%m-%d %H:%M:%S"),
        "subsystem": pe.OPTIONAL_HEADER.Subsystem,
        "image_base": hex(pe.OPTIONAL_HEADER.ImageBase),
        "entry": hex(pe.OPTIONAL_HEADER.AddressOfEntryPoint),
        "linker": f"{pe.OPTIONAL_HEADER.MajorLinkerVersion}.{pe.OPTIONAL_HEADER.MinorLinkerVersion}",
        "sections": [(s.Name.rstrip(b"\0").decode("latin-1"), s.Misc_VirtualSize, s.SizeOfRawData,
                      round(s.get_entropy(), 2)) for s in pe.sections],
        "imports": [],
        "n_exports": 0,
        "exports_sample": [],
    }
    if hasattr(pe, "DIRECTORY_ENTRY_IMPORT"):
        info["imports"] = [d.dll.decode("latin-1") for d in pe.DIRECTORY_ENTRY_IMPORT]
    if hasattr(pe, "DIRECTORY_ENTRY_EXPORT"):
        names = [e.name.decode("latin-1") for e in pe.DIRECTORY_ENTRY_EXPORT.symbols if e.name]
        info["n_exports"] = len(names)
        info["exports_all"] = names
    # packer heuristics
    secnames = [s[0] for s in info["sections"]]
    packed = any(n.upper().startswith(("UPX", ".ASPACK", ".PETITE", "PEC")) for n in secnames) or \
        any(s[3] > 7.6 and s[2] > 4096 for s in info["sections"] if s[0] in (".text",))
    info["packed_guess"] = packed
    # SafeDisc/secdrv markers
    with open(path, "rb") as f:
        blob = f.read()
    info["markers"] = [m for m in (b"stxt774", b"stxt371", b".stxt", b"SafeDisc", b"BoG_", b"secdrv", b"drvmgt",
                                   b"~df394b.tmp", b"CLCD32", b"dplayerx")
                       if m in blob]
    return info


def main():
    os.makedirs(OUT, exist_ok=True)
    files = []
    for dp, dn, fn in os.walk(ROOT):
        for f in fn:
            p = os.path.join(dp, f)
            rel = os.path.relpath(p, ROOT)
            ext = os.path.splitext(f)[1].lower() or "(none)"
            files.append((rel, os.path.dirname(rel) or ".", ext, os.path.getsize(p)))
    files.sort()
    with open(os.path.join(OUT, "inventory_files.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["path", "folder", "ext", "size"])
        w.writerows(files)

    by_folder_ext = collections.defaultdict(lambda: [0, 0])
    for rel, folder, ext, size in files:
        by_folder_ext[(folder.split(os.sep)[0], ext)][0] += 1
        by_folder_ext[(folder.split(os.sep)[0], ext)][1] += size

    # packages
    pkgrows = []
    census = collections.Counter()
    census_pk = collections.defaultdict(collections.Counter)
    census_bytes = collections.Counter()
    for rel, folder, ext, size in files:
        p = os.path.join(ROOT, rel)
        if not is_package(p):
            continue
        try:
            pkg = upkg.load(p)
        except Exception as ex:
            pkgrows.append([rel, "ERR", "", "", "", "", "", "", str(ex)])
            continue
        deps = sorted({i.name for i in pkg.imports if i.package == 0 and i.class_name == "Package"})
        cc = collections.Counter(e.class_name for e in pkg.exports)
        for k, v in cc.items():
            census[k] += v
            census_pk[rel][k] += v
        for e in pkg.exports:
            census_bytes[e.class_name] += max(e.size, 0)
        pkgrows.append([rel, pkg.version, pkg.licensee, f"{pkg.flags:#x}", size, len(pkg.names),
                        len(pkg.imports), len(pkg.exports), " ".join(deps),
                        "; ".join(f"{k}:{v}" for k, v in cc.most_common(8)),
                        hashlib.md5(pkg.data).hexdigest()[:12]])
    with open(os.path.join(OUT, "packages.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["file", "version", "licensee", "flags", "size", "names", "imports", "exports", "depends",
                    "top_classes", "md5_12"])
        w.writerows(pkgrows)
    with open(os.path.join(OUT, "class_census.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["class", "exports", "bytes", "packages"])
        for k, v in census.most_common():
            npk = sum(1 for pk in census_pk.values() if k in pk)
            w.writerow([k, v, census_bytes[k], npk])
    with open(os.path.join(OUT, "class_census_by_package.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh)
        w.writerow(["package", "class", "exports"])
        for pk, cc in census_pk.items():
            for k, v in cc.most_common():
                w.writerow([pk, k, v])

    # PE
    pes = []
    for rel, folder, ext, size in files:
        if ext in (".exe", ".dll", ".sys"):
            try:
                pes.append(pe_info(os.path.join(ROOT, rel)))
            except Exception as ex:
                pes.append({"file": rel, "error": str(ex)})
    with open(os.path.join(OUT, "pe_info.txt"), "w", encoding="utf-8") as fh:
        for i in pes:
            fh.write(f"== {i['file']}\n")
            if "error" in i:
                fh.write(f"  ERROR {i['error']}\n")
                continue
            for k in ("size", "machine", "timestamp_utc", "subsystem", "image_base", "entry", "linker",
                      "packed_guess", "markers", "n_exports"):
                fh.write(f"  {k}: {i[k]}\n")
            fh.write("  sections: " + ", ".join(f"{n}(v{vs:#x} r{rs:#x} H{e})" for n, vs, rs, e in i["sections"]) + "\n")
            fh.write("  imports: " + ", ".join(i["imports"]) + "\n")
        fh.write("\n\n#### full export lists\n")
        for i in pes:
            if i.get("exports_all"):
                fh.write(f"== {i['file']} ({len(i['exports_all'])})\n")
                for n in i["exports_all"]:
                    fh.write(f"  {n}\n")

    with open(os.path.join(OUT, "inventory_summary.txt"), "w", encoding="utf-8") as fh:
        fh.write(f"files: {len(files)}  bytes: {sum(f[3] for f in files)}\n\n")
        fh.write("folder/ext counts:\n")
        for (fo, ext), (n, b) in sorted(by_folder_ext.items()):
            fh.write(f"  {fo:12s} {ext:10s} {n:5d} {b:12d}\n")
        fh.write(f"\npackages: {len(pkgrows)}\n")
        vers = collections.Counter((r[1], r[2]) for r in pkgrows)
        fh.write("version/licensee: " + ", ".join(f"v{v}/l{l}:{n}" for (v, l), n in sorted(vers.items(), key=str)) + "\n")
        fh.write("\nclass census (all packages):\n")
        for k, v in census.most_common():
            fh.write(f"  {v:7d} {census_bytes[k]:11d}  {k}\n")
    print(f"{len(files)} files, {len(pkgrows)} packages, {len(census)} classes, {len(pes)} PE files")


if __name__ == "__main__":
    main()
