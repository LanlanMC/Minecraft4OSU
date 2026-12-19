# Minecraft4OSU (osu! Minecraft Ruleset)

English | [简体中文](README.zh-CN.md)

> **Play Minecraft in osu!lazer!** ~~maybe also osu! in Minecraft?~~

Minecraft4OSU is a custom ruleset for **osu!lazer** that launches and embeds a Minecraft instance directly inside the osu!lazer viewport using an out-of-process native host (`Minecraft4OSU.Host.exe`).

## Overview

- **Out-of-process architecture**: Runs Minecraft inside a dedicated host process (`Minecraft4OSU.Host.exe`) managed via Win32 Job Objects and IPC so the JVM stays isolated from the osu!lazer process.
- **Low-overhead frame & input bridging**: Supports DXGI/OpenGL/Vulkan capture bridges with shared-memory fallback and SDL3/input ring routing.
- **Song Select integration**: Scans a `.minecraft` directory's `versions/` folder and surfaces installed instances in osu!lazer's Song Select screen (also reads PCL metadata when present).

## Requirements

- **OS**: Windows 10 x64 or above
- **osu!lazer**: Compatible with the `ppy.osu.Game` version configured in [`Directory.Build.props`](Directory.Build.props)
- **Runtime**: [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (builds are currently framework-dependent)
- **Minecraft**: An existing local `.minecraft` installation and compatible Java runtime (not included)

## Usage

1. Download or build both output files:
   - `osu.Game.Rulesets.Minecraft.dll`
   - `Minecraft4OSU.Host.exe`
2. Place **both** files into your osu!lazer `rulesets` directory (for example, `%APPDATA%\osu\rulesets\`).
3. Launch **osu!lazer** and switch the active ruleset to **Minecraft**.
4. Open the ruleset settings and point it to your `.minecraft` directory.
5. Open **Song Select** to browse and launch any detected instance from `<.minecraft>/versions/`.

## Building from Source

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Windows 10 x64 or above

### Standard Build (NuGet)

By default, the repository restores `ppy.osu.Game` and `ppy.osu.Framework` from NuGet with no external checkout required:

```bat
dotnet build Minecraft4OSU.slnx -c Release
```

Or use the included build script to compile the ruleset and publish the single-file host executable into `publish/`:

```bat
build.bat
```

Pass `/nopause` to skip the prompt at the end (useful in scripts or CI):

```bat
build.bat /nopause
```

The outputs will be placed in:

```text
publish/
├── osu.Game.Rulesets.Minecraft.dll
└── Minecraft4OSU.Host.exe
```

### Developing Against Local `osu` / `osu-framework` Source (Optional)

If you want to build against local checkouts of `osu` and `osu-framework` instead of NuGet packages, create a gitignored `Directory.Build.local.props` file in the repository root:

```xml
<Project>
  <PropertyGroup>
    <UseLocalOsu>true</UseLocalOsu>
    <LocalOsuFrameworkProject>$(MSBuildThisFileDirectory)..\osu-framework\osu.Framework\osu.Framework.csproj</LocalOsuFrameworkProject>
    <LocalOsuGameProject>$(MSBuildThisFileDirectory)..\osu\osu.Game\osu.Game.csproj</LocalOsuGameProject>
    <LocalRulesetsDeployDir>path\to\your\osu\rulesets\</LocalRulesetsDeployDir>
  </PropertyGroup>
</Project>
```

- You can temporarily force NuGet packages at any time with `-p:UseLocalOsu=false` (run `dotnet restore --force` when switching modes).

## License

This project is licensed under the [MIT License](LICENSE).

### Third-Party Notices

- [osu!](https://github.com/ppy/osu) & [osu-framework](https://github.com/ppy/osu-framework) — MIT License
- [Lib.Harmony](https://github.com/pardeike/Harmony) (`0Harmony.dll`, embedded at build time) — MIT License
- [PCL-CE](https://github.com/PCL-Community/PCL-CE) — Apache License 2.0 (referenced for Minecraft instance/launch metadata integration)

## Disclaimer

Minecraft4OSU is an independent, fan-made project and is **not** affiliated with, endorsed by, or associated with **Mojang Studios**, **Microsoft**, **ppy Pty Ltd** (osu!), or **PCL-Community** (PCL-CE).

- "Minecraft" is a trademark of Mojang AB / Microsoft Corporation.
- "osu!" is a trademark of ppy Pty Ltd.
- This repository does **not** contain or distribute any Minecraft game files, assets, launchers, or account credentials. You must own a legitimate copy of Minecraft and supply your own local installation.
