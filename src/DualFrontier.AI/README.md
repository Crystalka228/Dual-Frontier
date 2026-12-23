# DualFrontier.AI

## Purpose
Behaviour a pawn can be given: A* pathfinding, behaviour-tree nodes and jobs. It is game code that
still lives in `src/`. The only production consumer is the vanilla scenario mod, which builds the
grid and the pathfinder and hands the pathfinder to movement.

## Boundaries
- References Contracts and Components only
  ([KERNEL_ARCHITECTURE](../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 3).
- AI takes what it needs as arguments. It is handed no world and no bus.
- Where each part ends up:
  [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](../../docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md)
  section 3.

## What the code does not show
- Nothing in production constructs a behaviour-tree node or a job. Of the jobs only `JobMeditate`
  runs; the others throw `NotImplementedException`.
- `Selector` and `Sequence` remember which child was running, so one tree instance serves one pawn.
- `TryFindPath` returns false both when there is no path and when it stops at its iteration cap.
  A caller cannot tell the two apart.
- A found path leaves out the start cell and ends at the target.
- The grid is built and scattered by the scenario mod when it initialises. A fresh `NavGrid` is
  wholly passable.

## Tests
No test names a type of this project.

---
register_id: DOC-F-SRC-AI
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-XX
last_modified: '2026-12-22'
content_language: en
next_review_due: null
title: DualFrontier.AI module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-22'
last_review_event: 'REV_5B: rewritten in the short form of a module document, each claim checked against the code.'
---
