# Records the M4.1 golden traces (Lev_Tut3, Lev_Tut3b) with the reference launcher (LOCAL RESEARCH TOOL; windowed,
# no focus / cursor grab, exits by itself). Every trace is recorded twice; the second run goes to _run2\ and both
# outputs (<name>.csv per-tick trace, <name>_events.csv event log) are compared byte for byte with the first.
# Usage: python -I tools\reflauncher\scripts\m4_1_record.py [name ...]   (default: every *.input.txt in m4_1\)
# Output: work\ref\hp1\traces\m4_1\<name>.csv, <name>_events.csv, _logs\<name>_run{1,2}.log, _record.tsv
import hashlib, os, shutil, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m4_1_common as C
import m4_1_summary as S
import m4_1_gesture as GS

TAB, NL = chr(9), chr(10)

D = C.M41


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest() if os.path.exists(path) else "-"


def lines(path):
    return sum(1 for _ in open(path, "rb")) - 1 if os.path.exists(path) else 0


def main():
    names = sys.argv[1:] or sorted(f[:-len(".input.txt")] for f in os.listdir(D) if f.endswith(".input.txt"))
    for d in ("_run2", "_logs"):
        os.makedirs(os.path.join(D, d), exist_ok=True)
    tsv = os.path.join(D, "_record.tsv")
    for name in names:
        script = os.path.join(D, name + ".input.txt")
        res = []
        for k, sub in ((1, ""), (2, "_run2/")):
            # Bad-run guard: a run whose lesson judge disagrees with the offline score of its own DrawnPoints (the
            # original's rare truncated-stroke score, see m4_1_gesture.py) is recorded again, at most 3 attempts.
            for attempt in range(1, 4):
                code, dt = C.run(script, f"m4_1/{sub}{name}.csv", f"m4_1/{sub}{name}_events.csv")
                shutil.copyfile(C.LOG, os.path.join(D, "_logs", f"{name}_run{k}.log"))
                bad = GS.check(os.path.join(D, sub, name + "_events.csv"))
                if not bad:
                    break
                print(f"{name} run{k} attempt {attempt}: BAD lesson score {bad[:2]} - re-recording", flush=True)
                with open(os.path.join(D, "_logs", "_badruns.txt"), "a", encoding="utf-8") as f:
                    f.write(TAB.join([name, f"run{k}", f"attempt{attempt}", str(bad)]) + NL)
            res.append((code, dt))
        same = True
        for suffix in (".csv", "_events.csv"):
            a, b = os.path.join(D, name + suffix), os.path.join(D, "_run2", name + suffix)
            same = same and os.path.exists(a) and os.path.exists(b) and open(a, "rb").read() == open(b, "rb").read()
        t, e = os.path.join(D, name + ".csv"), os.path.join(D, name + "_events.csv")
        row = "\t".join([name, str(lines(t)), str(lines(e)), sha(t), sha(e), "yes" if same else "NO",
                         f"{res[0][0]}/{res[1][0]}", f"{res[0][1]:.0f}/{res[1][1]:.0f}"])
        print(row, flush=True)
        if same:
            for suffix in (".csv", "_events.csv"):
                os.remove(os.path.join(D, "_run2", name + suffix))
        rows = {}
        if os.path.exists(tsv):     # re-read every time: several traces may be recorded in separate calls
            for line in open(tsv, encoding="utf-8").read().splitlines()[1:]:
                rows[line.split("\t")[0]] = line
        rows[name] = row
        with open(tsv, "w", encoding="utf-8", newline="\n") as f:
            f.write("name\ttrace_rows\tevent_rows\tsha256_trace\tsha256_events\tidentical\texit\tseconds\n")
            for k2 in sorted(rows):
                f.write(rows[k2] + "\n")
        S.digest(name)


if __name__ == "__main__":
    main()
