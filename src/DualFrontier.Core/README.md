# DualFrontier.Core

## Purpose

The managed half of the running engine: the system scheduler with its dependency graph, the
per-thread execution context, the domain event bus, the seeded random service, the
capability ledger and the engine log.
Application composes it; game systems derive from `SystemBase`. Entity storage is not here, it is
`NativeWorld` in Core.Interop.

## Boundaries

- It references Contracts and Core.Interop only, and names no game type (boundary law B-1,
  [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](../../docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md) section 2).
  Its `InternalsVisibleTo` grant to the game library Systems is the known exception named there.
- Most of it is internal. A mod reaches the engine through Contracts, never through this assembly.

## What the code does not show

- One bus is live. The genre properties of `IGameServices` return the same object over one
  `DomainEventBus` ([EVENT_BUS](../../docs/architecture/EVENT_BUS.md) sections 1 and 4).
- The bus remembers the delivery mode of an event type weakly and drops the type's subscriber list
  with its last subscriber. The unload of a mod removes all its handlers, also those subscribed through
  `SystemBase.Services`. Every strong container
  of `Type` in `src/` is listed, with its reason, by `StrongTypeContainerMetaTests`.
- A synchronous handler runs on the publisher's thread, inside a parallel phase, under the
  publisher's execution context. A handler subscribed through `SystemBase.Services` therefore sees
  the publisher's world and identity. One subscribed through `IModApi` or `ISystemContext` runs
  under its own captured context. Handlers must not block.
- `[Deferred]` events wait for the end of the current phase; one published during that flush waits
  for the next.
- Chance comes from `IGameServices.Random`. A draw depends on the world seed, the system's type,
  the tick and the entity, so no stream position exists to be saved
  ([TIME_AND_CONSISTENCY_MODEL](../../docs/architecture/TIME_AND_CONSISTENCY_MODEL.md) section 6).
  Only systems under `src/` reach it. A `GameServices` built without a tick reader counts flushes
  instead, so a session passes one.
- Subscribing an equal delegate twice does nothing within one load of one mod; two loads are two
  subscribers. A system that subscribes owes an `Unsubscribe` in `OnDispose`; the gameplay systems do
  not do it, and the unload of their mod does.
- One component type has one writer across the whole graph, and a second system of the same type
  is rejected at build.
- `Services` and `NativeWorld` work only on a thread the scheduler set up. An `await` inside a
  system loses the context.
- A fault in a mod system, in `Update` or in an event handler, quarantines the mod until it is
  unloaded. A core fault is written to standard error and rethrown
  ([CONCURRENCY_AND_MEMORY_MODEL](../../docs/architecture/CONCURRENCY_AND_MEMORY_MODEL.md) section 7).
- `Diagnostics/EngineLog` is the only way to the console in `src/`; `ConsoleMetaTests` holds that and names
  the exceptions. A write never waits and never throws, inside a tick too. Whoever writes what may be the last
  word of the process calls `Flush`. The last 1000 entries stay readable.
- The capability ledger starts empty: the engine owns no component or event type. Its rows are kept by
  owner and load, and a hidden load answers nobody but itself.
- Contexts, fault reports, handlers and queued events carry the number of the load of their mod. It is 0
  for the core and where the host gives none.
- `SpatialGrid` has no user in production. Native component ids are issued in Core.Interop.

## Tests

`tests/DualFrontier.Core.Tests`, under `Bus`, `Diagnostics`, `Randomness` and `Scheduling`. Mod fault routing and the ledger
are pinned in `tests/DualFrontier.Modding.Tests`.

---
register_id: DOC-F-SRC-CORE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-20
last_modified: 2026-12-24
content_language: en
next_review_due: null
title: DualFrontier.Core module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-24
last_review_event: 'UI_2A 2026-12-24: contexts, handlers, events and capability rows know the load of their mod, and the pipeline gives it.'
---
