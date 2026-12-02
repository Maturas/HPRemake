# Notice and disclaimer

## Unofficial fan project

HP Remake is an unofficial, non-commercial fan project. It is not affiliated with, endorsed by, sponsored by or
approved by Warner Bros. Entertainment Inc., Wizarding World Digital, Electronic Arts Inc., KnowWonder, Argonaut
Games, Warthog, J.K. Rowling, Unity Technologies or any other owner of the original games, their engines or the
*Harry Potter* brand.

*Harry Potter*, characters, names and related indicia are trademarks of and (c) Warner Bros. Entertainment Inc.
Harry Potter Publishing Rights (c) J.K. Rowling. *Unreal* is a trademark of Epic Games, Inc. PlayStation is a
trademark of Sony Interactive Entertainment Inc. All other trademarks are the property of their respective owners.
Names of games, studios and products are used only to identify the games this project is compatible with.

## No game data

This repository does not contain, and must never contain, any data from the original games: no executables,
packages, maps, textures, meshes, animations, sounds, music, videos, fonts, text or screenshots, and nothing
extracted or converted from them. The software reads the data at run time from a copy of each game that the user
owns and provides. Using this project requires your own legally obtained copies of the original games.

If you believe something in this repository infringes your rights, please open an issue (without attaching the
material) and it will be reviewed and removed promptly.

## No warranty

The software is provided "as is", without warranty of any kind. The authors are not liable for any claim, damages
or other liability arising from its use.

## Third-party components

| Component | Location | Licence |
|---|---|---|
| NVorbis (Ogg Vorbis decoder) | `src/Lib/ThirdParty/NVorbis/` | MIT, see `src/Lib/ThirdParty/NVorbis/LICENSE` |
| Cinzel, Cinzel Decorative, Alegreya Sans fonts (launcher UI) | `src/Unity/HPRemake/Assets/HPRemake/Runtime/Game/UI/Resources/HPRemake/LauncherFonts/` | SIL Open Font License 1.1, see `OFL.txt` in that folder |
| Unity packages (Input System, Netcode for GameObjects, Transport, URP, Test Framework, ...) | resolved by Unity from `src/Unity/HPRemake/Packages/manifest.json` | Unity Companion License / Unity terms; not redistributed here |
| xUnit, Xunit.SkippableFact, Microsoft.NET.Test.Sdk | NuGet packages referenced by the test projects | Apache 2.0 / MIT / MIT; not redistributed here |
