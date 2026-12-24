---
register_id: DOC-F-DISTRIBUTION
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: '2026-12-23'
last_modified: '2026-12-24'
content_language: en
next_review_due: null
title: DualFrontier.Distribution module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-24'
last_review_event: 'UI_2A 2026-12-24: the test of a restart from changed files; the pictures of the mod menu drawn anew.'
---

# distribution

## Purpose

Makes the folder the game is played from: the Launcher and what it needs, the game assemblies, the
root mods, the optional mods (Weather and its contracts: found, not started, switched on in the mod menu),
the game manifest, the shaders and the font atlas with the licences of its fonts. The folder starts wherever it is copied.

## Boundaries

- The only place that knows the Launcher and the mods at once, and it knows them for the build order
  only. The Launcher never learns of a mod
  ([GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](/docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md)
  section 2, rule B-5).
- Which mods belong to the game is said by `game.manifest.json`. The project repeats the list, because
  MSBuild needs project files. `OptionalMod` marks a mod that is shipped and is no root mod.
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

`tests/DualFrontier.Distribution.Tests`:

| Tests | What they hold | Needs |
| ----- | -------------- | ----- |
| `RootModListTests` | the two lists of root mods are one; every other mod of the project is marked optional | nothing |
| `DistributionFolderTests`, `GatheredFilesTests`, `RefusedPublishTests` | only the right folder is deleted; what makes no distribution is refused, and before anything is written. They run targets of a copy of the project | nothing |
| `Published/FolderContentTests` | the exact files (`PublishedFiles.cs` is the list), no part of the bridge in `dist/`, only the optional mods with `hotReload` | the published folders |
| `Published/OptionalModTests` | Weather goes into the running colony of `dist/` and out of it, and its load context is collected. It composes the engine of the test over the folder and starts no window | `dist/`, the native library |
| `Published/PlayerStartTests` | a copy of `dist/` outside the repository shows a colony that moves until its window is closed; each of the broken copies says in one line what is missing | `dist/`, Xvfb, the software Vulkan driver |
| `Published/MenuTests` | in a copy of `dist-devbridge/` the keys switch Weather on in the mod menu, it colours the sky, and they switch it off; it is restarted from changed files and runs on when the next ones are refused; a mod that breaks shows its mark and its reason. Three pictures | `dist-devbridge/` and the same |
| `Published/PictureTests` | a copy of `dist-devbridge/` after 60 ticks looks like the reference picture and ends cleanly | `dist-devbridge/` and the same |

- **They never publish.** A folder that is missing, of another commit, or older than a changed source proves
  nothing: its tests skip and name the command. The commit is read from the assemblies. A change under `native/`
  also needs the library built again, and that nobody checks.
- The suite workflow publishes both folders first, and fails when one of these tests was skipped.
- The real display and the real card are never used.

### The reference pictures

`Published/after-60-ticks.png` in the test project shows the whole map at camera zoom 0.2, drawn by the software
driver. A picture that differs is left beside the test assembly as `after-60-ticks.seen.png`, with the differing
pixels in `after-60-ticks.seen.difference.png`. Look at both first. When the change is wanted, draw the
reference again, from the root of the repository:

```
dotnet publish distribution -c Release -p:DevBridge=true
dotnet build tools/DualFrontier.DevBridge.Cli -c Release
alias df-devbridge='dotnet tools/DualFrontier.DevBridge.Cli/bin/Release/net10.0/DualFrontier.DevBridge.Cli.dll'
df-devbridge start --paused --launcher dist-devbridge
df-devbridge step 60
df-devbridge camera --zoom 0.2
df-devbridge shot --out tests/DualFrontier.Distribution.Tests/Published/after-60-ticks.png
df-devbridge stop
```

The seeds, the map and the number of colonists come from `game.manifest.json`, so a change there changes the
picture too.

The pictures of the mod menu lie beside it, compared in the same way: `menu.png`, `mark-of-a-fault.png` and
`menu-with-a-fault.png`. The camera looks beside the map, so they hold no colonist, and the language is fixed. After the
first three lines above, and a build of the solution for the mod that breaks:

```
P=tests/DualFrontier.Distribution.Tests/Published
export DUALFRONTIER_LANGUAGE=ru
df-devbridge start --paused --launcher dist-devbridge
df-devbridge camera --x -100000 --y -100000 --zoom 1
df-devbridge key F10; df-devbridge key Space; sleep 1
df-devbridge shot --out $P/menu.png
df-devbridge stop

cp -r dist-devbridge ../broken-game
cp -r tests/Fixture.FaultyMod/bin/Release/net10.0 ../broken-game/mods/FaultyPump
df-devbridge start --paused --launcher ../broken-game
df-devbridge camera --x -100000 --y -100000 --zoom 1
df-devbridge key F10; df-devbridge key Space; df-devbridge key Enter; sleep 1
df-devbridge step 5; sleep 8    # the notice of the change goes after six seconds
df-devbridge shot --out $P/mark-of-a-fault.png
df-devbridge key F10; sleep 1
df-devbridge shot --out $P/menu-with-a-fault.png
df-devbridge key Enter; sleep 1; df-devbridge stop
rm -r ../broken-game
```

The versions of the mods and their names stand in them, so a new version of one changes them.
