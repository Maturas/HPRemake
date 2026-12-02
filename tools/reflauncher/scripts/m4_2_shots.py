# Reference captures of the original for the M4.2 Unity tour (LOCAL RESEARCH TOOL; windowed, no focus/cursor grab).
# As m4_1_shots: separate runs (never the golden runs) of the golden input scripts of work\ref\hp1\traces\m4_2\ with
# the recorder command (trace/events to m4_2\_shots\, used only for the bad-run check) plus 640x480 engine shots
# (SHOT, software renderer) -> work\ref\hp1\shots\m4_2\<beat>_fNNNNN.png. No lesson-screen shots (owner).
# Usage: python -I tools\reflauncher\scripts\m4_2_shots.py [beat ...]
import os, re, shutil, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m4_2_common as C
import m4_1_gesture as GS

SHOTS_DIR = os.path.join(C.ROOT, "work", "ref", "hp1", "shots", "m4_2")
PATTERNS = {"SpellLearnTrigger1": "HPBase.IncendioPattern"}

# beat: (golden script, shot ticks, why)
BEATS = {
    "c2_hf_arrival": ("hf_arrival", [60, 400, 820, 1300, 1800, 2110], "Lev2_HogFront arrival, Hagrid, release 2107"),
    "c2_hf_card": ("hf_fredgeorge", [2130, 2800, 2970, 3460, 3700, 4250, 4580], "F&G CutScene8, card scene, card"),
    "c2_hf_gnomes": ("hf_gnomes", [2215, 2370, 2745, 2770, 2800, 2910, 3560, 3700], "gate, gnome bump/beans, Flipendo"),
    "c2_hf_snail": ("hf_snail", [2125, 2437, 2540, 2560, 2700], "snail trail damage, Flipendo stun"),
    "c2_hf_vt": ("hf_tentacula", [2125, 2222, 2310, 2402], "VT2 lunges"),
    "c2_hf_exit": ("hf_exit", [2118, 2125, 2240, 2400], "CutScene6 -> Lev2_Inc_A"),
    "c2_ia_snare": ("inca_snare", [8485, 8525, 8545, 8650, 8760, 8960, 9010, 9040, 9200], "Incendio on the 5 snares"),
    "c2_ia_doxie": ("inca_doxie", [8500, 9010, 9600, 9830, 9845, 10200, 10240, 10340], "doxie release, swoop, Flipendo"),
    "c2_ia_spiky": ("inca_spiky", [8485, 8570, 8645, 8670, 8680, 8720], "spikes, Incendio, thornless bush"),
    "c2_ia_vt1": ("inca_vt1", [8485, 8545, 8570, 8580, 8700, 8900], "Incendio on spellTrigger0, CutScene7, VT wilt"),
    "c2_ib_stars": ("incb_stars_all", [60, 130, 250, 370, 470, 800, 1300], "Inc_B stars, ALLSTARS"),
    "c2_hf3_arrival": ("hf3_arrival", [300, 1250, 1830, 2800, 4110], "HogFront_3 Neville/McGonagall"),
    "c2_f2_log": ("f2_log", [150, 190, 220, 260, 320], "Fire2 rolllog onto its station"),
    "c2_f1_seeds": ("f1_seedplant", [4605, 4700, 4800, 4890, 5270], "fire seed plant explodes, seeds land, pickup"),
    "c2_f1_hatch": ("f1_card_hatch", [5010, 5410, 5970, 6600, 6860, 7000, 7300, 8000, 9000, 10000],
                    "card scene, hut, Norbert hatch"),
}


def header_int(path, key):
    m = re.search(r"#\s*" + key + r"=(\S+)", open(path, encoding="utf-8").read())
    return int(m.group(1)) if m else None


def shoot(beat):
    script_name, ticks, why = BEATS[beat]
    script = os.path.join(C.M42, script_name + ".input.txt")
    if not os.path.exists(script):
        print(beat, "skipped: no", script_name); return
    ex = header_int(script, "exitafter")
    ticks = [t for t in ticks if t < ex]
    os.makedirs(os.path.join(C.M42, "_shots"), exist_ok=True)
    os.makedirs(SHOTS_DIR, exist_ok=True)
    for attempt in range(1, 4):
        cmd = C.command(script, f"m4_2/_shots/{beat}.csv", f"m4_2/_shots/{beat}_events.csv")
        cmd += ["-res=640x480", "-shot=" + ",".join(map(str, ticks)), f"-shotname=m4_2/{beat}"]
        t0 = time.time()
        try:
            r = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=1800); code = r.returncode
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/F", "/IM", "reflauncher.exe"], capture_output=True); code = "hang"
        shutil.copyfile(C.LOG, os.path.join(C.M42, "_shots", f"{beat}.log"))
        bad = GS.check(os.path.join(C.M42, "_shots", beat + "_events.csv"), patterns=PATTERNS)
        made = [t for t in ticks if os.path.exists(os.path.join(SHOTS_DIR, f"{beat}_f{t:05d}.png"))]
        print(f"{beat}\texit {code}\t{time.time() - t0:.0f}s\tshots {len(made)}/{len(ticks)}\t"
              f"{'BAD ' + str(bad[:1]) if bad else 'ok'}", flush=True)
        if not bad:
            break
    with open(os.path.join(SHOTS_DIR, "_shots.txt"), "a", encoding="utf-8") as f:
        f.write(f"{beat}\t{script_name}\t{','.join(map(str, ticks))}\t{why}\n")
    p = os.path.join(C.M42, "_shots", beat + ".csv")
    if os.path.exists(p):
        os.remove(p)


if __name__ == "__main__":
    for b in sys.argv[1:] or list(BEATS):
        shoot(b)
