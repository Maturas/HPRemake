# reflauncher2 — reference launcher for the original HP2 (local research tool)

**Status: local research tool only. Never part of any build, package or distribution of the remake.**
It contains no original code or data: it loads the HP2 engine DLLs and packages from our own extraction of the
player's disc (`work\hp2\install\`, read-only) and supplies the platform objects a UE1 launcher normally provides.
It never runs, patches, decrypts or reads `Game.exe` — neither the disc's SafeDisc-wrapped `system\Game.exe` nor the
third-party no-CD `HP2\Game.exe` (owner rule: no cracks). Game.exe is only the stock UE1 launcher (one export,
`GPackage`); the engine DLLs are unprotected. Writes go only below `work\ref\hp2\` (gitignored).
Plan and result: `docs\milestones\R0-hp2.md`. HP1 counterpart (unchanged, shared code): `tools\reflauncher\`.

## Owner rules (same as the HP1 tool)
- **Windowed only**: `-window` always on the engine command line, `StartupFullscreen=False` and `UseFullscreen=False`
  forced in the overlay `Game.ini` (HP2's `Default.ini` says `StartupFullscreen=True`), `fullscreen` tokens dropped.
- **No focus, no cursor grab**: the USER32 imports of Window.dll, WinDrv.dll and Engine.dll are redirected exactly as
  in the HP1 tool (README there, "No focus, no cursor grab"). A PrivetDr run intercepts SetActiveWindow, SetCapture,
  ClipCursor, one SystemParametersInfo set, ShowWindow and CreateWindowEx (logged at exit).
- **HP2 addition — no system-wide keyboard hook**: WinDrv.dll loads `WinKeyHook.dll` and calls its `DisableTaskKeys`
  (WinDrv.dll!0x15cd / !0x1774), which installs a low-level keyboard hook (`SetWindowsHookExA`) that swallows the
  Windows key / Alt+Tab / Ctrl+Esc for the whole desktop. The launcher loads WinKeyHook.dll itself before the engine
  and redirects its `SetWindowsHookExA`/`UnhookWindowsHookEx` imports: no hook is ever installed (always, also with
  `-realinput`; aborts if the redirect fails). In the PrivetDr runs WinDrv never reached the call (0 refused).
- Always `-exitafter=N`. One HP2 instance at a time.

## Build
```
tools\reflauncher2\build.bat
```
VS 2022 (`D:\VS2022`, x86 v143; `set VSVARS=...`) and Python 3 with `pefile`. Import libraries come from the export
tables of `work\hp2\install\system\{Core,Engine,Window}.dll` (HP1 tool's `gen_def.py`); compiles `src\main.cpp`
(an adapted copy of the HP1 `main.cpp`, differences marked `HP2:`) with the HP1 tool's `platform.cpp`/`ue1.h`
(unchanged) into `<repo>\build\reflauncher2\reflauncher2.exe` (`set ROOT=` to change the data/build root).
HP2's Core interface vftables (FMalloc 10, FArchive 21, FFileManager 14, FFeedbackContext 6 slots) are slot-for-slot
identical to HP1's (`tools\reflauncher\inspect\vtables.py` on both DLLs), and all 54 exports the HP1 tool uses exist.

## Usage
```
build\reflauncher2\reflauncher2.exe [options] [engine options]
```
Options are the HP1 tool's (see `tools\reflauncher\README.md`: `-map=`, `-renderer=`, `-res=`, `-fixeddt=`, `-maxfps=`,
`-exitafter=`, `-shot=`/`-gdishot`, `-trace=`/`-traceisa`/`-traceprops=`/`-tracechanged`/`-traceexclude=`, `-watch=`,
`-eventsout=`, `-input=` with the same script actions, `-seed=`, `-set=`, `-isolaterand=`, `-randlog`, `-realinput`,
`-exitafterlevel=`), with these differences:

| Option | HP2 |
|---|---|
| `-hp2dir=` | game folder, default `<root>\work\hp2\install` (replaces `-hp1dir=`) |
| `-outdir=` | default `<root>\work\ref\hp2` (overlay, `traces\`, `shots\`) |
| `-fresh` | deletes the overlay `Game.ini`/`User.ini` **and empties the overlay `Save\` and `Save\cache\`** (Adv1Willow autosaves `Save0.usa`+`.bmp`; every LoadMap reads `Save\cache\<map>_pa.usa`) |
| `-isolaterandcaller=` | default `Engine+0xccf60-0xd4600` (HP2's `UParticle`/`AParticleFX` code; HP1's was 0xbf640-0xc6db0) |
| `-lmdump`, `-view(s)`, `-whitetex`, `-noactors` | not ported (HP1 Render.dll/UModel layouts, not re-checked) |
| input `callstate <Actor or tag=Tag> <Function>` | (H2.2) ported from the HP1 tool (M4.8): the function as the actor's current state sees it, e.g. `callstate TriggerChangeLevel1 Trigger` (HP2's TriggerChangeLevel/SpellLessonTrigger define `Trigger` only inside a state, so `trigger` reaches the empty `Actor.Trigger`). Rebuilt exe re-records `willow_beans`/`privetdr_part3` byte-identical |

The package is `Game` (`Game.ini`, `Game.int`, log `work\ref\hp2\overlay\system\Game.log`); `appUserDir` (HP2:
`Documents\Harry Potter II\`) is pre-set to the overlay, so the inis and the save path (`overlay\Save`) never touch
Documents. Example:
```
reflauncher2.exe -map=PrivetDr -renderer=D3D -fixeddt=1/60 -seed=1 -nosound -fresh -exitafter=1200 ^
  -trace=Pawn,Mover -traceisa -tracefrom=1 -traceout=r0/x.csv -eventsout=r0/x_events.csv -input=script.txt
```
Recording scripts: `scripts\hp2_record.py <subdir> <script.txt>...` records each script twice, checks byte identity
of trace and event log, writes `<name>_digest.txt` and `_record.tsv` (columns/watch list in `scripts\hp2_common.py`;
script header keys `map`, `exitafter`, `tracefrom`, `eventsfrom`, `traceclasses`, `renderer`; H2.2+: `traceexclude`,
`watchset=h2` (`WATCH_H2`), `engineargs` e.g. `GAMESTATE=GSTATE010`; H2.4+: `watchset=h2b` (`WATCH_H2B`: challenge
score, stars, vendors, card locks, Ch1 creatures), `levelreset=1` (adds `-levelreset`, below)).
H2.4/H2.5 goldens (`scripts\h2\hub_*.txt`, `ch1_*.txt`), spec `docs\specs\hp2-hubs-traces.md`: chains set the GState
with the original's console command `exec SetGState GSTATEnnn` (not `set harry CurrentGameState`, which also changes
the class default and is then not carried by travel).

| Option | HP2 (H2.4) |
|---|---|
| `-levelreset` | class-filter caches (trace `-traceisa`, `-watch`) also check the class's object index and name, and the watch values are forgotten at a level change. Without it, a class garbage-collected with one map and another class loaded at the same address kept the old IsA answer (`hub_transition_a`: Grounds_hub's 6 DiffindoVines traced in one run of two), and a new level's actor at a freed address with the same name logged `set` instead of `init`. Off by default: the earlier goldens re-record unchanged. |

**Known limitation (H2.4)**: entering a map a second time in one run (its `overlay\Save\cache\<map>_pa.usa` exists,
written by `harry.LoadLevel`'s `SavePActors`) crashes in `ULevel::LoadPersistentActors`: the reader is asked for a
4-byte length at a position where the writer wrote a 1-byte property tag (offset 122 of `Entryhall_hub_pa.usa`), then
`FArchiveFileReader::Serialize` (shared `platform.cpp`) copies 1.5 GB into a stack buffer. Not solved; golden chains
enter each map once. H2.2/H2.3 goldens: `scripts\h2\*.txt`, spec
`docs\specs\hp2-ch1-traces.md`; captures `scripts\hp2_shots.py`.
`scripts\hp2_explore.py [map] [ticks] [input]` is a non-golden look-around (harry trace, watch list, window captures).
`scripts\hashtree.py` hashes a folder (install unchanged check).

## HP2-specific findings
- **Offsets**: `Actor.XLevel` is taken by reflection (HP2's Actor has 21 more fields; the HP1 tool's +0x80 is
  wrong for HP2). Viewport→Actor +0x30, Viewport→UInput +0x58, key-down table UInput+0xeb0, ULevel::Actors +0x2c and
  the UObject header are unchanged (HP2's `AActor::execGetCurrentKeyState`, Engine.dll!0x122c60, reads the same
  viewport +0x58 → +0xeb0 table).
- **Key reading natives**: `GetCurrentKeyState` (Actor native 330; `harry.PlayerInput` asks IK_LeftMouse/RightMouse/
  MiddleMouse while casting) reads that key-down table, which scripted `press`/`release` fill through
  `UWindowsViewport::CauseInputEvent`; WinDrv's `GetKeyState` import is redirected to the script's virtual keys as in
  HP1, so `UpdateInput` cannot clear them. No further hook needed. Engine.dll imports nothing from USER32.
- **`IsSoftwareRendering`** (native 329, Engine.dll!0x122a50) is true iff `GameRenderDevice` is SoftDrv, and
  `CreatureGenerator` then uses `MaxCreaturesOnSlowMachine` — the renderer is part of a golden trace's configuration.
  Goldens use D3D (Default.ini's device). Soft and D3D runs of the same script differ slightly (PrivetDr smoke: 740
  trace rows, Harry positions by ~0.1 unit) and each is deterministic. `IsOSVer2kOrXP` (native 327) wraps an OS
  version check; its value under Windows 11 was not traced (no PrivetDr/Adv1Willow script calls it in the smoke).
- **Random numbers**: HP2 adds `appFrand(min,max)` and `appRandRange` (Core exports Engine imports); both draw Core's
  CRT `rand()`, which the launcher wraps (stack attribution + isolated particle call sites), so no extra wrapper.
  Engine.dll also imports `srand`: only `FReplay::OpenFile` calls it (`srand(1)`) — HP2 has KW's own input
  record/replay (`FReplay`, frame ticks + input events in `UGameEngine::Tick`); not used by the launcher.
- **Level change detection**: PrivetDr's intro travels to PrivetDr itself (GSTATE010) and the new ULevel can get
  the old one's address; a level change is now also detected by the level's object index and LevelInfo.TimeSeconds
  going back (events `level` at 355:PrivetDr, 408:FlyingFordCutScene, 461:Adv1Willow in the smoke trace).
- **PrivetDr is cut-scene only**: PrivetIntro → Part2 → ServerTravel PrivetDr (GSTATE010) → Part3 →
  FlyingFordCutScene → Adv1Willow (first free walking, 207 s without input). Enter = `bSkipCutScene` →
  `HPConsole.StartFastForward` skips each part (deterministic under the fixed tick).
- Dialogue durations come from the sound data (`USound::GetDuration`, Engine.dll!0x59400), not the audio device, so
  `-nosound` keeps cut-scene timing.

## Open
- Audio (ALAudio/OpenAL + Ogg) not tried; recordings use `-nosound` (sound events come from the PlaySound/hear hooks).
- `-shot` without `-gdishot` (engine SHOT) not checked on HP2; window capture works.
- Lighting reference features not ported.

**Sound:** the launcher passes `-nosound` to the engine by default (owner rule 2026-11-13: test runs are silent); `-sound` turns this off.
