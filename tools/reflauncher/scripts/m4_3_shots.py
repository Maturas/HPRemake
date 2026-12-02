# Reference captures of the original for the M4.3 / M4.4 Unity tours (LOCAL RESEARCH TOOL; windowed, no focus/cursor grab).
# As m4_1_shots: separate runs (never the golden runs) of the golden input scripts of work\ref\hp1\traces\<set>\ with
# the recorder command (trace/events to <set>\_shots\, used only for the bad-run check) plus 640x480 engine shots
# (SHOT, software renderer) -> work\ref\hp1\shots\<set>\<beat>_fNNNNN.png. No lesson-screen shots (owner).
# Usage: python -I tools\reflauncher\scripts\m4_3_shots.py [--set m4_4] [beat ...]
import os, re, shutil, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m4_3_common as C
import m4_1_gesture as GS

SET = "m4_3"
SHOTS_DIR = os.path.join(C.ROOT, "work", "ref", "hp1", "shots", SET)
PATTERNS = {"SpellLearnTrigger0": "HPBase.LumosPattern"}

# beat: (golden script, shot ticks, why) per set; filled in after the recordings (spec section "Reference captures")
BEATS = {
    "m4_3": {
        "c3_intro_arrival": ("intro_arrival", [60, 100, 450, 950, 1125], "Lev3_Intro arrival, Hermione, release 1119"),
        "c3_intro_lesson": ("intro_lesson", [1140, 1380, 1740, 8030, 8340, 8500, 8700], "CutScene50, lesson frame, CutScene4 (no lesson screen)"),
        "c3_lumos_arrival": ("lumos_arrival", [120, 810, 1540], "Quirrell, the practice gargoyle"),
        "c3_lumos_gargoyle": ("lumos_gargoyle", [1545, 1565, 1600, 1620, 1680, 1800, 2370], "Lumos on gargoyle8, green, platforms"),
        "c3_lumos_peeves": ("lumos_peeves", [1545, 1660, 1760, 1900, 1950], "Peeves patrol and throw"),
        "c3_lumos_doxie": ("lumos_doxie", [1545, 1670, 1693, 1800], "doxie swoop"),
        "c3_lumos_stars": ("lumos_stars_all", [1545, 1845, 2165, 2305, 2400, 3000], "stars, ALLSTARS"),
        "c3_dun_cauldron": ("dun_cauldron", [205, 460, 900, 1520, 2650, 2700], "Snape's class, cauldron"),
        "c3_dun_baron": ("dun_wind_baron", [205, 380, 580, 700, 704, 1625], "wind, Bloody Baron, death"),
        "c3_dun_items": ("dun_ingredients", [202, 702], "Moly, Wiggentree bark"),
        "c3_dun_grid": ("dun_grid", [300, 330, 347, 360], "Flipendo on GridMover14"),
        "c3_dunb_gargoyles": ("dunb_gargoyles", [175, 226, 300, 930, 980, 1100, 1300], "gar2, MakeItSo"),
        "c3_dunb_exit": ("dunb_exit", [160, 292, 700, 1070, 1700], "Snape, -3 points"),
        "c3_pret_ron": ("pret_ron", [1035, 1200, 1705, 1900], "Ron leads"),
        "c3_troll_intro": ("troll_intro", [320, 540, 860, 980, 1085, 1150], "troll crash, chase start"),
        "c3_troll_caught": ("troll_chase_caught", [1210, 1270, 1340, 1356, 1400, 1450], "club swing, stomp"),
        "c3_troll_chase": ("troll_chase_run", [1240, 1290, 1600, 2240, 3000, 3240, 3520, 4170, 4780, 5020], "chase, jumps, bathroom cut"),
        "c3_troll_throws": ("troll_bath_throws", [5300, 5452, 5500, 5533, 5560, 5800, 6060], "throws, fragments"),
        "c3_troll_win": ("troll_bath_win", [5470, 5506, 5520, 6870, 9200, 9271, 9300, 9310, 9490, 9700, 10100], "flips, club, knockout, victory"),
    },
    "m4_4": {
        "c4_s1_arrival": ("s1_arrival", [60, 620, 840, 950, 1030], "Lev4_Sneak arrival, Filch"),
        "c4_s1_cloak": ("s1_cloak", [1140, 1155, 1162, 1250, 1360, 1410], "cloak fade in/out"),
        "c4_s1_caught": ("s1_caught", [1060, 1086, 1090, 1100, 1150, 1300, 1405], "heard, caught, scolded"),
        "c4_s1_station": ("s1_station", [1172, 1205, 1275, 1400, 1612, 1920], "padlock, Filch runs to station"),
        "c4_s1_peeves": ("s1_peeves", [1165, 1330, 1395, 1470, 1800], "tower Peeves cut scene"),
        "c4_s1_norbert": ("s1_norbert", [1105, 1300, 1420, 1700, 2100, 2240, 2600, 3000], "tower, Norbert, cloak off"),
        "c4_s2_arrival": ("s2_arrival", [100, 240, 1140, 1300, 1500, 2100], "Sneak2 bridge, Norris"),
        "c4_s2_norris": ("s2_norris_jump", [2760, 2840, 3250, 3290, 3330, 3550, 3590], "Norris jumps"),
        "c4_s2_mirror": ("s2_mirror", [2760, 2850, 3000, 3200], "mirror room"),
        "c4_s2_beans": ("s2_beans", [2835, 3625, 3855, 3975], "Fred and George take the beans"),
        "c4_s2_weights": ("s2_weights", [2765, 2900, 3410, 4010, 4610, 4800], "weights"),
        "c4_s2_exit": ("s2_exit", [2755, 2850, 2915], "exit to Lev5_Fluffy"),
    },
    "m4_5": {
        "c5_f_meet": ("f_meet", [5770, 6030, 6800, 8205], "Fluffy behind the doors, flute at release"),
        "c5_f_all_asleep": ("f_all_asleep", [8235, 8520, 8625, 9300, 9900, 10135, 10200, 10400], "flute, bite, heads asleep, fall"),
        "c5_s_sausage": ("s_sausage", [1275, 1310, 1372, 1700, 1820, 1860], "pit, Incendio, kids freed"),
        "c5_s_idle": ("s_idle", [1500, 1955, 2343], "snares grow, hit Harry"),
        "c5_c_win": ("c_win", [3455, 3600, 3920, 4700, 5400, 5600], "chess win"),
        "c5_p_start": ("p_start", [300, 1070, 1300, 1730], "potion room, shuffle"),
        "c5_q_meet": ("q_meet", [1000, 1400, 2000, 2210], "MeetQuirrell, block room"),
        "c5_q_phase1": ("q_phase1", [680, 845, 880, 1110, 1375, 1500], "Voldemort fight, Harry dies"),
        "c5_q_win": ("q_win", [725, 800, 900, 1200, 1800], "Voldemort defeated"),
        "c5_o_scene": ("o_scene", [100, 600, 1600, 2300, 3000], "Snape's office epilogue"),
        "c5_q_mirror": ("q_mirror", [720, 900, 1006, 1100], "mirror turned, reflected spell hits Quirrell"),
        "c5_q_column": ("q_column", [856, 880, 918], "column wobbles, falls on Quirrell"),
        "c5_q_gargoyle": ("q_gargoyle", [860, 926, 984], "gargoyle broken by Quirrell's spells"),
        "c5_q_phase2": ("q_phase2", [900, 976, 1040], "phase two: columns disintegrate, tracking spell"),
        "c5_w_warp": ("w_warp", [1480, 1486, 1550], "warp zone pass-through"),
    },
    "m4_8": {
        "b_tut2_fly": ("tut2_fly", [1670, 1900, 2050, 2150, 2300, 2450, 2600], "flying lesson: turn, pitch, brake, boost"),
        "b_tut2_lesson": ("tut2_lesson", [1700, 2200, 3200, 4300, 5340, 5800, 6400], "hoops, Perfect, exit"),
        "b_remchase": ("remchase_win", [700, 1062, 1420, 1600, 2200], "Draco bumps, spin-out, win"),
        "b_flykeys": ("flykeys_catch", [900, 1401, 1440, 1471, 2000], "key chase, catch bar, catch"),
    },
    "m4_10": {
        "q_quid1_play": ("quid1_intro_play", [400, 2200, 4000, 4500, 4800, 5110], "intro, play, follow the snitch"),
        "q_quid1_win": ("quid1_catch_win", [4625, 4647, 4800, 5500, 7000], "catch bar, catch, victory"),
        "q_slytha": ("slytha_win", [300, 700, 905, 926, 1200], "league match Quid_SlythA"),
    },
}


def header_int(path, key):
    m = re.search(r"#\s*" + key + r"=(\S+)", open(path, encoding="utf-8").read())
    return int(m.group(1)) if m else None


def shoot(beat):
    script_name, ticks, why = BEATS[SET][beat]
    script = os.path.join(C.DIRS[SET], script_name + ".input.txt")
    if not os.path.exists(script):
        print(beat, "skipped: no", script_name); return
    ex = header_int(script, "exitafter")
    ticks = [t for t in ticks if t < ex]
    os.makedirs(os.path.join(C.DIRS[SET], "_shots"), exist_ok=True)
    os.makedirs(SHOTS_DIR, exist_ok=True)
    for attempt in range(1, 4):
        cmd = C.command(script, f"{SET}/_shots/{beat}.csv", f"{SET}/_shots/{beat}_events.csv")
        cmd += ["-res=640x480", "-shot=" + ",".join(map(str, ticks)), f"-shotname={SET}/{beat}"]
        t0 = time.time()
        try:
            r = subprocess.run(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=1800); code = r.returncode
        except subprocess.TimeoutExpired:
            subprocess.run(["taskkill", "/F", "/IM", "reflauncher.exe"], capture_output=True); code = "hang"
        shutil.copyfile(C.LOG, os.path.join(C.DIRS[SET], "_shots", f"{beat}.log"))
        bad = GS.check(os.path.join(C.DIRS[SET], "_shots", beat + "_events.csv"), patterns=PATTERNS)
        made = [t for t in ticks if os.path.exists(os.path.join(SHOTS_DIR, f"{beat}_f{t:05d}.png"))]
        print(f"{beat}\texit {code}\t{time.time() - t0:.0f}s\tshots {len(made)}/{len(ticks)}\t"
              f"{'BAD ' + str(bad[:1]) if bad else 'ok'}", flush=True)
        if not bad:
            break
    with open(os.path.join(SHOTS_DIR, "_shots.txt"), "a", encoding="utf-8") as f:
        f.write(f"{beat}\t{script_name}\t{','.join(map(str, ticks))}\t{why}\n")
    p = os.path.join(C.DIRS[SET], "_shots", beat + ".csv")
    if os.path.exists(p):
        os.remove(p)


if __name__ == "__main__":
    args = sys.argv[1:]
    if args[:1] == ["--set"]:
        SET, args = args[1], args[2:]
        SHOTS_DIR = os.path.join(C.ROOT, "work", "ref", "hp1", "shots", SET)
    C.SET = SET
    for b in args or list(BEATS[SET]):
        shoot(b)
