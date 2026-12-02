"""Cross-map statistics from work/hp1/levels/*.json (run levels.py first).
Usage: python -I tools/hp1/levelstats.py [OUT_DIR]"""
import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
import collections, glob, json, os, sys
OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HPREMAKE_ROOT, r"work\hp1")
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import defaults
reg = defaults.Registry(os.path.join(HPREMAKE_ROOT, r"HP1"))
def eff(cls, prop):
    for c in reg.class_chain(cls):
        for n, i, v, e in reg.decode_tags(reg.pkgs[c["pkg"]], c["obj"].defaults, c["name"]):
            if n == prop and i == 0:
                return v
    return None
vuln = collections.Counter(); vuln_by = collections.defaultdict(collections.Counter)
learn = []; music = collections.Counter(); cuts = 0; cutlines = 0; saves = collections.Counter()
for f in sorted(glob.glob(os.path.join(OUT, "levels", "*.json"))):
    d = json.load(open(f, encoding="utf-8")); m = d["map"]
    for a in d["actors"]:
        p = a.get("props", {})
        v = p.get("eVulnerableToSpell", eff(a["cls"], "eVulnerableToSpell"))
        if v and v != "SPELL_None":
            vuln[v] += 1; vuln_by[v][a["cls"]] += 1
        if a["cls"] == "SpellLearnTrigger":
            learn.append((m, a["name"], {k: x for k, x in p.items() if k not in ("Location", "Rotation")}))
        if a["cls"] == "MusicEvent":
            music[str(p.get("Song"))] += 1
        if a["cls"] == "CutScene":
            cuts += 1; cutlines += sum(1 for k in p if "Script" in k)
        if a["cls"] == "savepoint":
            saves[m] += 1
with open(os.path.join(OUT, "levels", "level_stats.txt"), "w", encoding="utf-8") as fh:
    fh.write("eVulnerableToSpell over all placed actors (instance value or class default):\n")
    for k, v in vuln.most_common():
        fh.write(f"  {k:28s} {v:5d}  {dict(vuln_by[k].most_common(8))}\n")
    fh.write("\nSpellLearnTrigger instances:\n")
    for m, n, p in learn:
        fh.write(f"  {m} {n} {json.dumps(p, default=str)[:600]}\n")
    fh.write(f"\nCutScene actors: {cuts}, script lines (CastNScript entries): {cutlines}\n")
    fh.write("\nMusicEvent songs: " + json.dumps(music.most_common()) + "\n")
    fh.write("\nsavepoints per map: " + json.dumps(saves) + "\n")
print(open(os.path.join(OUT, "levels", "level_stats.txt"), encoding="utf-8").read()[:6000])
