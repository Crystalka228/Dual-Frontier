# DualFrontier.Components

## Purpose
The component structs of the game: pawn, item, building, combat, magic, world and shared data.
Systems read and write them; the vanilla scenario mod registers most of them. It is game code that still
lives in `src/`.

## Boundaries
- Data only. Behaviour belongs to systems.
- References Contracts and Core.Interop, the latter for the native string, map and set types
  ([KERNEL_ARCHITECTURE](../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 3).
- `[ModAccessible]` states what a mod may declare on a component
  ([MOD_OS_ARCHITECTURE](../../docs/architecture/MOD_OS_ARCHITECTURE.md), the capability model).

## What the code does not show
- The engine registers none of these types. The scenario mod does, except `FactionComponent` and
  `WorkbenchComponent`. A type nobody registered gets an id under `kernel` on first use.
- A `default` value or a fresh array element skips field initialisers: a `MindComponent` made that
  way has zero mood and a zero break threshold.
- `StorageComponent` holds native containers. A `default` one has no valid map, reports itself not
  full and has a total of zero. `Capacity` bounds the number of item kinds, not the quantity.
- The scenario seeds no storage, so no `StorageComponent` exists in the shipped colony.
- A consumable with no charges left is skipped by `ConsumeSystem`, not destroyed.
- No system reads `ReservationComponent`.
- Native containers and strings belong to the world, not to the entity that carries them
  ([RESOURCE_OWNERSHIP_AND_LIFETIME](../../docs/architecture/RESOURCE_OWNERSHIP_AND_LIFETIME.md)
  section 2.2).

## Tests
`tests/DualFrontier.Core.Interop.Tests` (the component tests and the vanilla round trip).

---
register_id: DOC-F-SRC-COMPONENTS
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
title: DualFrontier.Components module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-22'
last_review_event: 'REV_5B: rewritten in the short form of a module document, each claim checked against the code.'
---
