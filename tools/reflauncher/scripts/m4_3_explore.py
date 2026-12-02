# Exploration runs for the M4.3 / M4.4 beats (LOCAL RESEARCH TOOL; windowed, no focus / cursor grab, exits by itself).
# One run of a beat script from m4_3_scripts / m4_4_scripts (or of an input file) into <set>\_explore\, then a digest.
# Usage: python -I tools\reflauncher\scripts\m4_3_explore.py <set> <name> [exitafter]
import os, re, subprocess, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m4_3_common as C
import m4_3_summary as S


def main():
    st, name = sys.argv[1], sys.argv[2]
    d = os.path.join(C.DIRS[st], "_explore")
    C.SET = st
    os.makedirs(d, exist_ok=True)
    mod = __import__({"m4_3": "m4_3_scripts", "m4_4": "m4_4_scripts", "m4_5": "m4_5_scripts", "m4_8": "m4_8_scripts",
                   "m4_10": "m4_8_scripts"}[st])
    script = os.path.join(d, name + ".input.txt")
    mod.write([name], d)
    if len(sys.argv) > 3:
        t = open(script, encoding="utf-8").read()
        t = re.sub(r"# exitafter=\d+", "# exitafter=" + sys.argv[3], t)
        open(script, "w", encoding="utf-8", newline="\n").write(t)
    try:
        code, dt = C.run(script, f"{st}/_explore/{name}.csv", f"{st}/_explore/{name}_events.csv", timeout=1500)
    except subprocess.TimeoutExpired:
        subprocess.run(["taskkill", "/F", "/IM", "reflauncher.exe"], capture_output=True)
        code, dt = "hang", 1500
    print(name, "exit", code, f"{dt:.0f}s")
    S.digest(name, d)


if __name__ == "__main__":
    main()
