# Writes the M3 golden-trace input scripts to work\ref\hp1\traces\m3\<name>.input.txt (LOCAL RESEARCH TOOL).
# Header keys read by m3_common.command: tracefrom, exitafter, map (default Lev_Tut1), traceclasses (default Pawn,Mover).
# Every scripted tick below was found with exploration runs (work\ref\hp1\traces\m3\_explore) and is documented in
# docs\specs\hp1-tut1-traces.md. Usage: python -I tools\reflauncher\scripts\m3_scripts.py
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_gesture as G
from m3_common import M3

S = {}

# ---- (a) intro: map load -> Dumbledore's cutscene -> control hand-over (3461) -> camera leaves CutState (3523)
S["intro"] = dict(desc="Map load to hand-over, no input: Dumbledore's intro cutscene (CutScene4), students spawned by "
                       "the MOMDis dispatchers, music, subtitles; Harry PlayerWalking at 3461, camera Standardstate at "
                       "3523, 3 s idle.",
                  tracefrom=1, exitafter=3720, lines=[])

# ---- (b) to and through Quirrell's class. The route needs the Malfoy cutscene (CutScene1: opens the DADA door
# DADA1 through its Cast2Script[25] TRIGGER) and Hermione's (CutScene58) before CutScene59 (Quirrell) can be touched.
ROUTE = [
    "f3540 teleport 2800 -5796 960 32768 200 60",   # corridor east of the Malfoy corner, facing west (-X)
    "f3600 press Up", "f3700 release Up",            # CutScene1 (Malfoy) captures Harry at 3643, releases ~5300
    "f5310 press Up", "f5440 release Up",            # west along y=-6188 into CutScene58 (Hermione) at 5421
    "f6066 press Left", "f6084 release Left",        # released at 6056 facing Hermione (yaw -25767): 18 ticks x 383
    "f6086 press Up", "f6200 release Up",            # -> yaw -32661, west through the open door into CutScene59 (6170)
]
S["class"] = dict(desc="Teleport to the corridor east of the Malfoy corner (3540), run west: Malfoy cutscene "
                       "(CutScene1, 3642..~5300, opens the DADA door), Hermione (CutScene58, 5421..6056), turn left 18 "
                       "ticks, run west into Quirrell's class (CutScene59 6170..7020: QUIRRELL_001), the lesson starts "
                       "(SpellLearnTrigger0 Template 7021, Quirrell's intro lines, Draw at 7715).",
                  tracefrom=3530, exitafter=7740, lines=list(ROUTE))

# ---- (c) the Flipendo lesson, one draw at LessonLevel 0 with four qualities
DRAW = 7715            # SpellLearnTrigger0 enters state Draw (wand at the template's first point)
PRESS = 7730           # LeftMouse (AltFire = Button bAltFire) pressed: bStartedDrawing, first point stored
TICKS = 240            # ticks to draw the whole template (4 s of the 12 s DrawTime)


def draw(press, frac=1.0, offset=(0.0, 0.0), wobble=0.0, ticks=TICKS):
    """Press LeftMouse at `press`, move the wand along the first `frac` of the template from press+1, release."""
    tpl = G.flip_template()
    n = max(2, int(round(ticks * frac)))
    path = G.resample(tpl, n, frac=frac, offset=offset, wobble=wobble)
    return [f"f{press} press LeftMouse"] + G.script_lines(press + 1, path) + [f"f{press + n + 2} release LeftMouse"]


def lesson(frac, offset=(0.0, 0.0), wobble=0.0, ticks=TICKS):
    return list(ROUTE) + draw(PRESS, frac, offset, wobble, ticks)


S["lesson_fail"] = dict(desc="Draw only the first 30% of the Flipendo pattern exactly, release: score 0.379 < "
                             "PassMark[0] 0.5 -> spell_trace_incorrect, LessonJudgeVBad line, Template again, Draw "
                             "again at 8629.",
                        tracefrom=7700, exitafter=8700, lines=lesson(0.30))
S["lesson_pass"] = dict(desc="Draw the first 65% exactly: 0.5 <= score 0.642 <= fVGoodThreshold 0.8 -> Spells1 "
                             "incantation, LessonJudgeSuccess line, +5 house points (iNumHousePoints[0]), "
                             "LessonLevel 1, Template at 8670.",
                        tracefrom=7700, exitafter=8720, lines=lesson(0.65))
S["lesson_vgood"] = dict(desc="Draw the first 90% exactly: 0.8 < score 0.904 < 1 -> LessonJudgeVGood line, +5 "
                              "points, Template at 8874.",
                         tracefrom=7700, exitafter=8920, lines=lesson(0.90))
S["lesson_full"] = dict(desc="Draw the whole pattern exactly: score 1.0 -> LessonFullMarks line, +5 points, "
                             "Template at 8923.",
                        tracefrom=7700, exitafter=8960, lines=lesson(1.0))
# whole lesson: four full-marks draws (Draw entered at 7715, 9217, 10706, 12186; press 15 ticks later), final score
# popup, SpellLearnTrigger destroyed -> Event CUTFLIPBEGIN -> CutScene60 (QUIRRELL_014) -> CHANGELEVEL Lev_tut1b
# (level swap at 14649). Events from 7700, per-tick trace (Pawn only) from the last draw.
PRESSES = [7730, 9232, 10721, 12201]
S["lesson_complete"] = dict(desc="All four lesson levels drawn exactly (presses 7730/9232/10721/12201): 5+10+15+20 "
                                 "house points, SpellLessonFinalScore, CutScene60, CHANGELEVEL to Lev_tut1b at 14649, "
                                 "~250 ticks of Lev_Tut1b's opening.",
                            tracefrom=12180, eventsfrom=7700, exitafter=14900, traceclasses="Pawn",
                            lines=list(ROUTE) + sum((draw(p) for p in PRESSES), []))

# ---- (d) casting. In Lev_Tut1 every Knight is placed with bProjTarget=False, so HPBase.Target.setTarget reports
# "no targetKnight0" and Harry casts the dud spell (spellnone); the real Flipendo targets of the slice are in
# Lev_Tut1b (the barrel of the tutorial and the bean vases).
S["knight"] = dict(desc="Lev_Tut1, after the hand-over: teleport (-560,-1238) facing +X at Knight0 (224 units), hold "
                        "LeftMouse (AltFire) 40 ticks, release: Target spawned, no lock (bProjTarget False), "
                        "spellnone cast at 3645 (spell_dud), destroyed at 3662.",
                   tracefrom=3530, exitafter=3720, traceclasses="Pawn,Projectile,Knight",
                   lines=["f3540 teleport -560 -1238 -290 0 200 60", "f3600 press LeftMouse",
                          "f3640 release LeftMouse"])
S["tut1b_barrel"] = dict(desc="Lev_Tut1b from map load: Quirrell's intro cutscene (QUIRRELL_015, Quirrel_barrel), "
                              "hand-over at 718; turn left 33 ticks to face flipbarrel1, aim 30 ticks (Target locks "
                              "flipbarrel1, curSpell spellFlip), cast at 805, hit at 821 (barrel rolls), lands 978.",
                         map="Lev_Tut1b", tracefrom=1, exitafter=1000, traceclasses="Pawn,Projectile,flipbarrel",
                         lines=["f730 press Left", "f763 release Left", "f770 press LeftMouse",
                                "f800 release LeftMouse"])
S["tut1b_vase"] = dict(desc="Lev_Tut1b: teleport (-3140,-7560) yaw 29200 at FlipendoVaseMing3 (on a table), cast: "
                            "vase breaks at 1246 -> GreenJellyBean + shards; turn left 15 ticks, walk onto the bean: "
                            "numBeans 1.",
                       map="Lev_Tut1b", tracefrom=1090, exitafter=1520,
                       traceclasses="Pawn,Projectile,FlipendoVaseBronze,FlipendoVaseBronzeBroken,"
                                    "FlipendoVaseBronzeShard,Jellybean",
                       lines=["f1100 teleport -3140 -7560 820 29200 200 60", "f1200 press LeftMouse",
                              "f1230 release LeftMouse", "f1400 press Left", "f1415 release Left", "f1420 press Up",
                              "f1460 release Up"])

# ---- (e) pickups: the row of five beans in the climbing room (x=3135, y=-4642..-5233, z=464), two mounts, frog
S["beans"] = dict(desc="Lev_Tut1: teleport (3135,-4540) facing -Y, run 700 ticks: 5 beans (numBeans 1..5, "
                       "pickup11), ghost/armour SpecialEvents via Trigger9/11, two ledge mounts, ChocolateFrog3 "
                       "picked up at 4215 (pickup_frog).",
                  tracefrom=3530, exitafter=4320, traceclasses="Pawn,Jellybean,ChocolateFrog",
                  lines=["f3540 teleport 3135 -4540 520 -16384 200 60", "f3600 press Up", "f4300 release Up"])


def write(names=None):
    os.makedirs(M3, exist_ok=True)
    for name, s in S.items():
        if names and name not in names:
            continue
        with open(os.path.join(M3, name + ".input.txt"), "w", encoding="utf-8", newline="\n") as f:
            f.write(f"# {name}: {s['desc']}\n")
            f.write(f"# tracefrom={s['tracefrom']}\n# exitafter={s['exitafter']}\n")
            for k in ("eventsfrom", "map", "traceclasses"):
                if k in s:
                    f.write(f"# {k}={s[k]}\n")
            for l in s["lines"]:
                f.write(l + "\n")
        print(name, len(s["lines"]), "lines")


if __name__ == "__main__":
    write(sys.argv[1:] or None)
