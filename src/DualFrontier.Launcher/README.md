# DualFrontier.Launcher

## Purpose
The executable. `Program.Main` is the one composition root: it reads the distribution manifest,
creates the Vulkan runtime and the engine session, and draws what the simulation sends over the
presentation bridge. [ModMenu](ModMenu/MODULE.md) is its one screen.

## Boundaries
- References Application and Runtime only (a build with `-p:DevBridge=true` also
  [DevBridge](../DualFrontier.DevBridge/README.md)), and knows no game pack at compile time (B-5 in
  [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](../../docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md)).
- Who owns what and the shutdown order:
  [RESOURCE_OWNERSHIP_AND_LIFETIME](../../docs/architecture/RESOURCE_OWNERSHIP_AND_LIFETIME.md)
  sections 1 and 4.

## What the code does not show
- Building or publishing this project alone gives a manifest with no content beside it, and the
  game says that it is incomplete. Mods and game assemblies arrive by the mod projects' build; the
  folder for a player is made by [distribution/](../../distribution/MODULE.md).
- Content assemblies are absent from the dependency file; `DistributionAssemblyProbe` resolves
  them, by the same rule (`DistributionAssemblies.PathFor`) by which the composer looks for them first.
- `InputRouter` gives input to the open screen (`IInputScreen`) and drops the rest; a closed screen sees first
  presses of keys only. The one screen is the mod menu, which F10 opens. The simulation stands still while the window has lost the focus;
  a window that never had it, and a game with an open bridge, run on.
- Every frame goes on with the mod menu after the input (`Program.BetweenFrames`). Nothing in the menu waits, so
  without that call it never opens and its commit never ends.
- The session is disposed before the renderer: simulation and world go first, GPU after. An
  exception out of the main loop takes the same way: it is written to standard error, the session
  and the renderer are released, and then it ends the process. The atlas and the runtime are left
  to the process then.
- A start that this computer or this folder does not allow (`CannotStartException`) is one line on
  standard error behind `[CANNOT START]`. In a source tree a second line can hold a hint for a developer.
  Both are written before anything is released, because a release can hang or end the process:
  `TryStart` writes them in the filter of its catch, and `Runtime.Create` and `EngineComposer.CreateSession`
  release in a `finally`. With a `catch` in their place the release would come first. Then the atlas and
  the runtime go, and the exit code is 1. `TryStart` catches no other exception: a defect before the main loop
  ends the process as a crash (exit code 134 on Linux), and what .NET still releases then is not promised.
- Exit code 0 follows the closing of the window. Exit code 2 is a refused command line, in a bridge
  build only.
- The language of the texts comes from the system, or from the variable `DUALFRONTIER_LANGUAGE` of the environment.
- The command line is not read, except in a build with `-p:DevBridge=true`: there it takes the flags of the
  development bridge and refuses everything else. `LauncherDevBridge` and every `DF_DEVBRIDGE` block in
  `Program` are absent from a normal build. The bridge opens before the loop starts and is served once
  before every frame; it closes after the last frame and before the session.
- The tick command reaches an empty handler. A command type without a dispatch arm throws on
  the render thread.
- `LauncherRenderer.Screen` is what is drawn over the game; null draws nothing. The main loop sets it right before each
  picture, behind the bridge, whose input can open the menu too. The files it needs are read
  during the start, which refuses a game without them.
- The camera shows the whole map; its size comes from the scenario of the manifest (`MapView`). Pawn sprites come from a generated atlas, picked by a hash
  of the entity; the manifest's asset root supplies the compiled shaders. It is looked for from the
  directory of the manifest upwards, and the manifest from that of the program, whatever the working
  directory is. A distribution has both side by side. One that lacks its assets still finds those of a
  repository around it, so try a distribution outside the repository.

- Every line goes through the engine log ([Core](../DualFrontier.Core/README.md)). It puts lines out on a thread
  of its own, so who writes one before a step that can end the process flushes the log first.

## Tests
`tests/DualFrontier.Runtime.Tests`: `AmbientTintDispatchTests`,
`DistributionAssemblyProbeTests`, `Input/InputRouterTests`, `MainLoopExitTests`, `MenuFrameTests`, `RuntimeCompositionTests`, `StartRefusalTests`,
and `LauncherStartTests`, which starts the Launcher in a folder of its own.
`tests/DualFrontier.Modding.Tests/Screen`: the mod menu.
`tests/DualFrontier.DevBridge.Tests`: that a normal build has no development bridge.

---
register_id: DOC-F-SRC-LAUNCHER
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-05-23
last_modified: '2026-12-23'
content_language: en
next_review_due: post-Vanilla-mods-consumer-materialization closure
title: DualFrontier.Launcher — Production Launch Entry Point
review_cadence: phase-led
reviewer: Crystalka
last_review_date: '2026-12-23'
last_review_event: 'UI_1 2026-12-23: the engine log; where input goes, and the menu in the frame; the mod menu and its language.'
---
