# Writes the M4.1 golden-trace input scripts to work\ref\hp1\traces\m4_1\<name>.input.txt (LOCAL RESEARCH TOOL).
# Header keys read by m3_common.command: tracefrom, exitafter, eventsfrom, map, traceclasses.
# Every scripted tick below was found with exploration runs (work\ref\hp1\traces\m4_1\_explore) and is documented in
# docs\specs\hp1-tut3-traces.md. Usage: python -I tools\reflauncher\scripts\m4_1_scripts.py [name ...]
import json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_gesture as G
from m4_1_common import M41, travel_lines, ROOT

S = {}


def template(name):
    """Gesture points of HPBase.<name> (work\\hp1\\gestures.json, decoded from the original package)."""
    d = json.load(open(os.path.join(ROOT, "work", "hp1", "gestures.json"), encoding="utf-8"))
    return [(p["X"], p["Y"]) for p in d["HPBase." + name]["Points"]]


TICKS = 240            # ticks to draw a whole template (4 s of the 12 s DrawTime), as M3


def draw(pattern, press, frac=1.0, ticks=TICKS):
    """Press LeftMouse at `press`, move the wand along the first `frac` of the template from press+1, release 2 ticks
    after the path ends (M3 method, m3_gesture: the mouse deltas invert PlayerPawn's mouse smoothing)."""
    tpl = template(pattern)
    n = max(2, int(round(ticks * frac)))
    path = G.resample(tpl, n, frac=frac)
    return [f"f{press} press LeftMouse"] + G.script_lines(press + 1, path) + [f"f{press + n + 2} release LeftMouse"]


# ---- Lev_Tut3 route (one continuous play-through; every trace replays the route up to its own beat) ---------------
# Arrival CutScene5 releases Harry at 176 at CutMark32 facing +X; 140 ticks forward touch CutScene58 (Hermione) at 282,
# which triggers the Alohomora lesson (SpellLearnTrigger0: Template 956, Draw 1571).
R_ARRIVE = ["f190 press Up", "f330 release Up"]
A_DRAW = 1571                                   # SpellLearnTrigger0 enters Draw (level 0, first time)
A_FULL = [1586, 2937, 4389, 5819]               # presses of four full-marks Alohomora draws (Draw + 15)
# After the lesson (CutScene59 releases at 7924, Harry at CutMark38 yaw 1942): turn left 14 ticks, cast Alohomora at
# the lesson door's spellTrigger4 (PadLock0) -> CutScene60 (8007..8564, Harry ends in the next room).
R_DOOR1 = ["f7930 press Left", "f7944 release Left", "f7950 press LeftMouse", "f7980 release LeftMouse"]
# Doors 2 and 3 by teleport (M3 method): spellTrigger9 / PadLock2, then spellTrigger10 / PadLock1 -> CutScene6
# (Hermione and the students walk into the Charms classroom, release 9804); 440 ticks forward: savepoint7 (10152),
# CutScene61 (10201, Flitwick) -> Wingardium Leviosa lesson (SpellLearnTrigger1: Template 10834, Draw 11484).
R_DOORS = ["f8600 teleport -2990 -10802 750 32768 200 60", "f8660 press LeftMouse", "f8690 release LeftMouse",
           "f8900 teleport -3423 -10640 750 16384 200 60", "f8960 press LeftMouse", "f8990 release LeftMouse",
           "f9810 press Up", "f10250 release Up"]
W_DRAW = 11484
W_FULL = [11499, 12719, 13911, 15122]
# After the lesson (16428 CutScene63, release 17699 at CutMark41 yaw 21787): turn right 34 ticks, cast Wingardium
# Leviosa at WingardiumBlock3 (lifts 17834), swing it left with the mouse 75 ticks, push it away 10 ticks, drop it
# with a click at 18100 -> lands on Trigger1 (WingBlockIntro), CutScene7 18177..18738.
R_BLOCK = ["f17710 press Right", "f17744 release Right", "f17760 press LeftMouse", "f17790 release LeftMouse",
           "f17920 mousehold -20 0", "f17995 mousehold 0 0", "f18000 press Up", "f18010 release Up",
           "f18100 press LeftMouse", "f18102 release LeftMouse"]


def draws(pattern, presses, frac=1.0):
    return sum((draw(pattern, p, frac) for p in presses), [])


ALOHO_DONE = R_ARRIVE + draws("AlohoPattern", A_FULL)
TO_WING = ALOHO_DONE + R_DOOR1 + R_DOORS
WING_DONE = TO_WING + draws("LevPattern", W_FULL)

S["tut3_arrival"] = dict(
    desc="Lev_Tut3 from map load: arrival CutScene5 (release 176), 140 ticks forward into CutScene58 (Hermione, "
         "HERMIONE_003/004), Alohomora lesson starts (Template 956, hermione_lesson_45 1077, Draw 1571).",
    map="Lev_Tut3", tracefrom=1, exitafter=1600, lines=list(R_ARRIVE))

# ---- lesson qualities: the same prefix of the pattern drawn in every round, until the lesson ends by itself.
# HPBase.SpellLearnTrigger.Judge: pass (Success >= PassMark[LessonLevel], 0.5/0.65/0.8/0.95) -> next level, the 4th
# pass ends the lesson; fail at level 0 -> the round repeats; fail at level >= 1 -> final score, lesson ends.
A_Q = {   # name: (fraction, presses = Draw + 15, exitafter, what happens)
    "fail": (0.30, [1586, 2318], 3100, "score 0.3655 < 0.5 twice: round 1 repeats (Draw again 2303, 3035)"),
    "pass": (0.65, [1586, 2809], 3900, "score 0.5503: round 1 passed (+5), round 2 failed (< 0.65): lesson ends "
                                       "after 2 rounds, 5 points, trigger destroyed 3745"),
    "mid": (0.75, [1586, 2833, 4181], 5350, "score 0.7069: rounds 1 and 2 passed (+5, +10), round 3 failed (< 0.8): "
                                            "3 rounds, 15 points, destroyed 5195"),
    "vgood": (0.90, [1586, 2926, 4228, 5590], 6760, "score 0.9237: rounds 1-3 passed (+5, +10, +15), round 4 failed "
                                                    "(< 0.95): 4 rounds, 30 points, destroyed 6608"),
}
for _n, (_f, _p, _x, _d) in A_Q.items():
    S["aloho_" + _n] = dict(desc=f"Alohomora lesson, first {int(_f * 100)}% of the pattern in every round: {_d}.",
                            map="Lev_Tut3", tracefrom=1550, exitafter=_x,
                            lines=R_ARRIVE + draws("AlohoPattern", _p, _f))
# Wingardium Leviosa quality recordings: dropped (owner, 2026-11-12: the lesson mini-game is simplified in the remake).

S["aloho_complete"] = dict(
    desc="Four full-marks Alohomora draws (presses 1586/2937/4389/5819): 5+10+15+20 points, final score 7022, "
         "lesson ends 7322 -> CutScene59 (HERMIONE_017/018, release 7924); Alohomora on the lesson door "
         "(spellTrigger4, PadLock0 destroyed 8015) -> CutScene60 (HERMIONE_019, release 8564).",
    map="Lev_Tut3", tracefrom=5800, eventsfrom=1550, exitafter=8640, traceclasses="Pawn,Mover,Projectile,PadLock",
    lines=ALOHO_DONE + R_DOOR1)
S["tut3_doors"] = dict(
    desc="After aloho_complete: Alohomora on door 2 (spellTrigger9, PadLock2) and door 3 (spellTrigger10, PadLock1) "
         "-> CutScene6 (hermione_chall_1, release 9804), run to savepoint7 and CutScene61 (Flitwick_001), Wingardium "
         "Leviosa lesson starts (Template 10834, Draw 11484).",
    map="Lev_Tut3", tracefrom=8580, exitafter=11510, traceclasses="Pawn,Mover,Projectile,PadLock", lines=list(TO_WING))
S["wing_complete"] = dict(
    desc="Four full-marks Wingardium Leviosa draws (presses 11499/12719/13911/15122): 50 points, lesson ends 16428 "
         "-> CutScene63 (Flitwick_014/016, release 17699); Wingardium Leviosa on WingardiumBlock3, carried onto "
         "Trigger1, dropped at 18100 -> doors open, CutScene7 (Flitwick_017, release 18738).",
    map="Lev_Tut3", tracefrom=15100, eventsfrom=11450, exitafter=18900,
    traceclasses="Pawn,Mover,Projectile,WingardiumBlock,BaseCam", lines=WING_DONE + R_BLOCK)

# ---- (f)/(g) Challenge stars and the exit, after wing_complete's block puzzle (CutScene7 releases 18738). M3 method:
# teleports onto Star3, 6, 4, 2, 0, 1 (120 ticks apart, each picked up 24 ticks later), then onto StarsTrigger0 ->
# CutScene55 (Flitwick_019/020, all stars: +20 points); after its release, into Trigger17 -> CutScene1 -> ChangeLevel
# Lev_Tut3b.
R_STARS = ["f18760 teleport -5060 -6790 502 0 200 60", "f18880 teleport -4609 -6596 502 0 200 60",
           "f19000 teleport -5055 -5203 514 0 200 60", "f19120 teleport -5056 -4770 834 0 200 60",
           "f19240 teleport -3709 -5758 54 0 200 60", "f19360 teleport -5408 -9218 760 0 200 60",
           "f19480 teleport -3018 -4774 560 0 200 60", "f20500 teleport -2322 -4650 560 0 200 60"]
S["tut3_stars_exit"] = dict(
    desc="After wing_complete: the six challenge stars by teleport (picked up 18784..19384, numStars 1..6), "
         "StarsTrigger0 -> CutScene55 (19480, Flitwick_019/020, +20 points, release 20440), exit Trigger17 -> "
         "CutScene1 -> level change to Lev_Tut3b (20607), Lev_Tut3b arrival until 20900.",
    map="Lev_Tut3", tracefrom=18740, eventsfrom=1550, exitafter=20900, traceclasses="Pawn,Mover,Star",
    lines=WING_DONE + R_BLOCK + R_STARS)

# ---- (c) Alohomora on a chest. From map load (after the arrival scene): teleport next to bronzechest3 in the
# courtyard, aim (the Target's pitch is lowered with Down while aiming: HPBase.Target.setTarget, aForward < -64),
# cast: the chest opens at 344 and spills 6 beans at 491. Harry is teleported away at 400, because the ORIGINAL
# CRASHES when he picks up a spilled bean (access violation in Core.dll+0x50370, see the spec's open items).
S["tut3_chest"] = dict(
    desc="Alohomora on bronzechest3: teleport (-4747,-4302) yaw 9592, aim 260 (+Down 262-285), release 300, cast 305, "
         "chest 'turnover' 344, 6 beans spawned 491 and bouncing; Harry teleported away at 400 (no pickup).",
    map="Lev_Tut3", tracefrom=190, exitafter=800, traceclasses="Harry,Projectile,bronzechest,Jellybean",
    lines=["f200 teleport -4747 -4302 460 9592 200 60", "f260 press LeftMouse", "f262 press Down", "f285 release Down",
           "f300 release LeftMouse", "f400 teleport -4950 -4500 460 9592 200 60"])

# ---- Lev_Tut3b: arrival (release 178), Hedwig's letter (CutScene0 225, popup 499..1218), Peeves (encounter 1404).
# Four Flipendo hits; the Target's pitch is raised with mouse Y while aiming (SmoothMouseY > 256).
R_PEEVES = ["f190 press Up", "f600 release Up", "f1225 press Up", "f1500 release Up",
            "f1936 press Right", "f1956 release Right", "f1960 press LeftMouse", "f1990 release LeftMouse",
            "f2290 press Left", "f2309 release Left", "f2310 press LeftMouse", "f2312 mousehold 0 10",
            "f2330 mousehold 0 0", "f2340 release LeftMouse",
            "f2860 press Up", "f3020 release Up", "f3020 press Left", "f3023 release Left", "f3025 press LeftMouse",
            "f3027 mousehold 0 10", "f3033 mousehold 0 0", "f3050 release LeftMouse",
            "f3330 press Right", "f3340 release Right", "f3342 press LeftMouse", "f3344 mousehold 0 10",
            "f3349 mousehold 0 0", "f3370 release LeftMouse"]
S["tut3b_peeves"] = dict(
    desc="Lev_Tut3b from map load: arrival CutScene1 (release 178), Hedwig CutScene0 (225) and the letter popup "
         "(499..1218), Peeves encounter at 1404 (doors close, BossState camera), Flipendo hits at 2013, 2366, 3093, "
         "3407 (hitCount 4 -> 0), 'dieing' 3463, CutScene3 3493..3748.",
    map="Lev_Tut3b", tracefrom=1, exitafter=3800, traceclasses="Pawn,Projectile,Mover", lines=list(R_PEEVES))

# ---- Lev_Tut3b: Malfoy's wizard-cracker duel (lead's extra beat), from map load because Harry dies after about three
# cracker hits plus the Peeves damage when played after tut3b_peeves. Teleport to the duel (CutScene50, fight 1850);
# dodge with Down, pick a cracker up with Up, throw it with a click timed to Harry's facing (inputs found with
# _explore\_tools\malfoy.py). Hits 2129 / 2440 / 2689 -> CutScene52 (CSDracoLOSE 2831, MALFOY_011, release 3447,
# over 3659); teleport into CutScene8 (touch, Exitlevelcut) at 3700 -> level change to Lev2_HogFront at 3785.
R_MALFOY = [
    "f200 teleport -450 -1384 -98 16384 200 60",
    "f1960 press Down",
    "f2000 release Down",
    "f2030 press Up",
    "f2077 release Up",
    "f2078 press LeftMouse",
    "f2081 release LeftMouse",
    "f2249 press Down",
    "f2289 release Down",
    "f2321 press Up",
    "f2365 release Up",
    "f2391 press LeftMouse",
    "f2394 release LeftMouse",
    "f2515 press Down",
    "f2555 release Down",
    "f2596 press Up",
    "f2619 release Up",
    "f2640 press LeftMouse",
    "f2643 release LeftMouse",
    "f2668 press Down",
    "f2708 release Down",
]
R_MALFOY.append("f3700 teleport -449 -667 -227 16384 200 60")
S["tut3b_malfoy"] = dict(
    desc="Lev_Tut3b from map load: teleport to the duel (200), CutScene50, fight 1850, three cracker hits on "
         "BossRailMove0 (2129/2440/2689) -> CutScene52 CSDracoLOSE (2831..3659, Harry released 3447); teleport into "
         "CutScene8 at 3700 -> level change to Lev2_HogFront 3785, its opening CutScene0 until 4090.",
    map="Lev_Tut3b", tracefrom=190, exitafter=4090, traceclasses="Pawn,Projectile,Mover", lines=list(R_MALFOY))


def write(names=None):
    os.makedirs(M41, exist_ok=True)
    for name, s in S.items():
        if names and name not in names:
            continue
        with open(os.path.join(M41, name + ".input.txt"), "w", encoding="utf-8", newline="\n") as f:
            f.write(f"# {name}: {s['desc']}\n")
            f.write(f"# tracefrom={s['tracefrom']}\n# exitafter={s['exitafter']}\n")
            for k in ("eventsfrom", "map", "traceclasses"):
                if k in s:
                    f.write(f"# {k}={s[k]}\n")
            for l in travel_lines() + s["lines"]:
                f.write(l + "\n")
        print(name, len(s["lines"]), "lines")


if __name__ == "__main__":
    write(sys.argv[1:] or None)
