# Reference captures for HP2 golden beats: re-runs a golden input script (same command as hp2_record, never the golden
# run itself) with window captures (-gdishot, D3D) at the given ticks -> work\ref\hp2\shots\<subdir>\<name>_fNNNNN.png,
# and appends "<name>\t<ticks>\t<purpose>" to shots\<subdir>\_shots.txt. Trace/event output of the capture run goes to
# traces\_shots\ (not golden). LOCAL RESEARCH TOOL (windowed, never takes focus, exits by itself).
# Usage: python -I tools\reflauncher2\scripts\hp2_shots.py <subdir> <script.txt> <tick,tick,...> [purpose]
import os, subprocess, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp2_common as C

sub, script, ticks = sys.argv[1], os.path.abspath(sys.argv[2]), sys.argv[3]
purpose = sys.argv[4] if len(sys.argv) > 4 else ""
name = os.path.splitext(os.path.basename(script))[0]
os.makedirs(os.path.join(C.REF, "shots", sub), exist_ok=True)
os.makedirs(os.path.join(C.TRACES, "_shots"), exist_ok=True)
cmd = C.command(script, f"_shots/{name}.csv", f"_shots/{name}_events.csv")
cmd += ["-gdishot", f"-shot={ticks}", f"-shotname={sub}\\{name}"]
r = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=3600)
with open(os.path.join(C.REF, "shots", sub, "_shots.txt"), "a", encoding="utf-8", newline="\n") as f:
    f.write(f"{name}\t{ticks}\t{purpose}\texit {r.returncode}\n")
print(name, "exit", r.returncode)
