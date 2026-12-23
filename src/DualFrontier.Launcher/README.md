# DualFrontier.Launcher

## Purpose
The executable. `Program.Main` is the one composition root: it reads the distribution manifest,
creates the Vulkan runtime and the engine session, and draws what the simulation sends over the
presentation bridge.

## Boundaries
- References Application and Runtime only, and knows no game pack at compile time (B-5 in
  [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](../../docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md)).
- Who owns what and the shutdown order:
  [RESOURCE_OWNERSHIP_AND_LIFETIME](../../docs/architecture/RESOURCE_OWNERSHIP_AND_LIFETIME.md)
  sections 1 and 4.

## What the code does not show
- Building or publishing this project alone gives a manifest with no content beside it, and the
  process refuses to start. Mods and game assemblies arrive by the mod projects' build (F-81).
- Content assemblies are absent from the dependency file; `DistributionAssemblyProbe` resolves
  them. Its registration has no automated test (F-80).
- Input is drained every frame and thrown away, focus and resize events included.
- The session is disposed before the renderer: simulation and world go first, GPU after. An
  exception out of the main loop takes the same way: it is written to standard error, the session
  and the renderer are released, and then it ends the process. The atlas and the runtime are left
  to the process then. An exception before the main loop releases nothing in a ruled order.
- The tick command reaches an empty handler. A command type without a dispatch arm throws on
  the render thread.
- The camera assumes a 200 by 200 map. Pawn sprites come from a generated atlas, picked by a hash
  of the entity; the manifest's asset root supplies the compiled shaders.

## Tests
`tests/DualFrontier.Runtime.Tests`: `AmbientTintDispatchTests`,
`DistributionAssemblyProbeTests`, `MainLoopExitTests`, `RuntimeCompositionTests`.

---
register_id: DOC-F-SRC-LAUNCHER
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-05-23
last_modified: '2026-12-22'
content_language: en
next_review_due: post-Vanilla-mods-consumer-materialization closure
title: DualFrontier.Launcher — Production Launch Entry Point
review_cadence: phase-led
reviewer: Crystalka
last_review_date: '2026-12-22'
last_review_event: 'REV_5B: rewritten in the short form of a module document, each claim checked against the code.'
---
