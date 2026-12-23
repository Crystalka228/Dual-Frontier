# DualFrontier.Contracts

## Purpose

The engine SDK: the types through which a mod declares systems, data, events and resources.
Mods, the engine and the game libraries compile against it. It holds vocabulary and no
simulation; what it promises is carried out in Application and Core.

## Boundaries

- It references no project and nothing beyond the .NET base library.
- No game type and no new gameplay noun: boundary law B-1 and B-2
  ([GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](../../docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md) section 2).
  Some game vocabulary is still here (`OwnershipMode`, the combat feedback display layer);
  section 3 of that law marks it to leave.
- A changed signature or a new member on an interface breaks mods. Versioning is
  [CONTRACTS](../../docs/architecture/CONTRACTS.md) sections 4 and 5.
- A marker interface gets no members. Contract types shared between mods live in shared mods
  ([MOD_OS_ARCHITECTURE](../../docs/architecture/MOD_OS_ARCHITECTURE.md) section 5.7).

## What the code does not show

- The `InternalsVisibleTo` grants to Application and Core.Interop exist so that only the engine can
  create the SDK handles. A public constructor there would let a mod forge one.
- `[SystemAccess]` is required on a system and describes component types only. It orders systems;
  it does not limit which events one publishes, and nothing checks reads or writes at run time.
- `[Immediate]` delivers exactly as an unmarked event does. Only `[Deferred]` queues.
- `[EventTier]` steers the native bus, which managed events do not travel on today
  ([EVENT_BUS](../../docs/architecture/EVENT_BUS.md) section 4).
- Declared and not provided: `IModApi.Fields` and `IModApi.ComputePipelines` are null in
  production, and `ISystemServices.Pathfinding` throws because the host supplies no service.
- A declaration can look like a feature and have no consumer. `ShmWriterAttribute` is one.

## Tests

`tests/DualFrontier.Modding.Tests`, under `Api`, `Sdk`, `Capability`, `Parser` and `Manifest`.

---
register_id: DOC-F-SRC-CONTRACTS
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
title: DualFrontier.Contracts module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-22
last_review_event: 'REV_5B 2026-12-22: rewritten in the short module form; the subfolder documents are removed.'
---
