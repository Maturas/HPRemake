import os  # HPREMAKE_ROOT: the repository root (holds HP1\ HP2\ HP3\ work\); override with the environment variable
HPREMAKE_ROOT = os.environ.get("HPREMAKE_ROOT") or os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", ".."))
if os.sep + ".claude" + os.sep + "worktrees" + os.sep in HPREMAKE_ROOT:  # agent worktree: use the main checkout
    HPREMAKE_ROOT = HPREMAKE_ROOT.split(os.sep + ".claude" + os.sep)[0]
# HP2 reference recordings - shared definitions: recorder command line, columns, watch list, record-twice check and
# digest. LOCAL RESEARCH TOOL (drives build\reflauncher2\reflauncher2.exe, windowed, never takes focus, exits by
# itself; reads work\hp2\install\ read-only and writes work\ref\hp2\ only). One HP2 instance at a time.
import csv, hashlib, os, shutil, subprocess, time
from collections import Counter, defaultdict

ROOT = os.environ.get("HPREMAKE_ROOT", HPREMAKE_ROOT)
EXE = os.path.join(ROOT, "build", "reflauncher2", "reflauncher2.exe")
REF = os.path.join(ROOT, "work", "ref", "hp2")
TRACES = os.path.join(REF, "traces")
LOG = os.path.join(REF, "overlay", "system", "Game.log")

# Per-tick columns of every traced actor (-traceisa). Same set as the HP1 M3 traces, plus the v79 GState screening flag
# (Actor.bInCurrentGameState) and the player's CurrentGameState (PlayerPawn; "<none>" on other classes).
PROPS = ",".join([
    "@Class", "Location", "Rotation", "Velocity", "Physics", "@State", "AnimSequence", "AnimFrame", "AnimRate",
    "bHidden", "DrawType", "Base", "DesiredRotation", "CollisionRadius", "CollisionHeight",
    "KeyNum",                        # Mover
    "bInCurrentGameState", "CurrentGameState",
    "@Keys", "@Events", "@Calls"])

# Change log (-watch=Class:Path,...). HP2 cut-scenes are CutScene actors running CutScript threads (the .int thread
# language, H2.md); the camera is BaseCam with camera sets.
WATCH = [
    "CutScene:@State,bPlaying,numScriptsPlaying,nPlayedCount,bFastForwarding,bHasBeenDisabled",
    "CutScript:@State,bPlaying,curScriptPosition,lastCommand,sThreadName,nCues,lastCueNum,nPendingCues,bUsingBaseCam",
    "harry:@State,CurrentGameState,ViewTarget,Weapon,numHousePointsHarry,bSkipKeyPressed",
    "BaseCam:@State,CameraMode,CamTarget,bIgnoreTarget",
    "Trigger:@State,bInitiallyActive",
    "Dispatcher:@State",
    "SpecialEvent:@State",
    "Mover:@State,KeyNum,bInterpolating",
]

# H2.2/H2.3 additions (header "# watchset=h2"; the R0 smoke keeps WATCH alone so it stays reproducible): HUD counters
# (StatusItem.nCount: beans, cards, frogs, health ...), the wand's charge, the spell cursor's target, the Adv1Willow
# tutorial locks, save books, frog, willow, gnomes, spell-lesson triggers, grid movers.
WATCH_H2 = [w + ",bIsAiming,bIsAimingWithCharge,bLockOutForward,bLockOutBackward,bLockOutStrafeLeft,bLockOutStrafeRight"
            if w.startswith("harry:") else w for w in WATCH] + [
    "StatusItem:nCount,nMaxCount",
    "baseWand:bSpellCharges,fSpellCharge,CurrentSpell,LastCastedSpell,NumCastedSpells,bGlowingWand",
    "SpellCursor:@State,aCurrentTarget,aPossibleTarget",
    "Adv1TutManager:@State,bTriggerReceived,bConditionMet",
    "SavePoint:@State,bActive",
    "ChocolateFrog:@State",
    "WhompingWillow:@State",
    "GNOME:@State",
    "SpellLessonTrigger:@State,nLevel,nHitPointHits,nHitPointsInLevel,nHitPointsPassed,nCurrTimesAround",
    "GridMover:@State",
]

# H2.4/H2.5 additions (header "# watchset=h2b"; h2 stays as recorded): challenge score manager and stars, vendors
# (VendorManager + the selling characters), card locks, Ch1Rictusempra creatures, travel/start bookkeeping.
WATCH_H2B = WATCH_H2 + [
    "ChallengeScoreManager:@State,nCurrScore,nHighScore,nAwardGryffPoints,bFirstTime,bMastered,bSentWarnTimeEvent",
    "ChallengeStar:@State",
    "FinalStar:@State",
    "VendorManager:@State,nCurrPrice,nSubtractBeans,nItemsBoughtInCurrTransaction",
    "Characters:@State,bInCurrentGameState",
    "CardLockTrigger:@State",
    "firecrab:@State,iNumSpellHitsToFlip,fTimeOnBack",
    "orangesnail:@State,fStunTimeLeft",
    "spellTrigger:@State",
]

# H2.6 additions (header "# watchset=h2c"; h2b stays as recorded): Ch2Skurge's ectoplasm (size, visibility, the slimed
# pawn) and harry's ecto bookkeeping (reference count, ground speed, anim set) and health (StatusItem.nCount above).
WATCH_H2C = WATCH_H2B + [
    "Ectoplasma:DrawScale,bHidden,aSlimedHPawn,eVulnerableToSpell",
    "harry:iEctoRefCount,GroundSpeed,HarryAnimSet,bEctoFlashed,bPlayedEctoKnockBack",
]

# H2.7 additions (header "# watchset=h2d"; h2c stays as recorded): Ch3Diffindo's creatures (spiders, spiky plants,
# Tentacula, Bowtruckles, pixies) and the Diffindo props.
WATCH_H2D = WATCH_H2C + [
    "Spider:@State,currentMarker,forward,numSpells,bAttacking",
    "SpiderMarker:@State",
    "SpikyPlant:@State",
    "Tentacula:@State",
    "Bowtruckle:@State",
    "CornishPixie:@State",
    "HDiffindo:@State",
]

# H2.8 additions (header "# watchset=h2e"; h2d stays as recorded): the Tentacula's limbs and their bone attachment.
WATCH_H2E = WATCH_H2D + [
    "Tentacula:bHasGoodLimbs,AttackLimb,DesiredRotation",
    "TentaculaLimb:@State,AnimBone,Owner,bGood",
    "TentaculaSpell:AnimBone,Owner",
    "GenericColObj:AnimBone,Owner,bCollideActors",
]

# H2.8 Adv3DungeonQuest additions (header "# watchset=h2f"; h2e stays as recorded): Lumos (the wand light, the Lumos
# triggers/sparkles, gargoyles), Alohomora props (padlocks, chests, the beans they eject), secret areas, the Bicorn.
WATCH_H2F = WATCH_H2E + [
    "LumosLight:bLumosOn,bInfiniteLumos",
    "harry:bLumosOn",
    "LumosTrigger:@State,bFirstEventSent",
    "LumosSparkles:@State",
    "gargoyle:@State",
    "HAlohomora:@State",
    "chestbronze:@State,bOpened,iBean",
    "Jellybean:@State",
    "SecretAreaMarker:bFound",
    "Bicorn:@State",
    "TriggerChangeLevel:@State",
]

# H2.8 Adv4-Adv7 additions (header "# watchset=h2g"; h2f stays as recorded): large spiders, elevator movers and their
# triggers, the puzzle trigger, the sleeping Goyle and Harry's pick.
WATCH_H2G = WATCH_H2F + [
    "SpiderLarge:@State,numSpells,bStunned",
    "ElevatorMover:@State,KeyNum,bMoveKey",
    "PuzzleTrigger:bIsOpen",
    "SleepingGoyle:@State,WakeLevel",
    "harry:bFinishPickBitOfGoyle",
]

# H2.8 Adv7 additions (header "# watchset=h2h"; h2g stays as recorded): Polyjuice (Harry as Goyle).
WATCH_H2H = WATCH_H2G + [
    "harry:bIsGoyle,DrawScale,Mesh",
    "HarryToGoyleTrigger:@State",
]

# H2.8 Adv7 sneaking additions (header "# watchset=h2i"; h2h stays as recorded): the watchers (HChar: watch, follow,
# search, caught states) and Snape's cut scene.
WATCH_H2I = WATCH_H2H + [
    "HChar:@State",
]

# H2.8 hp2adv2 additions (header "# watchset=h2j"; h2i stays as recorded): spawners (SpiderSpawner, the GenericSpawner
# props such as Knightspawn, SpawnThingy) and the counters of Adv3's moving rooms.
WATCH_H2J = WATCH_H2I + [
    "SpiderSpawner:@State,Counter",
    "GenericSpawner:@State,Lives",
    "SpawnThingy:@State",
    "Counter:@State,NumToCount",
]


# H2.9 potion additions (header "# watchset=h2i"; h2h stays as recorded): the mixing cauldrons, Harry's anim channel
# (drinking), stationary flag, the potion bottles.
WATCH_H2I = WATCH_H2H + [
    "CauldronMixing:@State,bMixingEnabled,nPotionCount",
    "cHarryAnimChannel:@State",
    "harry:bKeepStationary,fTimeLastDrank",
    "WiggenWell:@State",
]

# H2.9 duel additions (header "# watchset=h2j"; h2i stays as recorded): the duel opponent (AI state, health, hit timer,
# shield, the charged spell), its upper-body channel, Harry's duel mode, the HUD spell selector, the prize jar.
WATCH_H2J = WATCH_H2I + [
    "Duellist:@State,Health,fTimeAfterHit,bReboundingSpells,CurrentSpellClass,nMaxHealth",
    "cAnimChannel:@State,bCasting",
    "harry:bInDuelingMode,bDuelIsOver,CurrentDuelSpell,fTimeAfterHit,bReboundingSpells,DuelRankHarry,DuelRankOppon,DuelRankBeans",
    "SpellSelector:CurrSelection",
    "JarBeans:@State,nAddBeans",
    "HPawn:@State",
]


# H2.10 boss additions (header "# watchset=h2k"; h2j stays as recorded). Note: WATCH_H2I/WATCH_H2J are each defined
# twice above (the H2.8 hp2adv2 and H2.9 hp2potion/hp2duel lists); the later definitions win, so h2j no longer has the
# spawner/HChar entries of H2.8 §9 — they are added back here. Aragog's fight: his health, cut-scene counter, anchors.
WATCH_H2K = WATCH_H2J + [
    "HChar:@State",
    "SpiderSpawner:@State,Counter",
    "GenericSpawner:@State,Lives",
    "SpawnThingy:@State",
    "Counter:@State,NumToCount",
    "Aragog:Health,cutSceneCounter,numAnchorsAttached,bPhaseOneOver,AttackType,numberOfSpells",
    "harry:iWebAnimRefCount,bLockedOnTarget",
]


# H2.12 Quidditch additions (header "# watchset=h2l"; h2k stays as recorded): the directors (match state, Snitch progress,
# the scripted scores, reaching), the players (health, stun, catch), the broom Harry (tracking, reaching, catch), the
# balls, the hoop trail, the score board, the commentator's gap.
WATCH_H2L = WATCH_H2K + [
    "QuidditchDirector:@State,ScorePhase,GryffScore,OpponentScore,bCanReachForSnitch,bHarryJoinedPursuit,bSeekerJoinedPursuit,bGryffWon,EndCue",
    "QuidditchPlayer:@State,bStunned,bCatchingTarget,bCaughtTarget,LookForTarget,KickTargetClassName",
    "BroomHarry:LookForTarget,bReaching,bCaughtTarget,KickTargetClassName,PrimaryAnim,SecondaryAnim",
    "QuidditchPawn:@State,bHidden,CurPath",
    "BroomHoopTrail:@State,HoopsToGo,CurrentStage",
    "QuidScoreManager:@State,nGryffindorScore,nOpponentScore",
    "QuidditchBar:@State,nPercentFull,bFlashing",
    "Peeves:@State",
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
    """Recorder command for an input script; header keys: map (default PrivetDr), exitafter, tracefrom (default 1),
    eventsfrom (default tracefrom), traceclasses (default Pawn,Mover); H2.2+: traceexclude (IsA classes left out of
    the per-tick trace), watchset (h2 = WATCH_H2), engineargs (extra engine tokens, comma-separated, e.g.
    GAMESTATE=GSTATE010)."""
    text = open(script, encoding="utf-8").read()
    mp = header_str(text, "map", "PrivetDr")
    ex = header_int(text, "exitafter")
    tf = header_int(text, "tracefrom", 1)
    ef = header_int(text, "eventsfrom", tf)
    cls = header_str(text, "traceclasses", "Pawn,Mover")
    # HP2's script reads the renderer: Actor.IsSoftwareRendering (native 329, Engine.dll!0x122a50) is true iff
    # [Engine.Engine] GameRenderDevice is SoftDrv.SoftwareRenderDevice, and CreatureGenerator then caps its creatures at
    # MaxCreaturesOnSlowMachine. Default.ini's device is D3DDrv, so golden traces use D3D unless a script says otherwise.
    rend = header_str(text, "renderer", "D3D")
    # -fresh: Game.ini/User.ini re-created from Default.ini/DefUser.ini and the overlay Save\ emptied (autosave,
    # persistent-actor cache), so a recording does not depend on earlier runs.
    cmd = [EXE, f"-map={mp}", f"-renderer={rend}", "-fixeddt=1/60", "-seed=1", "-nosound", "-fresh", f"-exitafter={ex}",
           f"-trace={cls}", "-traceisa", f"-tracefrom={tf}", f"-traceprops={PROPS}", f"-traceout={out_rel}",
           f"-eventsout={events_rel}", f"-eventsfrom={ef}", f"-input={script}"]
    exc = header_str(text, "traceexclude", "")
    if exc:
        cmd.append(f"-traceexclude={exc}")
    if header_str(text, "levelreset", "0") == "1":
        cmd.append("-levelreset")   # H2.4: class-filter/watch state reset at level changes (README)
    eng = header_str(text, "engineargs", "")
    if eng:
        cmd += eng.split(",")
    ws = header_str(text, "watchset", "")
    watch = {"h2": WATCH_H2, "h2b": WATCH_H2B, "h2c": WATCH_H2C, "h2d": WATCH_H2D, "h2e": WATCH_H2E, "h2f": WATCH_H2F, "h2g": WATCH_H2G, "h2h": WATCH_H2H, "h2i": WATCH_H2I, "h2j": WATCH_H2J, "h2k": WATCH_H2K, "h2l": WATCH_H2L}.get(ws, WATCH)
    cmd += [f"-watch={w}" for w in watch]
    return cmd


def sha(path):
    return hashlib.sha256(open(path, "rb").read()).hexdigest() if os.path.exists(path) else "-"


def rows(path):
    return sum(1 for _ in open(path, "rb")) - 1 if os.path.exists(path) else 0


def record_twice(script, name, subdir, timeout=1800):
    """Record `script` twice into traces\\<subdir>\\<name>.csv / _events.csv (2nd run in _run2\\), compare bytes,
    keep logs, append a line to _record.tsv. Returns (identical, info)."""
    out = os.path.join(TRACES, subdir)
    for d in ("_run2", "_logs"):
        os.makedirs(os.path.join(out, d), exist_ok=True)
    res = []
    for k, sub in ((1, ""), (2, "_run2/")):
        for suffix in (".csv", "_events.csv"):
            p = os.path.join(out, sub, name + suffix)
            if os.path.exists(p):
                os.remove(p)
        t0 = time.time()
        try:
            r = subprocess.run(command(script, f"{subdir}/{sub}{name}.csv", f"{subdir}/{sub}{name}_events.csv"),
                               stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=timeout)
            code = r.returncode
        except subprocess.TimeoutExpired:
            code = "timeout"
        res.append((code, time.time() - t0))
        if os.path.exists(LOG):
            shutil.copyfile(LOG, os.path.join(out, "_logs", f"{name}_run{k}.log"))
    same = True
    for suffix in (".csv", "_events.csv"):
        a, b = os.path.join(out, name + suffix), os.path.join(out, "_run2", name + suffix)
        same = same and os.path.exists(a) and os.path.exists(b) and open(a, "rb").read() == open(b, "rb").read()
    t, e = os.path.join(out, name + ".csv"), os.path.join(out, name + "_events.csv")
    info = {"name": name, "trace_rows": rows(t), "event_rows": rows(e), "sha256_trace": sha(t), "sha256_events": sha(e),
            "identical": "yes" if same else "NO", "exit": f"{res[0][0]}/{res[1][0]}",
            "seconds": f"{res[0][1]:.0f}/{res[1][1]:.0f}"}
    tsv = os.path.join(out, "_record.tsv")
    keep = {}
    if os.path.exists(tsv):
        for line in open(tsv, encoding="utf-8").read().splitlines()[1:]:
            keep[line.split("\t")[0]] = line
    keep[name] = "\t".join(str(info[k]) for k in info)
    with open(tsv, "w", encoding="utf-8", newline="\n") as f:
        f.write("\t".join(info) + "\n")
        for k2 in sorted(keep):
            f.write(keep[k2] + "\n")
    if same:
        for suffix in (".csv", "_events.csv"):
            p = os.path.join(out, "_run2", name + suffix)
            if os.path.exists(p):
                os.remove(p)
    return same, info


def digest(name, subdir, info, script=None):
    """<name>_digest.txt next to the trace: what moved / changed state / animation, spawns, destroys, sounds, cut-scene
    threads, level changes, input (HP1 m4_summary digest, extended with the player path and CutScript threads)."""
    out = os.path.join(TRACES, subdir)
    t, e = os.path.join(out, name + ".csv"), os.path.join(out, name + "_events.csv")
    first, cls, nrows = {}, {}, 0
    vals = defaultdict(lambda: defaultdict(set))
    player_rows = []
    with open(t, encoding="utf-8") as f:
        r = csv.reader(f)
        h = next(r)
        ix = {k: i for i, k in enumerate(h)}
        for row in r:
            nrows += 1
            a = row[3]
            cls[a] = row[ix["@Class"]]
            first.setdefault(a, int(row[0]))
            v = vals[a]
            v["loc"].add((row[ix["Location.X"]], row[ix["Location.Y"]], row[ix["Location.Z"]]))
            v["rot"].add((row[ix["Rotation.Pitch"]], row[ix["Rotation.Yaw"]], row[ix["Rotation.Roll"]]))
            v["state"].add(row[ix["@State"]])
            v["anim"].add(row[ix["AnimSequence"]])
            if cls[a].lower() == "harry":
                player_rows.append(row)
    top = lambda c: ";".join(f"{k}:{n}" for k, n in c.most_common())
    moved = Counter(cls[a] for a, v in vals.items() if len(v["loc"]) > 1)
    stated = Counter(cls[a] for a, v in vals.items() if len(v["state"]) > 1)
    animd = Counter(cls[a] for a, v in vals.items() if len(v["anim"]) > 1)
    ev, spawns, destroys, hears, inputs, levels, threads = Counter(), Counter(), Counter(), [], [], [], []
    with open(e, encoding="utf-8") as f:
        r = csv.reader(f)
        next(r)
        for row in r:
            fr, kind, actor, klass, key, value = row[0], row[2], row[3], row[4], row[5], row[6]
            ev[kind] += 1
            if kind == "spawn":
                spawns[klass] += 1
            elif kind == "destroy":
                destroys[klass] += 1
            elif kind == "hear":
                hears.append(key)
            elif kind == "input":
                inputs.append(f"{key} {value}@{fr}")
            elif kind == "level":
                levels.append(f"{fr}:{key}")
            elif kind in ("init", "set") and klass == "CutScene" and key == "bPlaying":
                threads.append(f"{actor} bPlaying={value}@{fr}")
    path = []
    if player_rows:
        for row in player_rows[:: max(1, len(player_rows) // 12)] + [player_rows[-1]]:
            path.append(f"f{row[0]} ({float(row[ix['Location.X']]):.1f},{float(row[ix['Location.Y']]):.1f},"
                        f"{float(row[ix['Location.Z']]):.1f}) {row[ix['@State']]} {row[ix['AnimSequence']]}")
    dg = [f"# {name}: {os.path.basename(script) if script else ''} identical twice: {info['identical']}, exit codes "
          f"{info['exit']}; trace rows {nrows}, event rows {info['event_rows']}",
          f"sha256 trace {info['sha256_trace']}",
          f"sha256 events {info['sha256_events']}",
          f"actors traced: {len(cls)} ({len(set(cls.values()))} classes): {top(Counter(cls.values()))}",
          f"moved (Location changed): {top(moved) or '-'}",
          f"state changed: {top(stated) or '-'}",
          f"AnimSequence changed: {top(animd) or '-'}",
          f"spawned: {top(spawns) or '-'}",
          f"destroyed: {top(destroys) or '-'}",
          f"heard: {len(hears)} ({top(Counter(hears)) or '-'})",
          f"cut-scenes: {', '.join(threads) or '-'}",
          f"level changes: {', '.join(levels) or '-'}",
          f"input: {', '.join(inputs) or '-'}",
          f"event rows: {dict(ev)}",
          "player path (sampled):"] + [f"  {p}" for p in path]
    open(os.path.join(out, name + "_digest.txt"), "w", encoding="utf-8", newline="\n").write("\n".join(dg) + "\n")
    return dg
