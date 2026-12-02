import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
# K17 follow-up: checks the ledge-audit failures (src\Tools\HP.Coverage LedgeAudit) against the ORIGINAL with the
# reference launcher (LOCAL RESEARCH TOOL; windowed, silent, no focus/cursor grab, exits by itself; writes work\ref\hp1\
# only). Input: the audit's failure TSV (HP_LEDGE_TSV=<file> dotnet run --project src\Tools\HP.Coverage -- --ledges):
# map, surf, edge x y z, height, stand x y z (cylinder centre 24 uu back from the wall), facing yaw.
# Per map one run: from a tick where Harry has control (TO, found in the golden scripts' descriptions), every sample is
# tried twice exactly as the audit does: teleport to the stand point facing the wall, hold Up 78 ticks (walk), then
# again with a jump (Ctrl tapped 6 ticks after Up). Harry is traced every tick (Location, Physics, @State, AnimSequence);
# a try "climbs" when Harry stands (PHYS_Walking) with his cylinder centre within 24 uu of edge z + CollisionHeight.
# Usage: python -I tools\reflauncher\scripts\ledge_ref.py <failures.tsv> [map ...]
# Output: work\ref\hp1\traces\ledges\<map>.csv + .input.txt, and a summary table on stdout (+ _summary.tsv).
import csv, os, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C

EXE = C.EXE
if not os.path.exists(EXE):   # a git worktree has no build: use the main checkout's launcher (HPREMAKE_ROOT)
    EXE = os.path.join(os.environ.get("HPREMAKE_ROOT", HPREMAKE_ROOT), "build", "reflauncher", "reflauncher.exe")
OUT_REL = "ledges"
OUT = os.path.join(C.ROOT, "work", "ref", "hp1", "traces", OUT_REL)
STEP = 400            # ticks per sample (walk try + jump try)

# First tick with control (teleports are safe), from the golden scripts (m4_1..m4_4 descriptions).
T0 = {"Lev_Tut3": 200, "Lev_Tut3b": 1300, "Lev2_Inc_A": 8480, "Lev2_Inc_B": 100, "Lev2_Fire2": 100,
      "Lev2_fire1": 4600, "Lev3_Intro": 1130, "Lev3_PreDungeon": 200, "Lev3_DungeonB": 150, "Lev3_PreTroll": 1030,
      "Lev4_Sneak": 1100, "Lev4_Sneak2": 2750}


def prefix(mp):
    if mp == "Lev2_Inc_A":   # Harry is released only after the Incendio lesson (m4_2 inca_lesson)
        import m4_2_scripts as M42S
        return M42S._draws()
    return []


def script_for(mp, samples, tries=(False, True)):
    t = T0[mp]
    # Creatures interrupt the tries (Harry's 'hit' state, death): cheats on, every other pawn killed before the first try.
    lines = prefix(mp) + [f"f{t - 6} exec set Harry bCheatsEnabled True", f"f{t - 4} exec killpawns"]
    wins = []
    for s in samples:
        x, y, z, yaw = s["sx"], s["sy"], s["sz"], s["yaw"]
        for jump in tries:
            lines += [f"f{t} teleport {x} {y} {z} {yaw} 200 60", f"f{t + 2} press Up", f"f{t + 80} release Up"]
            if jump:
                lines += [f"f{t + 8} tap Ctrl"]
            wins.append((s, jump, t, t + STEP // 2))
            t += STEP // 2
    return lines, wins, t + 10


def run_map(mp, samples, tag=None, tries=(False, True)):
    os.makedirs(OUT, exist_ok=True)
    tag = tag or mp
    lines, wins, end = script_for(mp, samples, tries)
    inp = os.path.join(OUT, f"{tag}.input.txt")
    with open(inp, "w", encoding="utf-8") as f:
        f.write(f"# ledge_ref {mp}\n" + "\n".join(lines) + "\n")
    tf = T0[mp] - 1
    cmd = [EXE, "-fresh", f"-map={mp}", "-renderer=Soft", "-fixeddt=1/60", "-seed=1", "-nosound",
           f"-exitafter={end}", "-trace=Harry", "-traceisa", f"-tracefrom={tf}",
           "-traceprops=Location,Physics,@State,AnimSequence,CollisionHeight",
           f"-traceout={OUT_REL}\\{tag}.csv", f"-input={inp}"]
    t0 = time.time()
    r = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=3600)
    rows = {}
    path = os.path.join(OUT, f"{tag}.csv")
    if os.path.exists(path):
        for row in csv.DictReader(open(path, encoding="utf-8", errors="replace")):
            if "harry" not in row.get("actor", "").lower():   # Harry0, InvisibleHarry0
                continue
            rows[int(row["frame"])] = row
    res = []
    for s, jump, a, b in wins:
        ez = float(s["ez"])
        best, states, top = None, [], None
        for f in range(a + 2, b):
            row = rows.get(f)
            if not row:
                continue
            st = row.get("@State", "")
            if st and (not states or states[-1] != st):
                states.append(st)
            z = float(row["Location.Z"])
            ch = float(row.get("CollisionHeight") or 43)
            walking = row.get("Physics") in ("1", "PHYS_Walking")
            if walking and f > a + 4:
                top = max(top, z - ch - ez) if top is not None else z - ch - ez
            if walking and abs(z - ch - ez) < 24 and f > a + 4 and best is None:
                best = f
        res.append((s, jump, best, states + [f"top{top:+.0f}" if top is not None else "top?"]))
    return r.returncode, time.time() - t0, res, len(rows)


def main():
    args = sys.argv[1:]
    each = "--each" in args            # one run per try (a death cannot spoil the later tries)
    args = [a for a in args if a != "--each"]
    tsv = args[0]
    only = set(a for a in args[1:] if "=" not in a)
    surfs = set(a.split("=", 1)[1] for a in args[1:] if a.startswith("surf="))
    by_map = {}
    for s in csv.DictReader(open(tsv, encoding="utf-8"), delimiter="\t"):
        if only and s["map"] not in only:
            continue
        if surfs and s["surf"] not in surfs:
            continue
        by_map.setdefault(s["map"], []).append(s)
    out = ["map\tsurf\tex\tey\tez\theight\twalk\tjump\tstates"]
    for mp, samples in by_map.items():
        if mp not in T0:
            print(f"{mp}: no control tick known, skipped")
            continue
        if each:
            res = []
            for i, smp in enumerate(samples):
                for jump in (False, True):
                    res += run_map(mp, [smp], f"{mp}_{smp['surf']}_{i}_{'jump' if jump else 'walk'}", (jump,))[2]
            print(f"{mp}: {len(samples) * 2} runs")
        else:
            code, secs, res, n = run_map(mp, samples)
            print(f"{mp}: exit {code}, {secs:.0f} s, {n} traced ticks")
        pair = {}
        for s, jump, best, states in res:
            pair.setdefault(id(s), [s, None, None, []])
            pair[id(s)][2 if jump else 1] = best
            pair[id(s)][3] += [x for x in states if x not in pair[id(s)][3]]
        for s, w, j, states in pair.values():
            line = f"{mp}\t{s['surf']}\t{s['ex']}\t{s['ey']}\t{s['ez']}\t{s['height']}\t{w or '-'}\t{j or '-'}\t{','.join(states)}"
            print("  " + line)
            out.append(line)
    name = ("_summary_" + "_".join(sorted(only)) + ".tsv") if only else "_summary.tsv"
    with open(os.path.join(OUT, name), "w", encoding="utf-8") as f:
        f.write("\n".join(out) + "\n")


if __name__ == "__main__":
    main()
