"""Map every native UnrealScript function (FUNC_Native) in HP1 packages to the DLL exporting its exec thunk.
Usage: python -I tools/hp1/natives.py [HP1_ROOT] [OUT_DIR]
Writes OUT_DIR/natives_map.csv and prints a summary. Also lists native classes (CLASS_Native? via exported
?StaticClass / ?PrivateStaticClass symbols) per DLL."""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import collections, csv, glob, os, re, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ue1obj, upkg, pefile
ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
FUNC_NATIVE = 0x400
# exec symbols
execs = {}
statcls = collections.defaultdict(set)
for dll in glob.glob(os.path.join(ROOT, "System", "*.dll")):
    pe = pefile.PE(dll, fast_load=False)
    if not hasattr(pe, "DIRECTORY_ENTRY_EXPORT"):
        continue
    for s in pe.DIRECTORY_ENTRY_EXPORT.symbols:
        if not s.name:
            continue
        n = s.name.decode("latin-1")
        m = re.match(r"\?exec(\w+)@([AU]\w+)@@", n)
        if m:
            execs[(m.group(2)[1:].lower(), m.group(1).lower())] = (os.path.basename(dll), hex(s.address))
        m = re.match(r"\?PrivateStaticClass@([AU]\w+)@@", n)
        if m:
            statcls[os.path.basename(dll)].add(m.group(2) if False else m.group(1)[1:])
rows = []
for path in sorted(glob.glob(os.path.join(ROOT, "System", "*.u"))):
    pkg = upkg.load(path)
    for e in pkg.exports:
        if e.class_name != "Function":
            continue
        o = ue1obj.read_object(pkg, e)
        if not (o.function_flags & FUNC_NATIVE):
            continue
        outer = pkg.exports[e.package - 1]
        cls = outer.name if outer.class_name == "Class" else pkg.obj_name(outer.package)
        dll, rva = execs.get((cls.lower(), e.name.lower()), ("", ""))
        rows.append([os.path.basename(path), cls, e.name, o.inative, hex(o.function_flags), dll, rva])
with open(os.path.join(OUT, "natives_map.csv"), "w", newline="") as f:
    w = csv.writer(f); w.writerow(["package", "class", "function", "iNative", "flags", "dll", "exec_rva"]); w.writerows(rows)
c = collections.Counter((r[0], bool(r[5])) for r in rows)
print("native functions per package (found exec in a DLL / not found):")
for pk in sorted({r[0] for r in rows}):
    print(f"  {pk:14s} {c[(pk, True)]:4d} {c[(pk, False)]:4d}")
print("by dll:", collections.Counter(r[5] for r in rows))
print("native classes (PrivateStaticClass exports) per DLL:")
for d, s in sorted(statcls.items()):
    print(f"  {d}: {len(s)}")
with open(os.path.join(OUT, "native_classes.txt"), "w") as f:
    for d, s in sorted(statcls.items()):
        f.write(f"{d} ({len(s)}): {' '.join(sorted(s))}\n")
