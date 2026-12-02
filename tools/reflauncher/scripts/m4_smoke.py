# M4.0 map smoke traces: every HP1 map loaded in the reference launcher (LOCAL RESEARCH TOOL; windowed, exits by
# itself, writes work\ref\hp1\ only), 600 ticks of 1/60 s from map load, seed 1, no input. Every live level actor
# (except ParticleFX) is traced with -tracechanged: one row when first seen, then a row only on ticks where one of its
# columns changed. The event log has present/spawn/destroy/level, playsound/stopsound/hear and the M3 watch list.
# Each map is recorded twice; the trace and the event log must be byte-identical.
# Usage: python -I tools\reflauncher\scripts\m4_smoke.py [map ...]          (default: every map in MAPS)
# Output: work\ref\hp1\traces\m4_0\<map>.csv, <map>_events.csv, _logs\<map>_run{1,2}.log,
#         _record.tsv (map, rows, events, sha256 trace/events, identical, exit codes, seconds, last frame)
import hashlib, os, shutil, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C

OUT = os.path.join(C.ROOT, "work", "ref", "hp1", "traces", "m4_0")
TICKS = 600

# Play order (Dobby.int level index, docs\analysis\HP1.md 5.1), then the front-end map, the Quidditch league maps
# (FEQuidMatchPage.games[]) and the engine entry map.
MAPS = ["Lev_Tut1", "Lev_Tut1b", "Lev_Tut2", "Lev_Tut3", "Lev_Tut3b", "Lev2_HogFront", "Lev2_Inc_A", "Lev2_Inc_B",
        "Lev2_HogFront_2", "Lev2_RemChase", "Lev2_HogFront_3", "Lev2_Fire2", "Lev2_fire1", "Lev2_Quid1", "Lev3_Intro",
        "Lev3_Lumos", "Lev3_PreDungeon", "Lev3_Dungeon", "Lev3_DungeonB", "Lev3_PreTroll", "Lev3_Troll", "Lev3_Quid2",
        "Lev4_Sneak", "Lev4_Sneak2", "Lev5_fluffy", "Lev5_Snare", "Lev5_FlyKeys", "Lev5_Chess", "Lev5_Final",
        "Snapes_Office",
        "startup",
        "Quid_SlythA", "Quid_SlythB", "Quid_SlythC", "Quid_RavenA", "Quid_RavenB", "Quid_RavenC",
        "Quid_HuffleA", "Quid_HuffleB", "Quid_HuffleC",
        "Entry"]

PROPS = ",".join(["@Class", "Location", "Rotation", "Physics", "@State", "AnimSequence", "bHidden", "DrawType", "Base",
                  "KeyNum"])


def command(mp, out_rel, events_rel):
    cmd = [C.EXE, f"-map={mp}", "-renderer=Soft", "-fixeddt=1/60", "-seed=1", "-nosound", f"-exitafter={TICKS}",
           "-trace=Actor", "-traceisa", "-tracechanged", "-traceexclude=ParticleFX", "-tracefrom=1",
           f"-traceprops={PROPS}", f"-traceout={out_rel}", f"-eventsout={events_rel}", "-eventsfrom=1"]
    cmd += [f"-watch={w}" for w in C.WATCH]
    return cmd


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest() if os.path.exists(path) else "-"


def lines(path):
    return sum(1 for _ in open(path, "rb")) - 1 if os.path.exists(path) else 0


def last_frame(path):
    if not os.path.exists(path) or os.path.getsize(path) < 2:
        return "-"
    with open(path, "rb") as f:
        f.seek(max(0, os.path.getsize(path) - 4096))
        tail = f.read().decode("utf-8", "replace").strip().splitlines()
    return tail[-1].split(",", 1)[0] if tail else "-"


def main():
    names = sys.argv[1:] or MAPS
    for d in ("_run2", "_logs"):
        os.makedirs(os.path.join(OUT, d), exist_ok=True)
    tsv = os.path.join(OUT, "_record.tsv")
    rows = {}
    if os.path.exists(tsv):
        for line in open(tsv, encoding="utf-8").read().splitlines()[1:]:
            rows[line.split("\t")[0]] = line
    for mp in names:
        res = []
        for k, sub in ((1, ""), (2, "_run2/")):
            for suffix in (".csv", "_events.csv"):
                p = os.path.join(OUT, sub, mp + suffix)
                if os.path.exists(p):
                    os.remove(p)
            t0 = time.time()
            try:
                r = subprocess.run(command(mp, f"m4_0/{sub}{mp}.csv", f"m4_0/{sub}{mp}_events.csv"),
                                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=1800)
                code = r.returncode
            except subprocess.TimeoutExpired:
                code = "timeout"
            res.append((code, time.time() - t0))
            if os.path.exists(C.LOG):
                shutil.copyfile(C.LOG, os.path.join(OUT, "_logs", f"{mp}_run{k}.log"))
        same = True
        for suffix in (".csv", "_events.csv"):
            a, b = os.path.join(OUT, mp + suffix), os.path.join(OUT, "_run2", mp + suffix)
            same = same and os.path.exists(a) and os.path.exists(b) and open(a, "rb").read() == open(b, "rb").read()
        t, e = os.path.join(OUT, mp + ".csv"), os.path.join(OUT, mp + "_events.csv")
        rows[mp] = "\t".join([mp, str(lines(t)), str(lines(e)), sha(t), sha(e), "yes" if same else "NO",
                              f"{res[0][0]}/{res[1][0]}", f"{res[0][1]:.0f}/{res[1][1]:.0f}",
                              f"{last_frame(t)}/{last_frame(e)}"])
        print(rows[mp], flush=True)
        if same:
            for suffix in (".csv", "_events.csv"):
                p = os.path.join(OUT, "_run2", mp + suffix)
                if os.path.exists(p):
                    os.remove(p)
        with open(tsv, "w", encoding="utf-8", newline="\n") as f:
            f.write("map\ttrace_rows\tevent_rows\tsha256_trace\tsha256_events\tidentical\texit\tseconds\tlast_frame\n")
            order = {m: i for i, m in enumerate(MAPS)}
            for k2 in sorted(rows, key=lambda m: (order.get(m, 999), m)):
                f.write(rows[k2] + "\n")


if __name__ == "__main__":
    main()
