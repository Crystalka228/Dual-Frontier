---
register_id: DOC-F-SRC-CORE-INTEROP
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
title: DualFrontier.Core.Interop module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-22
last_review_event: 'REV_5B 2026-12-22: rewritten in the short module form.'
module:
  can:
    component-type.register: Gives a component type its number in a world, by the mod that owns it
    compute.imitate: Runs the diffusion on the processor, the reference for the shader; tests only
    directory.find: Finds the directory of the game's own files, from the program upwards (ProgramDirectory)
    entity-id.pack: An entity id as the 64-bit number of the C ABI and back; the form is that of the C header
    entity-storage.access: Entities, components, spans and write batches, maps and sets of a world, from C#
    field.access: Registers, reads and writes the tile fields of a world, and says who registered one
    library-load.explain: Says why the system does not load a native library
    name.hash: 32 bits of a name, for a component type without a registry and for the id of a mod in the kernel
    native-kernel.call: The C# declarations of the kernel's entry points, and the wrappers over them
    native-kernel.start: Checks the ABI of the library and makes a world
    text.access: Turns a text into a handle of one world and back
  mirrors:
    dev-bridge: DevBridge/DevBridgeContract.cs VersionMajor VersionMinor
    kernel-abi: Bootstrap.cs AbiMajor
---

# DualFrontier.Core.Interop

## Purpose

The managed face of the native kernel `DualFrontier.Core.Native`: the P/Invoke declarations and
the wrappers over them, `NativeWorld` first. The engine and the game libraries reach native
storage through it.

## Boundaries

- It names no game type (boundary law B-1,
  [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](../../docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md) section 2).
- Calls into the kernel library are declared here, by pure P/Invoke
  ([KERNEL_ARCHITECTURE](../../docs/architecture/KERNEL_ARCHITECTURE.md), K-L2 and section 4).
- `CannotStartException` and `ProgramDirectory` have nothing to do with the kernel. They stand here
  because this is the lowest assembly that Application and Runtime both reference, and Contracts is the
  surface for mods.
- `DevBridge/` is the managed mirror of `df_devbridge.h`: numbers, structs, the binding of its
  one export and a wrapper that calls a provider through its table
  ([IDENTITY_AND_ABI_CONTRACT](../../docs/architecture/IDENTITY_AND_ABI_CONTRACT.md) section 3.7).
  It hosts nothing. The header describes the contract; the mirror does not repeat it.

## What the code does not show

- A normal library has no bridge export, and `DevBridgeNative.TryOpen` then returns false. The
  ABI version cannot tell the two libraries apart.
- Only `Bootstrap.Run` checks the library's ABI version; `new NativeWorld()` does not. A
  wrapper that calls an entry point added in a later MINOR needs `Bootstrap` to require that
  MINOR.
- `CannotStartException` means that this computer or this folder cannot run the game. The Launcher
  catches it, and nothing else, before the main loop. A defect must not be thrown as one: it would
  end without its stack.
- `NativeWorld` is not thread safe.
- `FieldRegistry`, `FieldHandle<T>` and `ComponentTypeRegistry` hold the raw world handle. It is a
  borrow that must not outlive the world, and nothing checks it. `NativeMap`, `NativeSet` and
  `NativeComposite` point into world-owned memory the same way.
- `Dispose` and the finalizer destroy the world even with spans and batches live.
  `DisposeChecked` refuses instead; the session shutdown uses it
  ([RESOURCE_OWNERSHIP_AND_LIFETIME](../../docs/architecture/RESOURCE_OWNERSHIP_AND_LIFETIME.md) section 6).
- While a span or batch is live the world refuses structural changes, mostly without a word.
  A span lease has no finalizer: a leaked one blocks them for the life of the world.
- Production builds the world with `Bootstrap.Run`, which binds a type registry. The public
  `new NativeWorld()` takes the older hash-id path. Implicit registration is allowed only for
  types of the default load context; a mod must register its components.
- An `InternedString` compares correctly only against one from the same world.
- The native system graph, wake registry, bus and pipeline slots are process-wide, not owned by
  a world. Tests that touch them must not run in parallel.
- A wrapper here does not mean the facility is in use. No production code calls the scheduling
  policy, shared memory, background queue, diagnostics or CPU diffusion wrappers, and nothing
  initialises the pipeline slots.

## Tests

`tests/DualFrontier.Core.Interop.Tests`; the world's checked destroy is in
`CheckedDestroyTests`, the upward search in `ProgramDirectoryTests`. `DevBridge/DevBridgeHeaderTests` compares the bridge header with its
mirror; the tests of the native provider skip unless the library is built with it.
