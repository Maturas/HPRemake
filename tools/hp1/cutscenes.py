"""Extract the in-map cutscene scripts (CutScene actors: Cast[], Locs[], CastNScript[40] string arrays;
CutScriptII / Conversation actors likewise) from work/hp1/levels/*.json into readable text.
Usage: python -I tools/hp1/cutscenes.py [OUT_DIR]   -> OUT/levels/cutscenes/<map>.txt + command census"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import collections, glob, json, os, re, sys
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
od = os.path.join(OUT, "levels", "cutscenes"); os.makedirs(od, exist_ok=True)
cmds = collections.Counter(); classes = ("CutScene", "CutScriptII", "Conversation", "CutScript")
nscr = nlines = 0; dlg_ids = set()
for f in sorted(glob.glob(os.path.join(OUT, "levels", "*.json"))):
    d = json.load(open(f, encoding="utf-8")); m = d["map"]; out = []
    for a in d["actors"]:
        if a["cls"] not in classes: continue
        p = a.get("props", {}); nscr += 1
        out.append(f"=== {a['cls']} {a['name']}  Tag={p.get('Tag')} Event={p.get('Event')} " +
                   " ".join(f"{k}={p[k]}" for k in p if k.startswith("b")))
        for k in sorted(p, key=lambda s: (re.sub(r"\[\d+\]", "", s), int((re.findall(r"\[(\d+)\]", s) or [0])[0]))):
            v = p[k]
            if k.startswith("Cast[") or k == "Cast" or k.startswith("Locs"):
                out.append(f"  {k} = {v}")
        for k in sorted(p, key=lambda s: (re.sub(r"\[\d+\]", "", s), int((re.findall(r"\[(\d+)\]", s) or [0])[0]))):
            v = p[k]
            if isinstance(v, str) and ("Script" in k or "Line" in k or "Action" in k):
                out.append(f"  {k:22s} {v}"); nlines += 1
                w = v.strip().split()
                if w: cmds[w[0].lower()] += 1
                for mm in re.findall(r"(?i)\bsay\s+(\S+)", v): dlg_ids.add(mm.lower())
            elif isinstance(v, dict) and any(isinstance(x, str) for x in v.values()) and "Action" in k:
                out.append(f"  {k:22s} {v}"); nlines += 1
    if out:
        open(os.path.join(od, m + ".txt"), "w", encoding="utf-8").write("\n".join(out) + "\n")
s = f"script actors {nscr}, script lines {nlines}\ncommand census (first word): {cmds.most_common(60)}\nsay ids {len(dlg_ids)}\n"
open(os.path.join(od, "_census.txt"), "w").write(s); print(s)
