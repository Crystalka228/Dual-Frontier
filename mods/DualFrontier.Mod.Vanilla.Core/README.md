# DualFrontier.Mod.Vanilla.Core

The shared mod of the vanilla set. It gives the domain mods one common type identity for
the slice vocabulary and for the text each of them logs at load.

## Boundaries

It is `kind: shared`: it has no `IMod` entry point, and it references only
`DualFrontier.Contracts` ([MOD_OS_ARCHITECTURE](/docs/architecture/MOD_OS_ARCHITECTURE.md)
section 5).

## What the code does not show

- The assembly is named after the mod id, not after the project. The loader derives the file
  name from the id, and another name cannot load.
- The shared load context is not collectible: a shared mod stays loaded until the process ends.
- The slice text is a method and not a `const` on purpose. A constant would be copied into each
  consumer, and the load would then prove nothing about the shared type.

## Tests

`VanillaSliceLoadTests` in `tests/DualFrontier.Modding.Tests/Vanilla` loads it with the
slices. Build the solution first: the test project has no build edge to these mods.

---
register_id: DOC-F-MODS-VANILLA-CORE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-XX
last_modified: 2026-12-22
content_language: en
next_review_due: null
title: Mod Vanilla Core
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-22
last_review_event: 'REV_5B: rewritten in the short module-document form against the code.'
reviewer: Crystalka
---
