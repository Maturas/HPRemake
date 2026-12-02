# Writes the M4.5 golden-trace input scripts (Chapter 5 + ending: Lev5_fluffy, Lev5_Snare, Lev5_Chess, Lev5_Final,
# Snapes_Office) to work\ref\hp1\traces\m4_5\<name>.input.txt (LOCAL RESEARCH TOOL). Header keys read by
# m3_common.command: tracefrom, exitafter, eventsfrom, map, traceclasses. Maps loaded directly with Lev4_Sneak2's
# hand-over values set at tick 1 (m4_3_common.TRAVEL5, from m4_4\s2_exit). Beats are short and isolated from a fresh
# load (Fluffy's heads draw FRand every 0.25 s, the potion shuffle draws Rand per swap). Every scripted tick was found
# with exploration runs (m4_3_explore.py m4_5 <name>, work\ref\hp1\traces\m4_5\_explore) and is documented in
# docs\specs\hp1-ch5-traces.md.
# Usage: python -I tools\reflauncher\scripts\m4_5_scripts.py [name ...]
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from m4_3_common import DIRS, TRAVEL5, travel_lines

S = {}


def tp(f, x, y, z, yaw):
    return f"f{f} teleport {x} {y} {z} {yaw} 200 60"


def hold(a, b, key):
    return [f"f{a} press {key}", f"f{b} release {key}"]


# ---- Lev5_fluffy ---------------------------------------------------------------------------------------------------
FL = dict(map="Lev5_fluffy", eventsfrom=1)
S["f_arrival"] = dict(FL, tracefrom=1, exitafter=5800, traceclasses="Pawn,Mover", lines=[],
    desc="Lev5_fluffy from map load.")
FH = "fluffy,fluffyHead,HarryL502,Flute,BlockPlayer"
REL = 8201                          # Harry released after CutScene2 (meet), flute spawned
HEAD = {"L": (1030, 2025, 14, 32768), "M": (1030, 2103, 14, 32768), "R": (1030, 2181, 14, 32768)}
MEET = [tp(5760, 1700, 2109, 60, 32768)]   # into CutScene2 (touch r150): Fluffy behind the doors, release 8201
S["f_meet"] = dict(FL, tracefrom=5700, exitafter=8300, traceclasses="Pawn,fluffyHead,Flute", lines=MEET, desc="meet")
S["f_idle"] = dict(FL, tracefrom=8150, exitafter=9150, traceclasses=FH, lines=MEET + [], desc="idle")
S["f_attack"] = dict(FL, tracefrom=8150, exitafter=9300, traceclasses=FH, lines=MEET + [tp(8210, *HEAD["M"])], desc="attack")
S["f_flute_head"] = dict(FL, tracefrom=8150, exitafter=9500, traceclasses=FH,
    lines=MEET + [tp(8210, *HEAD["R"])] + hold(8230, 8600, "LeftMouse"), desc="flute R")
S["f_flute_miss"] = dict(FL, tracefrom=8150, exitafter=8600, traceclasses=FH,
    lines=MEET + [tp(8210, 1150, 2103, 14, 32768)] + hold(8230, 8400, "LeftMouse"), desc="miss")
S["f_all_asleep"] = dict(FL, tracefrom=8150, exitafter=12200, traceclasses=FH + ",Pawn",
    lines=MEET + [tp(8210, *HEAD["M"])] + ["f8230 press LeftMouse", "f8694 release LeftMouse", "f8695 press LeftMouse",
                         "f9300 release LeftMouse", tp(9301, *HEAD["L"]), "f9320 press LeftMouse",
                         "f9568 release LeftMouse", tp(9568, *HEAD["L"]), "f9585 press LeftMouse",
                         "f9870 release LeftMouse", tp(9871, *HEAD["R"]), "f9890 press LeftMouse", "f10200 release LeftMouse"],
    desc="all asleep")
S["f_jump"] = dict(FL, tracefrom=8150, exitafter=8600, traceclasses="HarryL502",
    lines=MEET + hold(8220, 8225, "Ctrl") + [tp(8300, 2400, 2100, 60, 0)] + hold(8350, 8355, "Ctrl"), desc="jump")


# ---- Lev5_Snare ----------------------------------------------------------------------------------------------------
SN = dict(map="Lev5_Snare", eventsfrom=1)
SC = "Harry,DevilsSnareNew,DevilsSnareHead,SausageRollKidOnAStick,DevilKidHead,HERMIONE,RON"
S["s_arrival"] = dict(SN, tracefrom=1, exitafter=1300, traceclasses="Pawn,DevilsSnareHead,DevilKidHead,Mover", lines=[],
    desc="Lev5_Snare from map load.")
REL_S = 1273                        # Harry released in the pit at (192,561,-448), yaw 48372


def casts(start, n, period=90, aim=30):
    out = []
    for k in range(n):
        out += [f"f{start + k * period} press LeftMouse", f"f{start + k * period + aim} release LeftMouse"]
    return out


PIT = (192, 561, -440)
KID0 = 44420                        # yaw from the pit spot toward SausageRollKidOnAStick0
# The pit camera keeps Harry facing about -Y and the Target trace picks whatever lies on that line (growing snare
# heads first); only the first two casts from the release spot reach the kids' heads (DevilKidHead0, then 1). The
# other four hits per kid are launcher calls of SausageRollKidOnAStick.HandleIncendioSpell (what the head's
# Incendio forwards to; decision, documented in the spec).
S["s_sausage"] = dict(SN, tracefrom=1250, exitafter=2900, traceclasses=SC + ",Projectile",
    lines=[tp(1280, *PIT, KID0), "f1300 press LeftMouse", "f1330 release LeftMouse", "f1390 press LeftMouse",
           "f1420 release LeftMouse"]
          + sum(([f"f{1500 + 90 * k} call SausageRollKidOnAStick0 HandleIncendioSpell",
                  f"f{1545 + 90 * k} call SausageRollKidOnAStick1 HandleIncendioSpell"] for k in range(4)), []),
    desc="sausage")
S["s_idle"] = dict(SN, tracefrom=1250, exitafter=2500, traceclasses=SC, lines=[], desc="idle")
S["s_incendio_snare"] = dict(SN, tracefrom=1250, exitafter=1700, traceclasses=SC + ",Projectile",
    lines=[tp(1280, *PIT, KID0)] + [f"f{1300 + 90 * k} press LeftMouse" for k in range(4)]
          + [f"f{1330 + 90 * k} release LeftMouse" for k in range(4)], desc="incendio snare")

# ---- Lev5_Chess ----------------------------------------------------------------------------------------------------
CH = dict(map="Lev5_Chess", eventsfrom=1)
CC = "Harry,ChessPiece,ChessBoard,ChessSelectFlaredSquare,ChessTrail"
S["c_arrival"] = dict(CH, tracefrom=1, exitafter=850, traceclasses="Pawn,ChessPiece", lines=[], desc="arrival")
S["c_board"] = dict(CH, tracefrom=800, exitafter=3500, traceclasses=CC + ",Pawn",
    lines=[tp(850, 1, 4110, -320, 49152)] + hold(2380, 2440, "Up"), desc="board")
BOARD = [tp(850, 1, 4110, -320, 49152)] + hold(2380, 2440, "Up")   # CutScene1 (released 2364), walk onto the board
S["c_move"] = dict(CH, tracefrom=3400, exitafter=3900, traceclasses=CC,
    lines=BOARD + ["f3460 mousehold 10 0", "f3815 mousehold 0 0"] + hold(3830, 3836, "Up"), desc="move")
S["c_win"] = dict(CH, tracefrom=3400, exitafter=5900, traceclasses=CC + ",Pawn",
    lines=BOARD + ["f3460 mousehold 10 0", "f3518 mousehold 0 0"] + hold(3530, 3536, "Up")
          + ["f4560 mousehold -10 0", "f4620 mousehold 0 0"] + hold(4630, 4636, "Up")
          + ["f4950 mousehold 10 0", "f4979 mousehold 0 0"] + hold(4990, 4996, "Up"), desc="win")
S["c_death"] = dict(CH, tracefrom=3400, exitafter=4600, traceclasses=CC + ",Pawn",
    lines=BOARD + hold(3470, 3476, "Up") + hold(4350, 4356, "Up"), desc="death")

# ---- Lev5_Final ----------------------------------------------------------------------------------------------------
FI = dict(map="Lev5_Final", eventsfrom=1)
PC = "Harry,DummyPotionBottle,MagicPotionBottle,PotionPuzzleControler,Projectile"
S["p_arrival"] = dict(FI, tracefrom=1, exitafter=200, traceclasses="Pawn,Mover", lines=[], desc="arrival")
S["p_start"] = dict(FI, tracefrom=150, exitafter=1800, traceclasses=PC + ",Pawn",
    lines=[tp(200, -1026, 2000, 0, 49152)], desc="start")
POTION = [tp(200, -1026, 2000, 0, 49152)]   # into CutScene3 (r450): its script walks Harry into Trigger6 -> shuffle 1


def bottle(f, x, y=1816):
    """Teleport in front of a bottle (x, y) and Flipendo it (aim 30 ticks): the back row (y ~1816) from the north
    facing -Y, the front row (y ~1772) from the south facing +Y (from the north a back-row bottle can take the hit)."""
    if y > 1795:
        return [tp(f, x, y + 90, -15, 49152), f"f{f + 20} press LeftMouse", f"f{f + 50} release LeftMouse"]
    return [tp(f, x, y - 90, -15, 16384), f"f{f + 20} press LeftMouse", f"f{f + 50} release LeftMouse"]


# Owner (2026-11-12): mini-games low priority - one win beat only (no level / lose variants).
WINLINES = POTION + bottle(1740, -1093) + bottle(2780, -951, 1772) + bottle(3880, -949, 1772) + bottle(5040, -972, 1817) + bottle(6200, -1069, 1770)
S["p_win"] = dict(FI, tracefrom=6150, exitafter=7400, traceclasses=PC + ",Pawn", lines=WINLINES, desc="win")
QC = "Harry,BossQuirrelFlip,BossQuirrel,GridMover,Projectile,Mirror,Column,Hub5Gargoyle"
S["q_meet"] = dict(FI, tracefrom=150, exitafter=2250, traceclasses=QC + ",Pawn",
    lines=[tp(200, -1549, 953, 80, 49152), tp(900, -1538, -300, -180, 49152)], desc="meet")
MEETQ = [tp(200, -1549, 953, 80, 49152), tp(900, -1538, -300, -180, 49152)]   # CutScene11, CutScene12 (release 2171)
S["q_flip"] = dict(FI, tracefrom=2150, exitafter=3000, traceclasses=QC,
    lines=MEETQ + [tp(2180, -1200, -460, -208, 49152), "f2200 press LeftMouse", "f2230 release LeftMouse"], desc="flip")
S["q_phase1"] = dict(FI, tracefrom=150, exitafter=1580, traceclasses=QC + ",Pawn",
    lines=[tp(200, -939, -2564, 60, 49152)], desc="phase1")
FIGHT = [tp(200, -939, -2564, 60, 49152)]   # into Trigger0 (BensCoolCutscene) -> CutScene1 -> FinalQuirrelTrig, release 675
S["q_win"] = dict(FI, tracefrom=600, exitafter=9450, traceclasses=QC + ",Pawn",
    lines=FIGHT + ["f700 exec set BossQuirrel Health 10", "f720 call BossQuirrel0 HandleHitByColumn"], desc="win")

# Chapter 5 leftovers (M4.8 trace round). Fight from FIGHT (release 675); Quirrell circles the mirror (768,-3264) at
# ~210 uu, the columns stand at ~430 uu, the gargoyles at ~440 uu. Harry is put behind the object so Quirrell's
# straight spells meet it on their way to him.
# Mirror: Harry south of the mirror (Quirrell north of it); `call Mirror0 TakeSpellEffect` = what Harry's own spell
# hit does (spell = the player: not a Voldemort spell -> turn to face the boss), repeated every 2 s (ignored while
# rotating); Quirrell's spells that meet the mirror are reflected (Instigator None) and can hit him.
S["q_mirror"] = dict(FI, tracefrom=600, exitafter=3000, traceclasses=QC + ",Pawn",
    lines=FIGHT + [tp(700, 768, -3560, 44, 16384)] + [f"f{720 + 120 * k} call Mirror0 TakeSpellEffect" for k in range(19)],
    desc="mirror")
# Column: Harry outside Hub5Column4 (radially); Quirrell's spell wobbles it (Stationary.TakeSpellEffect), then
# `call Hub5Column4 TakeSpellEffect` every 30 ticks = Harry's spell on the wobbling column -> isFalling (ignored in
# the other states).
S["q_column"] = dict(FI, tracefrom=600, exitafter=3000, traceclasses=QC + ",ColumnShard,Pawn",
    lines=FIGHT + [tp(700, 1068, -2744, 44, 43691)] + [f"f{720 + 30 * k} callstate Hub5Column4 TakeSpellEffect" for k in range(76)],
    desc="column")
# Gargoyle: Harry outside Hub5Gargoyle4; Quirrell's spells break it (CurrentLife 1..3, mesh swaps, destroyed).
S["q_gargoyle"] = dict(FI, tracefrom=600, exitafter=3000, traceclasses=QC + ",Pawn",
    lines=FIGHT + [tp(700, 1331, -2939, 44, 38229)], desc="gargoyle")
# Phase two: Health 50, one HandleHitByColumn -> 40 -> StartBattlePhaseTwo (mid-game event, columns disintegrate).
S["q_phase2"] = dict(FI, tracefrom=600, exitafter=3200, traceclasses=QC + ",ColumnShard,Pawn",
    lines=FIGHT + ["f700 exec set BossQuirrel Health 50", "f720 call BossQuirrel0 HandleHitByColumn"], desc="phase2")
S["x_warp2"] = dict(FI, tracefrom=150, exitafter=2000, traceclasses="Harry",
    lines=[tp(200, 6000, 2980, 60, 0)] + hold(210, 500, "Up") + [tp(600, 6500, 2980, 60, 32768)] + hold(610, 900, "Up")
          + [tp(1000, 4861, 3300, 60, 16384)] + hold(1010, 1300, "Up") + [tp(1400, 4864, 1600, 60, 49152)]
          + hold(1410, 1700, "Up"), desc="warp probe")
# Warp zone pass-through: teleport into the WarpZoneInfo2 room copy at (4864,1600) facing -Y, walk (Up): Harry
# crosses the portal at 1485 and comes out in WarpZoneInfo0's zone (found with x_warp2).
S["w_warp"] = dict(FI, tracefrom=1390, exitafter=1600, traceclasses="Harry,CamTarget,BaseCam,WarpZoneInfo",
    lines=[tp(1400, 4864, 1600, 60, 49152)] + hold(1410, 1590, "Up"), desc="warp")
S["x_warp"] = dict(FI, tracefrom=1, exitafter=30, traceclasses="ZoneInfo,Pawn", lines=[], desc="warp zone locations")

# ---- Snapes_Office -------------------------------------------------------------------------------------------------
SO = dict(map="Snapes_Office", eventsfrom=1)
S["o_scene"] = dict(SO, tracefrom=1, exitafter=3300, traceclasses="Pawn", lines=[], desc="scene")
S["o_end"] = dict(SO, tracefrom=3150, exitafter=4000, traceclasses="Harry", lines=["f3600 tap Escape"],
    desc="end")

def write(names=None, d=None):
    d = d or DIRS["m4_5"]
    os.makedirs(d, exist_ok=True)
    for name, s in S.items():
        if names and name not in names:
            continue
        lines = sorted(s["lines"], key=lambda l: int(l.split()[0][1:]))
        with open(os.path.join(d, name + ".input.txt"), "w", encoding="utf-8", newline="\n") as f:
            f.write(f"# {name}: {s['desc']}\n")
            f.write(f"# tracefrom={s['tracefrom']}\n# exitafter={s['exitafter']}\n")
            for k in ("eventsfrom", "map", "traceclasses"):
                if k in s:
                    f.write(f"# {k}={s[k]}\n")
            for l in travel_lines(s.get("travel", TRAVEL5), extra=s.get("travel_extra", ())) + lines:
                f.write(l + "\n")
        print(name, len(lines), "lines")


if __name__ == "__main__":
    write(sys.argv[1:] or None)
