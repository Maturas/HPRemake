"""List virtual-call sites through a global interface pointer in the Ghidra decompiles.

python -I tools/reflauncher/inspect/slots.py <GlobalName> [maxPerSlot] [dirs...]
e.g.  slots.py GConfig 4 Core Engine
Prints, per vtable byte offset, the number of call sites and a few argument lists (file, args).
"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import glob, os, re, sys, collections
sys.stdout.reconfigure(encoding="utf-8", errors="replace")
g = sys.argv[1]
mx = int(sys.argv[2]) if len(sys.argv) > 2 else 4
dirs = sys.argv[3:] or ["Core", "Engine"]
root = os.path.join(HPREMAKE_ROOT, r"work\hp1\decomp")
rx = re.compile(r"\(\*\*\(code \*\*\)\(\*\([A-Za-z_ ]+\*+\)" + re.escape(g) + r" \+ (0x[0-9a-f]+)\)\)\s*(\([^;]*);")
rx0 = re.compile(r"\(\*\*\(code \*\*\)\*\([A-Za-z_ ]+\*+\)" + re.escape(g) + r"\)\s*(\([^;]*);")
c = collections.defaultdict(list)
for d in dirs:
    for f in glob.glob(os.path.join(root, d, "*.c")):
        s = open(f, encoding="utf-8", errors="replace").read()
        for m in rx.finditer(s):
            c[int(m.group(1), 16)].append((d + "/" + os.path.basename(f)[:70], " ".join(m.group(2).split())[:160]))
        for m in rx0.finditer(s):
            c[0].append((d + "/" + os.path.basename(f)[:70], " ".join(m.group(1).split())[:160]))
for k in sorted(c):
    print(f"{k:#x} (slot {k//4}): {len(c[k])} sites")
    for x in c[k][:mx]:
        print("    ", x[0], x[1])
