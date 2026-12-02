# Writes work\ref\hp1\traces\m2\index.md from the input scripts and _record.tsv (LOCAL RESEARCH TOOL).
# Usage: python -I tools\reflauncher\scripts\m2_index.py
import csv, os, re

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
M2 = os.path.join(ROOT, "work", "ref", "hp1", "traces", "m2")


def main():
    rec = {}
    for line in open(os.path.join(M2, "_record.tsv"), encoding="utf-8").read().splitlines()[1:]:
        p = line.split("\t")
        rec[p[0]] = p
    out = ["# M2 golden traces (original HP1 engine, Lev_Tut1)", "",
           "Recorded with `tools\\reflauncher` (local research tool, windowed, sound off): `-map=Lev_Tut1 -renderer=Soft "
           "-fixeddt=1/60 -seed=1 -nosound -trace=harry -traceextra=BaseCam:Location,Rotation,@State`, column set in "
           "`tools\\reflauncher\\scripts\\m2_record.py`. Each trace was recorded twice; `identical` = the two CSVs are "
           "byte-identical (sha256 below). What each trace shows and the numbers read off them: "
           "`docs\\specs\\hp1-movement-traces.md`.", "",
           "Files per trace: `<name>.csv` (one row per tick, `frame` = engine tick, `time` = game seconds) and "
           "`<name>.input.txt` (the input script that produced it; its header has `tracefrom`/`exitafter`, the "
           "positioning and a description). Common start: the intro cutscene hands control to Harry at tick 3461; "
           "teleported traces move him at tick 3540 and give the first input at 3600.", "",
           "| trace | ticks | start (actual, after FarMoveActor) | identical | sha256 (run 1) | description |",
           "|---|---|---|---|---|---|"]
    for name in sorted(n[:-len(".input.txt")] for n in os.listdir(M2) if n.endswith(".input.txt")):
        script = open(os.path.join(M2, name + ".input.txt"), encoding="utf-8").read()
        desc = ""
        for l in script.splitlines()[3:4]:
            desc = l.lstrip("# ").strip()
        start = "cutscene end mark"
        csvp = os.path.join(M2, name + ".csv")
        ticks = "-"
        if os.path.exists(csvp):
            rows = list(csv.DictReader(open(csvp, encoding="utf-8")))
            ticks = f"{rows[0]['frame']}-{rows[-1]['frame']}"
            m = re.search(r"f(\d+) teleport", script)
            if m:
                tf = m.group(1)
                r = next((r for r in rows if r["frame"] == tf), None)
                if r:
                    start = (f"({float(r['Location.X']):.2f}, {float(r['Location.Y']):.2f}, {float(r['Location.Z']):.2f}) "
                             f"yaw {r['Rotation.Yaw']}")
        p = rec.get(name)
        ident = p[4] if p else "not recorded"
        sha = p[2][:16] + "..." if p else "-"
        out.append(f"| `{name}` | {ticks} | {start} | {ident} | `{sha}` | {desc} |")
    out += ["", "Helpers: `tools\\reflauncher\\scripts\\m2_summary.py <csv>` prints the event timeline of a trace; "
            "`m2_scripts.py` regenerates the input scripts; `m2_record.py [names]` re-records (twice) and updates "
            "`_record.tsv`. `_logs\\` holds the launcher log of every run.", ""]
    open(os.path.join(M2, "index.md"), "w", encoding="utf-8", newline="\r\n").write("\n".join(out))
    print("index.md written")


if __name__ == "__main__":
    main()
