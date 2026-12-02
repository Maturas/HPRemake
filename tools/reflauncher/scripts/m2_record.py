# Records the M2 golden trace suite with the reference launcher (LOCAL RESEARCH TOOL; windowed, exits by itself).
# Every trace is recorded twice; the second run goes to _run2\ and is compared byte for byte with the first.
# Usage: python -I tools\reflauncher\scripts\m2_record.py [name ...]      (default: every *.input.txt in m2\)
# Output: work\ref\hp1\traces\m2\<name>.csv, _logs\<name>_run{1,2}.log, _record.tsv (name, rows, sha256, identical)
import hashlib, os, re, shutil, subprocess, sys, time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
EXE = os.path.join(ROOT, "build", "reflauncher", "reflauncher.exe")
M2 = os.path.join(ROOT, "work", "ref", "hp1", "traces", "m2")
LOG = os.path.join(ROOT, "work", "ref", "hp1", "overlay", "System", "HP.log")

# Columns (see tools\reflauncher\README.md "Trace CSV"). Stage prefixes: pre: before the tick, raw: entry of
# PlayerInput, in: entry of PlayerTick, out: return of PlayerTick; @-columns are launcher pseudo-columns.
PROPS = ",".join([
    "Location", "Velocity", "Acceleration", "Rotation", "ViewRotation", "DesiredRotation", "Physics", "Base",
    "AnimSequence", "AnimFrame", "AnimRate", "@State", "bIsWalking", "bIsCrouching", "bIsTurning", "bAnimTransition",
    "bJustFired", "bJustAltFired", "bPressedJump", "bFallingMount", "MountDelta", "Destination", "Floor",
    "CollisionRadius", "CollisionHeight", "PrePivot", "EyeHeight", "fTimeInAir",
    "pre:bPressedJump",
    "raw:aBaseX", "raw:aBaseY", "raw:aMouseX", "raw:aStrafe", "raw:aUp", "raw:aLookUp",
    "in:aForward", "in:aTurn", "in:aStrafe", "in:aUp", "in:aLookUp", "in:SmoothMouseX", "in:bPressedJump",
    "out:aForward", "out:aTurn", "out:aStrafe", "out:Acceleration",
    "@Keys", "@Events", "@Calls", "@Rand"])
EXTRA = "BaseCam:Location,Rotation,@State"


def header_int(text, key):
    m = re.search(r"#\s*" + key + r"=(\d+)", text)
    if not m:
        raise SystemExit(f"script lacks '# {key}=N'")
    return int(m.group(1))


def run(name, script, out_rel):
    text = open(script, encoding="utf-8").read()
    tf, ex = header_int(text, "tracefrom"), header_int(text, "exitafter")
    cmd = [EXE, "-map=Lev_Tut1", "-renderer=Soft", "-fixeddt=1/60", "-seed=1", "-nosound", f"-exitafter={ex}",
           "-trace=harry", f"-tracefrom={tf}", f"-traceprops={PROPS}", f"-traceextra={EXTRA}",
           f"-traceout={out_rel}", f"-input={script}"]
    t0 = time.time()
    r = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=900)
    return r.returncode, time.time() - t0


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest()


def main():
    names = sys.argv[1:] or sorted(f[:-len(".input.txt")] for f in os.listdir(M2) if f.endswith(".input.txt"))
    os.makedirs(os.path.join(M2, "_run2"), exist_ok=True)
    os.makedirs(os.path.join(M2, "_logs"), exist_ok=True)
    rows = {}
    tsv = os.path.join(M2, "_record.tsv")
    if os.path.exists(tsv):
        for line in open(tsv, encoding="utf-8").read().splitlines()[1:]:
            rows[line.split("\t")[0]] = line
    for name in names:
        script = os.path.join(M2, name + ".input.txt")
        res = []
        for k, rel in ((1, f"m2/{name}.csv"), (2, f"m2/_run2/{name}.csv")):
            code, dt = run(name, script, rel)
            shutil.copyfile(LOG, os.path.join(M2, "_logs", f"{name}_run{k}.log"))
            res.append((code, dt))
        a, b = os.path.join(M2, name + ".csv"), os.path.join(M2, "_run2", name + ".csv")
        same = os.path.exists(a) and os.path.exists(b) and open(a, "rb").read() == open(b, "rb").read()
        n = sum(1 for _ in open(a, encoding="utf-8")) - 1 if os.path.exists(a) else 0
        rows[name] = "\t".join([name, str(n), sha(a) if os.path.exists(a) else "-", sha(b) if os.path.exists(b) else "-",
                                "yes" if same else "NO", f"{res[0][0]}/{res[1][0]}", f"{res[0][1]:.0f}/{res[1][1]:.0f}"])
        print(rows[name], flush=True)
        if same:
            os.remove(b)
        with open(tsv, "w", encoding="utf-8", newline="\n") as f:
            f.write("name\trows\tsha256_run1\tsha256_run2\tidentical\texit\tseconds\n")
            for k2 in sorted(rows):
                f.write(rows[k2] + "\n")


if __name__ == "__main__":
    main()
