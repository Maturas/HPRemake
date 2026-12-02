# Digest of the M4.2 golden traces (LOCAL RESEARCH TOOL): for every <name>_events.csv in work\ref\hp1\traces\m4_2
# writes <name>_digest.txt - the beat timeline without per-tick noise (same filter as m3_summary / m4_1_summary).
# Usage: python -I tools\reflauncher\scripts\m4_2_summary.py [name ...]
import csv, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_summary as M3S
from m4_2_common import M42

csv.field_size_limit(1 << 30)


def digest(name, d=M42):
    path = os.path.join(d, name + "_events.csv")
    rows = list(csv.DictReader(open(path, encoding="utf-8")))
    heard = {(r["frame"], r["actor"], r["key"]) for r in rows if r["kind"] == "hear"}
    out = []
    for r in rows:
        if r["value"] is None:
            r["value"] = ""
        if r["kind"] == "playsound" and (r["frame"], r["actor"], r["key"]) not in heard and \
                not any(s in r["key"] for s in M3S.NOISY_SOUNDS):
            out.append(f"{r['frame']:>6} playsound(unheard) {r['actor']} {r['key']} {r['value']}")
            continue
        if not M3S.keep(r):
            continue
        v = r["value"] if len(r["value"]) < 160 else r["value"][:157] + "..."
        out.append(f"{r['frame']:>6} {r['kind']:<9} {r['actor']} {r['key']} {v}")
    with open(os.path.join(d, name + "_digest.txt"), "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    print(f"{name}: {len(rows)} events; digest {len(out)} lines")


def main():
    names = sys.argv[1:] or sorted(f[:-len("_events.csv")] for f in os.listdir(M42) if f.endswith("_events.csv"))
    for n in names:
        digest(n)


if __name__ == "__main__":
    main()
