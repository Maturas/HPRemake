# Writes the M4.8 (broom levels: Lev_Tut2, Lev2_RemChase, Lev5_FlyKeys) and M4.10 (Quidditch: Lev2_Quid1, one league
# map) golden-trace input scripts to work\ref\hp1\traces\m4_8\ / m4_10\<name>.input.txt (LOCAL RESEARCH TOOL). Header
# keys read by m3_common.command: tracefrom, exitafter, eventsfrom, map, traceclasses. Maps loaded directly with the
# travel values of the map before them set at tick 1. Every scripted tick was found with exploration runs
# (m4_3_explore.py m4_8|m4_10 <name>) and is documented in docs\specs\hp1-broom-traces.md.
# Owner (2026-11-12): minigames low priority - a few short beats each, no variants.
# Usage: python -I tools\reflauncher\scripts\m4_8_scripts.py [name ...]
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from m4_3_common import DIRS, TRAVEL3, TRAVEL4, TRAVEL5, travel_lines
import m4_2_common as C42

S8, S10 = {}, {}
import m4_1_common as C41
TRAVEL_TUT2 = list(C41.TRAVEL)       # Lev_Tut1b's hand-over (m4_1 TRAVEL)
TRAVEL_CH2 = list(C42.TRAVEL)        # Chapter 2 maps (m4_2 TRAVEL)


def hold(a, b, key):
    return [f"f{a} press {key}", f"f{b} release {key}"]


def tp(f, x, y, z, yaw):
    return f"f{f} teleport {x} {y} {z} {yaw}"


BROOM = "BroomHarry,GameReferee,BroomHooch,QuidditchPawn,QuidPlayer,InterpolationManager,BroomHoop"

def hub(m):
    """Hub flow: a directly loaded map has HPConsole.bInHubFlow False, so the referees (GameReferee.PlayMode PM_Auto)
    run in replay / league mode (no exit travel). Set the console flag at tick 1 and reload the map at tick 2 (the
    console survives the level change; the SET of the travel values also set the class defaults the new Harry gets)."""
    return ["f1 exec set HPConsole bInHubFlow True", f"f2 exec open {m}"]


# ---- Lev_Tut2 (flying lesson) ---------------------------------------------------------------------------------------
# Hub flow (hub()): Lev_Tut2 is loaded again at tick 2; the intro cut scene hands over at 1667 (BroomHarry
# PlayerWalking), referee GameTrial 1668.
T2 = dict(map="Lev_Tut2", travel=TRAVEL_TUT2)
TRIAL = 1668
NOHOOP = BROOM.replace(",BroomHoop", "")
S8["tut2_fly"] = dict(T2, tracefrom=1660, exitafter=2870, traceclasses=NOHOOP,
    lines=hub("Lev_Tut2") + hold(1848, 1968, "Left") + hold(1968, 2088, "Up") + hold(2088, 2208, "Down")
          + hold(2208, 2388, "Right") + hold(2208, 2388, "Up") + hold(2388, 2508, "Z") + hold(2508, 2688, "A"),
    desc="20 s keyboard flight from the trial start: 3 s straight, Left 2, Up 2, Down 2, Right+Up 3, brake Z 2, "
         "boost A 3, nothing 3")
S8["tut2_wall"] = dict(T2, tracefrom=1660, exitafter=2050, traceclasses=NOHOOP,
    lines=hub("Lev_Tut2") + hold(1670, 1830, "A"),
    desc="boost (A) straight from the trial start into the courtyard wall, then nothing for 3 s")


def tut2_hoops():
    """Path-1 hoops (PathNumber 1, Stage 1..5, HoopNumber order) with their Locations, read from the exploration run
    x_tut2 (watch BroomHoop:PathNumber,Stage,HoopNumber init rows + present rows)."""
    import csv, collections
    ev = os.path.join(DIRS["m4_8"], "_explore", "x_tut2_events.csv")
    if not os.path.exists(ev):
        return []
    h = collections.defaultdict(dict)
    for r in csv.reader(open(ev, encoding="utf-8")):
        if len(r) >= 7 and r[3].startswith("BroomHoop"):
            if r[2] == "present":
                h[r[3]]["loc"] = [float(x) for x in r[6].split(",")]
            elif r[2] == "init" and r[5] in ("PathNumber", "Stage", "HoopNumber"):
                h[r[3]][r[5]] = int(r[6])
    return [d["loc"] for _, _, _, d in sorted(((d["PathNumber"], d["Stage"], d["HoopNumber"], d) for d in h.values()
                                               if d.get("PathNumber") == 1), key=lambda t: t[:3])]


def hoop_teleports(start, period=45, back=120):
    """Teleport 120 uu in front of each path-1 hoop in order (facing along the line from the previous hoop, at the
    hoop height); Harry's own flight carries him through the hoop (Touch -> OnTouchEvent). Launcher shortcut for the
    flying between hoops (documented in the spec)."""
    import math
    out, prev = [], (-2128.5, 79.8)                      # BroomHarry at the trial start
    for k, (x, y, z) in enumerate(tut2_hoops()):
        dx, dy = x - prev[0], y - prev[1]
        n = math.hypot(dx, dy) or 1.0
        yaw = int(round(math.atan2(dy, dx) * 32768 / math.pi)) & 0xffff
        out.append(tp(start + k * period, round(x - back * dx / n, 1), round(y - back * dy / n, 1), round(z, 1), yaw))
        prev = (x, y)
    return out


S8["tut2_lesson"] = dict(T2, tracefrom=1660, exitafter=8000, traceclasses="BroomHarry,GameReferee,BroomHooch",
    lines=hub("Lev_Tut2") + hoop_teleports(1680),
    desc="the lesson through all 82 path-1 hoops (teleport in front of each) to Perfect and the exit to Lev_Tut3")


# ---- Lev2_RemChase (Remembrall chase) -------------------------------------------------------------------------------
# Hub flow; GameIntro2 + Draco Fly 549, GamePlay 645, BroomHarry PlayerWalking 646 (x_rem).
RC = dict(map="Lev2_RemChase", travel=TRAVEL_CH2)
RCC = "BroomHarry,GameReferee,BroomDraco,QuidditchPawn,InterpolationManager,ThrownRemembrall"
S8["remchase_intro_chase"] = dict(RC, tracefrom=3, exitafter=2450, traceclasses=RCC,
    lines=hub("Lev2_RemChase") + hold(660, 1200, "A") + hold(1300, 1360, "Left") + hold(1500, 1560, "Right"),
    desc="intro, then 30 s chase: boost 9 s, short Left / Right")
# Bumps: launcher calls of BroomDraco.Touch (Other = the player = BroomHarry; what Harry's own collision delivers),
# 120 ticks apart (bHit clears on Draco's AnimEnd); after BumpsToWin-1 the referee is in GameBump, then the action
# key (Ctrl = Jump alias -> bBroomAction) -> OnActionKeyPressed -> Draco.OnBroomBump -> SpinOut -> GameWon.
S8["remchase_win"] = dict(RC, tracefrom=640, exitafter=4500, traceclasses=RCC,
    lines=hub("Lev2_RemChase") + [f"f{700 + 120 * k} call BroomDraco0 Touch" for k in range(5)]
          + ["f1400 tap Ctrl", "f1700 tap Ctrl"],
    desc="bump Draco (Touch calls), action key in GameBump, win cut scene, exit to Lev2_HogFront_3")


# ---- Lev5_FlyKeys (catch the flying key) ----------------------------------------------------------------------------
# Hub flow; Harry released 795, FlyingKeyReferee GamePlay 796 (x_keys). The key flies at ~550 uu/s, faster than Harry
# (400): shortcut at 1400 = `exec set FlyingKeyReferee fProgressPercent 99.9` + teleport just behind the key at its
# x_keys location of that tick, facing its yaw -> progress 100 -> GameCatch (catch bar), action key in the window.
FK = dict(map="Lev5_FlyKeys", travel=TRAVEL5)
FKC = "BroomHarry,GameReferee,FlyingKey,AngryKey,baseQHudGame,InterpolationManager"
KEYCATCH = ["f1470 tap Ctrl"]          # catch bar (iCatchPos 48) below 48 at 1467-1475 in the exploration
S8["flykeys_catch"] = dict(FK, tracefrom=3, exitafter=4500, traceclasses=FKC,
    lines=hub("Lev5_FlyKeys") + hold(800, 1390, "A")
          + ["f1400 exec set FlyingKeyReferee fProgressPercent 99.9", tp(1400, 2260.0, -1276.0, 388.6, 43845)]
          + KEYCATCH,
    desc="intro, chase (boost), progress shortcut + teleport behind the key, catch bar, action key, win -> Lev5_Chess")


def behind(st, explore, cls, tick, back=30):
    """Teleport line at `tick` putting Harry `back` uu behind the first `cls` actor of an exploration trace (its
    Location at that tick, minus its velocity direction), facing its flight direction. Valid while the pawn's path
    does not depend on Harry (checked in the recorded beat: same Location as the exploration at that tick)."""
    import csv, math
    p = os.path.join(DIRS[st], "_explore", explore + ".csv")
    if not os.path.exists(p):
        return []
    r = csv.reader(open(p, encoding="utf-8"))
    h = next(r)
    ix = {n: i for i, n in enumerate(h)}
    for row in r:
        if int(row[0]) == tick - 1 and row[ix["@Class"]] == cls:      # state after tick-1 = before `tick`
            x, y, z = (float(row[ix["Location." + c]]) for c in "XYZ")
            vx, vy = float(row[ix["Velocity.X"]]), float(row[ix["Velocity.Y"]])
            n = math.hypot(vx, vy) or 1.0
            yaw = int(round(math.atan2(vy, vx) * 32768 / math.pi)) & 0xffff
            return [tp(tick, round(x - back * vx / n, 1), round(y - back * vy / n, 1), round(z, 1), yaw)]
    return []


# ---- Quidditch (M4.10 §3) -------------------------------------------------------------------------------------------
# Lev2_Quid1 hub flow: GameIntro2 322, GameIntro3 3951 (Harry FlyingOnPath), GamePlay 4411 (x_quid1).
Q1 = dict(map="Lev2_Quid1", travel=TRAVEL3)
QC = "BroomHarry,GameReferee,QuidditchPawn,QuidPlayer,baseQHudGame,QuidCommentator"
S10["quid1_intro_play"] = dict(Q1, tracefrom=3, exitafter=5620, traceclasses=QC,
    lines=hub("Lev2_Quid1") + sum((behind("m4_10", "x_quid1", "Snitch", t, 120) for t in range(4620, 5620, 60)), []),
    desc="intro states to GamePlay, then 20 s following the snitch (teleport 120 uu behind it every second, Harry's "
         "own flight in between): progress curve")
QCATCH1 = ["f4646 tap Ctrl"]  # bar < iCatchPos 48 at 4642-4653 (exploration);                        # action-key taps in GameCatch, from the exploration of the catch bar (spec)
S10["quid1_catch_win"] = dict(Q1, tracefrom=4400, exitafter=9000, traceclasses=QC,
    lines=hub("Lev2_Quid1") + ["f4620 exec set QuidditchReferee fProgressPercent 99.9"]
          + behind("m4_10", "x_quid1", "Snitch", 4620) + QCATCH1,
    desc="GamePlay, progress shortcut + teleport behind the snitch -> GameCatch, action key, GameWon, End -> next map")
# Lev3_Quid2 (M4.12) hub flow: GameIntro2 1668, GameIntro3 1913, GamePlay 2603 (x_quid2). Same shortcut as quid1 200
# ticks into play; the catch-bar press from the exploration x_quid2_catch (bar < iCatchPos, spec).
Q2 = dict(map="Lev3_Quid2", travel=TRAVEL4)
Q2SHORT = ["f2800 exec set QuidditchReferee fProgressPercent 99.9"] + behind("m4_10", "x_quid2", "Snitch", 2800)
QCATCH2 = ["f2826 tap Ctrl"]
S10["quid2_catch_win"] = dict(Q2, tracefrom=3, exitafter=9500, traceclasses=QC,
    lines=hub("Lev3_Quid2") + Q2SHORT + QCATCH2,
    desc="intro to GamePlay, progress shortcut + teleport behind the snitch -> GameCatch, action key, GameWon, End -> Lev4_Sneak")
# League: Quid_SlythA loaded directly = league mode (bInHubFlow False): GameIntro3 at 2, GamePlay 685 (x_slytha).
QS = dict(map="Quid_SlythA", travel=TRAVEL3)
QCATCHS = ["f925 tap Ctrl"]     # bar < 48 at 923-925 (exploration)
S10["slytha_win"] = dict(QS, tracefrom=1, exitafter=4500, traceclasses=QC,
    lines=["f900 exec set QuidditchReferee fProgressPercent 99.9"] + behind("m4_10", "x_slytha", "Snitch", 900) + QCATCHS,
    desc="league match Quid_SlythA: arrival, play, progress shortcut, catch, GameWon, league FinishGame")


# ---- exploration (not recorded) -------------------------------------------------------------------------------------
S8["x_tut2"] = dict(map="Lev_Tut2", tracefrom=1, exitafter=4000, traceclasses="Pawn,GameReferee", travel=TRAVEL_TUT2,
                    lines=[], desc="explore Lev_Tut2 from load")
S8["x_tut2b"] = dict(map="Lev_Tut2", tracefrom=1, exitafter=2400, traceclasses="Pawn,GameReferee", travel=TRAVEL_TUT2,
                     lines=hub("Lev_Tut2") + hold(1700, 2300, "A"), desc="explore Lev_Tut2 hub flow, boost")
S8["x_rem"] = dict(map="Lev2_RemChase", tracefrom=1, exitafter=4000, traceclasses="Pawn,GameReferee",
                   travel=TRAVEL_CH2, lines=hub("Lev2_RemChase"), desc="explore Lev2_RemChase from load")
S8["x_keys"] = dict(map="Lev5_FlyKeys", tracefrom=1, exitafter=4000, traceclasses="Pawn,GameReferee", travel=TRAVEL5,
                    lines=hub("Lev5_FlyKeys"), desc="explore Lev5_FlyKeys from load")
S10["x_quid1"] = dict(map="Lev2_Quid1", tracefrom=1, exitafter=5000, traceclasses="Pawn,GameReferee", travel=TRAVEL3,
                      lines=hub("Lev2_Quid1"), desc="explore Lev2_Quid1 from load")
S10["x_quid2"] = dict(map="Lev3_Quid2", tracefrom=1, exitafter=7000, traceclasses="Pawn,GameReferee", travel=TRAVEL4,
                      lines=hub("Lev3_Quid2"), desc="explore Lev3_Quid2 (story, vs Hufflepuff) from load, hub flow")
S10["x_quid2_catch"] = dict(Q2, tracefrom=2700, exitafter=4200, traceclasses=QC,
    lines=hub("Lev3_Quid2") + Q2SHORT, desc="explore the Lev3_Quid2 catch bar after the progress shortcut (no press)")
S10["x_slytha"] = dict(map="Quid_SlythA", tracefrom=1, exitafter=4000, traceclasses="Pawn,GameReferee",
                       travel=TRAVEL3, lines=[], desc="explore Quid_SlythA from load")


def write(names=None, d=None):
    for sets, dd in ((S8, DIRS["m4_8"]), (S10, DIRS["m4_10"])):
        for name, s in sets.items():
            if names and name not in names:
                continue
            if not names and name.startswith("x_"):
                continue
            out = d or dd
            os.makedirs(out, exist_ok=True)
            lines = sorted(s["lines"], key=lambda l: int(l.split()[0][1:]))
            with open(os.path.join(out, name + ".input.txt"), "w", encoding="utf-8", newline="\n") as f:
                f.write(f"# {name}: {s['desc']}\n")
                f.write(f"# tracefrom={s['tracefrom']}\n# exitafter={s['exitafter']}\n")
                hubflow = any(" exec open " in l for l in lines)
                # hub flow: the event log starts after the reload (the old level's destroy rows at tick 2 come in
                # no fixed order between runs)
                f.write(f"# eventsfrom={s.get('eventsfrom', 3 if hubflow else 1)}\n")
                for k in ("map", "traceclasses"):
                    f.write(f"# {k}={s[k]}\n")
                # hub-flow beats reload the map at tick 2: the travel values are set on the new Harry at tick 3
                tick = 3 if any(" exec open " in l for l in lines) else 1
                for l in sorted(travel_lines(s.get("travel", TRAVEL5), tick=tick) + lines, key=lambda l: int(l.split()[0][1:])):
                    f.write(l + "\n")
            print(name, len(lines), "lines")


if __name__ == "__main__":
    write(sys.argv[1:] or None)
