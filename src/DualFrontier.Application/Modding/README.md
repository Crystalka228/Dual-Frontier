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
- `Apply` is one transaction. A batch that fails at any stage, a throwing system `Initialize` or
  world seeder included, is a failed result: the graph from before runs again and nothing the batch
  registered stays ([MOD_OS_ARCHITECTURE](../../../docs/architecture/MOD_OS_ARCHITECTURE.md)
  section 8.3).
- What a refused batch does leave: its shared mods, the world data that its systems (in `Initialize`)
  and its seeders wrote together with the component ids of that data, events it had already queued, and the bus subscriptions that a
  `SystemBase` system made without the mod API (LEDGER F-102).
- The unload of faulted mods at the start of `Apply` is a transition of its own. A refusal of the
  batch does not bring them back.
- A batch is validated together with the active mods. A dependency may be active already, and a mod
  that is active cannot be applied again.
- One id names one mod, across regular and shared mods, because the capability ledger and the unload
  know a mod by its id alone (section 1.5 of the same law). A shared mod holds its id for the session.
- Two directories with one id: discovery offers neither. The start refuses the folder; the menu goes on without
  both, and `ModMenuController.DiscoveryProblems` names them, as it names a manifest that cannot be read.
- `ManifestParser` refuses an id that no dependency could name (small letters, digits and dots, at least one
  dot). A manifest object that code builds itself is not checked.
- A regular mod with types that do not load is refused, and the error names them. Only with an absent optional
  dependency is it loaded without them, with a warning; the loader, the validator and the ledger then pass them
  over alike (`LoadableTypes`). A shared mod is refused for an exported type that does not load.
- `ManifestJson.cs` is also compiled into the build tool `DualFrontier.Mod.ManifestRewriter`.
- A mod registers while its `Initialize` runs. After its release, before the first unload step, its API
  accepts nothing more, so `IMod.Unload` cannot put anything back (section 4.1).
- `FailedModIds` lists the whole refused batch. `Errors` says which mod is at fault.
  `ValidationError.FileAtFault` marks what a file causes: missing, unreadable, no assembly, a version that
  does not fit, an absent dependency. The kind does not say it, and what is not marked is a defect. A game
  assembly that is missing is not marked, because it shows only when code of a mod runs. For the root mods the composer has asked before (see
  [Loop](../Loop/README.md)); a mod from the menu is not asked for.
- World seeders run once, outside the graph, after the systems are initialized and before the mods
  count as active.
- The shared context is never unloaded; a resident shared mod is reused on the next `Apply`.
- A manifest with no capabilities at all may publish and subscribe, with only a console warning.
- The first fault of a mod, in a system or in an event handler, is written once to standard error;
  later ones are counted (`ModFaultHandler.GetFault`). From then on the scheduler skips the systems
  of the mod, but its event handlers stay subscribed.
- A faulted mod is unloaded at the next `Apply`, and in the shipped composition no second `Apply`
  happens (LEDGER F-97). The unload ends the skip and the fault, so the same id can run again.
- Unload is best effort: each step turns a throw into a warning. A context that is not collected
  within ten seconds is reported, not reclaimed.
- An unload that cannot build the next graph, because a replaced core system throws or conflicts when
  it comes back, takes the systems of the mod out of the graph in force.
- `UnloadAll` goes in reverse load order, so a dependent leaves before what it depends on.
- Nothing throws `ModIsolationException` or calls `HandleModFault`, which reports a fault but does
  not skip the mod. No production code uses `SubscriberContractValidator`.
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
first_authored: 2026-04-20
last_modified: 2026-12-23
content_language: en
next_review_due: null
title: Application Modding submodule
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-22
last_review_event: 'REV_5B 2026-12-22: rewritten in the short module form.'
module:
  can:
    manifest-json.parse: Reads the JSON of a manifest with comments and trailing commas, a field by its name in any case
    mod.apply: Loads and registers a batch of mods, all or nothing
    mod.discover: Finds the mods in a folder by their manifests; an id that occurs twice gives neither
    mod.select: Collects which mods a player wants and applies them; no host drives it yet
    mod.unload: Takes a mod out of the running session, with the kernel's part of it
    mod.validate: Refuses a batch that breaks a rule and names the mod; LoadableTypes in Core says which types count
    mod-capability.check: Refuses a call the manifest does not ask for; the ledger of who owns a type is in Core
    mod-fault.record: Keeps the first exception of a mod and counts the rest; ExceptionText in Core writes it as text
    mod-manifest.parse: Turns mod.manifest.json into a manifest object; what a legal mod id is says ModIdRule in Contracts
    mod-owner.compose: Writes the name under which a mod owns its types, fields and tokens
    write-conflict.find: Refuses a batch in which two systems write one component, and names their mods
  provides:
    mod-manifest: src/DualFrontier.Contracts/Modding/ModManifest.cs SchemaVersion
  repeats:
    graph.sort: One linear order of mods with an error for each mod in a cycle, not phases of systems
---
