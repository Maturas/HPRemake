# Record HP2 input scripts twice each with the reference launcher and check that trace and event log are
# byte-identical; write <name>_digest.txt. LOCAL RESEARCH TOOL (windowed, no focus, exits by itself; writes
# work\ref\hp2\ only; one HP2 instance at a time).
# Usage: python -I tools\reflauncher2\scripts\hp2_record.py <subdir> <script.txt> [...]
#   e.g. hp2_record.py r0 tools\reflauncher2\scripts\privetdr_smoke.txt
# Output: work\ref\hp2\traces\<subdir>\<name>.csv, <name>_events.csv, <name>_digest.txt, _record.tsv, _logs\
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hp2_common as C

sub = sys.argv[1]
ok = True
for script in sys.argv[2:]:
    name = os.path.splitext(os.path.basename(script))[0]
    same, info = C.record_twice(os.path.abspath(script), name, sub)
    ok = ok and same
    for line in C.digest(name, sub, info, script):
        print(line)
sys.exit(0 if ok else 1)
