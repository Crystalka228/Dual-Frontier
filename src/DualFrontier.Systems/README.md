# DualFrontier.Systems

## Purpose
The gameplay systems. The vanilla scenario mod registers some of them where they stand; the rest
are placeholders for later game slices. It is game code that still lives in `src/`.

## Boundaries
- References Contracts, Core, Components and Events
  ([KERNEL_ARCHITECTURE](../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 3).
- A system declares what it reads and writes, and each component type has one writer
  ([THREADING](../../docs/architecture/THREADING.md) section 4). No `async` (section 8).

## What the code does not show
- The scenario mod registers the pawn systems except `SkillSystem`, and `InventorySystem` and
  `HaulSystem`. No mod registers anything from `Combat/`, `Magic/` or `Faction/`, nor
  `CraftSystem`, `SkillSystem` or `MapSystem`.
- Most unregistered systems have an empty `Update`: they run nothing if registered. Some handlers
  in `Combat/` and `Magic/`, and the lease registry, throw `NotImplementedException`.
- `ConsumeSystem` and `SleepSystem` cannot write `JobComponent`. They publish deferred events that
  `JobSystem` handles.
- Systems that subscribe do it through `SystemBase.Services`, past every record, so unloading
  their mod leaves the handlers on the bus (F-102).
- They are mod systems: a throw quarantines the whole scenario mod, and only a line on
  standard error shows it (F-97).
- `MovementSystem` assumes a 200 by 200 map whatever the manifest says (F-104). Its draws come
  from `Services.Random`, keyed by the world seed, the system, the tick and the entity.
- `HaulSystem` moves a stored stack to another storage as data; no pawn walks. With no storage
  seeded, it and `InventorySystem` have nothing to do.
- State a system keeps in fields lives and dies with the instance.

## Tests
`tests/DualFrontier.Modding.Tests` (`Vanilla/`, `Loop/`) runs them through the real mod pipeline.
`tests/DualFrontier.Systems.Tests` holds only a storage smoke test.

---
register_id: DOC-F-SRC-SYSTEMS
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-20
last_modified: '2026-12-22'
content_language: en
next_review_due: null
title: DualFrontier.Systems module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-22'
last_review_event: 'REV_5B: rewritten in the short form of a module document, each claim checked against the code.'
---
