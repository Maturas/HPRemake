# M4.2 golden traces (Chapter 2 grounds: Lev2_HogFront .. Lev2_fire1) - shared definitions (LOCAL RESEARCH TOOL).
# Drives build\reflauncher\reflauncher.exe (windowed, no focus/cursor grab, exits by itself); writes work\ref\hp1\ only.
# Same recorder command as M4.1 (m4_1_common.command: M3's -renderer=Soft -fixeddt=1/60 -seed=1 -nosound -traceisa
# ... plus -fresh) with the watch list extended by the Chapter 2 classes (creatures, Devil's Snare, fire seeds,
# rolling obstacles, Hagrid's hut items).
import os, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C3
import m4_1_common as C41

ROOT = C3.ROOT
EXE = C3.EXE
M42 = os.path.join(ROOT, "work", "ref", "hp1", "traces", "m4_2")
LOG = C3.LOG

WATCH = list(C41.WATCH) + [
    "baseHarry:iFireSeedCount,bHasFlute,Health",
    "VenomousTent1:@State",
    "VenomousTent2:@State,hitCount,iLungeCount,bFirstHit",
    "SpikyBush:@State",
    "SpikyBushNoThorns:@State",
    "Snail:@State,hitCount",
    "Doxie1:@State,strength",
    "FireCrab:@State,hitCount,iNumSpellHitsToFlip,NumShots",
    "FireSeedPlant:@State,bFirstHit",
    "FireSeeds:@State",
    "FireSeedTrigger:@State,iCurrentNumSeeds",
    "DevilsSnare:@State,bDidFirstGrow",
    "DevilsSnareEncounter:@State,bGrowing",
    "Tut1Gnome:@State,strength",
    "boulder:@State",
    "rolllog:@State",
    "canary:@State",
    "TriggerChangeActorMesh:@State",
    "Flute:@State",
    "GreenPotionBottle:@State",
    "WizzardCardIcon:@State",
]

# Travel values Lev_Tut3b hands over to Lev2_HogFront, read from m4_1\tut3b_malfoy at its level change (3785):
# house points H/G/S/Hu/R 50/50/72/30/43, numBeans 0, numStars 0, lifePotions 43 (Malfoy's cracker hit at 2468).
# tut3b_malfoy was itself recorded from a directly loaded Lev_Tut3b with the M4.1 travel set, so these are the values
# of that golden chain, not of a full play-through (which would carry the lesson points and stars). Wizard cards:
# none collected on the way (all bHasCard False, the class default). Known spells: not set - in HP1 PC the spell is
# chosen by the target (baseWand.ChooseSpell(eVulnerableToSpell) with bAutoSelectSpell), baseWand.spellList only feeds
# the spell-book page (hudSpellBook), so "Incendio learned" has no gameplay value to set.
TRAVEL = [("numHousePointsHarry", 50), ("numHousePointsGryffindor", 50), ("numHousePointsSlytherin", 72),
          ("numHousePointsHufflepuff", 30), ("numHousePointsRavenclaw", 43), ("numBeans", 0), ("numStars", 0),
          ("lifePotions", 43)]


def travel_lines(tick=1, extra=()):
    return [f"f{tick} exec set baseHarry {k} {v}" for k, v in list(TRAVEL) + list(extra)]


def command(script, out_rel, events_rel):
    cmd = C3.command(script, out_rel, events_rel)
    cmd = [c for c in cmd if not c.startswith("-watch=")]
    cmd += [f"-watch={w}" for w in WATCH]
    cmd.insert(1, "-fresh")          # as M4.1: overlay HP.ini/User.ini re-created for every run
    return cmd


def run(script, out_rel, events_rel, timeout=3600, extra=()):
    t0 = time.time()
    r = subprocess.run(command(script, out_rel, events_rel) + list(extra), stdout=subprocess.DEVNULL,
                       stderr=subprocess.DEVNULL, timeout=timeout)
    return r.returncode, time.time() - t0
