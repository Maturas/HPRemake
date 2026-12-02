"""Dump the spell-gesture templates (Engine.Gesture objects in HPBase.u: Points array<vector>, Segments array<int>)
used by SpellLearnTrigger / Gesture.CompareGesture (native, Engine.dll).  -> OUT/gestures.json
Usage: python -I tools/hp1/gestures.py [HP1_ROOT] [OUT_DIR]"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import defaults, upkg
root = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"HP1")
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
reg = defaults.Registry(root); res = {}
for pn, pkg in reg.pkgs.items():
    for e in pkg.exports:
        if e.class_name == "Gesture":
            r = upkg.object_body_start(pkg, e)
            tags = upkg.read_prop_tags(pkg, r, e.offset + e.size)
            res[f"{pn}.{e.path}"] = {n: v for n, i, v, err in reg.decode_tags(pkg, tags, "Gesture")}
json.dump(res, open(os.path.join(out, "gestures.json"), "w"), indent=1)
print(len(res), "gestures")
