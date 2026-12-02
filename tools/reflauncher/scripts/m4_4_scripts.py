# Writes the M4.4 golden-trace input scripts (Chapter 4, sneaking: Lev4_Sneak, Lev4_Sneak2) to
# work\ref\hp1\traces\m4_4\<name>.input.txt (LOCAL RESEARCH TOOL). Header keys read by m3_common.command: tracefrom,
# exitafter, eventsfrom, map, traceclasses. Maps loaded directly with the Lev3_Troll hand-over values set at tick 1
# (m4_3_common.TRAVEL4, from m4_3\troll_bath_win). Beats are short and isolated from a fresh load (the sneak actors'
# CanSee draws FRand beyond 1000 uu, Norris' LookAround draws Rand). Every scripted tick was found with exploration
# runs (m4_3_explore.py m4_4 <name>, work\ref\hp1\traces\m4_4\_explore) and is documented in
# docs\specs\hp1-ch4-traces.md.
# Usage: python -I tools\reflauncher\scripts\m4_4_scripts.py [name ...]
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from m4_3_common import DIRS, TRAVEL4, travel_lines

S = {}


def tp(f, x, y, z, yaw):
    return f"f{f} teleport {x} {y} {z} {yaw} 200 60"


def cast(press, release):
    return [f"f{press} press LeftMouse", f"f{release} release LeftMouse"]


def walk(a, b, key="Up"):
    return [f"f{a} press {key}", f"f{b} release {key}"]


# ---- Lev4_Sneak ----------------------------------------------------------------------------------------------------
S1 = dict(map="Lev4_Sneak", eventsfrom=1)
ROOM2 = (1800, -1300, 220, 0)      # a spot in room 2, away from every active sneak actor (SneakFilch1 is Dormant)
S["s1_arrival"] = dict(S1, tracefrom=1, exitafter=1100, traceclasses="Pawn,FilchLantern,Mover", lines=[],
    desc="Lev4_Sneak from map load: CutScene2 (bLevelLoadStarts; storybook text 3, Harry's walk-in over "
         "WoodRedFloor_3 622 / BlueCarp_lev1 678 (HitTexture), Filch 'Eh? Whassat!' 837, Trigger room1_filch: "
         "SneakFilch0 bSneakActive 942), Harry released 1029 (InvisibleHarry: Opacity 0.5, bHasCloak True, bVisible "
         "False), SneakFilch0 Dormant -> patrol 1030 (FilchLantern trailer).")
S["s1_patrol"] = dict(S1, tracefrom=1000, exitafter=2300, traceclasses="InvisibleHarry,SneakFilch,FilchLantern", lines=[],
    desc="No input after the release: SneakFilch0 walks his PatrolPoint route (room1_PatrolPoint0 chain); the still, "
         "cloaked Harry (Opacity 0.5) is never noticed, also while Filch faces him at 380-480 uu (1710-1950).")
S["s1_cloak"] = dict(S1, tracefrom=1000, exitafter=1600, traceclasses="InvisibleHarry",
    lines=[tp(1100, *ROOM2)] + cast(1150, 1350),
    desc="Teleport to room 2 (no active sneak actor) 1100; aim without a target 1150-1350: playeraiming, Opacity "
         "0.5 -> 1.0 (MakeVisible), HAR_visible + bVisible True at the midpoint 1160; release 1350, PlayerWalking 1393, "
         "fade back, HAR_invisible + bVisible False 1404.")
S["s1_seen_casting"] = dict(S1, tracefrom=1000, exitafter=1800, traceclasses="InvisibleHarry,SneakFilch",
    lines=[tp(1400, 182, -250, -60, 16384)] + cast(1430, 1490),
    desc="Teleport 300 uu in front of the patrolling SneakFilch0 (he walks -Y toward Harry) 1400; aim 1430: visible "
         "1440 -> Filch sees him (Opacity >= 0.8): RunLocation 1442; the cast at 1490 (aiming in sight) -> Caught "
         "1490, Harry harryfrozen 1491, 'No one gets past Argus Filch' 1510, stateDead 1777 (the reload of save99 "
         "follows at 1808, not recorded).")
S["s1_caught"] = dict(S1, tracefrom=1000, exitafter=1430, traceclasses="InvisibleHarry,SneakFilch,FilchLantern",
    lines=walk(1040, 1140),
    desc="Walk (Up) from the release spot toward SneakFilch0's back 1040-1140: IsMoving 1055, heard on the room-1 rug "
         "(within fOnCarpetDistance): RunLocation 1085, bump -> Caught 1087, harryfrozen 1088, revealed (bVisible) "
         "1099, 142FilchC6 'No one gets past Argus Filch' 1143, KillHarry -> stateDead 1410 (save99 reload 1441, not "
         "recorded).")
S["s1_heard"] = dict(S1, tracefrom=1000, exitafter=1500, traceclasses="InvisibleHarry,SneakFilch,FilchLantern",
    lines=walk(1040, 1086) + [tp(1086, *ROOM2)],
    desc="As s1_caught, but Harry is teleported to room 2 the tick after Filch hears him (RunLocation 1085): Filch "
         "runs to the heard location, lookaround 1106 (lantern, line), back to patrol 1412.")
S["s1_station"] = dict(S1, tracefrom=1000, exitafter=2000, traceclasses="InvisibleHarry,SneakFilch,FilchLantern,Mover",
    lines=[tp(1100, 129, -580, -55, 49152)] + cast(1170, 1200) + [tp(1250, *ROOM2)],
    desc="Teleport in front of the room-1 door (SneakToStationNavPoint1) facing it 1100; Alohomora on spellTrigger6 "
         "1170-1200 (aim only after landing: no aiming while falling) -> room1_door_dis1: PadLock, Mover8 open 1272 and "
         "SneakBaseStation0 (Tag room1_door) -> SneakFilch0 RuningToStation 1272 over the SneakToStationNavPoints; "
         "Harry teleported to room 2 at 1250; Filch at the station: lookaround 1610, new patrol 1919.")
S["s1_station_caught"] = dict(S1, tracefrom=1000, exitafter=1885,
    traceclasses="InvisibleHarry,SneakFilch,FilchLantern,Mover",
    lines=[tp(1100, 129, -580, -55, 49152)] + cast(1170, 1200),
    desc="As s1_station but Harry stays at the door: Filch, running to the station, catches him there: Caught 1567, "
         "harryfrozen 1569, 'No one gets past Argus Filch' 1596, stateDead 1863 (reload 1894, not recorded).")
S["s1_peeves"] = dict(S1, tracefrom=1000, exitafter=2300, traceclasses="InvisibleHarry,SneakFilch,hub4Peeves",
    lines=[tp(1100, 2208, 1951, 1225, 49152), "f1160 trigger tag=tower_peeves_cut"],
    desc="Teleport onto the tower floor (PatrolPoint33) 1100; launcher trigger of tower_peeves_cut 1160 (Trigger10, "
         "its Event, hangs over the stair shaft: a teleport into it falls to Harry's death) -> CutScene16: "
         "SneakFilch7 patrol 1173, hub4Peeves0 patrol 1328 -> atStation 1390 (the vase) -> waitforTrigger2, "
         "SneakFilch6 (cut Filch) 'Peeves! You'll be banished for this!' 1468, Filch7 Dormant again 1781, Harry "
         "'That could come in handy...' 1799, release 2181.")
S["s1_norbert"] = dict(S1, tracefrom=1000, exitafter=3400, traceclasses="Pawn,Mover",
    lines=[tp(1100, 2208, 2200, 1225, 16384)],
    desc="Teleport into CutScene0 (touch r250, the tower lift Mover22 'updatower') 1100 -> freeNorbert CutScene17 "
         "1415 (Charlie's friends, Norbert), TriggerToggleHasCloak: bVisible True 2237, ChangeLevel Lev4_Sneak2 at "
         "3092 (2612 actors); Sneak2 arrival CutScene10, SneakFilch0 patrol 3320, Harry released 3322.")


# ---- Lev4_Sneak2 ---------------------------------------------------------------------------------------------------
S2 = dict(map="Lev4_Sneak2", eventsfrom=1)
S["s2_arrival"] = dict(S2, tracefrom=1, exitafter=2800, traceclasses="InvisibleHarry,SneakFilch,SneakNorris,Mover",
    lines=[],
    desc="Lev4_Sneak2 from map load: CutScene10 (bLevelLoadStarts), SneakFilch0 (bridge_filch) active + patrol 228, "
         "Harry released 230; no input: Filch's PatrolPoint0 (EventToSend bridge_norris1_cut) starts CutScene2 at 1134: "
         "Filch Dormant, SneakNorris0 walks in, 'Mrs. Norris! I could have sworn I heard footsteps...' 1494, the "
         "bridge-room door locks; Harry released 2743.")
S["s2_norris_jump"] = dict(S2, tracefrom=2700, exitafter=4500, traceclasses="InvisibleHarry,SneakFilch,SneakNorris",
    lines=[tp(2750, 720, 1, 1000, 0)],
    desc="After the arrival: teleport into Trigger0 (Event room1_door1_cut) 2750 -> CutScene4: SneakNorris1 and the cut "
         "Filch SneakFilch5 ('Aha! I've heard you for sure this time! ... you keep watch from above!' 2837), "
         "SneakNorris1 bSneakActive 3248, patrol 3249 on the shelves: stateJump 3285-3376 and 3547-3629 "
         "(bCalcTrajectory False on this map: fixed jump speeds), Filch 'You'll not get past me now' 3585, Harry "
         "released 3932.")
S["s2_mirror"] = dict(S2, tracefrom=2700, exitafter=3400, traceclasses="Pawn",
    lines=[tp(2750, 1523, -4083, 990, 0)],
    desc="After the arrival: teleport into Trigger10 (r200, Event mirror_in_cut) 2750 -> CutScene11 (the mirror room; "
         "also Trigger room3_norris: SneakFilch2 and SneakNorris2 active + patrol 2750), Harry visible (bVisible "
         "True) 2847, released 3250.")
S["s2_beans"] = dict(S2, tracefrom=2700, exitafter=4100, traceclasses="InvisibleHarry,Pawn",
    lines=["f2700 exec set baseHarry numBeans 30", tp(2750, 7776, -7296, 200, 0)],
    desc="numBeans set to 30 at 2700 (the travel has 0); teleport into CutScene29 (touch r16, Fred and George) 2750: "
         "'Hey, Harry!' 2831, 'Do you have 25 beans for us?' 3622, Trigger TakeAllBeans: numBeans 30 -> 5 at 3853, "
         "'That's it! That's all the beans we need!' 3970.")
S["s2_weights"] = dict(S2, tracefrom=2700, exitafter=5300, traceclasses="InvisibleHarry,ElevatorMover,fred,george,Mover",
    lines=["f2760 trigger tag=room4_weight1_round", "f3400 trigger tag=room4_weight1_round",
           "f4000 trigger tag=room4_weight2_round", "f4600 trigger tag=room4_weight2_round"],
    desc="Weights room by launcher triggers of the RoundRobins (in the game a WingardiumBlock on a plate opens "
         "Mover62/64/66/68, whose Event is room4_weightN_round; triggering the plate movers' tags by launcher did "
         "nothing): room4_weight1_round 2760 -> CutScene1 (room4_weight1_cut1) -> ElevatorTrigger3: ElevatorMover0 "
         "KeyNum 1 at 2765, CutScene15 2971; again 3400 -> CutScene9 -> ElevatorTrigger2: KeyNum 2 at 3405; "
         "room4_weight2_round 4000 -> CutScene7 -> ElevatorMover1 KeyNum 1 at 4004; 4600 -> CutScene8 -> KeyNum 2 at "
         "4603, CutScene16 4796, Harry released 5103. One key per MoveTime 3 s (the per-tick Location in the trace).")
S["s2_exit"] = dict(S2, tracefrom=2700, exitafter=3000, traceclasses="InvisibleHarry",
    lines=[tp(2750, 8449, -4783, 920, 0)],
    desc="After the arrival: teleport into CutScene0 (touch r60) 2750 -> ChangeLevel Lev5_Fluffy at 2921 (680 actors).")


def write(names=None, d=None):
    d = d or DIRS["m4_4"]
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
            for l in travel_lines(s.get("travel", TRAVEL4), extra=s.get("travel_extra", ())) + lines:
                f.write(l + "\n")
        print(name, len(lines), "lines")


if __name__ == "__main__":
    write(sys.argv[1:] or None)
