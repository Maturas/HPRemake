"""HP2 data inventory: file types, packages (version/licensee/exports/deps), PE files.

python -I tools/hp2/inventory.py <install_root> <outdir> [extra_exe ...]
Writes files.csv, types.csv, packages.csv, pe.txt, class_census.csv, class_census_by_pkg.csv
"""
from __future__ import annotations

import collections
import csv
import datetime
import hashlib
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(__file__), "..", "upkg"))
import upkg  # noqa: E402

PKG_EXT = {".u", ".utx", ".uax", ".umx", ".unr", ".usx", ".ukx", ".uvx"}


def is_pkg(path: str) -> bool:
    try:
        with open(path, "rb") as f:
            return f.read(4) == b"\xc1\x83\x2a\x9e"
    except OSError:
        return False


def pe_info(path: str) -> list[str]:
    import pefile
    out = []
    data = open(path, "rb").read()
    try:
        pe = pefile.PE(data=data)
    except Exception as ex:  # not PE
        return [f"{path}: not PE ({ex})"]
    ts = pe.FILE_HEADER.TimeDateStamp
    out.append(f"== {path}  size={len(data)} md5={hashlib.md5(data).hexdigest()}")
    out.append(f"   machine={pe.FILE_HEADER.Machine:#x} timestamp={ts:#x} "
               f"({datetime.datetime.fromtimestamp(ts, datetime.UTC):%Y-%m-%d %H:%M:%S} UTC) "
               f"linker={pe.OPTIONAL_HEADER.MajorLinkerVersion}.{pe.OPTIONAL_HEADER.MinorLinkerVersion} "
               f"entry={pe.OPTIONAL_HEADER.AddressOfEntryPoint:#x} imagebase={pe.OPTIONAL_HEADER.ImageBase:#x} "
               f"dll={pe.is_dll()}")
    for s in pe.sections:
        name = s.Name.rstrip(b"\0").decode("latin-1")
        out.append(f"   section {name:8s} va={s.VirtualAddress:#08x} vsize={s.Misc_VirtualSize:#08x} "
                   f"raw={s.SizeOfRawData:#08x} entropy={s.get_entropy():.2f} chars={s.Characteristics:#x}")
    imports = []
    if hasattr(pe, "DIRECTORY_ENTRY_IMPORT"):
        for imp in pe.DIRECTORY_ENTRY_IMPORT:
            imports.append(f"{imp.dll.decode()}({len(imp.imports)})")
    out.append("   imports: " + ", ".join(imports))
    if hasattr(pe, "DIRECTORY_ENTRY_EXPORT"):
        names = [e.name.decode() if e.name else f"#{e.ordinal}" for e in pe.DIRECTORY_ENTRY_EXPORT.symbols]
        out.append(f"   exports: {len(names)}")
        # show the "autoclass"/native registration style exports that matter for UnrealScript natives
        interesting = [n for n in names if n.startswith(("int", "GPackage", "autoclass", "?exec", "?intH", "?intU", "?intA"))]
        for n in interesting[:40]:
            out.append(f"     {n}")
        if len(interesting) > 40:
            out.append(f"     ... {len(interesting) - 40} more")
    try:
        for fi in getattr(pe, "FileInfo", []) or []:
            for entry in fi:
                for st in getattr(entry, "StringTable", []):
                    for k, v in st.entries.items():
                        out.append(f"   version: {k.decode()} = {v.decode(errors='replace')}")
    except Exception:
        pass
    return out


def main(argv):
    root, outdir = argv[1], argv[2]
    extra = argv[3:]
    os.makedirs(outdir, exist_ok=True)
    files = []
    for dp, _dn, fns in os.walk(root):
        for fn in fns:
            p = os.path.join(dp, fn)
            files.append((os.path.relpath(p, root).replace("\\", "/"), os.path.getsize(p)))
    files.sort()
    types = collections.defaultdict(lambda: [0, 0])
    with open(os.path.join(outdir, "files.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["path", "size"])
        for p, s in files:
            w.writerow([p, s])
            folder = p.split("/")[0] if "/" in p else "."
            ext = os.path.splitext(p)[1].lower() or "(none)"
            types[(folder, ext)][0] += 1
            types[(folder, ext)][1] += s
    with open(os.path.join(outdir, "types.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["folder", "ext", "count", "bytes"])
        for (folder, ext), (c, s) in sorted(types.items()):
            w.writerow([folder, ext, c, s])

    census = collections.Counter()
    census_pkg = collections.defaultdict(collections.Counter)
    pkg_rows = []
    for p, s in files:
        full = os.path.join(root, p)
        if not is_pkg(full):
            continue
        try:
            pkg = upkg.load(full)
        except Exception as ex:
            pkg_rows.append([p, s, "", "", "", "", "", "", f"LOAD FAIL {ex}"])
            continue
        deps = sorted({i.name for i in pkg.imports if i.package == 0})
        for e in pkg.exports:
            census[e.class_name] += 1
            census_pkg[p][e.class_name] += 1
        pkg_rows.append([p, s, pkg.version, pkg.licensee, f"{pkg.flags:#x}", len(pkg.names), len(pkg.imports),
                         len(pkg.exports), " ".join(deps)])
    with open(os.path.join(outdir, "packages.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["path", "size", "version", "licensee", "flags", "names", "imports", "exports", "depends"])
        w.writerows(pkg_rows)
    with open(os.path.join(outdir, "class_census.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["class", "count"])
        for k, v in census.most_common():
            w.writerow([k, v])
    with open(os.path.join(outdir, "class_census_by_pkg.csv"), "w", newline="") as f:
        w = csv.writer(f)
        w.writerow(["package", "class", "count"])
        for p in sorted(census_pkg):
            for k, v in census_pkg[p].most_common():
                w.writerow([p, k, v])

    lines = []
    for p, _s in files:
        if p.lower().endswith((".exe", ".dll", ".sys")):
            lines += pe_info(os.path.join(root, p))
    for x in extra:
        lines += pe_info(x)
    with open(os.path.join(outdir, "pe.txt"), "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print(f"{len(files)} files, {len(pkg_rows)} packages, {sum(census.values())} exports, "
          f"{len(census)} distinct export classes")


if __name__ == "__main__":
    main(sys.argv)
