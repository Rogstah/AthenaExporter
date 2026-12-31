# AthenaExporter

A Windows console tool that exports Fortnite cosmetics from your own game installation into the folder layout used by [Ultimate Fortnite Modding Tool](https://github.com/notzyron/Ultimate-Fortnite-Modding-Tool) (UFMT).

## Features

| Type | ID | Exported |
|---|---|---|
| Skin | CID | Meshes, physics, textures, icons, lobby animation, settings file |
| Pickaxe | PID | Mesh, physics, textures, icons, swing/impact/ready sounds, settings file |
| Emote | EID | Animations, icons, loop/intro sounds, settings file |

- Finds Fortnite through the Epic Games Launcher
- Downloads AES keys and mappings automatically
- Lets you pick edit styles for skins and pickaxes
- Exports to an output folder of your choice

## Requirements

- Windows x64
- Fortnite installed
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Visual Studio 2026 (optional)

## Build

Run `build.bat`, or open `AthenaExporter.sln` and build **Release | x64**.

The executable is written to `AthenaExporter/bin/Release/net10.0/`.

## Usage

1. Start `AthenaExporter.exe` and choose an output folder.
2. Choose Emote, Skin or Pickaxe.
3. Enter the item ID and a codename (letters, digits and `_`).
4. Open the exported folder in UFMT. Do not press **Reimport**, as it deletes the generated settings file.

## Known limitations

- Color-only styles, particle effects and emote props are not exported
- Backpacks are not supported
- Dual pickaxes export the main hand only, and static-mesh pickaxes are not supported
- Hair without a color texture gets a flat color approximation
- Sounds using RAD Audio need `radadec.exe` in a `tools` folder next to the executable
- A Fortnite update can break parsing until the keys, mappings or CUE4Parse are updated

## Network access

The tool contacts `uedb.dev` and `fortnite-api.com` for keys and mappings, Epic's CDN for streamed assets, and GitHub for the vgmstream audio decoder. CUE4Parse may also download compression libraries on first start.

## Third-party software

- [CUE4Parse](https://github.com/FabianFG/CUE4Parse) is included as source, together with its prebuilt `CUE4Parse-Natives.dll`. It is licensed under Apache 2.0, see `CUE4Parse/LICENSE` and `CUE4Parse/NOTICE`.
- [vgmstream](https://github.com/vgmstream/vgmstream) is downloaded at runtime.

## Disclaimer

This project is not affiliated with or endorsed by Epic Games. Fortnite and its assets belong to Epic Games. No game assets or keys are included. Do not upload or redistribute exported files, and use the tool at your own risk in line with Epic's terms.
