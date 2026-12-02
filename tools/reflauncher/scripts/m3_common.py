# M3 golden traces (Lev_Tut1 vertical slice) - shared definitions: recorder command line, columns, watches.
# LOCAL RESEARCH TOOL (drives build\reflauncher\reflauncher.exe, windowed, exits by itself; writes work\ref\hp1\ only).
import os, subprocess, time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..", ".."))
EXE = os.path.join(ROOT, "build", "reflauncher", "reflauncher.exe")
M3 = os.path.join(ROOT, "work", "ref", "hp1", "traces", "m3")
LOG = os.path.join(ROOT, "work", "ref", "hp1", "overlay", "System", "HP.log")

# Per-tick columns of every traced actor (-traceisa: every live level actor that IsA one of the trace classes).
# Properties a class lacks are written as "<none>". @-columns: see tools\reflauncher\README.md. No @Rand: during the
# lesson the count of Engine.dll's (isolated) particle draws depends on rendering, so it differed between two runs
# (lesson_full@7727: Engine:16 vs 13) while every simulation column stayed identical.
PROPS = ",".join([
    "@Class", "Location", "Rotation", "Velocity", "Physics", "@State", "AnimSequence", "AnimFrame", "AnimRate",
    "bHidden", "DrawType", "Base", "DesiredRotation", "CollisionRadius", "CollisionHeight",
    "KeyNum",                        # Mover
    "@Keys", "@Events", "@Calls"])

CUT = []
for i in range(7):
    CUT += [f"Cast[{i}].nCurAction", f"Cast[{i}].bWaiting", f"Cast[{i}].strWaitingFor", f"Cast[{i}].bFinished",
            f"Cast[{i}].fNextActionTime"]
# Change log (-watch=Class:Path,...; "!Path" = snapshot written with the other changes of that actor).
WATCH = [
    "CutScene:@State,bPlaying,bCanPlay," + ",".join(CUT),
    "baseHud:@State,DebugString,bCutSceneMode,fCutSceneBoarderOffset,curIconMessage.valid,curIconMessage.message,curPopup,"
    "bCountingDown,fCountdownTime,bScoreCountUp",
    "baseHarry:@State,numBeans,numStars,numHousePointsHarry,numHousePointsGryffindor,numHousePointsSlytherin,"
    "numHousePointsHufflepuff,numHousePointsRavenclaw,numLastHousePointsHarry,lifePotions,Song,SongSection,Transition,"
    "bDontLoopSong,PercentMusicVolume,FadeRate,FlashFog,ConstantGlowFog,LessonScore,LessonPass,iLessonPoints,"
    "iLevelReached,Weapon,ViewTarget,bJustAltFired",
    "baseWand:curSpell,LastCastedSpell,bPointing",
    "BaseCam:@State,DirectionActor,PositionActor",
    "Trigger:@State,bInitiallyActive",
    "Dispatcher:@State",
    "SpecialEvent:@State",
    "MusicEvent:@State",
    "AmbientSound:AmbientSound,SoundRadius,SoundVolume",
    "SpellLearnTrigger:@State,LessonLevel,SpellLevel,bStartedDrawing,TimeDrawn,TotalDrawnTime,WandX,WandY,Success,fDist,"
    "DrawTime,iFirstPoint,iLastPoint,TotalHousePointScore,!DrawnPoints",
    "Knight:@State",
    "Target:@State,victim,TargetPitch,TargetYaw",
    "baseSpell:@State,target,Location,Velocity",
    "Mover:@State,KeyNum,bInterpolating",
]


def header_int(text, key, default=None):
    import re
    m = re.search(r"#\s*" + key + r"=(\d+)", text)
    if not m:
        if default is not None:
            return default
        raise SystemExit(f"script lacks '# {key}=N'")
    return int(m.group(1))


def header_str(text, key, default):
    import re
    m = re.search(r"#\s*" + key + r"=(\S+)", text)
    return m.group(1) if m else default


def command(script, out_rel, events_rel):
    """Recorder command for an M3 input script; header keys: tracefrom, exitafter, eventsfrom (default tracefrom),
    map (default Lev_Tut1), traceclasses (default Pawn,Mover)."""
    text = open(script, encoding="utf-8").read()
    tf, ex = header_int(text, "tracefrom"), header_int(text, "exitafter")
    mp = header_str(text, "map", "Lev_Tut1")
    cls = header_str(text, "traceclasses", "Pawn,Mover")
    ef = header_int(text, "eventsfrom", tf)
    cmd = [EXE, f"-map={mp}", "-renderer=Soft", "-fixeddt=1/60", "-seed=1", "-nosound", f"-exitafter={ex}",
           f"-trace={cls}", "-traceisa", f"-tracefrom={tf}", f"-traceprops={PROPS}", f"-traceout={out_rel}",
           f"-eventsout={events_rel}", f"-eventsfrom={ef}", f"-input={script}"]
    cmd += [f"-watch={w}" for w in WATCH]
    return cmd


def run(script, out_rel, events_rel, timeout=1800):
    t0 = time.time()
    r = subprocess.run(command(script, out_rel, events_rel), stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                       timeout=timeout)
    return r.returncode, time.time() - t0
