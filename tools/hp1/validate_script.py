"""Parse every script object (Class/State/Function/Struct/Const/Enum/*Property) of every HP1 package that holds
classes, check each ends exactly at its export end, and histogram the bytecode tokens (custom-token check).
Usage: python -I tools/hp1/validate_script.py [HP1_ROOT] [OUT_DIR]"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import collections, glob, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import ue1obj, upkg
ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
OUT = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
KINDS = ("Class", "State", "Function", "Struct", "Const", "Enum")
hist = {}
ok = collections.Counter(); bad = collections.Counter(); lines = []
script_bytes = collections.Counter(); script_mem = collections.Counter()
natives_used = collections.Counter()
for path in sorted(glob.glob(os.path.join(ROOT, "System", "*.u"))):
    pkg = upkg.load(path)
    pn = os.path.basename(path)
    for e in pkg.exports:
        if e.class_name in KINDS or e.class_name.endswith("Property"):
            try:
                o = ue1obj.read_object(pkg, e, hist)
                ok[e.class_name] += 1
                if o.script_size:
                    script_mem[pn] += o.script_size
                    script_bytes[pn] += o.script_disk_size
                if e.class_name == "Function" and o.inative:
                    natives_used[(pn, e.path, o.inative)] += 1
            except Exception as ex:
                bad[e.class_name] += 1
                lines.append(f"FAIL {pn} {e.path} {e.class_name}: {ex}")
with open(os.path.join(OUT, "script_validation.txt"), "w") as f:
    f.write("parsed OK: " + ", ".join(f"{k}={v}" for k, v in ok.most_common()) + "\n")
    f.write("failed:    " + ", ".join(f"{k}={v}" for k, v in bad.most_common()) + "\n")
    f.write("\n".join(lines[:200]) + "\n")
    f.write("\nbytecode token histogram (token: count):\n")
    for k in sorted(hist):
        f.write(f"  {k:#04x}: {hist[k]}\n")
    f.write("\nscript size per package (in-memory / on-disk bytes):\n")
    for k in sorted(script_mem):
        f.write(f"  {k:16s} {script_mem[k]:8d} {script_bytes[k]:8d}\n")
    f.write("\nfunctions with iNative != 0 (package, function, native index):\n")
    for (pn, p, n) in sorted(natives_used, key=lambda x: (x[0], x[2])):
        f.write(f"  {pn:12s} {n:5d} {p}\n")
print(open(os.path.join(OUT, "script_validation.txt")).read()[:3000])
