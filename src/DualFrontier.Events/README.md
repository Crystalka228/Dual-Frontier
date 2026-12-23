# DualFrontier.Events

## Purpose
The event, command and query records of the game. `DualFrontier.Systems` publishes and subscribes
them. It is game code that still lives in `src/`.

## Boundaries
- References Contracts and Components only
  ([KERNEL_ARCHITECTURE](../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 3).
- An event is an immutable record.
- Delivery rules, and the intent then granted or refused model, are law in
  [EVENT_BUS](../../docs/architecture/EVENT_BUS.md) sections 2 and 8.

## What the code does not show
- There is one bus keyed by the event type. The folders and the genre getters on `IGameServices`
  route nothing.
- An event without `[Deferred]` runs its handlers on the publisher's thread, inside the
  publisher's call. A deferred one runs after the phase barrier, in the context the subscriber had
  when it subscribed. That is how one system asks another to write a component it may not write.
- Many records are placeholders: some declare no fields yet, and most are never published.
- `PawnMovedEvent`, `PawnStateChangedEvent` and `MoodBreakEvent` are published to nobody
  (F-86 in [the ledger](../../docs/LEDGER.md)).

## Tests
Delivery behaviour is pinned in `tests/DualFrontier.Core.Tests/Bus`.

---
register_id: DOC-F-SRC-EVENTS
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
title: DualFrontier.Events module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-22'
last_review_event: 'REV_5B: rewritten in the short form of a module document, each claim checked against the code.'
---
