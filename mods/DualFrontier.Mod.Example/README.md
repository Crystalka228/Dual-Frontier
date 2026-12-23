# DualFrontier.Mod.Example

The reference mod for an author: the smallest mod with a component of its own and a system that
reads and writes it through the SDK. For an event shared between mods, read the Weather pair
instead ([MODDING](/docs/architecture/MODDING.md) section 9).

## Boundaries

`DualFrontier.Contracts` is its only reference, and a test pins that. Copy this shape.

## What the code does not show

- The game never loads it. Its project sets `DeployToLauncher` to false, so its build copies it to
  the test fixtures and not to the Launcher.
- Nothing detects a mod that tries to cast `IModApi` to its implementation, and nothing unloads
  a mod for it. The protection is structural: the type is internal to an assembly a mod does not
  reference ([MOD_OS_ARCHITECTURE](/docs/architecture/MOD_OS_ARCHITECTURE.md) section 4.5).

## Tests

`tests/DualFrontier.Modding.Tests/Sdk` loads it through the real pipeline and pins its
reference list. The test project builds this mod first, also when it is built alone.

---
register_id: DOC-F-MODS-EXAMPLE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-20
last_modified: 2026-12-22
content_language: en
next_review_due: null
title: Mod Example
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-22
last_review_event: 'REV_5B: rewritten in the short module-document form against the code.'
reviewer: Crystalka
---
