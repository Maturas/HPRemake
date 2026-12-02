"""Collect #exec MESH/ANIM/MESHMAP import directives from the ScriptText of HP1 packages and cross-check
them against the decoded SkeletalMesh/LodMesh data (Scale, Origin, RotOrigin, notifies).

  python -I skelexec.py <HP1 root> <out_dir>
    writes <out_dir>/exec_directives.csv  (one row per directive, commented-out ones flagged)
           <out_dir>/exec_vs_data.csv     (per mesh: #exec ORIGIN/SCALE vs decoded Origin/Scale/RotOrigin)
"""
from __future__ import annotations
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]

import csv
import os
import re
import sys

sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg"))
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import upkg  # noqa: E402
import skelmesh as S  # noqa: E402

RX = re.compile(r"^\s*(//)?\s*#exec\s+(MESH|ANIM|MESHMAP)\s+(\w+)\s+(.*)$", re.I)
KV = re.compile(r'(\w+)\s*=\s*("[^"]*"|\S+)')


def main(root, outdir):
    os.makedirs(outdir, exist_ok=True)
    rows = []
    for f in S.iter_packages(root):
        try:
            p = upkg.load(f)
        except Exception:
            continue
        for e in p.exports:
            if e.class_name != "TextBuffer" or e.size <= 0:
                continue
            try:
                txt = upkg.read_textbuffer(p, e)
            except Exception:
                continue
            owner = p.obj_name(e.package)
            for ln in txt.splitlines():
                m = RX.match(ln)
                if not m:
                    continue
                kv = {k.upper(): v.strip('"') for k, v in KV.findall(m.group(4))}
                rows.append({"package": os.path.basename(f), "class": owner, "commented": bool(m.group(1)),
                             "kind": m.group(2).upper(), "verb": m.group(3).upper(), "args": kv, "line": ln.strip()})
    with open(os.path.join(outdir, "exec_directives.csv"), "w", newline="", encoding="utf-8") as fo:
        w = csv.writer(fo)
        w.writerow(["package", "class", "commented", "kind", "verb", "target", "line"])
        for r in rows:
            tgt = r["args"].get("MESH") or r["args"].get("ANIM") or r["args"].get("MESHMAP") or ""
            w.writerow([r["package"], r["class"], int(r["commented"]), r["kind"], r["verb"], tgt, r["line"]])

    # per-mesh effective directives (last uncommented wins)
    eff: dict[tuple, dict] = {}  # keyed by (package, mesh): names repeat across packages
    for r in rows:
        if r["commented"]:
            continue
        a = r["args"]
        key = (r["kind"], r["verb"])
        if key == ("MESH", "ORIGIN"):
            eff.setdefault((r["package"], a.get("MESH", "").lower()), {})["origin"] = a
        elif key == ("MESHMAP", "SCALE"):
            eff.setdefault((r["package"], a.get("MESHMAP", "").lower()), {})["scale"] = a
        elif key in (("MESH", "MODELIMPORT"), ("MESH", "IMPORT")):
            eff.setdefault((r["package"], a.get("MESH", "").lower()), {})["import"] = a

    out = []
    for f in S.iter_packages(root):
        try:
            p = upkg.load(f)
        except Exception:
            continue
        for e in p.exports:
            if e.class_name not in ("SkeletalMesh", "LodMesh", "Mesh"):
                continue
            o = S.read_object(p, e)
            d = eff.get((os.path.basename(f), e.name.lower()), {})
            org, sc, imp = d.get("origin", {}), d.get("scale", {}), d.get("import", {})
            out.append([os.path.basename(f), e.class_name, e.name,
                        imp.get("MODELFILE") or imp.get("ANIVFILE") or imp.get("DATAFILE", ""),
                        imp.get("LODSTYLE", ""),
                        " ".join(org.get(k, "") for k in ("X", "Y", "Z")),
                        " ".join(org.get(k, "") for k in ("PITCH", "YAW", "ROLL")),
                        " ".join(sc.get(k, "") for k in ("X", "Y", "Z")),
                        " ".join(f"{v:g}" for v in o["Origin"]), " ".join(str(v) for v in o["RotOrigin"]),
                        " ".join(f"{v:g}" for v in o["Scale"]),
                        " ".join(f"{v:.2f}" for v in o["BoundingBox"]["min"] + o["BoundingBox"]["max"])])
    with open(os.path.join(outdir, "exec_vs_data.csv"), "w", newline="", encoding="utf-8") as fo:
        w = csv.writer(fo)
        w.writerow(["package", "class", "mesh", "import_file", "lodstyle", "exec_origin_xyz", "exec_origin_pyr",
                    "exec_scale_xyz", "data_Origin", "data_RotOrigin_pyr", "data_Scale", "data_BoundingBox"])
        w.writerows(out)
    print(f"{len(rows)} directives, {len(out)} meshes")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
