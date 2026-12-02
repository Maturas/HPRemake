# M4.3 / M4.4 golden traces (Chapter 3: Lev3_Intro .. Lev3_Troll; Chapter 4: Lev4_Sneak, Lev4_Sneak2) - shared
# definitions (LOCAL RESEARCH TOOL). Drives build\reflauncher\reflauncher.exe (windowed, no focus/cursor grab, exits by
# itself); writes work\ref\hp1\ only. Same recorder command as M4.2 (m4_2_common.command: M3's -renderer=Soft
# -fixeddt=1/60 -seed=1 -nosound -fresh -traceisa ...) with the watch list extended by the Chapter 3 / 4 classes.
import os, subprocess, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import m3_common as C3
import m4_2_common as C42

ROOT = C3.ROOT
EXE = C3.EXE
LOG = C3.LOG
TRACES = os.path.join(ROOT, "work", "ref", "hp1", "traces")
DIRS = {"m4_3": os.path.join(TRACES, "m4_3"), "m4_4": os.path.join(TRACES, "m4_4"), "m4_5": os.path.join(TRACES, "m4_5"),
        "m4_8": os.path.join(TRACES, "m4_8"), "m4_10": os.path.join(TRACES, "m4_10")}
SET = None      # the set being recorded (m4_3_record / _explore / _shots set it); "m4_5" adds WATCH5

WATCH = list(C42.WATCH) + [
    # Chapter 3 (M4.3 Â§1)
    "baseHarry:bClubDeath,bAllowHarryToDie,bHasDittany,bHasMoly,bHasBark,bHasMucus",
    "BossTrollChase:@State,GroundSpeed,bSwingingClub,fSwingClubTime,bIgnoreHarry,AnimSequence",
    "BathroomTroll:@State,ThrowRate,iCurrentObject,bKnockedOut,bThrowing,AnimSequence",
    "BathroomClub:@State,RemainingTimeToHit",
    "BathroomRon:@State",
    "BathroomHermione:@State",
    "BaseToiletObject:@State",
    "TrollThrowBaseFragment:@State",
    "gargoyle:@State",
    "H202Gargoyle:@State",
    "PotionsMasterCauldron:@State",
    "BloodyBaron:@State",
    "Teleporter:@State",
    "TriggerWind:@State",
    "DestroyTrigger:@State",
    "GiveHousePoints:@State",
    "CameraTrigger:@State",
    "LumosPlatform:@State,bHidden",
    "tut1gnomegeneric:@State",
    "H202Ron:@State",
    "H202Draco:@State",
    # Chapter 4 (M4.4 Â§1)
    "BaseSneakActor:@State,bSneakActive,GroundSpeed,LastBaseStation,NearestPathNode",
    "InvisibleHarry:Opacity,bHasCloak,bVisible,IsMoving,HitTexture",
    "SneakBaseStation:@State",
    "hub4Peeves:@State",
    "ElevatorMover:@State,KeyNum",
    "ElevatorTrigger:@State",
    "TakeAllBeansTrigger:@State",
    "TriggerToggleHasCloak:@State",
]

# Chapter 3 travel: what Lev2_fire1 hands over in the M4.2 golden chain (m4_2\f1_card_hatch at its ChangeLevel 10163:
# house points H/G/S/Hu/R 50/50/72/30/43, numBeans 0, numStars 0, lifePotions 50 after the green potion). Known spells
# are not set (M4.2 decision: HP1 PC picks the spell by the target, baseWand.ChooseSpell(eVulnerableToSpell);
# spellList only feeds the spell-book page). Wizard cards: none.
TRAVEL3 = [("numHousePointsHarry", 50), ("numHousePointsGryffindor", 50), ("numHousePointsSlytherin", 72),
           ("numHousePointsHufflepuff", 30), ("numHousePointsRavenclaw", 43), ("numBeans", 0), ("numStars", 0),
           ("lifePotions", 50)]
# Chapter 4 travel: the Lev3_Troll hand-over of m4_3\troll_bath_win at its ChangeLevel (10343): house points
# 117/117/161/77/95, numBeans 0, numStars 0 (Lev3_Quid2 is skipped, AD4). lifePotions: 50, not the 19 of that run
# (its damage depends on how many thrown objects our scripted Flipendos happened to stop; decision, see the spec).
TRAVEL4 = [("numHousePointsHarry", 117), ("numHousePointsGryffindor", 117), ("numHousePointsSlytherin", 161),
           ("numHousePointsHufflepuff", 77), ("numHousePointsRavenclaw", 95), ("numBeans", 0), ("numStars", 0),
           ("lifePotions", 50)]


# Chapter 5 watches (M4.5 Â§1), only for the m4_5 set (the m4_3 / m4_4 recordings keep their exact watch list).
# "@Bone:<Name>" = Actor.BonePos(Name) after the tick (launcher pseudo-path, M4.5): Fluffy's head Dummy bones,
# the snares' four tendril bones, the kids' head bones (the sim agent's BonePos-parity question).
WATCH5 = [
    "fluffy:@State,fAttackTimer,AnimSequence,@Bone:Dummy18,@Bone:Dummy09,@Bone:Dummy22",
    "fluffyHead:@State,_Timer,bSleeping,bActuallySleeping,bCanAttack,ListenTime,SleepTime,AnimSequence",
    "HarryL502:Flute,bAltFire",
    "baseWand:bHidden",
    "DevilsSnareNew:@State,AnimSequence,AnimRate,bGrowingFast,NoDamageTimer,bActive,bFreezeWhenDoneReceding,"
    "DesiredRotation,@Bone:TENT_Bone17,@Bone:TENT_Bone21,@Bone:TENT_Bone25,@Bone:TENT_Bone27",
    "SausageRollKidOnAStick:@State,_iCurrentIdleAnim,bActive,AnimSequence,@Bone:Ron,@Bone:Hermione",
    "HERMIONE+RON:@State",
    "ChessBoard:@State,iPieceMove," + ",".join(f"PieceOrder[{i}]" for i in range(8)) + ",bCombat,iDefendingPiece,HarrysPosition",
    "ChessPiece:@State,ChessTargetLocation,bMoved",
    "Harry:bHarrysMove,bChessMoving,ChessTargetLocation",
    "PotionPuzzleControler:@State,nComplexityLevel,nNumSwitches,RandVal,SoundRandVal,bUsingHighPerformace,"
    "Position1Bottle,Position2Bottle,Position3Bottle,Position4Bottle,Position5Bottle,Position6Bottle",
    "DummyPotionBottle:@State,NewLocation,Mesh",
    "BossQuirrelFlip:@State,bQuirrelActive,fSleepTime,fTimeBetweenShots,RapidShotCounter,NumRemainingShots,"
    "bHarryVisible,aTargetBlock",
    "BossQuirrel:@State,Health,CurrentYaw,DestinationYaw,bBattlePhaseOne,NumColumnsLeft,PauseTime,VolleyCount,"
    "NumShots,NumRemainingShots,bClockWiseMove,bLastShotWasTracking",
    "Mirror:@State,Rotation,rotateTime,targetDirection",
    "Column:@State,Mesh",
    "Hub5Gargoyle:@State,CurrentLife,Mesh",
    "baseSpell:Instigator",
    "WarpZoneInfo:@State,numDestinations,OtherSideActor",
    "TriggerShakeCamera:@State",
    "Pawn:Region.Zone",                 # added in the M4.8 round (warp-zone beat); earlier m4_5 recordings lack it
]
# Chapter 5 travel: Lev4_Sneak2's exit (m4_4\s2_exit@2921) hands over the Chapter 4 values unchanged: house points
# 117/117/161/77/95, numBeans 0, numStars 0, lifePotions 50.
TRAVEL5 = list(TRAVEL4)

# Broom levels + Quidditch watches (M4.8 Â§1 / M4.10 Â§3), only for the m4_8 / m4_10 sets.
WATCH8 = [
    "BroomHarry:@State,AirSpeed,AirSpeedNormal,AirSpeedBoost,Deceleration,fPitchControl,fYawControl,fRotationRateYaw,"
    "bAuxBoost,bHitWall,bHittingWall,WallAvoidanceYaw,PrimaryAnim,SecondaryAnim,bHasEverBoosted,bHasEverBraked,"
    "bActioned,LookForTarget,bLookingForTarget,TargetToCatch,PathAfterCatch,Health",
    "baseHarry:bBroomYawLeft,bBroomYawRight,bBroomPitchUp,bBroomPitchDown,bBroomBoost,bBroomBrake,bBroomAction",
    "GameReferee:@State",
    "BroomPracticeReferee:CurrentPath,CurrentStage,NextHoopToHit,HoopsHit,HoopsInStage,HousePointsEarned,"
    "bBoostHintShown,bBrakeHintShown,bSecretFound,bReplay",
    "BroomHoop:@State,PathNumber,Stage,HoopNumber",
    "BroomHooch:@State",
    "BroomHud:CurrentNumberHoops,MaxNumberHoops,bDrawHoopCount,bDrawHoopProgressBar",
    "RemembrallReferee:bWrongWay",
    "BroomDraco:@State,Bumps,bHarryAhead,bTimeToLaunchABludger,LaunchedBludger",
    "QuidditchPawn:@State,CurPath,bProjectile,bMine,bGettingBackOnPath,Target",
    "QuidditchReferee:fProgressPercent,CatchTriesLeft,bSnitchVisible,bSeekerJoinedPursuit,bHarryJoinedPursuit,"
    "bHarryReaching,GryffScore,OpponentScore,bWonLeague,bLeagueMode,Seeker,Commentator",
    "baseQHudGame:@State,iTargetPos,iCatchPos,iAimPoint,bGrabbed,fGrabTime,bMore",
    "QuidPlayer:@State",
    "QuidCommentator:@State",
    "InterpolationManager:@State",
]


def travel_lines(travel, tick=1, extra=()):
    return [f"f{tick} exec set baseHarry {k} {v}" for k, v in list(travel) + list(extra)]


def command(script, out_rel, events_rel):
    cmd = C3.command(script, out_rel, events_rel)
    cmd = [c for c in cmd if not c.startswith("-watch=")]
    cmd += [f"-watch={w}" for w in WATCH + (WATCH5 if SET == "m4_5" else []) + (WATCH8 if SET in ("m4_8", "m4_10") else [])]
    cmd.insert(1, "-fresh")          # as M4.1/M4.2: overlay HP.ini/User.ini re-created for every run
    return cmd


def run(script, out_rel, events_rel, timeout=3600, extra=()):
    t0 = time.time()
    r = subprocess.run(command(script, out_rel, events_rel) + list(extra), stdout=subprocess.DEVNULL,
                       stderr=subprocess.DEVNULL, timeout=timeout)
    return r.returncode, time.time() - t0
