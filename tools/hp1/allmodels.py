import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import sys, glob, os, csv
sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\hp1")); sys.path.insert(0, os.path.join(HPREMAKE_ROOT, r"tools\upkg"))
import upkg, model
ok=fail=0; rows=[]; fails=[]
for f in sorted(glob.glob(os.path.join(HPREMAKE_ROOT, r"HP1\Maps\*.unr"))):
    pkg=upkg.load(f); ms=[e for e in pkg.exports if e.class_name=="Model"]
    big=max(ms,key=lambda x:x.size) if ms else None
    for e in ms:
        try:
            r=model.parse_model(pkg,e)
            if r["leftover"]!=0: raise ValueError(f"leftover {r['leftover']}")
            ok+=1
            if e is big: rows.append([os.path.basename(f), e.name, e.size]+[r[k] for k in ("points","nodes","surfs","zones","lightmaps","lightbits_bytes","leaves","lights")])
        except Exception as ex:
            fail+=1; fails.append((os.path.basename(f), e.name, str(ex)[:80]))
print("models ok",ok,"fail",fail, fails[:5])
with open(os.path.join(HPREMAKE_ROOT, r"work\hp1\levels\bsp_summary.csv"),"w",newline="") as fh:
    w=csv.writer(fh); w.writerow(["map","model","bytes","points","nodes","surfs","zones","lightmaps","lightbits_bytes","leaves","light_refs"]); w.writerows(rows)
