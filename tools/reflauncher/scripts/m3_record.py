# Records the M3 golden trace suite with the reference launcher (LOCAL RESEARCH TOOL; windowed, exits by itself).
# Every trace is recorded twice; the second run goes to _run2\ and both outputs (the per-tick trace <name>.csv and the
# event log <name>_events.csv) are compared byte for byte with the first.
# Usage: python -I tools\reflauncher\scripts\m3_record.py [name ...]      (default: every *.input.txt in m3\)
# Output: work\ref\hp1\traces\m3\<name>.csv, <name>_events.csv, _logs\<name>_run{1,2}.log,
#         _record.tsv (name, rows, events, sha256 of run 1 trace/events, identical, exit codes, seconds)
import hashlib, os, shutil, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest() if os.path.exists(path) else "-"


def lines(path):
    return sum(1 for _ in open(path, "rb")) - 1 if os.path.exists(path) else 0


def main():
    names = sys.argv[1:] or sorted(f[:-len(".input.txt")] for f in os.listdir(C.M3) if f.endswith(".input.txt"))
    for d in ("_run2", "_logs"):
        os.makedirs(os.path.join(C.M3, d), exist_ok=True)
    tsv = os.path.join(C.M3, "_record.tsv")
    rows = {}
    if os.path.exists(tsv):
        for line in open(tsv, encoding="utf-8").read().splitlines()[1:]:
            rows[line.split("\t")[0]] = line
    for name in names:
        script = os.path.join(C.M3, name + ".input.txt")
        res = []
        for k, sub in ((1, ""), (2, "_run2/")):
            code, dt = C.run(script, f"m3/{sub}{name}.csv", f"m3/{sub}{name}_events.csv")
            shutil.copyfile(C.LOG, os.path.join(C.M3, "_logs", f"{name}_run{k}.log"))
            res.append((code, dt))
        same = True
        for suffix in (".csv", "_events.csv"):
            a, b = os.path.join(C.M3, name + suffix), os.path.join(C.M3, "_run2", name + suffix)
            same = same and os.path.exists(a) and os.path.exists(b) and open(a, "rb").read() == open(b, "rb").read()
        t, e = os.path.join(C.M3, name + ".csv"), os.path.join(C.M3, name + "_events.csv")
        rows[name] = "\t".join([name, str(lines(t)), str(lines(e)), sha(t), sha(e), "yes" if same else "NO",
                                f"{res[0][0]}/{res[1][0]}", f"{res[0][1]:.0f}/{res[1][1]:.0f}"])
        print(rows[name], flush=True)
        if same:
            for suffix in (".csv", "_events.csv"):
                os.remove(os.path.join(C.M3, "_run2", name + suffix))
        with open(tsv, "w", encoding="utf-8", newline="\n") as f:
            f.write("name\ttrace_rows\tevent_rows\tsha256_trace\tsha256_events\tidentical\texit\tseconds\n")
            for k2 in sorted(rows):
                f.write(rows[k2] + "\n")


if __name__ == "__main__":
    main()
