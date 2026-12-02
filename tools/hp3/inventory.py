"""HP3 data inventory + package census.

Usage: python -I tools/hp3/inventory.py <repo>/HP3 <repo>/work/hp3
Writes:
  inventory_files.tsv      every file: path, size, ext, magic
  inventory_folders.txt    per folder/extension counts and sizes
  packages.tsv             every Unreal package: version, licensee, flags, names/imports/exports, deps
  census_by_package.tsv    export class counts per package
  census_total.tsv         export class counts summed over all packages (+ number of packages)
  scripttext_census.tsv    TextBuffer count and how many hold non-empty text, per package
  binaries.txt             PE / ELF info for executables and libraries
"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import os
import sys
import struct
import collections
import hashlib

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "upkg"))
import upkg  # noqa: E402

STOCK_PACKAGES = {"Core", "Engine", "Editor", "UWindow", "Fire", "IpDrv", "UWeb", "GamePlay", "GUI",
                  "UnrealEd", "Window", "UDebugMenu"}


def walk(root):
    for dp, dn, fn in os.walk(root):
        for f in sorted(fn):
            yield os.path.join(dp, f)


def pe_info(path):
    import pefile
    pe = pefile.PE(path, fast_load=False)
    out = []
    import datetime
    ts = pe.FILE_HEADER.TimeDateStamp
    out.append(f"  machine={pe.FILE_HEADER.Machine:#x} timestamp={ts:#x} "
               f"({datetime.datetime.fromtimestamp(ts, datetime.UTC):%Y-%m-%d %H:%M:%S} UTC) "
               f"imagebase={pe.OPTIONAL_HEADER.ImageBase:#x} linker={pe.OPTIONAL_HEADER.MajorLinkerVersion}."
               f"{pe.OPTIONAL_HEADER.MinorLinkerVersion}")
    secs = []
    for s in pe.sections:
        nm = s.Name.rstrip(b"\0").decode("latin-1")
        secs.append(f"{nm}(v{s.Misc_VirtualSize:#x} r{s.SizeOfRawData:#x} H={s.get_entropy():.2f})")
    out.append("  sections: " + " ".join(secs))
    packed = any(s.Name.startswith((b"UPX", b".aspack", b".petite", b".nsp")) for s in pe.sections)
    out.append(f"  packed-section-names: {packed}")
    imps = []
    if hasattr(pe, "DIRECTORY_ENTRY_IMPORT"):
        for e in pe.DIRECTORY_ENTRY_IMPORT:
            imps.append(f"{e.dll.decode()}({len(e.imports)})")
    out.append("  imports: " + ", ".join(imps))
    if hasattr(pe, "DIRECTORY_ENTRY_EXPORT"):
        exps = [x.name.decode("latin-1") if x.name else f"#{x.ordinal}" for x in pe.DIRECTORY_ENTRY_EXPORT.symbols]
        out.append(f"  exports: {len(exps)}")
        # notable: autoclass/ native registration
        notable = [x for x in exps if x.startswith(("?Exec", "?autoclass", "?Static", "GPackage", "?Register"))
                   or "Native" in x or x.startswith("int")]
        out.append(f"  exports(sample notable, {len(notable)}): " + " | ".join(notable[:12]))
    try:
        if hasattr(pe, "VS_FIXEDFILEINFO") and pe.FileInfo:
            for fi in pe.FileInfo:
                for e in fi:
                    if hasattr(e, "StringTable"):
                        for st in e.StringTable:
                            kv = {k.decode(): v.decode() for k, v in st.entries.items()}
                            out.append("  version: " + "; ".join(f"{k}={v}" for k, v in kv.items() if v))
    except Exception:
        pass
    return out


def elf_info(path):
    d = open(path, "rb").read()
    out = []
    if d[:4] != b"\x7fELF":
        return ["  not ELF"]
    cls = d[4]
    e_type, e_machine = struct.unpack_from("<HH", d, 16)
    out.append(f"  ELF class={'32' if cls == 1 else '64'} type={e_type} machine={e_machine}")
    if cls == 1:
        e_shoff = struct.unpack_from("<I", d, 32)[0]
        e_shentsize, e_shnum, e_shstrndx = struct.unpack_from("<HHH", d, 46)
        shs = []
        for i in range(e_shnum):
            o = e_shoff + i * e_shentsize
            nm, typ, fl, addr, off, size, link, info, align, entsz = struct.unpack_from("<10I", d, o)
            shs.append((nm, typ, off, size, link, entsz))
        stro = shs[e_shstrndx][2]

        def sname(n, base):
            e = d.index(b"\0", base + n)
            return d[base + n:e].decode("latin-1")
        names = [sname(s[0], stro) for s in shs]
        out.append("  sections: " + " ".join(names))
        for (nm, typ, off, size, link, entsz), name in zip(shs, names):
            if typ in (2, 11):  # SYMTAB / DYNSYM
                n = size // 16
                syms = []
                strbase = shs[link][2]
                for k in range(n):
                    st_name = struct.unpack_from("<I", d, off + k * 16)[0]
                    if st_name:
                        syms.append(sname(st_name, strbase))
                out.append(f"  {name}: {n} symbols, e.g. {', '.join(syms[1:8])}")
        # SONAME / NEEDED via strings
        strs = [s for s in d.split(b"\0") if s.endswith(b".so") or b".so." in s]
        out.append("  so-strings: " + ", ".join(sorted({s.decode('latin-1')[-40:] for s in strs})[:10]))
    return out


def main(root, outdir):
    os.makedirs(outdir, exist_ok=True)
    files = list(walk(root))
    folder_stats = collections.defaultdict(lambda: [0, 0])
    rows = []
    pkgs = []
    for p in files:
        rel = os.path.relpath(p, root).replace("\\", "/")
        sz = os.path.getsize(p)
        ext = os.path.splitext(p)[1].lower() or "(none)"
        with open(p, "rb") as f:
            magic = f.read(16)
        folder = rel.split("/")[0] if "/" in rel else "."
        folder_stats[(folder, ext)][0] += 1
        folder_stats[(folder, ext)][1] += sz
        rows.append((rel, sz, ext, magic[:8].hex()))
        if struct.unpack_from("<I", magic, 0)[0] == upkg.PACKAGE_TAG if len(magic) >= 4 else False:
            pkgs.append(p)
    with open(os.path.join(outdir, "inventory_files.tsv"), "w", encoding="utf-8") as f:
        f.write("path\tsize\text\tmagic8\n")
        for r in rows:
            f.write("\t".join(map(str, r)) + "\n")
    with open(os.path.join(outdir, "inventory_folders.txt"), "w", encoding="utf-8") as f:
        tot = sum(r[1] for r in rows)
        f.write(f"TOTAL {len(rows)} files {tot} bytes ({tot / 2**20:.1f} MiB)\n")
        for (fo, ext), (n, s) in sorted(folder_stats.items()):
            f.write(f"{fo:14s} {ext:10s} {n:5d} files {s:12d} bytes ({s / 2**20:8.2f} MiB)\n")

    census = {}
    total = collections.Counter()
    pkgcount = collections.Counter()
    st_rows = []
    with open(os.path.join(outdir, "packages.tsv"), "w", encoding="utf-8") as f:
        f.write("path\tsize\tversion\tlicensee\tflags\tnames\timports\texports\tguid\tdepends\n")
        for p in pkgs:
            rel = os.path.relpath(p, root).replace("\\", "/")
            try:
                pk = upkg.load(p)
            except Exception as ex:
                f.write(f"{rel}\tERROR {ex}\n")
                continue
            deps = sorted({i.name for i in pk.imports if i.package == 0})
            f.write(f"{rel}\t{os.path.getsize(p)}\t{pk.version}\t{pk.licensee}\t{pk.flags:#x}\t{len(pk.names)}\t"
                    f"{len(pk.imports)}\t{len(pk.exports)}\t{pk.guid.hex()}\t{','.join(deps)}\n")
            c = collections.Counter(e.class_name for e in pk.exports)
            census[rel] = c
            for k, v in c.items():
                total[k] += v
                pkgcount[k] += 1
            # script text census
            ntb = nonempty = 0
            chars = 0
            for e in pk.exports:
                if e.class_name == "TextBuffer":
                    ntb += 1
                    try:
                        t = upkg.read_textbuffer(pk, e)
                    except Exception:
                        t = ""
                    if t.strip():
                        nonempty += 1
                        chars += len(t)
            st_rows.append((rel, ntb, nonempty, chars))
            # free memory
            del pk
    with open(os.path.join(outdir, "census_by_package.tsv"), "w", encoding="utf-8") as f:
        f.write("package\tclass\tcount\n")
        for rel, c in census.items():
            for k, v in sorted(c.items(), key=lambda kv: -kv[1]):
                f.write(f"{rel}\t{k}\t{v}\n")
    with open(os.path.join(outdir, "census_total.tsv"), "w", encoding="utf-8") as f:
        f.write("class\ttotal_exports\tpackages\n")
        for k, v in total.most_common():
            f.write(f"{k}\t{v}\t{pkgcount[k]}\n")
    with open(os.path.join(outdir, "scripttext_census.tsv"), "w", encoding="utf-8") as f:
        f.write("package\ttextbuffers\tnonempty\tchars\n")
        for r in st_rows:
            f.write("\t".join(map(str, r)) + "\n")

    with open(os.path.join(outdir, "binaries.txt"), "w", encoding="utf-8") as f:
        for p in files:
            ext = os.path.splitext(p)[1].lower()
            rel = os.path.relpath(p, root)
            if ext in (".exe", ".dll"):
                f.write(f"{rel} ({os.path.getsize(p)} bytes)\n")
                try:
                    for line in pe_info(p):
                        f.write(line + "\n")
                except Exception as ex:
                    f.write(f"  PE error {ex}\n")
                f.write(f"  md5={hashlib.md5(open(p, 'rb').read()).hexdigest()}\n")
            elif ".so" in os.path.basename(p):
                f.write(f"{rel} ({os.path.getsize(p)} bytes)\n")
                for line in elf_info(p):
                    f.write(line + "\n")
    print(f"{len(rows)} files, {len(pkgs)} packages")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
