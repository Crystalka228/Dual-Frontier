# DualFrontier.Mod.Weather

World weather as a mod: it changes the weather on a fixed cadence, announces each change and
tints the scene to match. It is the reference for a regular mod that publishes and subscribes
to a type of a shared mod.

## Boundaries

It references `DualFrontier.Contracts` and the Weather contracts mod only. Its manifest declares
the publish and subscribe capabilities for the event
([MODDING](/docs/architecture/MODDING.md) sections 7 and 9).

## What the code does not show

- The game ships it switched off: it is no root mod of `game.manifest.json`, and the mod menu (F10) switches it
  on and off.
- The next weather depends only on the tick and the current weather. There is no random state.
- The weather state is one entity this mod creates. After a reload the mod adopts the existing
  entity, so the weather resumes and does not reset. The new instance paints it at its first tick, from the
  entity: it publishes no change, because the weather has not changed.
- On dispose it removes its tint, when this instance has painted one. Dropping the subscription alone would leave
  the last tint on the scene; and a version that was refused must leave the tint of the one that runs on.
- Its component carries no `[ModAccessible]`, so it has no capability token, and another regular
  mod cannot name its type.

## Tests

`tests/DualFrontier.Modding.Tests/Weather`: the whole mechanic and the capability gate.

---
register_id: DOC-F-MODS-WEATHER
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-12-22
last_modified: 2026-12-24
content_language: en
next_review_due: null
title: Mod Weather
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-24
last_review_event: 'UI_2A 2026-12-24: it takes back only its own tint and paints the weather it finds.'
reviewer: Crystalka
---
