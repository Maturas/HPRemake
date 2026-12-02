# Reference captures of the original for the M4.1 Unity tour (LOCAL RESEARCH TOOL; windowed, no focus/cursor grab).
# Separate runs, never the golden runs: each replays a golden input script of work\ref\hp1\traces\m4_1\ with the
# recorder command (trace/events go to m4_1\_shots\, used only for the bad-run check) plus 640x480 engine shots
# (SHOT, software renderer) -> work\ref\hp1\shots\m4_1\<beat>_fNNNNN.png. <beat> is the M41TourPlayModeTests beat
# name, so the tour's LauncherCapture(beat, tick) finds the capture of the same tick and writes a side-by-side.
# Usage: python -I tools\reflauncher\scripts\m4_1_shots.py [beat ...]
import os, shutil, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m4_1_common as C
import m4_1_gesture as GS

SHOTS_DIR = os.path.join(C.ROOT, "work", "ref", "hp1", "shots", "m4_1")


def tour_ticks(exitafter, t0=0):
    """The tour's five evenly spaced shots of a golden beat without GoldenTicks (M41TourPlayModeTests)."""
    return [t0 + 1 + (exitafter - 2 - t0) * k // 4 for k in range(5)]


# beat: (golden script, shot ticks, why)
BEATS = {
    "t3_arrival": ("tut3_arrival", [30, 60, 176, 300, 400, 700, 956, 1077, 1100, 1300, 1499, 1571],
                        "1587-1743), judge/score 1745-1800"),
    "t3_chest": ("tut3_chest", [205, 275, 295, 310, 330, 345, 500, 700],
                 "Alohomora symbol (SpellShape_Aloh) on bronzechest3 while aiming 260-300, cast 305, chest opens 344"),
    "t3_block": ("wing_complete", [17700, 17765, 17780, 17795, 17810, 17834, 17900, 18000, 18100, 18180],
                 "Wingardium symbol on WingardiumBlock3 while aiming 17760-17790, block lifted 17834, carried, dropped "
                 "18100, CutScene7 18177"),
    "t3_stars": ("tut3_stars_exit", [18765, 18790, 19245, 19390, 19490, 19800],
                 "star pickups (Star3 18760, Star0 19240, Star1 19360), StarsTrigger CutScene55 19480"),
    "t3_exit": ("tut3_stars_exit", [20505, 20560, 20606, 20612, 20700, 20850],
                "Trigger17 -> CutScene1 20500, level change 20607, Lev_Tut3b arrival"),
    "t3b_peeves": ("tut3b_peeves", sorted(set(tour_ticks(3800) + [178, 300, 600, 1404, 1500, 2013, 3093, 3407, 3500,
                                                                  3600]))[1:],
                   "Lev_Tut3b arrival, Hedwig, Peeves encounter 1404, hits 2013/3093/3407, dieing 3463, CutScene3"),
    "t3b_malfoy": ("tut3b_malfoy", [300, 1850, 2129, 2440, 2689, 2900, 3000],
                   "Malfoy duel: fight 1850, hits 2129/2440/2689, CutScene52"),
}


def header_int(path, key):
    import re
    m = re.search(r"#\s*" + key + r"=(\S+)", open(path, encoding="utf-8").read())
    return int(m.group(1)) if m else None


def shoot(beat):
    script_name, ticks, why = BEATS[beat]
    script = os.path.join(C.M41, script_name + ".input.txt")
    if not os.path.exists(script):
        print(beat, "skipped: no", script_name); return
    ex = header_int(script, "exitafter")
    ticks = [t for t in ticks if t < ex]
    os.makedirs(os.path.join(C.M41, "_shots"), exist_ok=True)
    for attempt in range(1, 4):
        cmd = C.command(script, f"m4_1/_shots/{beat}.csv", f"m4_1/_shots/{beat}_events.csv")
        cmd += ["-res=640x480", "-shot=" + ",".join(map(str, ticks)), f"-shotname=m4_1/{beat}"]
        t0 = time.time()
        r = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=3600)
        shutil.copyfile(C.LOG, os.path.join(C.M41, "_shots", f"{beat}.log"))
        bad = GS.check(os.path.join(C.M41, "_shots", beat + "_events.csv"))
        made = [t for t in ticks if os.path.exists(os.path.join(SHOTS_DIR, f"{beat}_f{t:05d}.png"))]
        print(f"{beat}\texit {r.returncode}\t{time.time() - t0:.0f}s\tshots {len(made)}/{len(ticks)}\t"
              f"{'BAD ' + str(bad[:1]) if bad else 'ok'}\t{','.join(map(str, made))}", flush=True)
        if not bad:
            break
    with open(os.path.join(SHOTS_DIR, "_shots.txt"), "a", encoding="utf-8") as f:
        f.write(f"{beat}\t{script_name}\t{','.join(map(str, ticks))}\t{why}\n")
    # the per-run trace is only needed for the check
    for suf in (".csv",):
        p = os.path.join(C.M41, "_shots", beat + suf)
        if os.path.exists(p):
            os.remove(p)


if __name__ == "__main__":
    for b in sys.argv[1:] or list(BEATS):
        shoot(b)
