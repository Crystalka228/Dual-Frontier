---
register_id: DOC-F-DISTRIBUTION
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: '2026-12-23'
last_modified: '2026-12-23'
content_language: en
next_review_due: null
title: DualFrontier.Distribution module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-23'
last_review_event: 'DIST_1 2026-12-23: written with the module.'
---

# distribution

## Purpose

Makes the folder the game is played from: the Launcher and what it needs, the game assemblies, the
root mods, the game manifest and the shaders. The folder starts wherever it is copied.

## Boundaries

- The only place that knows the Launcher and the mods at once, and it knows them for the build order
  only. The Launcher never learns of a mod
  ([GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](/docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md)
  section 2, rule B-5).
- Which mods belong to the game is said by `game.manifest.json`. The project repeats the list, because
  MSBuild needs project files.
- What a mod consists of is said by `mods/Directory.Build.targets`, for this folder and for a development
  build alike.
- No code, no installer, no archive, no signing. It does not run CMake.

## Commands

From the root of the repository, after the native library
([DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md) section 3, build commands):

| Command | Result |
| ------- | ------ |
| `dotnet publish distribution -c Release` | `dist/`, for a computer that has the .NET 10 runtime |
| `dotnet publish distribution -c Release -r linux-x64 --self-contained` | `dist/` with a .NET runtime of its own |
| `dotnet publish distribution -c Release -p:DevBridge=true` | `dist-devbridge/`, with the development bridge; needs the library of the bridge |

The game is `DualFrontier.Launcher` in that folder. Both folders are ignored by git.

## What the project file does not show

- **Each publish deletes the folder first**, and only when everything to put into it exists. A folder
  without `game.manifest.json` is not deleted but refused, unless it is empty.
- **The two forms share `dist/`.** The last publish decides which one it is.
- **The bridge cannot get into `dist/`.** Builds with and without it share `bin/` and `obj/`, so what an
  earlier build left there is never taken: `--no-build` is refused, and so is a Launcher or a dependency file
  of the other kind. Do not publish both kinds at once.
- An output folder (`-o`) is refused. Copy the result instead.
- Without the native library the error comes after the build of the managed projects, because the
  Launcher is asked for it.
- The first self-contained publish fetches the runtime from the package source.
- A folder for another operating system or processor is refused: the kernel is built for the system it is built on.
- The folder is not everything: a player also needs a Vulkan driver and the X libraries that the root
  [README](/README.md) names. A .NET runtime in a home directory is found only through `DOTNET_ROOT`.
- A build of the solution builds this project too, to an empty assembly, and assembles nothing.

## Tests

`tests/DualFrontier.Distribution.Tests`: `RootModListTests` holds the two lists of root mods together,
`DistributionFolderTests` that only the right folder is deleted. They run single targets on a copy of the
project and need no built game.
