"""Attempt a UE1 UModel (BSP) parse on HP1 maps to report BSP/lightmap presence and sizes.
Usage: python -I tools/hp1/model.py <map.unr> [ExportName]   (default: largest Model export)
Layout tried = stock UE1/UT (see docs/analysis/HP1.md section 3)."""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import sys, os, struct
sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg")); import upkg
from upkg import Reader

def tarr(r, fn):
    n = r.index(); return [fn(r) for _ in range(n)], n

def parse_model(pkg, e, verbose=False):
    r = upkg.object_body_start(pkg, e); end = e.offset + e.size   # RF_HasStack models carry a state frame
    upkg.read_prop_tags(pkg, r, end)
    res = {}
    r.bytes(25); r.bytes(16)          # BoundingBox, BoundingSphere
    n = r.index(); r.bytes(12 * n); res["vectors"] = n
    n = r.index(); r.bytes(12 * n); res["points"] = n
    n = r.index()
    for _ in range(n):
        r.bytes(16 + 8 + 1); [r.index() for _ in range(7)]; r.bytes(2 + 1 + 8)
    res["nodes"] = n
    n = r.index()
    for _ in range(n):
        r.index(); r.u32(); [r.index() for _ in range(6)]; r.bytes(4); r.index()
    res["surfs"] = n
    n = r.index()
    for _ in range(n):
        r.index(); r.index()
    res["verts"] = n
    res["shared_sides"] = r.i32(); nz = r.i32(); res["zones"] = nz
    for _ in range(nz):
        r.index(); r.bytes(16)
    res["polys_ref"] = r.index()
    n = r.index()
    for _ in range(n):
        r.i32(); r.bytes(12); r.index(); r.index(); r.f32(); r.f32(); r.i32()
    res["lightmaps"] = n
    n = r.index(); r.bytes(n); res["lightbits_bytes"] = n
    n = r.index(); r.bytes(25 * n); res["bounds"] = n
    n = r.index(); r.bytes(4 * n); res["leafhulls"] = n
    n = r.index()
    for _ in range(n):
        r.index(); r.index(); r.index(); r.bytes(8)
    res["leaves"] = n
    n = r.index(); [r.index() for _ in range(n)]; res["lights"] = n
    res["root_outside"] = r.i32(); res["linked"] = r.i32()
    res["leftover"] = end - r.p
    return res

if __name__ == "__main__":
    pkg = upkg.load(sys.argv[1])
    ms = [e for e in pkg.exports if e.class_name == "Model"]
    e = max(ms, key=lambda x: x.size) if len(sys.argv) < 3 else pkg.find(sys.argv[2])
    try:
        print(os.path.basename(sys.argv[1]), e.name, e.size, parse_model(pkg, e))
    except Exception as ex:
        print("FAIL", e.name, ex)
