# DualFrontier.Mod.Weather.Contracts

The shared mod that owns the weather vocabulary, so that every mod reacting to weather sees the
same event type. It runs no code.

## Boundaries

It is `kind: shared` and references only `DualFrontier.Contracts`. A regular mod may not export
an event type, which is why the event lives here and not in the Weather mod
([MODDING](/docs/architecture/MODDING.md) section 9).

## What the code does not show

- A mod that publishes or subscribes to the event must list this mod in `dependencies` and
  declare the capability under this mod's id.
- The assembly is named after the mod id; the loader cannot find it under another name.
- The shared load context is not collectible: once loaded it stays until the game ends, also when the Weather mod
  is switched off, and a new version needs a new process.

## Tests

`tests/DualFrontier.Modding.Tests/Weather`. `tests/Fixture.WeatherGateNegative` is a mod
that publishes the event without declaring it, and the runtime gate must refuse it.

---
register_id: DOC-F-MODS-WEATHER-CONTRACTS
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-12-22
last_modified: 2026-12-23
content_language: en
next_review_due: null
title: Mod Weather Contracts
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-23
last_review_event: 'UI_1 2026-12-23: the game ships it, switched off.'
reviewer: Crystalka
---
