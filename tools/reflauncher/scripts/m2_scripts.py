# Writes the M2 golden-trace input scripts to work\ref\hp1\traces\m2\<name>.input.txt (LOCAL RESEARCH TOOL).
# Each script carries its own header keys read by m2_record.py:  # tracefrom=N   # exitafter=N
# Usage: python -I tools\reflauncher\scripts\m2_scripts.py
import os

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
OUT = os.path.join(ROOT, "work", "ref", "hp1", "traces", "m2")

T = 3540   # teleport frame (the camera leaves CutState at 3523)
G = 3600   # 'go' frame: first scripted input, after 60 settle ticks


def tp(x, y, z, yaw):
    return f"f{T} teleport {x} {y} {z} {yaw} 200 60"


def ev(lst):
    return [f"f{G + dt} {e}" for dt, e in lst]


S = {}
S["stand_idle"] = dict(
    desc="Stand still from the intro hand-over: no input at all. Harry stays at his cutscene end mark "
         "(-658.23,-1185.72,-291.5) yaw -21830 in the Entrance Hall; covers the CutScene->PlayerWalking hand-over, "
         "the camera leaving CutState (3523) and ~3 s of idle.",
    tracefrom=3440, exitafter=3720, lines=[])
S["run_stop"] = dict(
    desc="Flat floor, Entrance Hall: teleport (-1000,-900) yaw 0 (+X). Up held 120 ticks (accelerate, cruise), "
         "release, coast to rest. The line y=-900 is clear up to the east wall x=-320.",
    lines=[tp(-1000, -900, -290, 0)] + ev([(0, "press Up"), (120, "release Up")]), dur=200)
S["turn_run_keys"] = dict(
    desc="Keyboard turning (Left/Right = RotLeft/RotRight, Axis aBaseX Speed -/+150) while running and standing. "
         "Teleport (-900,-900) yaw 0; Up at G; Left held 60 ticks from G+45; straight 30; Right 60 ticks; "
         "release Up at G+225; standing Left turn 30 ticks from G+270.",
    lines=[tp(-900, -900, -290, 0)] + ev([(0, "press Up"), (45, "press Left"), (105, "release Left"),
                                           (135, "press Right"), (195, "release Right"), (225, "release Up"),
                                           (270, "press Left"), (300, "release Left")]), dur=360)
S["turn_run_mouse"] = dict(
    desc="Mouse turning (MouseX = Axis aMouseX Speed 6; PlayerPawn.PlayerInput mouse smoothing) while running and "
         "standing. Teleport (-900,-900) yaw 0; Up at G; mouse +10 px/tick for 60 ticks from G+45, 0 for 30, "
         "-10 px/tick for 60, release Up at G+225; standing: one 40 px impulse at G+270, then +10 px/tick for "
         "30 ticks from G+300.",
    lines=[tp(-900, -900, -290, 0)] + ev([(0, "press Up"), (45, "mousehold 10 0"), (105, "mousehold 0 0"),
                                           (135, "mousehold -10 0"), (195, "mousehold 0 0"), (225, "release Up"),
                                           (270, "mouse 40 0"), (300, "mousehold 10 0"), (330, "mousehold 0 0")]),
    dur=400)
S["wall90"] = dict(
    desc="Run straight into a wall at 90 deg: teleport (-600,-900) yaw 0, Up held 180 ticks; Harry reaches the "
         "east wall (x=-320, normal -X) after ~1.4 s and keeps pushing.",
    lines=[tp(-600, -900, -290, 0)] + ev([(0, "press Up"), (180, "release Up")]), dur=240)
S["wall45"] = dict(
    desc="Run into a wall at 45 deg and slide: teleport (-620,-1180) yaw 8192, Up held 180 ticks; contacts the "
         "east wall (x=-320) near y=-895, slides +Y along it into the corner with the wall at y=-736.",
    lines=[tp(-620, -1180, -290, 8192)] + ev([(0, "press Up"), (180, "release Up")]), dur=240)
S["stairs_up_down"] = dict(
    desc="Entrance Hall stairs (16-unit visible steps; collision is an invisible semisolid ramp, slope 0.5): "
         "teleport (-700,-1300) yaw -16384 (facing -Y, up). Up 95 ticks (stops below the cutscene trigger at "
         "y~-1694), release; Left 85 ticks turns ~180 deg; Up 140 ticks runs down onto the hall floor.",
    lines=[tp(-700, -1300, -290, -16384)] + ev([(0, "press Up"), (95, "release Up"), (130, "press Left"),
                                                 (215, "release Left"), (230, "press Up"), (370, "release Up")]),
    dur=430)
S["step24_back"] = dict(
    desc="Step-up of 24 units (< MaxStepHeight 25), no ramp: climbing room, 496 floor, teleport (3420,-4780) "
         "yaw 0 (+X). Up 75 ticks: step face at x=3520 onto the 32-deep 520 platform, then the wall at x=3552. "
         "Then Down (MoveBackward) 60 ticks: backs down the step.",
    lines=[tp(3420, -4780, 542, 0)] + ev([(0, "press Up"), (75, "release Up"), (110, "press Down"),
                                           (170, "release Down")]), dur=240)
S["jump_stand"] = dict(
    desc="Standing jump on flat floor: teleport (-700,-1000) yaw 0, tap Ctrl (Jump) at G.",
    lines=[tp(-700, -1000, -290, 0)] + ev([(0, "tap Ctrl")]), dur=150)
S["jump_run"] = dict(
    desc="Running jump on flat floor: teleport (-1000,-900) yaw 0, Up at G, tap Ctrl at G+40 (at GroundSpeed), "
         "Up held through the landing, release at G+130.",
    lines=[tp(-1000, -900, -290, 0)] + ev([(0, "press Up"), (40, "tap Ctrl"), (130, "release Up")]), dur=200)
S["jump_wall"] = dict(
    desc="Running jump into a wall: teleport (-600,-900) yaw 0, Up at G, tap Ctrl at G+80 (~40 units before the "
         "east wall x=-320), Up held until G+200: HitWall in the air, slide down, land.",
    lines=[tp(-600, -900, -290, 0)] + ev([(0, "press Up"), (80, "tap Ctrl"), (200, "release Up")]), dur=260)
S["fall_ledge64"] = dict(
    desc="Run off a 64-unit ledge: climbing room, top of the 496 block, teleport (2800,-4600) yaw 0 (+X). Up at "
         "G; edge at x=2880, falls to the 432 floor, lands running; release at G+90.",
    lines=[tp(2800, -4600, 542, 0)] + ev([(0, "press Up"), (90, "release Up")]), dur=180)
S["mount64"] = dict(
    desc="Ledge mount, 64 units (climb64): climbing room 432 floor, teleport (3060,-4600) yaw 32768 (-X). Up "
         "held: mountable (PolyFlags 0x1000) wall at x=2880 (top 496), mount, then runs on the 496 floor into "
         "the wall at x=2752. Release at G+240.",
    lines=[tp(3060, -4600, 478, 32768)] + ev([(0, "press Up"), (240, "release Up")]), dur=300)
S["mount96_32"] = dict(
    desc="Ledge mounts 96 then 32: corridor floor 48, teleport (-32,-4200) yaw -16384 (-Y). Up held: mountable "
         "wall at y=-4272 (top 144: climb96start + climb96end), then the 32 ledge at y=-4320 (top 176: "
         "climb32). Release at G+290.",
    lines=[tp(-32, -4200, 94, -16384)] + ev([(0, "press Up"), (290, "release Up")]), dur=360)
S["mount32"] = dict(
    desc="Ledge mount, 32 units (climb32) with a running approach: climbing room, top of the 592 block, teleport "
         "(3136,-5420) yaw -16384. Up held until G+90: mountable wall at y=-5504 (top 624).",
    lines=[tp(3136, -5420, 638, -16384)] + ev([(0, "press Up"), (90, "release Up")]), dur=200)
S["jump_mount96"] = dict(
    desc="Running jump at the 96 ledge (mount while airborne): teleport (-32,-4100) yaw -16384, Up at G, tap "
         "Ctrl at G+20, Up held until G+200.",
    lines=[tp(-32, -4100, 94, -16384)] + ev([(0, "press Up"), (20, "tap Ctrl"), (200, "release Up")]), dur=260)
S["jump_wall160_nomount"] = dict(
    desc="Jump at a mountable wall 160 high (432->592) in the climbing room's 128-unit gap: teleport (3408,-5340) "
         "yaw -16384, Up at G, tap Ctrl at G+10. At the apex the ledge is ~99 above the feet (> MaxMountHeight "
         "96.5): no mount, HitWall, slide down, land.",
    lines=[tp(3408, -5340, 478, -16384)] + ev([(0, "press Up"), (10, "tap Ctrl"), (170, "release Up")]), dur=230)
S["fall_mount160"] = dict(
    desc="Run off the 160-high block and catch the opposite mountable wall top while falling (FallingMount -> "
         "Mounting -> MountFinish, climb96end): teleport (3408,-5470) yaw 16384 on the 592 block; Up 60 ticks.",
    lines=[tp(3408, -5470, 638, 16384)] + ev([(0, "press Up"), (60, "release Up")]), dur=220)

TUT1 = """# M2 golden trace 'tut1_run_jump' - the R0 trace re-recorded with the M2 column set (script unchanged).
# tracefrom=3481
# exitafter=3780
# Lev_Tut1, -fixeddt=1/60: the intro cutscene (Dumbledore) hands control to the player at frame ~3461.
#  3481-3570 stand still (1.5 s), 3571 press Up (run forward, MoveForward = Axis aBaseY Speed=+300),
#  3691 tap Ctrl (Jump), 3751 release Up, 3751-3780 stand. No teleport: Harry starts at his cutscene end mark.
f3571   press    Up
f3691   tap      Ctrl
f3751   release  Up
"""

if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    for name, s in S.items():
        tf = s.get("tracefrom", T)
        ex = s.get("exitafter", G + s.get("dur", 0))
        hdr = [f"# M2 golden trace '{name}' - Lev_Tut1, original HP1 engine via tools\\reflauncher "
               f"(see work\\ref\\hp1\\traces\\m2\\index.md)",
               f"# tracefrom={tf}", f"# exitafter={ex}", "# " + s["desc"],
               "# Start state: the intro cutscene hands control to the player at frame 3461; the camera (PotCam0) "
               "leaves CutState at 3523."]
        if s["lines"]:
            hdr.append(f"# Positioning: 'teleport X Y Z Yaw 200 60' at f{T} (ULevel::FarMoveActor; Rotation, "
                       f"ViewRotation, DesiredRotation = (0,Yaw,0); Velocity = Acceleration = 0; camera placed 200 "
                       f"behind / 60 above), then {G - T} settle ticks; first input at f{G}.")
        with open(os.path.join(OUT, name + ".input.txt"), "w", newline="\r\n") as f:
            f.write("\n".join(hdr + s["lines"]) + "\n")
    with open(os.path.join(OUT, "tut1_run_jump.input.txt"), "w", newline="\r\n") as f:
        f.write(TUT1)
    print(f"{len(S) + 1} scripts -> {OUT}")
