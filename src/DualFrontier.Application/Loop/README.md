# Application / Loop

## Purpose

Builds one engine session and owns its life: `EngineComposer` assembles the parts and loads the
distribution's root mods, `GameLoop` ticks the scheduler on its own thread at a fixed step, and
`EngineSession` takes it all down.

## Boundaries

- The composer builds engine parts and names no game type. A root mod that is missing, duplicated
  or fails to load is fatal; no partial game starts.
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
- Cancelling the loop ends it after the tick in progress, also inside a catch-up batch.
- Pausing sets a flag and returns. It does not wait for the tick in progress, nor for the
  catch-up batch it belongs to.
  `SimulationStateController` likewise sets a flag; with no pipeline initialised, "quiescent"
  is true at once.
- The loop has no `catch`: an exception that escapes the scheduler ends the process.
- `EngineHealth` records a quarantined mod until the mod is unloaded. Nothing in the engine or host
  reads it; the player sees the fault on standard error only (LEDGER F-97).
- A root mod is found in the `mods` folder of the distribution root. Building the Launcher alone
  leaves that folder empty; build the solution (LEDGER F-81).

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
last_modified: 2026-12-22
content_language: en
next_review_due: null
title: Application Loop submodule
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-22
last_review_event: 'REV_5B 2026-12-22: rewritten in the short module form.'
---
