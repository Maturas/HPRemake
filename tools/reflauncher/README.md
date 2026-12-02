# reflauncher — reference launcher for the original HP1 (local research tool)

**Status: local research tool only. Never part of any build, package or distribution of the remake.**
It contains no original code or data: it loads the player's own installed `HP1\System\*.dll` and packages and
supplies the platform objects a UE1 launcher normally provides. It does not use `HP.exe` (SafeDisc-wrapped) and
does not touch, decrypt or bypass it. It writes only below `work\ref\hp1\` (gitignored). Plan: `docs\milestones\R0-reference-launcher.md`.

## Owner rule: windowed only

Every game window this tool starts runs **windowed, never exclusive fullscreen**. This is not an option:
- the engine command line always gets WinDrv's own `-window` switch (`UWindowsViewport::OpenWindow`,
  WinDrv.dll!0x83e0, asks the render device for fullscreen only if `StartupFullscreen && !ParseParam("WINDOW")`;
  the renderer then picks `BLIT_Fullscreen|BLIT_DirectDraw` vs `BLIT_DibSection`, SoftDrv.dll!0x4aad2);
- every run overrides `[WinDrv.WindowsClient] StartupFullscreen=False` and `[D3DDrv.D3DRenderDevice] UseFullscreen=False`
  in the overlay `HP.ini`, whatever the inis say;
- any command-line token containing `fullscreen` is dropped;
- never send `TOGGLEFULLSCREEN` (or Alt+Enter) through an input script.
Always pass `-exitafter=<frames>` in test runs so the window closes itself.

## Build

```
tools\reflauncher\build.bat
```
Needs VS 2022 (`D:\VS2022`, x86 v143; override with `set VSVARS=...\vcvarsall.bat`) and Python 3 with `pefile`.
The script writes `.def` files from the export tables of `HP1\System\{Core,Engine,Window}.dll` (`gen_def.py`), makes
import libraries with `lib /def /machine:x86`, and compiles `src\*.cpp` into `build\reflauncher\reflauncher.exe`
(gitignored, plus a `.map`). Flags that matter: `/Zc:wchar_t-` (the engine's TCHAR is `unsigned short`, mangled `G`),
`/EHa` (the DLLs' guard/unguard blocks throw through our frames), and `/DELAYLOAD` of the engine DLLs so the exe
can set the DLL directory before they load. Data exports are read with `GetProcAddress`.

## Usage

```
build\reflauncher\reflauncher.exe [options] [engine options]
```
| Option | Meaning |
|---|---|
| `-map=Lev_Tut1` | startup map (becomes the first engine token, the stock UE1 startup URL). Without it: the front end (`Startup.unr`). |
| `-renderer=Soft` / `-renderer=D3D` | `SoftDrv.SoftwareRenderDevice` / `D3DDrv.D3DRenderDevice` (any `Pkg.Class` also accepted) |
| `-res=640x480`, `-bits=32` | viewport size / colour depth (windowed and fullscreen keys are both set) |
| `-fixeddt=1/60` | fixed tick length passed to `UGameEngine::Tick` (no sleeping) — repeatable runs |
| `-maxfps=60` | cap the loop rate (real-time runs; the front-end splash is timed by wall clock) |
| `-exitafter=N` | request exit after N ticks (always use it) |
| `-shot=F[,F...]`, `-shotname=name` | screenshot after tick F → `work\ref\hp1\shots\<name>[_fNNNNN].png` |
| `-gdishot` | take screenshots by capturing the window (PrintWindow) instead of the engine's `SHOT` (needed for D3D) |
| `-cam=X,Y,Z,Pitch,Yaw,Roll`, `-camframe=F` | from tick F, write the player's Location/Rotation/ViewRotation (see open problems) |
| `-trace=harry` | record every instance of that class per tick (class-name match) |
| `-traceprops=Location,Velocity,...` | properties to record (default Location, Velocity, Acceleration, Rotation, Physics, AnimSequence, AnimFrame, Base) |
| `-tracefrom=F`, `-traceout=file.csv` | first recorded tick; output name in `work\ref\hp1\traces\` |
| `-input=script.txt` | timed scripted input (format below) |
| `-seed=N` | `srand(N)` in the engine's CRT (msvcrt.dll) before `UGameEngine::Init` (the startup map's BeginPlay already draws `FRand`; `appInit` seeded from the clock) and again at the start of the main loop |
| `-set=Section:Key=Value` | extra ini override for this run (written to the overlay `HP.ini`) |
| `-fresh` | delete the overlay `HP.ini`/`User.ini` first (re-created from `Default.ini`/`DefUser.ini`) |
| `-hp1dir=`, `-outdir=` | defaults `<repo>\HP1`, `<repo>\work\ref\hp1` |
| `-msgbox` | show a message box on a critical error (default: log + stderr only) |
| `-isolaterand=Fire,Render` | (default `Fire,Render`; `none` = off) give these modules' `appRand`/`appFrand` imports a private generator, see "Random numbers" |
| `-isolaterandcaller=Engine+0xA-0xB,...` | (default `Engine+0xbf640-0xc6db0`, the `UParticle`/`AParticleFX` code) call sites whose `appRand`/`appFrand` draws also get the private generator |
| `-randlog` | log every tick's `appRand`/`appFrand` call sites (`Module+RVA:count`) — to find new nondeterminism |
| `-realinput` | let the user's keyboard/mouse/joystick reach the game (default: blocked, see "Input isolation") |
| `-traceisa` | (M3) `-trace=` becomes a comma list of class names matched with IsA (e.g. `Pawn,Mover,Projectile`); the targets are re-collected every tick from the player's level (`ULevel::Actors`, without `bDeleteMe` actors), so spawned/destroyed actors appear/disappear; one row per actor per tick; stage columns and `@Calls` belong to the player (viewport actor) |
| `-tracechanged` | (M4.0) with `-traceisa`: an actor's row is written when it is first seen and afterwards only on ticks where one of its columns changed (smoke traces of every actor in a map); a pointer reused by a later spawn counts as a new actor |
| `-traceexclude=Class,...` | (M4.0) IsA classes left out of `-traceisa` (the smoke traces exclude `ParticleFX`: their lifetime depends on rendering) |
| `-exitafterlevel=N` | (M4.0) request exit N ticks after the first level change (event `level`) |
| `-watch=Class[+Class]:Path,...` | (M3, repeatable) change log: every live actor that IsA a class; each path exported after every tick, a row when its text changes (`!Path`: only written when the actor's watched `@State` changes, e.g. a 500-entry array) |
| `-eventsout=file.csv`, `-eventsfrom=N` | (M3) event log in `work\ref\hp1\traces\` (default `<traceout>_events.csv` when `-watch` is given); first logged tick (default `-tracefrom`) — see "Event log" |
| `-lmdump=F`, `-lmsurfs=file`, `-lmdumpname=name` | after tick F, call the original `GLightManager->SetupForSurf` for each `iSurf zone` line of the file and write the 7-bit lightmap texels to `work\ref\hp1\lightmaps\<name>.bin` (format in `main.cpp`, M1 lighting) |
| `-view=X,Y,Z,Pitch,Yaw,Roll`, `-viewframe=F`, `-viewshot=name` | after tick F, draw one frame from that view with the engine's renderer (Lock, CreateMasterFrame, DrawWorld, Unlock) and capture it to `shots\<name>.png` + `<name>.txt` (view, FovAngle, client size, TimeSeconds) |
| `-views=file` | several views: lines `<frame> <name> X Y Z Pitch Yaw Roll` (`scripts\views_*.txt`) |
| `-whitetex` | set every UPalette colour to white and FLUSH the render caches: the image shows lighting only (texture × lightmap with a white texture; non-palettised textures keep their colour) |
| `-noactors` | DrawType = DT_None and bHidden on every actor for the view frame (BSP only) |
| `-nodynlights` | with `-noactors`: LightType = LT_None on non-static actors for the view frame |
| `-screencopy` | capture view frames by copying the screen pixels; the exe is DPI-aware so the copy is 1:1. **Wrong whenever another window covers ours** (M4.0: a capture contained a browser window) — not needed any more: the default capture (PrintWindow with PW_RENDERFULLCONTENT) now swallows the window's paint messages during the capture, so the engine cannot repaint its own frame over the `-view` frame, and it reads the window even when covered |
Other tokens are passed to the engine (e.g. `-nosound`).

Examples (all windowed):
```
rem front end, software renderer, 15 s real time, screenshot
reflauncher.exe -renderer=Soft -maxfps=60 -exitafter=900 -nosound -shot=890 -shotname=frontend
rem Lev_Tut1 at Harry's start (the intro cutscene hands over control at tick ~3461 with -fixeddt=1/60)
reflauncher.exe -map=Lev_Tut1 -renderer=D3D -gdishot -fixeddt=1/60 -nosound -exitafter=3485 -shot=3480 -shotname=Lev_Tut1_start_d3d
rem 5 s golden trace: stand, run forward, jump
reflauncher.exe -map=Lev_Tut1 -renderer=Soft -fixeddt=1/60 -seed=1 -nosound -exitafter=3780 -trace=harry -tracefrom=3481 ^
  -traceout=tut1_run_jump.csv -input=tools\reflauncher\scripts\tut1_run_jump.txt
```

### Input script
One event per line, `#` comments: `<time> <action> <arg>`. Time is game seconds since the first tick or `f<tick>`;
an event fires before the first tick that reaches it. Actions: `press <Key>`, `release <Key>`, `tap <Key>` (press,
release after that tick), `exec <console command>` (viewport `Exec`), `shot [name]`. Keys: `Up Down Left Right Ctrl
Shift Alt Space Enter Escape Tab F1..F12 A..Z 0..9 LeftMouse RightMouse` or `0xNN` (EInputKey = virtual-key code).
Bindings come from `DefUser.ini` (Up = MoveForward, Ctrl = Jump, **Escape = quit**).
Keys go through `UWindowsViewport::CauseInputEvent`. Because `UWindowsViewport::UpdateInput` (WinDrv.dll!0x96a0)
re-polls `GetKeyState` every tick and releases keys that are not physically down, WinDrv's `GetKeyState` import is
redirected (in memory) to the script's virtual key table — this also isolates recordings from the real keyboard.
More actions (M2):
- `teleport X Y Z Yaw [CamBack CamUp]` — moves the player (first `-trace` class instance; with `-traceisa` or without `-trace` (M4.0) the viewport actor) with
  `ULevel::FarMoveActor` (what `AActor::execSetLocation` calls, Engine.dll!0x10bef0; script functions with a native
  index cannot be called through `ProcessEvent`), sets `Rotation`, `ViewRotation`, `DesiredRotation` = (0,Yaw,0) and
  zeroes `Velocity`/`Acceleration` in raw property memory. With `CamBack`, the first `BaseCam` actor is also moved
  `CamBack` units behind and `CamUp` above that point. Teleport only after the camera has left `CutState`
  (Lev_Tut1: tick 3523) — the end of the intro cutscene puts the camera back near the cutscene end mark.
- `mouse DX DY` — one `IK_MouseX`/`IK_MouseY` (0xE4/0xE5) `IST_Axis` event with that pixel delta before this tick.
- `mousehold DX DY` — the same before every tick until the next `mousehold` (`mousehold 0 0` stops). Fractional
  pixels are passed through (the M3 gesture scripts use one `mousehold` per tick).

More actions (M4.0):
- `mouseto X Y` — (M4.2) absolute menu cursor: one `WM_MOUSEMOVE` with client coordinates sent directly to the game
  window procedure (past the input-isolation filter; the real cursor is not moved). WinDrv stores it in
  `WindowsMouseX/Y`, which `HPMenu.HPConsole` reads for the menu; used for the front-end captures (`shotsrontend`).
- `trigger <ActorName>` / `trigger tag=<Tag>` — call the UnrealScript event `Trigger(Other, EventInstigator)` of that
  live level actor (or of every live actor with that Tag, in `ULevel::Actors` order, like `Actor.TriggerEvent`) with
  Other = EventInstigator = the player, through the exported `AActor::ProcessEvent` (script events have no native
  index, so ProcessEvent runs them). `PlayerPawn.CauseEvent` is not usable: it needs `bCheatsEnabled`.
- `call <ActorName|tag=Tag> <Function>` — the same for any script function whose parameters are at most two object
  references (both get the player), e.g. `call CutScene8 Touch` for a touch-started cut-scene. `call` looks the
  function up in the class chain only (a state's override is not seen).
- `callstate <ActorName|tag=Tag> <Function>` — (M4.8) the same, but the function is looked up as the actor's current
  state sees it (Core's exported `UObject::FindFunction`: active state first, then the class chain), e.g.
  `callstate Hub5Column4 TakeSpellEffect` runs `Column.Wobbling.TakeSpellEffect` while the column wobbles. `call` was
  left unchanged so the earlier recordings that use it stay reproducible.

### No focus, no cursor grab (owner rule, M4.0)
A run never takes the keyboard focus and never captures, clips, moves or hides the user's mouse cursor. In recording
mode (everything except `-realinput`) the in-memory USER32 import entries of Window.dll, WinDrv.dll and Engine.dll are
redirected (`PatchFocusImports`, logged at start; the calls caught are counted in the last log lines,
"intercepted calls"):
- `CreateWindowExW/A` of a top-level window: `WS_EX_NOACTIVATE` (+ `WS_EX_APPWINDOW` so it keeps a taskbar button),
  `WS_EX_TOPMOST` removed; `ShowWindow`: SW_SHOW → SW_SHOWNA, SW_SHOWNORMAL/RESTORE/DEFAULT/MAXIMIZED →
  SW_SHOWNOACTIVATE, minimise → SW_SHOWMINNOACTIVE; `SetWindowPos`: always `SWP_NOACTIVATE`, HWND_TOPMOST → HWND_TOP;
- no-ops: `SetForegroundWindow`, `SetActiveWindow`, `SetFocus`, `SetCapture`/`ReleaseCapture` (remember the
  handle only), `ClipCursor`, `SetCursorPos`, `ShowCursor` (private counter), `SetCursor(NULL)`;
- `SystemParametersInfoW/A` "set" actions (mouse acceleration/speed, screen saver, sticky/toggle/filter keys,
  keyboard speed, work area, ...) are not applied; queries pass through.
A Lev_Tut1 run used to call SetActiveWindow, SetCapture, ClipCursor and one SystemParametersInfo set (WinDrv's
mouse-capture path) — all now intercepted. DirectInput is not used (`UseDirectInput=False`), and the renderers'
DirectDraw cooperative level is the windowed one under `-window`. The `-view`/`-views` capture reads the window with
PrintWindow (no z-order change); only with `-screencopy` is the window put topmost **without activating it** for the
capture and back to non-topmost right after.
Verified: `m4_0` Lev_Tut1 smoke and `m3` knight (scripted keys + mouse) re-recorded byte-identical to their goldens,
and a watcher polling every 50 ms saw no foreground change and no cursor clip during the runs. `-realinput`
(interactive use) keeps the original behaviour.

### Input isolation
Scripted recordings must not see the user. Real input messages (`WM_KEYFIRST..WM_KEYLAST`,
`WM_MOUSEFIRST..WM_MOUSELAST`, `WM_INPUT`) are dropped in the launcher's message pump (`UWindowsViewport::ViewportWndProc`
turns `WM_MOUSEMOVE` into `IK_MouseX/Y` axis events, WinDrv.dll!0x115e, and `WM_KEYDOWN` into presses), and the run
overrides `UseJoystick=False` (`UpdateInput` polls `joyGetPosEx` otherwise, WinDrv.dll!0x96a0), `CaptureMouse=False`,
`UseDirectInput=False`. The count of dropped messages is logged at exit. Found the hard way: a recording made while
the mouse moved over the window turned Harry during the 70 ticks between the cutscene hand-over and the first scripted
event. `-realinput` restores the old behaviour.
When the window loses focus WinDrv releases all keys, and `UpdateInput` re-presses held keys only while the window
has the focus; so before every tick the launcher re-presses any scripted key missing from the viewport's key table
(`UWindowsViewport`+0x58 → `UInput`+0xeb0), logged as "re-pressed" and counted at exit.

### Random numbers
UnrealScript `FRand`/`Rand` use Core's `appFrand`/`appRand`, i.e. the CRT `rand()` of the main thread (`-seed=N` seeds
it). Render.dll (`appFrand`, 361 calls per drawn frame in Lev_Tut1) and Fire.dll (`appRand`, procedural fire textures;
no calls in the M2 traces) draw from the same sequence, and how often they draw depends on how often the window is painted / textures are
updated with the viewport's real-time clock — not on the simulation. Two otherwise identical M2 recordings differed in
Harry's idle animation choice (`stand_idle`, `turn_run_keys`) for that reason. The launcher therefore redirects those
modules' imports of `appRand`/`appFrand` (in-memory IAT) to wrappers that count calls per module (trace column
`@Rand`, e.g. `Engine:9,Render:361`) and, for the modules in `-isolaterand` (default `Fire,Render`), return values
from a private copy of the same LCG instead, so the game's sequence only advances on simulation draws (Engine.dll's
own draws stay on the shared sequence and are counted). The same is done for individual call sites with `-isolaterandcaller`: by default Engine.dll's particle code
(`AParticleFX::EmitParticles`/`GetParams`..., Engine.dll 0xbf640-0xc6db0), whose emission count per tick varied
between runs (found with `-randlog`: callers Engine+0xc1f09/0xc2466/0xc5113...). This changes only visual randomness
(fire sparks, light flicker, particle spawn), never the simulation.
Core's own CRT `rand()` import is wrapped as well: every draw is attributed to the first stack frame outside
Core/msvcrt/the launcher (`@Rand` entries `crt:<Module>=n`, `crt:Core` = UnrealScript `FRand`/`Rand` and Core
internals), and draws with an isolated call-site range anywhere on the stack (e.g. particle scripts called back from
`AParticleFX::Update`) also use the private generator (`crt:...(isolated)`).

### Trace CSV
`frame,time,dt,actor,<columns>`. Struct values exported by `UProperty::ExportText` as `(A=..,B=..)` are split into
`Prop.A` columns; float components (X/Y/Z/W or values with a decimal point) and `FloatProperty` scalars are re-read from
memory and printed with `%.9g` (exact round trip), ints as integers, everything else as the quoted ExportText text.
Values are sampled after `UGameEngine::Tick` unless a stage prefix says otherwise. Pseudo-columns:
- `@State` — current state name (`UObject::StateFrame` +0xc → `FStateFrame::StateNode` +0x1c → name; the layout used by
  `UObject::execGetStateName`, Core.dll!0x42d90);
- `@Keys` — keys (and `mousehold`) the script holds during the tick; `@Events` — script events fired before the tick;
- `@Rand` — `appRand`/`appFrand` calls per module since the previous row (see "Random numbers");
- `@Calls` — UnrealScript events the engine delivered to the first trace target through `ProcessEvent` since the
  previous row, in order (`PlayerInput;PlayerTick;...;Landed;Mount;HitWall;AnimEnd;Bump;...`). Exec functions run
  by key presses (e.g. `Jump`) appear here too.
Stage prefixes (`<stage>:Prop`, first target only): `pre:` just before `UGameEngine::Tick` (after the tick's script
events); `raw:` on entry to the target's `PlayerInput` event (axes as `UInput` left them, e.g. `aBaseY`); `in:` on
entry to `PlayerTick` (after `PlayerInput`: `aForward`, `aTurn`, `SmoothMouseX`); `out:` when `PlayerTick` returns
(after `PlayerMove`/`ProcessMove`). The input axes are zero again after the tick, so post-tick `aForward`/`aTurn`
columns are useless — use the stages. A stage not reached in a tick is written as empty fields.
The stages come from a `ProcessEvent` hook: the traced object gets a private copy of its C++ vtable with slot 4
(`AActor::ProcessEvent`; `APawn::Mount` calls `(*vtbl+0x10)(Function, Parms, 0)`, Engine.dll!0xebc90) redirected to a
wrapper that records and then calls the original, so the simulation is unchanged.

Pseudo-path `@Bone:<BoneName>` (M4.5; trace column or `-watch` path): the actor's `Actor.BonePos(BoneName)` (KW native
257) after the tick, `X,Y,Z`. The launcher calls Engine.dll's exported `AActor::execBonePos` with a hand-made `FFrame`
(Core's `FFrame` vftable, Node = the class, Object, Code = `EX_NameConst <FName> EX_EndFunctionParms`), the bytecode
`BonePos('Name')` compiles to. `<none>` = unknown name, `<fault>` = the call raised. Probing does not change the
simulation (M4.5 check: Lev5_fluffy run with and without `@Bone` watches: trace identical, events identical minus
the bone rows).

Property paths (columns, `-watch`): `Name`, `Name[i]` (static array element), `Name.Member`, `Name[i].Member...`
(struct members; `UStructProperty::Struct` +0x5c, `UProperty::ArrayDim` +0x34, resolved once per class). A dynamic
array (`array<T>`, `UArrayProperty::Inner` +0x5c) is written as `N:e0;e1;...` with each element's components
comma-separated. Pseudo-column `@Class` (class name). With `-traceisa`, a property a class lacks is written as
`"<none>"` in as many columns as the header has for it.

### Event log (M3)
`frame,time,kind,actor,class,key,value`, one row per event, written as it happens (sound rows during the tick, the
rest after it; `time` = game time at the end of that tick):
- `input` — an input-script action fired before the tick (key = action, value = argument);
- `present` (dynamic actors at the first logged tick and after a level change: not `bStatic`, not brushes; value =
  Location), `spawn` (key = Owner, value = Location), `destroy`, `level` (the player's level changed, e.g. a cutscene
  `CHANGELEVEL`; key = the new package);
- `init` / `set` — a `-watch` path first seen / changed (value = exported text; struct components comma-separated),
  `snap` — a `!Path` snapshot;
- `playsound` / `stopsound` — every call of the natives `PlaySound` (264) / `StopSound` (568). Their `GNatives`
  entries (Core export) are wrapped: the wrapper reads, without evaluating, the first parameter's bytecode
  (`EX_ObjectConst` 0x20 + object, `EX_LocalVariable` 0x00 / `EX_InstanceVariable` 0x01 + property; else `?opNN`) and
  the second (`EX_ByteConst` slot, or `default`), logs key = sound, value = `fn=<calling script function> slot=..`, and
  calls the original exec function. FFrame layout: Node +4, Object +8, Code +0xc, Locals +0x10
  (`AActor::execPlaySound`, Engine.dll!0x10ace0);
- `hear` — the player's `ClientHearSound(Actor, Id, Sound, SoundLocation, Parameters)` event (seen by the
  ProcessEvent hook): a sound that passed `AActor::CheckHearSound` (Engine.dll!0x10a870: within radius, measured from
  the player's `ViewTarget` = the camera when set, line-of-sight or 0.6x radius). Value: `slot` ((Id>>1)&7),
  `nooverride` (Id&1), `vol` (Parameters.X/100), `radius` (as passed: 0 = default; the device uses 1600), `pitch`
  (Parameters.Z/100), `loc`, `id` (= ObjectIndex*16 + Slot*2 + bNoOverride, `execPlaySound`). With `-nosound` there is
  no audio device, so this is the full record of what the player would hear.

### Fire.dll and DEP (M3)
Fire.dll runs code inside its own `.data` section (RVA 0x15000; `UFireTexture::ConstantTimeTick` jumps to 0x16010),
which Windows' DEP stops with an execute access violation: Lev_Tut1 crashed when the lesson's `F_spark` fire texture
was first drawn (tick 7142), and this is also the Lev_Tut2 crash below. The launcher marks the module's writable,
non-executable sections `PAGE_EXECUTE_READWRITE` as soon as Fire.dll is loaded (`FixFireDep`, logged).

M3 golden traces: `scripts\m3_scripts.py` writes the input scripts to `work\ref\hp1\traces\m3\` (gesture paths from
`scripts\m3_gesture.py`), `scripts\m3_record.py` records each twice and checks that both the trace and the event log
are byte-identical (`_record.tsv`; command line and watch list in `scripts\m3_common.py`); see
`docs\specs\hp1-tut1-traces.md`.

M4.0 map smoke traces and level flow: `scripts\m4_smoke.py` records every HP1 map (600 ticks from load, every actor
with `-tracechanged`, event log + M3 watch list) twice into `work\ref\hp1\traces\m4_0\` and checks byte identity
(`_record.tsv`); `scripts\m4_summary.py` writes `_summary.tsv` and `<map>_digest.txt`; `scripts\m4_levelflow.py` lists
every map exit with the actor chain that fires it (`level_flow_static.tsv`); `scripts\m4_levelflow_run.py` fires each
exit in the launcher and records the level it travels to (`level_flow.tsv`, `flow\`). See `docs\specs\hp1-map-traces.md`.

M2 golden traces: `scripts\m2_scripts.py` writes the input scripts to `work\ref\hp1\traces\m2\`, `scripts\m2_record.py`
records each twice and checks that the two CSVs are byte-identical (`_record.tsv`); see `docs\specs\hp1-movement-traces.md`.

## Overlay file system
- Reads: a path inside `HP1\` is served from `work\ref\hp1\overlay\<same relative path>` if that file exists, else
  from `HP1\`. Directory listings are the union of both.
- Writes (create, append, copy, move, delete, mkdir): always into the overlay; append copies the original first. A
  write outside `HP1\` and the overlay is refused and counted ("refused writes" in the last log line).
- `appUserDir()` (Core.dll!0x74f90, normally `Documents\Harry Potter\`, created on first use) is pre-set to the overlay
  root, so `HP.ini`, `User.ini`, the save path and `SHOT` bitmaps land in `work\ref\hp1\overlay\` and the user's
  Documents folder is never touched.
- The log is `work\ref\hp1\overlay\System\HP.log` (also echoed to stdout).
- The DLL directory and working directory are `HP1\System` (`SetDllDirectoryW`, `SetCurrentDirectoryW`; appInit also
  calls `GFileManager->SetDefaultDirectory(appBaseDir())`), used read-only.
- Verify `HP1\` is untouched: hash it before and after (`work\ref\hp1\hp1_hashes_before.txt` / `_after.txt`).

## Platform interfaces (evidence in `src\ue1.h`)
`FMalloc` (10 slots, KnowWonder adds MemSize/SetTag/GetTag), `FOutputDevice`/`FOutputDeviceError`/`FFeedbackContext`
(1/2/6 slots, no data), `FFileManager` (14 slots), `FArchive` (21 slots incl. `StreamAr`, 0x30 bytes; unspecialised
slots forward to Core's own implementations), `FConfigCache` (19 slots; launcher-implemented, layout from call sites;
sections handed out as real `TMultiMap<FString,FString>` structures built exactly like Core's inline TMap so the
engine can modify them). Inspection helpers: `inspect\vtables.py` (exported vftables), `inspect\callsites.py`
(argument counts at the DLLs' virtual call sites), `inspect\slots.py` (same over the Ghidra decompiles).

## Renderers on Windows 11 (tested 2026-11-07, RTX 4090 laptop)
- **SoftDrv**: works windowed (DIB section). The engine `SHOT` command captures correctly.
- **D3DDrv** (D3D7 via ddraw): works windowed. The engine `SHOT` returns a magenta image (its ReadPixels does not see
  the presented frame); use `-gdishot`.
- Fullscreen (DirectDraw exclusive) crashed in `UWindowsViewport::ddSetMode` in the first test runs — it is now
  impossible by construction (see the owner rule).

## Lighting reference (M1)
```
rem 1. surface lists + geometry:   HP.Convert lighting   (work\convert\hp1\lighting\<map>_surfs.txt, _geom.bin, pages)
rem 2. original lightmaps for every map (windowed, exits by itself):
powershell -File tools\reflauncher\scripts\lmdump_all.ps1
rem 3. compare texel by texel:     HP.Convert lighting   (lighting_stats.csv, ref_* columns)
rem 4. lighting-only views of the original, then our render + agreement numbers:
reflauncher.exe -map=Lev_Tut1 -renderer=D3D -fixeddt=1/60 -nosound -exitafter=3490 -views=tools\reflauncher\scripts\views_Lev_Tut1.txt -whitetex -noactors -screencopy
python -I tools\reflauncher\scripts\lightview.py work
ef\hp1\shots\lighting\Lev_Tut1_v1.png
```
Lev_Tut1's intro cutscene ends at tick ~3461; earlier frames are letterboxed. Lev_Tut2 crashed in Fire.dll
(`UWetTexture::ConstantTimeTick`, execute access violation) independent of these options — DEP; fixed in M3 (see
"Fire.dll and DEP"), not re-tested on Lev_Tut2.

## Open problems
- `-cam` moves Harry, not the view: HP1 renders through its own camera actor (HPBase `BaseCam`/`CamTarget`), which
  follows Harry with lag. Use `-view`/`-views` (own frame from any viewpoint) for captures.
- The front-end splash advances on wall-clock time, so front-end runs are not repeatable under `-fixeddt`.
- `Localization: No localization: reflauncher.General.Product` warnings: Core localises by the exe name.

**Sound:** the launcher passes `-nosound` to the engine by default (owner rule 2026-11-13: test runs are silent); `-sound` turns this off.
