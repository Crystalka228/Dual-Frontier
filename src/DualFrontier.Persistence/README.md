# DualFrontier.Persistence

## Purpose
Snapshot records and codecs for save data: tile run-length encoding, float quantisation, entity
index ranges and a string pool. All of it works on bytes in memory and does no I/O.

## Boundaries
- References Contracts and Components only
  ([KERNEL_ARCHITECTURE](../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 3).
- The save format is not law yet:
  [PERSISTENCE_SNAPSHOT_CONTRACT](../../docs/architecture/PERSISTENCE_SNAPSHOT_CONTRACT.md) is a
  draft.

## What the code does not show
- No project in `src/` or `mods/` references this one. `SaveSystem` in Application does not use
  it, and its `Save` and `Load` throw. The game cannot save.
- `DfCompressor.Compress` and `Decompress` throw `NotImplementedException`.
- `Version` is lost: the encoded form carries indices only, `DecodeRanges` returns version 0, and
  whoever restores an entity must give it a version through its world.
- `EncodeRanges` silently skips ids whose index is zero or less.
- Quantisation clamps to 0..1 and truncates, so a round trip loses up to 1/255.
- The encoded tile map carries no dimensions; the caller keeps width and height.
- The string pool throws when it is full rather than losing data.

## Tests
`tests/DualFrontier.Persistence.Tests`.

---
register_id: DOC-F-SRC-PERSISTENCE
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
title: DualFrontier.Persistence module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-22'
last_review_event: 'REV_5B: rewritten in the short form of a module document, each claim checked against the code.'
---
