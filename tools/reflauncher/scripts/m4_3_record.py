# Records the M4.3 (Chapter 3) and M4.4 (Chapter 4 sneaking) golden traces with the reference launcher (LOCAL RESEARCH
# TOOL; windowed, no focus / cursor grab, exits by itself). As m4_2_record: every trace twice, the second run to
# _run2\, trace CSV and event log compared byte for byte; _record.tsv; digest. Bad-run guard for the Lumos lesson
# (Lev3_Intro SpellLearnTrigger0, m4_1_gesture.check with the Lumos pattern). A run that hangs is killed after
# `timeout` seconds and reported as exit "hang".
# Usage: python -I tools\reflauncher\scripts\m4_3_record.py [--set m4_4] [name ...]   (default set m4_3; default
# names: every *.input.txt in the set's folder)
import hashlib, os, shutil, subprocess, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m4_3_common as C
import m4_3_summary as S
import m4_1_gesture as GS

TAB, NL = chr(9), chr(10)
SET = "m4_3"
D = C.DIRS[SET]
PATTERNS = {"SpellLearnTrigger0": "HPBase.LumosPattern"}     # Lev3_Intro's lesson trigger


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest() if os.path.exists(path) else "-"


def lines(path):
    return sum(1 for _ in open(path, "rb")) - 1 if os.path.exists(path) else 0


def run_once(script, name, sub, timeout):
    try:
        code, dt = C.run(script, f"{SET}/{sub}{name}.csv", f"{SET}/{sub}{name}_events.csv", timeout=timeout)
    except subprocess.TimeoutExpired:
        subprocess.run(["taskkill", "/F", "/IM", "reflauncher.exe"], capture_output=True)
        code, dt = "hang", timeout
    return code, dt


def record(name, timeout=1800):
    script = os.path.join(D, name + ".input.txt")
    res = []
    for k, sub in ((1, ""), (2, "_run2/")):
        for attempt in range(1, 4):
            code, dt = run_once(script, name, sub, timeout)
            shutil.copyfile(C.LOG, os.path.join(D, "_logs", f"{name}_run{k}.log"))
            ev = os.path.join(D, sub, name + "_events.csv")
            bad = GS.check(ev, patterns=PATTERNS) if os.path.exists(ev) else []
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
    row = TAB.join([name, str(lines(t)), str(lines(e)), sha(t), sha(e), "yes" if same else "NO",
                    f"{res[0][0]}/{res[1][0]}", f"{res[0][1]:.0f}/{res[1][1]:.0f}"])
    print(row, flush=True)
    if same:
        for suffix in (".csv", "_events.csv"):
            os.remove(os.path.join(D, "_run2", name + suffix))
    tsv = os.path.join(D, "_record.tsv")
    rows = {}
    if os.path.exists(tsv):
        for line in open(tsv, encoding="utf-8").read().splitlines()[1:]:
            rows[line.split(TAB)[0]] = line
    rows[name] = row
    with open(tsv, "w", encoding="utf-8", newline=NL) as f:
        f.write(TAB.join(["name", "trace_rows", "event_rows", "sha256_trace", "sha256_events", "identical", "exit",
                          "seconds"]) + NL)
        for k2 in sorted(rows):
            f.write(rows[k2] + NL)
    S.digest(name, D)
    return same


def main():
    global SET, D
    args = sys.argv[1:]
    if args[:1] == ["--set"]:
        SET, args = args[1], args[2:]
        D = C.DIRS[SET]
    C.SET = SET
    names = args or sorted(f[:-len(".input.txt")] for f in os.listdir(D) if f.endswith(".input.txt"))
    for d in ("_run2", "_logs"):
        os.makedirs(os.path.join(D, d), exist_ok=True)
    for name in names:
        record(name)


if __name__ == "__main__":
    main()
