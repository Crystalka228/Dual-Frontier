# Application / Loop

## Purpose

Builds one engine session and owns its life: `EngineComposer` assembles the parts and loads the
distribution's root mods, `GameLoop` ticks the scheduler on its own thread at a fixed step, and
`EngineSession` takes it all down.

## Boundaries

- The composer builds engine parts and names no game type. A root mod that is missing, duplicated
  or fails to load is fatal; no partial game starts. Files that are missing,
  unreadable or of the wrong version are a `CannotStartException`. Whatever else keeps a root mod from
  loading is a defect and an `InvalidOperationException`, which must end the process as one.
- A session that is refused is released in a `finally`: the host says why in the filter of its catch, before
  the release.
- Before the first root mod loads, the composer reads the references of the root mods from their
  metadata and names every assembly that neither the host, the distribution root nor a shared mod of the
  set can give (`DistributionAssemblies`). Assemblies of the distribution are followed to their own
  references. Nothing is loaded for it.
- The shutdown order is law: K-L20 and
  [RESOURCE_OWNERSHIP_AND_LIFETIME](../../../docs/architecture/RESOURCE_OWNERSHIP_AND_LIFETIME.md) section 4.

## What the code does not show

- The session owns the native world. It dies last among the session's parts and before the GPU,
  because the world releases its compute pipelines while the device is still alive. The host
  calls `session.Dispose` before it shuts the renderer down.
- Shutdown first stops the thread and waits for the pipeline, with one deadline for both waits. A
  missed wait ends the process with no teardown. A world that refuses destruction ends it too,
  after the mods, native scheduler and bus are gone.
- Shutdown writes to standard error: a line for each warning of an unload, and at the end one line
  with the number of dropped events, unloaded mods and warnings. The last line is absent when a
  step ended the process. The exit code does not change with it (LEDGER F-98).
- There is no retry: a second `Dispose` does nothing, even after a step threw. Use after
  disposal is not detected: `Controller` still reaches the pipeline of a destroyed world.
- Cancelling the loop ends it after the tick or the work item in progress, also inside a catch-up
  batch. Work that waits then is refused, and so is everything posted later.
- The pause has three owners: the engine (the mod menu), the development bridge and the lost focus of the
  window. The simulation runs only while none holds it. The focus hinders neither a step nor the reading of the
  world. `SetPaused` is the hold of the engine: it returns at once and
  does not wait for the tick in progress. `LoopHold`, through which the mod menu takes it, knows when that
  tick has ended, by work it posts behind the pause. The bridge pauses from posted work, so its answer means
  that no tick is running.
- `GameLoop.Post` runs work on the simulation thread between two ticks, paused or not. After about
  a third of a step of such work the loop goes on to the next tick. The loop looks for work and for a
  pause in one volatile word, in each gap; work can wait up to one step, because the loop sleeps
  and nobody wakes it.
- While mods are edited the main thread owns the world. `EngineProbe.TryGetWorld` refuses then, but
  a work item that had begun before the menu opened still runs to its end, like a tick.
- `EngineSession.OpenProbe` keeps nothing until it is called for the first time.
- `SimulationStateController` sets a flag of its own; with no pipeline initialised, "quiescent"
  is true at once.
- An exception that escapes the scheduler ends the process, also out of a step; `TickThrew` tells
  the work that asked for the step. A throw of posted work goes to its sender and the loop goes on.
- What the start did not stop for, warnings and manifests that cannot be read, is written and kept
  (`EngineSession.Start`).
- `EngineHealth` records a mod at fault until it is unloaded. Only the probe
  reads it; the player sees the fault in the mod menu, which asks `EngineSession.ReadFaults`.
- A root mod is found in the `mods` folder of the distribution root. Building the Launcher alone
  leaves that folder empty; build the solution, or publish [distribution/](../../../distribution/MODULE.md).

## Tests

`tests/DualFrontier.Modding.Tests/Loop` (composition and the shutdown transaction) and
`tests/DualFrontier.Application.Tests/Loop`.

---
register_id: DOC-F-SRC-APPLICATION-LOOP
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-20
last_modified: 2026-12-23
content_language: en
next_review_due: null
title: Application Loop submodule
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-23
last_review_event: 'UI_1 2026-12-23: the hold of the mod menu, and what the start found; the focus holds the pause.'
---
