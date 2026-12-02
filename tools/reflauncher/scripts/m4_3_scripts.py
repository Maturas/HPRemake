# Writes the M4.3 golden-trace input scripts (Chapter 3) to work\ref\hp1\traces\m4_3\<name>.input.txt (LOCAL RESEARCH
# TOOL). Header keys read by m3_common.command: tracefrom, exitafter, eventsfrom, map, traceclasses.
# Every map is loaded directly with the Chapter 2 hand-over values set at tick 1 (m4_3_common.TRAVEL3). Beats are short
# and isolated: load -> (arrival cut scene) -> teleport -> one encounter -> stop. Every scripted tick was found with
# exploration runs (m4_3_explore.py, work\ref\hp1\traces\m4_3\_explore) and is documented in
# docs\specs\hp1-ch3-traces.md. Aiming: press LeftMouse (Target picks the best target in view), release -> cast; facing
# set with the launcher teleport (Yaw), as M4.2.
# Usage: python -I tools\reflauncher\scripts\m4_3_scripts.py [name ...]
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from m4_3_common import DIRS, TRAVEL3, travel_lines

S = {}


def tp(f, x, y, z, yaw):
    return f"f{f} teleport {x} {y} {z} {yaw} 200 60"


def cast(press, release, down=None):
    out = [f"f{press} press LeftMouse"]
    if down:
        out += [f"f{down[0]} press Down", f"f{down[1]} release Down"]
    return out + [f"f{release} release LeftMouse"]


def walk(a, b, key="Up"):
    return [f"f{a} press {key}", f"f{b} release {key}"]


def draws(pattern, presses, frac=1.0):
    import m4_1_scripts as M41S
    return sum((M41S.draw(pattern, p, frac) for p in presses), [])


# ---- Lev3_Intro ----------------------------------------------------------------------------------------------------
IN = dict(map="Lev3_Intro", eventsfrom=1)
S["intro_arrival"] = dict(IN, tracefrom=1, exitafter=1500, traceclasses="Pawn,Mover", lines=[],
    desc="Lev3_Intro from map load: CutScene0 (bLevelLoadStarts, Hermione: HERMIONE_024 95, _53 438, _025 558), "
         "TriggerSpwnBsChrOnPPnt3/4 spawn gen_male_10 / gen_fem_18 (1058/1069, destroyed at their patrol ends "
         "1472/1379), Harry released 1119.")
L_PRESSES = [2443, 3898, 5278, 6805]
S["intro_lesson"] = dict(IN, tracefrom=1, exitafter=8900, traceclasses="Harry,Tut1Quirrell,H202Draco,Mover",
    lines=[tp(1130, 1776, -5301, 1389, 0)] + draws("LumosPattern", L_PRESSES),
    desc="After the arrival (released 1119): teleport into CutScene50 (touch r128, Tag CutScriptII: QUIRRELL_024 "
         "1372) 1130 -> TRIGGER SpellLearnTrigger 1734 (Template), Lumos lesson (DrawTime 12, Teacher Tut1Quirrell0): "
         "Draw 2428/3883/5263/6790, four full LumosPattern strokes pressed 15 ticks after each Draw (each judge 1): "
         "LessonLevel 1..4 at 3436/4891/6271/7798, points 55/65/80/100, iLessonPoints 50 at 8029; Event CUTFLIPBEGIN "
         "-> CutScene4 8329 (Quirrell, Mover36 door), ChangeLevel Lev3_Lumos at 8739.")


# ---- Lev3_Lumos ----------------------------------------------------------------------------------------------------
# Travel after the Lumos lesson (m4_3\intro_lesson@7798): house points H/G/S/Hu/R 100/100/157/51/77, iLessonPoints 50.
TRAVEL_LUMOS = [("numHousePointsHarry", 100), ("numHousePointsGryffindor", 100), ("numHousePointsSlytherin", 157),
                ("numHousePointsHufflepuff", 51), ("numHousePointsRavenclaw", 77), ("numBeans", 0), ("numStars", 0),
                ("lifePotions", 50)]
LU = dict(map="Lev3_Lumos", eventsfrom=1, travel=TRAVEL_LUMOS)
S["lumos_arrival"] = dict(LU, tracefrom=1, exitafter=1600, traceclasses="Pawn,Mover", lines=[],
    desc="Lev3_Lumos from map load: CutScene1 (bLevelLoadStarts; Quirrell: QUIRRELL_037 110, QUIRRELL_038 807 'You may "
         "practice on that gargoyle'), Harry released 1534 at (-176,1904) next to gargoyle8; Doxie0/1 idlehover.")
S["lumos_gargoyle"] = dict(LU, tracefrom=1500, exitafter=2400,
    traceclasses="Harry,gargoyle,Mover,Projectile,LumosPlatform",
    lines=[tp(1540, -176, 1904, -83, 35550)] + cast(1560, 1590),
    desc="After the arrival: turn toward spellTrigger2 (gargoyle8) by teleport on the spot 1540; Lumos aimed 1560 "
         "(Target on spellTrigger2), cast 1590 (spelllumas0 1595, hit 1615) -> Event GargoylePlatforms1: Dispatcher6 "
         "+ gargoyle8 Green 1615, growl 1676; AfterGarCut CutScene2 1706 (QUIRRELL_039 1784, Mover29 1802 = the Lumos "
         "platforms), release 2369.")
S["lumos_peeves"] = dict(LU, tracefrom=1500, exitafter=2500, traceclasses="Harry,tut3Peeves,Mover,Projectile",
    lines=[tp(1540, 2767, 357, 470, 0)],
    desc="After the arrival: teleport into Trigger2 (r30, Event PeevesDispatcher; Star10 lies on it: numStars 1 at "
         "1564) 1540 -> Dispatcher4 + CutScene9/14: tut3peeves2 waitfor -> patrol 1542 (EmotivePeeves19), Peeves' path "
         "bumps Harry 1660 (lifePotions 50 -> 40, Harry 'hit'), Pdoor movers 1663, atStation 1748, attackHarry 1755, "
         "throwing 1877, spellpeevesthrow0 1900 hits 1949 (-> 36), patrol/atStation/attackHarry cycle.")
S["lumos_doxie"] = dict(LU, tracefrom=1500, exitafter=2200, traceclasses="Harry,Doxie1,Mover",
    lines=[tp(1540, 4512, 4, 440, 49152)],
    desc="After the arrival: teleport into Trigger0 (r128, Event DoxieDoor1) 1540 -> Mover3/4 open, Doxie0 "
         "PreMovePrep 1540, MoveToScowl 1551, SwoopAttacking 1668, hit 1693 (lifePotions 50 -> 45, Harry 'hit'), "
         "Backoff, second swoop hit 2079 (-> 40).")
_LSTARS = [(1, 1271, -84), (-331, -47, 204), (445, 903, 198), (1358, 1043, 444), (2770, 1360, 444), (6097, -128, 162),
           (2767, 356, 444)]
for _n, _k, _d in (("all", 7, "7 stars (Star10 last: its spot is Trigger2 -> the Peeves cut scenes 9/14 run) -> "
                                "ALLSTARS CutScene7 (+20: points 120/120/160/77/95), TriggerReportCard, ChangeLevel "
                                "Lev3_PreDungeon at ~3119"),
                   ("some", 5, "5 stars (winnerStarCount 6, avgStarCount 5) -> SOMESTARS CutScene0 (+10: Harry 110), ChangeLevel "
                                 "3063"),
                   ("min", 3, "3 stars -> MINSTARS CutScene5 (+5: Harry 105), ChangeLevel 3125")):
    S["lumos_stars_" + _n] = dict(LU, tracefrom=1500, exitafter=3300, traceclasses="Harry,Star",
        lines=[tp(1540 + 100 * i, x, y, z + 20, 0) for i, (x, y, z) in enumerate(_LSTARS[:_k])]
              + [tp(2300, 6991, 350, 710, 0)],
        desc=f"After the arrival: teleports onto {_k} of the 7 Stars from 1540 every 100 ticks (picked up 24 ticks "
             f"later), onto StarsTrigger1 (r150) 2300: {_d}.")


# ---- Lev3_PreDungeon -----------------------------------------------------------------------------------------------
# Travel after the Lumos challenge with all stars (m4_3\lumos_stars_all@2300): 120/120/160/77/95, numStars 0.
TRAVEL_PRED = [("numHousePointsHarry", 120), ("numHousePointsGryffindor", 120), ("numHousePointsSlytherin", 160),
               ("numHousePointsHufflepuff", 77), ("numHousePointsRavenclaw", 95), ("numBeans", 0), ("numStars", 0),
               ("lifePotions", 50)]
PD = dict(map="Lev3_PreDungeon", eventsfrom=1, travel=TRAVEL_PRED)
S["pred_arrival"] = dict(PD, tracefrom=1, exitafter=600, traceclasses="Pawn,Mover", lines=[],
    desc="Lev3_PreDungeon from map load: CutScene5 (bLevelLoadStarts, a walk-in) releases Harry at 121; H202Ron0 "
         "(pred_ron) stays in its idle loop (traced as a Pawn).")
S["pred_exit"] = dict(PD, tracefrom=100, exitafter=500, traceclasses="Harry,Mover",
    lines=[tp(200, -784, -1139, -230, 0)],
    desc="Teleport into CutScene4 (touch r75 at the dungeon stairs) 200 -> ChangeLevel Lev3_Dungeon at 221; Dungeon "
         "CutScene4 arrival (bCutSceneMode 223..384).")



# ---- Lev3_Dungeon --------------------------------------------------------------------------------------------------
DU = dict(map="Lev3_Dungeon", eventsfrom=1, travel=TRAVEL_PRED)
S["dun_arrival"] = dict(DU, tracefrom=1, exitafter=600, traceclasses="Pawn,Mover", lines=[],
    desc="Lev3_Dungeon from map load: CutScene4 (bLevelLoadStarts, walk-in, Mover24 79), Harry released 163; "
         "PotionsMasterCauldron0 spawns Cauldron_Blue 182 (blueState); BloodyBaron0 Idle (bWaitForTrigger).")
S["dun_dittany"] = dict(DU, tracefrom=150, exitafter=700, traceclasses="Harry,Dittany,Mover",
    lines=[tp(200, 938, 1032, 945, 0), tp(400, 1779, 1020, 915, 0)],
    desc="Teleport onto Dittany1 (938,1032) 200: nothing - Dittany1 has bCollideActors False in the map (decoration, "
         "no Touch, bHasDittany stays False); teleport into CutScene3 (touch r20) 400: Harry says harry_76.")
S["dun_ingredients"] = dict(DU, tracefrom=150, exitafter=1000, traceclasses="Harry,Molly,WiggentreeBark,Mover",
    lines=[tp(200, -163, -5200, -1955, 0), tp(700, -4997, -1313, -735, 0)],
    desc="Teleport onto Molly0 200: Touch -> troll_booger_squish, destroyed, bHasMoly True, Event GotMolly (Mover2 "
         "KeyNum 1) and CutScene9 (touch r90 there: 'From what Hermione told me, I think that's the Moly.'); onto "
         "WiggentreeBark0 700: same -> bHasBark True, Event GotWiggentreeBark (Mover13, MusicEvent10), CutScene7.")
S["dun_cauldron"] = dict(DU, tracefrom=150, exitafter=2900, traceclasses="Pawn,PotionsMasterCauldron",
    lines=[tp(200, 2617, 1015, 935, 32768), tp(2660, 2385, 1021, 960, 32768)] + walk(2670, 2700),
    desc="Teleport into CutScene2 (touch r100, Snape's class: Snape_new_7 200, 'Wiggenweld' 453, 'You're late ... Five "
         "points from Gryffindor' 891 - no points are removed, house points unchanged -, the ingredient list 1511, "
         "'Be quick about it' 2073; TriggerSetBaseCharOnPatrolPath), release 2643; teleport 80 uu east of "
         "PotionsMasterCauldron0 facing it 2660 and walk into it 2670-2700: Harry stops at x 2366 (blocked), the "
         "cauldron stays in blueState (no quick-inventory bottle: Bump does nothing).")
S["dun_wind_baron"] = dict(DU, tracefrom=150, exitafter=1830, traceclasses="Harry,BloodyBaron,TriggerWind,Mover",
    lines=[tp(200, -3037, -1594, -880, 16384)],
    desc="Teleport into Trigger0 (r128, Event WindDispatcher) 200: Dispatcher2/4 (Wind, WindSound, GhostLaugh, "
         "TriggerLight), CutScene0 ('Oh no! It's the Bloody Baron!' 378, Mover21), BloodyBaron0 (Tag WindDispatcher, "
         "bWaitForTrigger) Idle -> patrol 200; Harry released 574 standing in the Baron's path: bumps 702/875/1048/"
         "1463/1624 (nGhostDamage 10: lifePotions 50 -> 40 -> 30 -> 20 -> 10 -> 0, Baron 'stunned' after each), "
         "Harry stateDead 1624. Stops before the save reload (1839 in exploration: the reload loads the overlay's "
         "save99, which is whatever an earlier run left - not repeatable).")
S["dun_grid"] = dict(DU, tracefrom=150, exitafter=600, traceclasses="Harry,GridMover,Mover",
    lines=[tp(200, 250, -5008, -2272, 0)] + walk(220, 280) + cast(320, 340),
    desc="Teleport west of GridMover14 (GridMover2, Event Bob) facing +X 200; walking into it 220-280 does not move "
         "it (Harry stops at x 302.5); Flipendo 320-340 (Target on GridMover14, spell 345): flipendo_block_move 346, "
         "KeyNum 1, moved by MoveIncrement in 3 ticks (FinishedOpening 349). The GridResetTriggers lie on the pit "
         "floor (z -2600): reaching them kills Harry (stateDead at once in exploration), so no reset is recorded.")
S["dun_exit"] = dict(DU, tracefrom=150, exitafter=500, traceclasses="Harry",
    lines=[tp(200, -5513, -579, -760, 0)],
    desc="Teleport into CutScene5 (touch r128) 200 -> Harry walks HarryExit0/1, ChangeLevel Lev3_DungeonB at 306; "
         "DungeonB CutScene6 over 348.")


# ---- Lev3_DungeonB -------------------------------------------------------------------------------------------------
DB = dict(map="Lev3_DungeonB", eventsfrom=1, travel=TRAVEL_PRED)
S["dunb_arrival"] = dict(DB, tracefrom=1, exitafter=300, traceclasses="Pawn,Mover", lines=[],
    desc="Lev3_DungeonB from map load: CutScene6 (bLevelLoadStarts) captures nothing, over at 42; BloodyBaron0/1 "
         "Idle (bWaitForTrigger).")
S["dunb_gargoyles"] = dict(DB, tracefrom=100, exitafter=1500, traceclasses="Harry,gargoyle,Mover,LumosPlatform",
    lines=[tp(150, -5397, 1992, -10, 26900)] + cast(170, 200) + [tp(900, -6730, 875, -350, 41100)] + cast(920, 950),
    desc="Teleport onto savepoint1 facing spellTrigger0 (gargoyle0, Event gar2) 150; Lumos 170-200 (spell 205, hit "
         "224) -> gargoyle0 Green 224, growl 285, CutScene9 'gar2' 224-640; teleport onto savepoint0 facing "
         "spellTrigger10 (Event MakeItSo) 900; Lumos 920-950 (hit 977) -> CutScene2 MakeItSo (Trigger GargoyleGlow: "
         "gargoyle2 Green 980, growl 1041; Trigger GargoylePlatforms1), release 1396. Exit code 1 in both runs: an assertion "
         "in UObject::UnhashObject while purging a GameSaveInfo at engine exit (appPreExit), after the last tick - the "
         "teleports land on savepoint1/0, which save; the trace is complete.")
S["dunb_ingredients"] = dict(DB, tracefrom=100, exitafter=700, traceclasses="Harry,FlobberwormMucus,Dittany,Mover",
    lines=[tp(150, -5504, 767, 80, 0), tp(500, -2999, 360, 950, 0)],
    desc="Teleport onto FlobberwormMucus1 150: Touch -> destroyed, bHasMucus True (Event GotFlobberwormMucus); onto "
         "Dittany1 (collidable on this map, r20) 500: destroyed, bHasDittany True (Event GotDittany).")
S["dunb_wind"] = dict(DB, tracefrom=100, exitafter=1500, traceclasses="Harry,BloodyBaron,TriggerWind,Mover",
    lines=[tp(150, -3473, 1186, 730, 0), tp(300, -2563, 1200, 730, 0), tp(450, -2753, 2030, 730, 0),
           tp(600, -2438, 2019, 940, 0)],
    desc="Teleports into the torch Triggers 14/15/16 (150/300/450): nothing - they are ClassProximityType "
         "Hub3.BloodyBaron (the patrolling ghost blows the torches: TriggerWind1-3 + SpecialEvent wind bursts, see "
         "dunb_destroy); into Trigger0 (Event WindDispatcher) 600: Dispatcher2/4, MusicEvent4, BloodyBaron0 patrol "
         "600; its path hits Harry 1076 and 1236 (lifePotions 50 -> 40 -> 30, Baron stunned after each).")
S["dunb_destroy"] = dict(DB, tracefrom=100, exitafter=1300, traceclasses="Harry,BloodyBaron",
    lines=[tp(150, -3779, 1496, 690, 0), tp(1100, -2785, 3683, 700, 0)],
    desc="Teleport into Trigger17 (Event SomeGhostDude) 150: BloodyBaron1 patrol (a loop past the torch Triggers "
         "14/15/16, ClassProximityType BloodyBaron: SpecialEvent wind bursts 161/1074) - it never reaches "
         "DestroyTrigger0; teleport Harry into DestroyTrigger0 (r96, Events SomeGhostDude) 1100: BloodyBaron1, "
         "SpecialEvent7 and the trigger itself destroyed at once.")
S["dunb_exit"] = dict(DB, tracefrom=100, exitafter=1900, traceclasses="Pawn",
    lines=[tp(150, -2088, 350, 935, 0)],
    desc="Teleport into CutScene1 (Tag Snape2, touch r100) 150: Snape; Trigger RemoveHousePoints -> GiveHousePoints0 "
         "(HousePoints -3): Harry/Gryffindor 120 -> 117, Slytherin 160 -> 161 at 291 ('A further 3 points from "
         "Gryffindor'), 'no value in my classroom' 689, 'Halloween feast' 1065; ChangeLevel Lev3_PreTroll at 1822 "
         "(PreTroll CutScene0: 'A huge troll is on the rampage!' 1962).")


# ---- Lev3_PreTroll -------------------------------------------------------------------------------------------------
# Travel after Snape's RemoveHousePoints (m4_3\dunb_exit@291): 117/117/161/77/95, Dittany/Moly/Bark/Mucus not set
# (they are not checked anywhere on the later maps).
TRAVEL_PRET = [("numHousePointsHarry", 117), ("numHousePointsGryffindor", 117), ("numHousePointsSlytherin", 161),
               ("numHousePointsHufflepuff", 77), ("numHousePointsRavenclaw", 95), ("numBeans", 0), ("numStars", 0),
               ("lifePotions", 50)]
PT = dict(map="Lev3_PreTroll", eventsfrom=1, travel=TRAVEL_PRET)
S["pret_arrival"] = dict(PT, tracefrom=1, exitafter=1100, traceclasses="Pawn,Mover", lines=[],
    desc="Lev3_PreTroll from map load: CutScene0 (bLevelLoadStarts; Ron: 'A huge troll is on the rampage!' 140, "
         "'She needs our help!' 458), Harry released 731, Ron (Tut1Ron0) runs ahead, scene over 1019.")
S["pret_ron"] = dict(PT, tracefrom=700, exitafter=2100, traceclasses="Harry,Tut1Ron",
    lines=[tp(1030, -450, -1837, -10, 0), tp(1700, -1187, -2007, 40, 0)],
    desc="'Ron follow': teleport into CutScene2 (touch r140) 1030 -> Ron moves to the next corner (scene 1030-1334, "
         "Harry not captured); into CutScene4 (r140) 1700 -> Ron moves on (1700-2040). Ron's path is in the per-tick "
         "trace (Tut1Ron0).")
S["pret_exit"] = dict(PT, tracefrom=700, exitafter=1300, traceclasses="Harry,Tut1Ron",
    lines=[tp(1030, -1377, -2897, 175, 0)],
    desc="Teleport into CutScene5 (touch r140) 1030: Harry walks on, ChangeLevel Lev3_Troll at 1197 (2010 actors), "
         "Troll CutScene0 starts.")



# ---- Lev3_Troll ----------------------------------------------------------------------------------------------------
TR = dict(map="Lev3_Troll", eventsfrom=1, travel=TRAVEL_PRET)
TRC = "Harry,BossTrollChase,BaseCam,CameraTrigger,tut1gnomegeneric"
BATH = "Harry,bathroomtroll,BathroomClub,BathroomRon,BathroomHermione,BaseToiletObject,TrollThrowBaseFragment,BaseCam,Projectile"
FAR = tp(1090, 15400, -2175, -420, 32768)     # Harry far ahead of the troll: past the chase's last patrol point
S["troll_intro"] = dict(TR, tracefrom=1, exitafter=1200, traceclasses=TRC + ",BathroomRon", lines=[],
    desc="Lev3_Troll from map load: CutScene0 (bLevelLoadStarts; 'what's that smell?' 306, BossTrollChase0 walk/swing/"
         "roar 531-857, 'This way, Harry!' 980, trigger EricSezRUN -> BossEncounterTrigger0 -> CameraTrigger0 "
         "TrollChaseCam), Harry released 1081: BaseCam0 Standardstate -> PatrolState 1081 (the chase camera), "
         "BossTrollChase0 stateDoRoar 1081, patrol 1142 (troll_attack3, GroundSpeed 447.8 falling with distance).")
S["troll_chase_caught"] = dict(TR, tracefrom=1000, exitafter=1560, traceclasses=TRC, lines=[],
    desc="No input after the release (1081): the troll runs at Harry, GroundSpeed 447.8 -> MinGroundSpeed 175 at 1201, "
         "club swing bSwingingClub 1208 (fSwingClubTime counts), stateMoveToHarryAndClubHim 1269 (GroundSpeed 350, Harry "
         "CutIdleing), s_spell_oops 1298, troll_club_hit at fSwingClubTime 2.45 (1355): Harry stateDead + bClubDeath, "
         "troll stateStompOnHarry, BaseCam CutState 1356; swing over 1448. Stops before the save99 reload (1570).")
S["troll_chase_behind"] = dict(TR, tracefrom=1000, exitafter=2100, traceclasses=TRC, lines=[FAR, tp(1700, 1577, -2126, 40, 0)],
    desc="Harry teleported far ahead 1090 (the troll runs/jumps after him), then 400 uu BEHIND the troll at 1700: "
         "stateMoveToHarryAndClubHim 1700 (Harry CutIdleing), club kill 1897 (stateDead, bClubDeath, "
         "stateStompOnHarry). Stops before the reload (2112).")
S["troll_chase_run"] = dict(TR, tracefrom=1000, exitafter=5100, traceclasses=TRC + "," + BATH, lines=[FAR],
    desc="Harry teleported to (15400,-2175), past the chase's end, 1090: the troll runs the whole TrollChasePoints chain "
         "(60 points from PatrolPoint65) with stateJump at 1239/1555/1705/2109/2233/2472/2634/2804/2966 (95 ticks "
         "each), reaches PatrolPoint49 (bStopBossEncounter, EventToSend StartTrollBossCutScene) 3237: bIgnoreHarry, "
         "CutScene1 (troll into the bathroom, BossTrollChase0 destroyed 3597, BathroomTroll0 'The Troll is "
         "enormous!' 4166, Ron 'I'll try to charm the troll's club' 4776), release 5015: BathroomTroll0 Combat, "
         "BathroomClub0 Levitating, BathroomRon0 casting 5016, wand spellFastFlip 5020, BaseCam BossState 5020 "
         "(troll_bath_start).")
S["troll_bath_throws"] = dict(TR, tracefrom=4900, exitafter=7180, traceclasses=BATH, lines=[FAR],
    desc="As troll_chase_run, then no input: objects grabbed at WeaponLoc and thrown 159 ticks later (FlyingState): "
         "pipe 5293/5452 hits Harry 5533 (-8, fragments TrollThrowFrag0-5 + ChessExplo), toilet 5555/5714 hits 5793 "
         "(-15), sink 5817/5976 hits 6055 (-15), stone 6279/6438 hits 6520 (-8; a roar delayed this throw by 200), "
         "wood 6741/6900; club MovingState 6868; Harry dead 6978 (lifePotions 0). Ron not hit in this run. Stops "
         "before the save99 reload (7193).")
FLIPS = [5452, 5714, 6176, 6438, 6700, 6962, 7212, 7441, 7846, 8032, 8208, 8377, 8538, 8709]       # FlyingState ticks of the thrown objects (found by exploration)
S["troll_bath_win"] = dict(TR, tracefrom=4900, exitafter=10450, traceclasses=BATH,
    lines=[FAR] + sum(([tp(t - 12, 15663, -2101, -470, 650)] + cast(t + 8, t + 48) for t in FLIPS), []),
    desc="As troll_chase_run, then for the first 14 thrown objects (FlyingState ticks FLIPS): teleport on the spot "
         "facing the troll (yaw 650) 12 ticks before, aim from +8, cast the forced Flipendo (spellFastFlip, no target "
         "lock: HUD 'no target') at +48: every one breaks in the air (pipe 5506: TrollThrowFrag x6 + ChessExplo); the "
         "throws come faster as the club nears (ThrowRate: FlyingState gaps 262 -> 135 ticks, 18 throws in all). Club "
         "MovingState 6868 (TimeToHit 40 s); the last four objects are not flipped: hits on Harry 8923/9067/9206 "
         "(50 -> 42 -> 34 -> 19). Club FallingState 9270 (Ron EndCast), bounces off the troll 9308 (velocity mirrored: "
         "HitWall, not Landed) -> BathroomTroll0 Concussed 9308, bKnockedOut 9489 -> Event VictoryCutscene: CutScene3 "
         "('Hermione! Are you alright?' 9493 ...), ChangeLevel Lev3_Quid2 at 10343 (the port requests Lev4_Sneak, AD4) "
         "(troll_bath_flip + troll_bath_win).")

def write(names=None, d=None):
    d = d or DIRS["m4_3"]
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
            for l in travel_lines(s.get("travel", TRAVEL3), extra=s.get("travel_extra", ())) + lines:
                f.write(l + "\n")
        print(name, len(lines), "lines")


if __name__ == "__main__":
    write(sys.argv[1:] or None)
