# Application / Modding

## Purpose

Loads, validates, registers and unloads mods. `ModIntegrationPipeline` is the production path;
`ModMenuController` is the editing session over it, which no host drives yet.

## Boundaries

- A mod works through `IModApi` and Contracts
  ([MOD_OS_ARCHITECTURE](../../../docs/architecture/MOD_OS_ARCHITECTURE.md) sections 1 and 4).
- The mod load context does not wall anything off: whatever is not a shared mod assembly resolves
  from the default context. What keeps engine internals out of reach is what a mod project
  compiles against and C# visibility (section 1.4 of that law;
  [KERNEL_ARCHITECTURE](../../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 4).
- The pipeline knows no game type.

## What the code does not show

- `Apply` and unload refuse while the pipeline's running flag is set. That flag is not the loop:
  pausing returns before the simulation thread has stopped ticking (see [Loop](../Loop/README.md)).
- A failed batch leaves things behind. After `Initialize`, rollback removes every mod's systems,
  not only the batch's, and keeps the rejected mods' subscriptions, managed stores, API entries and
  sub-schedulers; `OnDispose` never runs (LEDGER F-83).
- A throw from the scheduler rebuild or a world seeder comes after the mods are active and has no
  rollback (LEDGER F-82, F-87).
- World seeders run once, outside the graph, after the commit.
- The shared context is never unloaded; a resident shared mod is reused on the next `Apply`.
- A manifest with no capabilities at all may publish and subscribe, with only a console warning.
- A faulted mod is unloaded at the next `Apply`, and in the shipped composition no second `Apply`
  happens (LEDGER F-97).
- Unload is best effort: each step turns a throw into a warning. A context that is not collected
  within ten seconds is reported, not reclaimed.
- `UnloadAll` goes in load order, so a dependency leaves before its dependents (LEDGER F-98).
- Nothing throws `ModIsolationException` or calls `HandleModFault`, and no production code uses
  `SubscriberContractValidator`.
- The Vulkan resource step of unload is a placeholder that always succeeds.

## Tests

`tests/DualFrontier.Modding.Tests`, under `Pipeline`, `Menu`, `Sharing`, `Validator` and `Sdk`.

---
register_id: DOC-F-SRC-APPLICATION-MODDING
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
title: Application Modding submodule
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-22
last_review_event: 'REV_5B 2026-12-22: rewritten in the short module form.'
---
