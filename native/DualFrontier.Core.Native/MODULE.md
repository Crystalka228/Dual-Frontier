---
register_id: DOC-F-NATIVE-CORE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-05-11
last_modified: 2026-12-23
content_language: en
next_review_due: null
title: Native Core module
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-22
last_review_event: 'REV_5B: rewritten in the short module-document form against the code.'
reviewer: Crystalka
---

# DualFrontier.Core.Native

The C++ kernel: component storage, scheduling primitives, the event bus, fields and the GPU
compute side. Managed code reaches it only through `DualFrontier.Core.Interop`.

## Boundaries

- It knows nothing of the game.
- The only surface is the C ABI (`DF_API`); the C++ classes are not exported. Its error
  semantics: [KERNEL_ARCHITECTURE](/docs/architecture/KERNEL_ARCHITECTURE.md) section 5 and
  [IDENTITY_AND_ABI_CONTRACT](/docs/architecture/IDENTITY_AND_ABI_CONTRACT.md) section 4;
  ownership and layout across it: section 3 of the latter.
- The ABI has a version, `df_abi_version` (IDENTITY_AND_ABI_CONTRACT section 3.1). A change to
  the surface moves `DF_ABI_VERSION_MAJOR` or `DF_ABI_VERSION_MINOR` in `df_capi.h`; nothing
  checks that it did.
- Native code calls managed code only through the registered batched trampoline
  (KERNEL_ARCHITECTURE section 4, Rule 5). The bus subscribe functions take a callback as well;
  no production code uses them.
- The native half of the development bridge (`include/df_devbridge.h`, `src/devbridge.cpp`) is
  compiled only with the CMake option `DF_DEVBRIDGE`, off by default. It reads a world and
  changes nothing. The header describes the whole bridge, its managed half and its socket too,
  and has a version of its own (IDENTITY_AND_ABI_CONTRACT section 3.7).

## What the code does not show

- Several objects are one per process, not one per world: among them the system graph, the wake
  registry, the event-type registry and the bus. Some are never cleared
  ([RESOURCE_OWNERSHIP_AND_LIFETIME](/docs/architecture/RESOURCE_OWNERSHIP_AND_LIFETIME.md)
  rows R5, R11 and R23). The bus locks per tier. Register and compute on the others from one
  thread; only the system graph and the wake registry fail loudly on concurrent entry.
- The mod unload primitive looks complete and is not. It clears a mod's bus subscriptions and
  drains the Normal batch. Revoking capabilities and clearing wake, shared-memory, affinity and
  access registrations are stubs that report zero.
- Its two preconditions can pass without checking anything. The sim-paused flag starts as
  paused, and an uninitialized pipeline counts as quiescent. No production code initializes the pipeline.
- Production registers no native subscriber, so the unload clears nothing there
  ([EVENT_BUS](/docs/architecture/EVENT_BUS.md)).

## Building

`dotnet build` does not build this library. Build it with CMake first; the commands are in
[DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md) section 3. Configuring needs
the Vulkan SDK. If the library is missing, the managed build still succeeds and the failure
shows as `DllNotFoundException` at run time.

## Tests

`df_native_selftest`, built from `test/`, needs no .NET
([TESTING_STRATEGY](/docs/methodology/TESTING_STRATEGY.md) sections 2.5 and 3.6). It compiles
the sources into itself, so a pass says nothing about what the shared library exports. The
bridge scenarios are in it only when the tree is built with `DF_DEVBRIDGE`. The managed side of
the ABI is tested in `tests/DualFrontier.Core.Interop.Tests`.
