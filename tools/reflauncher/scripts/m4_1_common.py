# M4.1 golden traces (Lev_Tut3, Lev_Tut3b) - shared definitions (LOCAL RESEARCH TOOL).
# Drives build\reflauncher\reflauncher.exe (windowed, no focus/cursor grab, exits by itself); writes work\ref\hp1\ only.
# Same recorder command as M3 (m3_common.command: -renderer=Soft -fixeddt=1/60 -seed=1 -nosound -traceisa ...) with
# the M3 watch list extended by the classes M4.1 brings in (spells Alohomora / Wingardium Leviosa, chests, padlocks,
# blocks, stars, Peeves, Malfoy's BossRailMove).
import os, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C

ROOT = C.ROOT
EXE = C.EXE
M41 = os.path.join(ROOT, "work", "ref", "hp1", "traces", "m4_1")
LOG = C.LOG

PROPS = C.PROPS
WATCH = list(C.WATCH) + [
    "baseProps:bIsLevitating,bStopLevitating,bWasCarried,eVulnerableToSpell,bProjTarget",
    "bronzechest:@State,bProjTarget",
    "PadLock:bHidden",
    "Star:@State",
    "StarsTrigger:alreadytriggered",
    "tut3Peeves:@State,hitCount,bTriggered,curAttackPoint",
    "baseBoss:@State,iNumHits,bShowBossHealth",
]

# Travel values Lev_Tut1b hands over when the game is played from the start (recorded in m3\lesson_complete at the
# level change into Lev_Tut1b, 14649, and unchanged by Lev_Tut1b's opening): house points H/G/S/Hu/R 50/50/72/30/43,
# numBeans 0, numStars 0, lifePotions 50. A directly loaded map starts with the class defaults (all 0), so every
# M4.1 script sets these before tick 1 with the engine's SET command (UObject::StaticExec -> GlobalSetProperty; sets
# the live Harry and the class default). Lev_Tut2 (broom lesson, skipped by the remake, AD4) is left out on purpose.
TRAVEL = [("numHousePointsHarry", 50), ("numHousePointsGryffindor", 50), ("numHousePointsSlytherin", 72),
          ("numHousePointsHufflepuff", 30), ("numHousePointsRavenclaw", 43), ("numBeans", 0), ("numStars", 0),
          ("lifePotions", 50)]


def travel_lines(tick=1):
    return [f"f{tick} exec set baseHarry {k} {v}" for k, v in TRAVEL]


def command(script, out_rel, events_rel):
    cmd = C.command(script, out_rel, events_rel)
    cmd = [c for c in cmd if not c.startswith("-watch=")]
    cmd += [f"-watch={w}" for w in WATCH]
    # -fresh: re-create the overlay HP.ini/User.ini from Default.ini/DefUser.ini for every run, so no run depends on
    # config a previous run saved at exit (an exploration run's first Alohomora draw once scored 0.4846 instead of 1
    # with identical input; the overlay inis are the only state shared between runs besides Save\).
    cmd.insert(1, "-fresh")
    return cmd


def run(script, out_rel, events_rel, timeout=3600):
    t0 = time.time()
    r = subprocess.run(command(script, out_rel, events_rel), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                       timeout=timeout)
    return r.returncode, time.time() - t0
