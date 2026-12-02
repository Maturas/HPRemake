# M4.0 map sweep captures for the Unity agent's M4MapSweep: for every view file work\tour\m4_0\maps\views\<map>.txt
# (lines `<frame> <name> X Y Z Pitch Yaw Roll`), load the map in the reference launcher (LOCAL RESEARCH TOOL; windowed,
# 640x480, exits by itself) and draw that view with the original renderer -> work\ref\hp1\shots\m4_0\<map>.png (+ .txt
# with view, FovAngle, client size, TimeSeconds). The view file's own shot name is replaced by m4_0/<map>; the copied
# view files go to work\ref\hp1\shots\m4_0\_views\. D3D renderer (as the M1 lighting captures), PrintWindow capture (reads the window even when covered).
# Usage: python -I tools\reflauncher\scripts\m4_views.py [map ...]
import os, shutil, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C

SRC = os.path.join(C.ROOT, "work", "tour", "m4_0", "maps", "views")
OUT = os.path.join(C.ROOT, "work", "ref", "hp1", "shots", "m4_0")


def main():
    names = sys.argv[1:] or sorted(f[:-4] for f in os.listdir(SRC) if f.endswith(".txt"))
    os.makedirs(os.path.join(OUT, "_views"), exist_ok=True)
    os.makedirs(os.path.join(OUT, "_logs"), exist_ok=True)
    for mp in names:
        lines, last = [], 0
        for l in open(os.path.join(SRC, mp + ".txt"), encoding="utf-8"):
            p = l.split("#")[0].split()
            if len(p) == 8:
                lines.append(f"{p[0]} m4_0/{mp} {' '.join(p[2:])}")
                last = max(last, int(p[0]))
        vf = os.path.join(OUT, "_views", mp + ".txt")
        open(vf, "w", encoding="utf-8", newline="\n").write("\n".join(lines) + "\n")
        png = os.path.join(OUT, mp + ".png")
        if os.path.exists(png):
            os.remove(png)
        cmd = [C.EXE, f"-map={mp}", "-renderer=D3D", "-res=640x480", "-fixeddt=1/60", "-seed=1", "-nosound",
               f"-exitafter={last + 10}", f"-views={vf}"]
        t0 = time.time()
        try:
            code = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=900).returncode
        except subprocess.TimeoutExpired:
            code = "timeout"
        if os.path.exists(C.LOG):
            shutil.copyfile(C.LOG, os.path.join(OUT, "_logs", mp + ".log"))
        print(f"{mp}\t{code}\t{'ok' if os.path.exists(png) else 'MISSING'}\t{time.time() - t0:.0f}s", flush=True)


if __name__ == "__main__":
    main()
