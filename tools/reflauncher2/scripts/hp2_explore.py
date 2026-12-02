# One exploratory HP2 run (not a golden trace): PrivetDr (or argv[1]) for N ticks (argv[2], default 2400), no input
# unless argv[3] names an input script; traces harry every tick, logs the HP2 watch list, takes window captures every
# 300 ticks. LOCAL RESEARCH TOOL (windowed, no focus, exits by itself; writes work\ref\hp2\ only).
# Usage: python -I tools\reflauncher2\scripts\hp2_explore.py [map] [ticks] [input.txt]
import os, subprocess, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp2_common as C

mp = sys.argv[1] if len(sys.argv) > 1 else "PrivetDr"
n = int(sys.argv[2]) if len(sys.argv) > 2 else 2400
cmd = [C.EXE, f"-map={mp}", "-renderer=Soft", "-fixeddt=1/60", "-seed=1", "-nosound", f"-exitafter={n}",
       "-trace=harry", "-tracefrom=1", f"-traceprops={C.PROPS}", f"-traceout=explore/{mp}.csv",
       f"-eventsout=explore/{mp}_events.csv", "-gdishot", "-shot=" + ",".join(str(f) for f in range(300, n + 1, 300)),
       f"-shotname=explore_{mp}"]
if len(sys.argv) > 3:
    cmd.append(f"-input={sys.argv[3]}")
cmd += [f"-watch={w}" for w in C.WATCH]
r = subprocess.run(cmd, timeout=3600)
print("exit", r.returncode)
