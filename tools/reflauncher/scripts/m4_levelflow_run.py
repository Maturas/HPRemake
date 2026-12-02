# M4.0 level flow (dynamic part): for every exit in level_flow_static.tsv (m4_levelflow.py), load the map in the
# reference launcher (LOCAL RESEARCH TOOL; windowed, exits by itself, writes work\ref\hp1\ only), fire that exit actor
# directly with the input-script action `trigger <actor>` (CutScene with bTriggerStarts, TriggerChangeLevel,
# TriggerGotoStoryBook) or `call <actor> Touch` (touch-only CutScene), and record which level the engine travels to and
# when (event `level`). Seed 1, -fixeddt=1/60, no other input.
# Usage: python -I tools\reflauncher\scripts\m4_levelflow_run.py [map[:exit_actor] ...] [--at=N] [--max=N] [--fullwatch] [--teleport]
# Output: work\ref\hp1\traces\m4_0\flow\<map>__<actor>{.input.txt,_events.csv,.log}, level_flow.tsv
import csv, os, re, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C

M40 = os.path.join(C.ROOT, "work", "ref", "hp1", "traces", "m4_0")
FLOW = os.path.join(M40, "flow")
TELEPORT = "--teleport" in sys.argv
FULLWATCH = "--fullwatch" in sys.argv   # the M3 watch list (cast threads' nCurAction etc.) to see where a scene waits
WATCH = ["CutScene:@State,bPlaying", "baseHud:bCutSceneMode", "TriggerGotoStoryBook+TriggerChangeLevel:@State"]


def actor_loc(mp, actor):
    import json
    for a in json.load(open(os.path.join(C.ROOT, "work", "convert", "hp1", "levels", mp, "actors.json"),
                            encoding="utf-8"))["actors"]:
        if a["name"] == actor:
            return a["location"]
    return None


def run(mp, actor, how, at, mx):
    name = f"{mp}__{actor}"
    script = os.path.join(FLOW, name + ".input.txt")
    with open(script, "w", encoding="utf-8", newline="\n") as f:
        f.write(f"# M4.0 level flow: fire {mp}.{actor} at tick {at}\n# map={mp}\n")
        if TELEPORT:
            # --teleport: put the player on the exit actor first (where a touch-started scene is entered in play)
            loc = actor_loc(mp, actor)
            if loc:
                f.write(f"f{at - 1} teleport {loc[0]} {loc[1]} {loc[2]} 0\n")
        f.write(f"f{at} {how}\n")
    ev = os.path.join(FLOW, name + "_events.csv")
    if os.path.exists(ev):
        os.remove(ev)
    cmd = [C.EXE, f"-map={mp}", "-renderer=Soft", "-fixeddt=1/60", "-seed=1", "-nosound", f"-exitafter={mx}",
           "-exitafterlevel=5", f"-eventsout=m4_0/flow/{name}_events.csv", "-eventsfrom=1", f"-input={script}"]
    cmd += [f"-watch={w}" for w in (C.WATCH if FULLWATCH else WATCH)]
    t0 = time.time()
    try:
        code = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=3600).returncode
    except subprocess.TimeoutExpired:
        code = "timeout"
    log = open(C.LOG, encoding="utf-8", errors="replace").read() if os.path.exists(C.LOG) else ""
    open(os.path.join(FLOW, name + ".log"), "w", encoding="utf-8").write(log)
    level, lvl_tick, storybook, changelog = "-", "-", "-", "-"
    if os.path.exists(ev):
        for r in csv.reader(open(ev, encoding="utf-8")):
            if len(r) > 5 and r[2] == "level" and level == "-":
                level, lvl_tick = r[5], r[0]
    m = re.findall(r"TriggerGotoStoryBook (\d+) (\w+)", log)
    if m:
        storybook = f"{m[0][0]}->{m[0][1]}"
    m = re.findall(r"Changing level to:([^\r\n,]+)", log)
    if m:
        changelog = m[0]
    called = "yes" if re.search(r"call: " + re.escape(actor) + r" ", log) else "NO"
    return [mp, actor, how, str(at), called, storybook, changelog, level, lvl_tick, str(code), f"{time.time() - t0:.0f}"]


def main():
    args = [a for a in sys.argv[1:] if not a.startswith("--")]
    at = next((int(a[5:]) for a in sys.argv[1:] if a.startswith("--at=")), 120)
    mx = next((int(a[6:]) for a in sys.argv[1:] if a.startswith("--max=")), 6000)
    os.makedirs(FLOW, exist_ok=True)
    rows = list(csv.DictReader(open(os.path.join(M40, "level_flow_static.tsv"), encoding="utf-8"), delimiter="\t"))
    out = os.path.join(M40, "level_flow.tsv")
    done = {}
    if os.path.exists(out):
        for r in list(csv.reader(open(out, encoding="utf-8"), delimiter="\t"))[1:]:
            done[(r[0], r[1])] = r
    for r in rows:
        key = (r["map"], r["exit_actor"])
        if args and r["map"] not in args and f"{r['map']}:{r['exit_actor']}" not in args:
            continue
        how = f"call {r['exit_actor']} Touch" if r["kind"].startswith("CutScene") and "bTriggerStarts" not in r["starts"] \
            else f"trigger {r['exit_actor']}"
        res = run(r["map"], r["exit_actor"], how, at, mx)
        exp = r["target"].split("->")[-1].strip()
        got = res[7].split(".")[0] if res[7] != "-" else "-"
        res.insert(2, r["kind"])
        res.append(exp)
        res.append("yes" if got.lower() == exp.lower() else "NO")
        done[key] = res
        print("\t".join(res), flush=True)
        with open(out, "w", encoding="utf-8", newline="\n") as f:
            f.write("map\texit_actor\tkind\taction\tat_tick\tcalled\tstorybook\tconsole_changelevel\tlevel_event\t"
                    "level_tick\texit\tseconds\texpected\tmatch\n")
            for k in sorted(done, key=lambda k: [i for i, x in enumerate(rows) if (x["map"], x["exit_actor"]) == k][:1] or [999]):
                f.write("\t".join(done[k]) + "\n")


if __name__ == "__main__":
    main()
