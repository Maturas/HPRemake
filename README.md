# HP Remake

An unofficial, non-commercial fan remake of the early *Harry Potter* video games, rebuilt in Unity on a
deterministic C# simulation. The aim is faithfulness: the original gameplay code is ported class by class and
checked against recordings of the original games, so levels, puzzles, enemies and bosses behave as they did in
2001-2004. Modern additions (co-op, modern controls, widescreen, controller support) are optional and clearly
separated from the faithful code paths.

> **No game data is included.** This repository contains only source code, tools and documentation. To play, you
> need your own legally obtained copies of the original games. See [Legal](#legal) and [NOTICE.md](NOTICE.md).

## Games

| Game | Platform | Original developer | Status |
|---|---|---|---|
| Philosopher's Stone (2001) | PC | KnowWonder | **Complete**: playable start to finish |
| Chamber of Secrets (2002) | PC | KnowWonder | **Complete**: story playable to the credits |
| Prisoner of Azkaban (2004) | PC | KnowWonder | **In development**: Hogwarts Express and the early spell-challenge maps are playable; level select lists all 32 gameplay maps |
| Philosopher's Stone (2001) | PS1 | Argonaut | In development: parts of the story are playable (runs the original level scripts on a script VM) |
| Chamber of Secrets (2002) | PS1 | Argonaut | In development: early parts playable |
| PS2 versions, Quidditch World Cup | PS2 / PC | various | Planned / experimental, not playable |

## Screenshots

Captured from the remake running on the owner's own copies of the games. Each pair is the same moment of the same
level: **Faithful** is 800×600 with every modern option off (original 4:3 view, texture filtering, cut-scene border
and subtitles); **Modern** is 1920×1080 with Hor+ widescreen, anisotropic filtering, SMAA, bloom and the modern
subtitles with speaker names.

<table>
<tr><th width="40%">Faithful (800×600)</th><th>Modern (1920×1080)</th></tr>
<tr><td colspan="2"><b>Philosopher's Stone (PC)</b></td></tr>
<tr><td><img src="media/screenshots/hp1-dumbledore-faithful.jpg" alt="HP1, Dumbledore in the entrance hall, faithful"></td><td><img src="media/screenshots/hp1-dumbledore-modern.jpg" alt="HP1, Dumbledore in the entrance hall, modern"></td></tr>
<tr><td><img src="media/screenshots/hp1-hagrid-faithful.jpg" alt="HP1, Hagrid in the castle grounds, faithful"></td><td><img src="media/screenshots/hp1-hagrid-modern.jpg" alt="HP1, Hagrid in the castle grounds, modern"></td></tr>
<tr><td colspan="2"><b>Chamber of Secrets (PC)</b></td></tr>
<tr><td><img src="media/screenshots/hp2-dobby-faithful.jpg" alt="HP2, Dobby at Privet Drive, faithful"></td><td><img src="media/screenshots/hp2-dobby-modern.jpg" alt="HP2, Dobby at Privet Drive, modern"></td></tr>
<tr><td><img src="media/screenshots/hp2-willow-faithful.jpg" alt="HP2, the Whomping Willow, faithful"></td><td><img src="media/screenshots/hp2-willow-modern.jpg" alt="HP2, the Whomping Willow, modern"></td></tr>
<tr><td colspan="2"><b>Prisoner of Azkaban (PC)</b></td></tr>
<tr><td><img src="media/screenshots/hp3-express-faithful.jpg" alt="HP3, the Hogwarts Express compartment, faithful"></td><td><img src="media/screenshots/hp3-express-modern.jpg" alt="HP3, the Hogwarts Express compartment, modern"></td></tr>
<tr><td><img src="media/screenshots/hp3-clocktower-faithful.jpg" alt="HP3, the clock tower, faithful"></td><td><img src="media/screenshots/hp3-clocktower-modern.jpg" alt="HP3, the clock tower, modern"></td></tr>
<tr><td colspan="2"><b>Philosopher's Stone (PS1)</b>: faithful render mode (PS1 resolution, texels and dither) vs modern render mode</td></tr>
<tr><td><img src="media/screenshots/hp1ps1-intro-faithful.jpg" alt="HP1 PS1, intro, faithful render mode"></td><td><img src="media/screenshots/hp1ps1-intro-modern.jpg" alt="HP1 PS1, intro, modern render mode"></td></tr>
</table>

### Split-screen co-op

<table>
<tr><th>2 players</th><th>3 players</th></tr>
<tr><td><img src="media/screenshots/hp1-coop-2p.jpg" alt="HP1, two-player split screen"></td><td><img src="media/screenshots/hp1-coop-3p.jpg" alt="HP1, three-player split screen"></td></tr>
<tr><td colspan="2" align="center">Philosopher's Stone (PC): Harry, Ron and Hermione in the castle grounds</td></tr>
<tr><td><img src="media/screenshots/hp2-coop-2p.jpg" alt="HP2, two-player split screen"></td><td><img src="media/screenshots/hp2-coop-3p.jpg" alt="HP2, three-player split screen"></td></tr>
<tr><td colspan="2" align="center">Chamber of Secrets (PC): the castle grounds</td></tr>
<tr><td><img src="media/screenshots/hp2-pvp-duel.jpg" alt="HP2, Harry against Ron in a PvP duel"></td><td><img src="media/screenshots/hp3-coop-3p.jpg" alt="HP3, three-player split screen"></td></tr>
<tr><td align="center">PvP duel (experimental): Harry against Ron</td><td align="center">Prisoner of Azkaban (PC): the courtyard</td></tr>
</table>

## Features

- **Faithful simulation.** The game logic of the originals (UnrealScript in the PC games) is hand-ported to C#
  on top of generated scaffolding, running at a fixed 60 Hz tick. Rendering interpolates between ticks, so the
  frame rate is uncapped. Faithful lighting and rendering modes reproduce the original look.
- **Local co-op.** Up to 3 players in split screen. In HP1 and HP2, players 2 and 3 play Ron and Hermione with
  Harry's moves and spells. In HP3, players take the playable Harry, Ron and Hermione.
- **Online co-op.** Host or join by IP address (Unity Netcode for GameObjects / Unity Transport, default port
  7777), with client-side prediction. Local and online players can be mixed.
- **PvP duel (experimental).** Harry against Ron in local split screen or online.
- **Modern controls (optional).** Strafing movement, mouse look, casting while moving, an over-the-shoulder aim
  camera and a crosshair. Off by default; with it off the original control scheme runs unchanged.
- **Modern display options.** Widescreen, resolution and quality settings, full controller support, rebinding.
- **Launcher.** One program for all games, with per-game save slots, level select and a data-location screen
  where you point the remake at your own copy of each game.

Every intentional difference from the original is labelled in the code with a `Not the original (...)` comment.

## Legal

This is an unofficial fan project. It is **not affiliated with, endorsed by or sponsored by** Warner Bros.
Entertainment, Wizarding World Digital, Electronic Arts, KnowWonder, Argonaut Games, J.K. Rowling or any other
rights holder. *Harry Potter* and all related names, characters and indicia are trademarks of and (c) Warner Bros.
Entertainment Inc. All other trademarks belong to their respective owners.

- The repository contains **no game assets**: no textures, models, maps, sounds, music, videos, fonts or text
  taken from the games. The remake reads everything at run time from **your own installed copy** of each game.
- You must own the original games to use this project. Do not open issues or pull requests that contain game
  files, extracted assets or links to them; they will be removed.
- The project is non-commercial and must not be sold.

See [NOTICE.md](NOTICE.md) for the full notice and third-party licences.

## Requirements

- **Windows 10/11, 64-bit** (the tools and the player build are Windows-only today).
- **Unity 6000.5.8f1** (Unity 6), with the Windows Build Support (IL2CPP) module for player builds.
  IL2CPP player builds also need Visual Studio 2022 with "Desktop development with C++" (MSVC v143, Windows SDK).
- **.NET 9 SDK** (9.0.200 or later) for the engine-free libraries, the command-line tools and the tests.
- **Python 3.12** (optional): the analysis tools in `tools/` and the HP2 disc extractor.
- Your own copies of the games you want to play:
  - *Philosopher's Stone* PC (installed),
  - *Chamber of Secrets* PC (installed, or the original disc to extract with the tool below),
  - *Prisoner of Azkaban* PC (installed),
  - optional: the PS1 disc images (`.bin`/`.cue`) of *Philosopher's Stone* and *Chamber of Secrets*.

## Setup

### 1. Clone

```
git clone <this repository> HPRemake
cd HPRemake
```

### 2. Provide your game data

The remake never modifies your game files. It finds them in this order: the folder chosen in the launcher's
data-location screen, then a command-line switch, then an environment variable, then a folder with the default
name next to (or above) the repository / player build.

| Game | Default folder (in the repository root) | Command line | Environment variable |
|---|---|---|---|
| HP1 PC | `HP1\` (the install folder, containing `System\`, `Maps\`, ...) | `-hp1 <dir>` | `HPREMAKE_HP1` |
| HP2 PC | `work\hp2\install\` or `HP2\` (an install with `Maps\` and `System\`) | `-hp2 <dir>` | `HPREMAKE_HP2` |
| HP3 PC | `HP3\` (the install folder) | `-hp3 <dir>` | `HPREMAKE_HP3` |
| HP1 PS1 | `HP1_PS1\` (a folder holding the disc image) | launcher | - |
| HP2 PS1 | `HP2_PS1\` (a folder holding the disc image) | launcher | - |

All of these folders, and `work\`, are listed in `.gitignore` and must never be committed.

The simplest setup is to copy (or link) each installed game folder into the repository root as `HP1`, `HP2` and
`HP3`. You can also leave the games where they are and set the folders in the launcher (the setting is saved per
machine).

**HP2 from the disc.** If you only have the *Chamber of Secrets* disc (or an image of it) and no installation, the
clean-room InstallShield 6 extractor can unpack it without running the original installer:

```
python -I tools\hp2\iscab.py info    <disc>\setup\data1.hdr
python -I tools\hp2\iscab.py extract <disc>\setup\data1.hdr work\hp2
```

The game files end up in `work\hp2\install\`.

There is no separate conversion step for playing: the remake decodes the original packages (maps, textures,
meshes, sounds, music, videos) at run time from your copy. `HP.Convert` (below) only bakes and validates assets
for development and reports.

### 3. Build the libraries and run the tests (optional)

The engine-free libraries (`src/Lib`) double as Unity packages and as normal .NET projects:

```
dotnet build src\HPRemake.sln -c Release
dotnet test  src\HPRemake.sln -c Release
```

Build output goes to `build\` (outside `src\`). Tests that need game data are **skipped** automatically when the
data is not present, so the suite also runs on a machine without the games. Set the environment variable
`HP_AGENT=<name>` to give a build its own `build\obj\<name>` and `build\bin\<name>` folders.

### 4. Open the Unity project

Open `src\Unity\HPRemake` in Unity **6000.5.8f1**. The first import takes a while. The project references the
libraries in `src\Lib` as local packages (`Packages\manifest.json`), so there is nothing to copy. Open
`Assets\HPRemake\Scenes\Bootstrap.unity` and press Play: the launcher appears and shows which games it found.

### 5. Make a Windows player build

From the editor menu **HP Remake > M3 Build Windows player (release)**, or from the command line:

```
Unity.exe -batchmode -projectPath src\Unity\HPRemake ^
  -executeMethod HPRemake.EditorTools.M3Batch.BuildPlayer -buildOut build\player -quit
```

Options: `-buildBackend il2cpp|mono` (default IL2CPP), `-buildOut <dir>` (default `work\build\m3`). Start
`HPRemake.exe` from the output folder. Put (or link) your game folders next to the build, or set them in the
launcher.

## Command-line options (player and editor)

| Option | Effect |
|---|---|
| `-hp1 <dir>`, `-hp2 <dir>`, `-hp3 <dir>` | Use this copy of the game |
| `-local -game hp1\|hp2\|hp3 -map <Map> [-players 1-3]` | Start a level directly (local, optional split screen) |
| `-host [port] [-game hp2] [-map <Map>]` | Host an online session (default port 7777) |
| `-join [address]` | Join an online session (literal IP address) |
| `-pvplocal <arena>`, `-pvphost <arena> [-port n]` | Experimental PvP duel |
| `-launcher <screen>` | Open a launcher screen directly |
| `-mute` | Start with all audio muted |
| `-nodata` | Run as on a machine without any game data |
| `-settings <file>` | Use this settings file instead of the per-user one |
| `-screen-fullscreen 0 -screen-width W -screen-height H` | Unity's standard window options |

More switches exist for automated testing; see `GameApp.cs`.

## Command-line tools

| Tool | Purpose |
|---|---|
| `src/Tools/HP.Scaffold` | Generates the class scaffolding (`src/Lib/HP.Game.*/Generated/`) from the original packages; `--check` verifies it is up to date |
| `src/Tools/HP.Convert` | Decodes and bakes assets from a game copy and writes a zero-failure report (`list` shows commands) |
| `src/Tools/HP.Decompile` | UnrealScript bytecode decompiler for HP2/HP3, validated against HP1's shipped script source |
| `src/Tools/HP.Coverage` | All-maps smoke run and coverage reports (written under `work\`) |
| `tools/` (Python) | Format analysis and reference tools for each game (`tools/hp1`, `hp2`, `hp3`, `ps1`, `upkg`, ...) |
| `tools/reflauncher*` | Local research tools that run the original engine windowed to record reference traces (need your own install and MSVC) |

Run them with `dotnet run --project src\Tools\<Tool> -- <args>`. Everything they write goes under `work\`, which
is never committed. The Python tools default to the repository root; set `HPREMAKE_ROOT` to use another folder.

## Repository layout

```
HP1\ HP2\ HP3\ HP*_PS1\     your own game data (not in git)
work\                       extracted / converted data, logs, builds (not in git)
build\                      .NET build output (not in git)
src\
  HPRemake.sln              all .NET projects
  Lib\Unreal.Formats\       engine-free readers for Unreal packages (v61-v129), assets, audio and video codecs
  Lib\HP.Sim\               engine-free simulation core: actor model, fixed tick, collision, physics, snapshots
  Lib\HP.Fx\                engine-free effects
  Lib\HP.Game.HP1\ .HP2\ .HP3\   ported gameplay per game (Generated\ scaffolding + Ported\ hand ports)
  Lib\Psx.Formats\ Psx.Vm\  PS1 formats and the level-script VM
  Lib\ThirdParty\           bundled third-party libraries (see NOTICE.md)
  Tools\                    command-line tools
  Tests\                    xUnit tests (skip without game data)
  Unity\HPRemake\           the Unity project: presentation, UI, input, netcode, settings
tools\                      Python analysis tools, Ghidra scripts, reference launchers, publish script
```

## Testing

- `dotnet test src\HPRemake.sln` runs the format, simulation and "golden" tests. Golden tests compare the
  simulation against reference traces recorded from the original games; they need the game data and the
  recordings under `work\`, and skip otherwise.
- Unity EditMode and PlayMode tests are in `src\Unity\HPRemake\Assets\HPRemake\Tests` (Unity Test Runner).
- `dotnet run --project src\Tools\HP.Scaffold -- --check` (and `--game hp2|hp3`) verifies the generated
  scaffolding matches your copy of the game.

## Contributing

Contributions are welcome. Please:

- **Never commit game data** or anything extracted from it (textures, meshes, sounds, music, maps, videos, fonts,
  dialogue text, screenshots of the games). Generated files are produced locally from your own copy.
- Keep faithful code faithful: cite the original (`Package.Class.Function`) when porting, and mark every
  intentional change with a `// Not the original (...)` comment.
- Keep `src/Lib` engine-free (no `UnityEngine` references, C# 9) so it builds both in Unity and with the .NET SDK.
- Add or update tests; tests that need game data must skip when it is absent.
- Run `dotnet build` and `dotnet test` on `src\HPRemake.sln` before opening a pull request.

## License

The project's own code is licensed under the **GNU General Public License v3.0** (see [LICENSE](LICENSE)). This does not grant any rights to the original games or their
trademarks; see [Legal](#legal). Third-party components keep their own licences (see [NOTICE.md](NOTICE.md)).
