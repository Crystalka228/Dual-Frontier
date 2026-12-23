# DualFrontier.Mod.Vanilla.Scenario

The vanilla game as a mod. It registers the game's components and systems, builds the
walkability grid, and seeds the starting colony that the distribution manifest describes.
Without a scenario in the manifest it refuses to initialize rather than invent one.

## Boundaries

It references game assemblies in `src/` besides `DualFrontier.Contracts`. This breaks the mod
reference rule ([KERNEL_ARCHITECTURE](/docs/architecture/KERNEL_ARCHITECTURE.md) section 4;
[ledger](/docs/LEDGER.md) F-100). Its build copies those assemblies beside the Launcher,
because a mod's load context cannot find them in the mod directory.

## What the code does not show

- Seeding runs from a world-seeder hook, outside the system graph. A seeding system would be a
  second writer of components that gameplay systems already own.
- The colony is seeded once, marked by a component of this mod's own. Terrain is scattered at every
  initialization, because the grid is new each time.
- Unloading leaves the colony entities in the world.
- The gameplay systems subscribe to the bus outside the mod's records, so unload does not
  remove those subscriptions ([ledger](/docs/LEDGER.md) F-102).
- A throw in one system, in its update or in an event handler, quarantines this mod, which stops
  all of the game's systems; only a line on standard error says so ([ledger](/docs/LEDGER.md) F-97).
- The presentation system compares the world with what it last drew, and does not subscribe to
  events. Only colonists are drawn; items are not.

## Tests

`ScenarioSeedingTests` and `ScenarioWaveGateTests` in
`tests/DualFrontier.Modding.Tests/Vanilla`.

---
register_id: DOC-F-MODS-VANILLA-SCENARIO
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-12-22
last_modified: 2026-12-22
content_language: en
next_review_due: null
title: Mod Vanilla Scenario
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-22
last_review_event: 'REV_5B: authored in the short module-document form against the code.'
reviewer: Crystalka
---
