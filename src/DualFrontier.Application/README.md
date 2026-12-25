# DualFrontier.Application

## Purpose

Composes the engine and runs it: the session, the fixed-step loop, the mod pipeline and the
one-way bridge to presentation. The Launcher is its host. The game reaches it only as mods.

## Boundaries

- It references Contracts, Core and Core.Interop only. No game type, by reference or by name:
  boundary law B-1 and B-5,
  [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](../../docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md) section 2.
  Pathfinding, seeding and gameplay systems arrive from mods.
- It knows no renderer. Domain threads only enqueue commands on `PresentationBridge`; the host's
  main thread drains them. Commands are plain data and hold no component.
- Loading and the loop are described in [Loop](Loop/README.md) and [Modding](Modding/README.md).

## What the code does not show

- The Launcher's handler for the tick counter is a silent stub: the loop enqueues
  `TickAdvancedCommand` every tick and nothing draws it.
- `SaveSystem` looks like an implementation: `Save` and `Load` both throw. Application does not
  reference Persistence.
- No input reaches it but the focus of the window, which holds the pause of the loop.
- `BusFacade` is dormant: it is never constructed, and its native dispatch switch is off.
  `ManagedBusBridge` does run: the loop drains the native background tier through it and
  shutdown clears the native bus. Production registers no native subscriber
  ([EVENT_BUS](../../docs/architecture/EVENT_BUS.md) section 4).
- The native system graph is empty in production: the engine has no systems of its own and the
  pipeline rebuilds only the managed graph. Nothing registers the native-to-managed scheduler
  callback either (LEDGER F-70).
- No layer is ever registered with `CompositionFramework`.
- The distribution manifest loader refuses an unknown key and a missing field, as a start the folder
  does not allow (`CannotStartException`). The manifest is looked for from the directory of the program
  upwards; a failure names every place.
- `Settings` keeps the values of the player in one file outside the folder of the game (`SettingsStore`). Only
  `SettingsPlace` names the folders of a user; the store gets its folder handed in, and without one it reads and
  writes nothing. No setting refuses a start: what cannot be used takes its default with a warning. A write puts
  only what changed into the file as it is then, so keys of a newer version and changes of another program stay.
  The chosen mods and the records are merged mod by mod. A `settings.json` that is a link stays one, and the file behind
  it is written.
  No host makes a store yet.

## Tests

`tests/DualFrontier.Application.Tests` (bridge, display, simulation state) and
`tests/DualFrontier.Modding.Tests` (session, pipeline, manifest, settings).

---
register_id: DOC-F-SRC-APPLICATION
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
title: DualFrontier.Application module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24: the settings of the player.'
---
