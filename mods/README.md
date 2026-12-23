# mods/

Every mod of this repository, one assembly each. The vanilla game is composed from these;
the engine names none of them. How to write a mod: [MODDING](/docs/architecture/MODDING.md).

## What the game loads

The game loads the root set of [game.manifest.json](/game.manifest.json): the `Vanilla.*`
mods. A missing root mod, or two directories with one mod id, stops the start.

The other mods are not loaded by the game:

- the Weather pair is copied into the Launcher output but is not a root mod. Nothing in the
  shipped game drives the mod menu, so it runs only in tests;
- the Example mod is copied to the test fixtures only.

The domain mods (World, Pawn, Inventory, Combat, Magic) hold no mechanics yet. Each logs
what it will own; the gameplay systems still live in `src/DualFrontier.Systems`.

## Boundaries

A mod compiles against `DualFrontier.Contracts` and the contracts of shared mods
([KERNEL_ARCHITECTURE](/docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 4).
One mod departs from this: Vanilla.Scenario also references game assemblies that still live in
`src/` ([ledger](/docs/LEDGER.md) F-100).

The loader does not enforce the rule. A mod's load context answers only for shared-mod
assemblies and leaves the rest to the default context
([MODDING](/docs/architecture/MODDING.md) section 5).

## What the code does not show

- A mod project sets `RuntimeMod` to true, and [Directory.Build.targets](Directory.Build.targets)
  copies its assembly and manifest to the test fixtures and to the Launcher output after its own
  build. `DeployToLauncher` set to false keeps it out of the Launcher; the Example mod does that.
- So building the Launcher alone leaves its `mods/` directory empty. Build the solution,
  or publish [distribution/](/distribution/MODULE.md).
- The load context never probes the mod's own directory. A private dependency placed beside a
  mod is not found.
- A shared mod leaves `entryAssembly` empty, so the loader looks for `<mod id>.dll`. Its
  project must set `AssemblyName` to the mod id.
- A Release build rewrites `hotReload` to false in the deployed manifests of the projects that
  set `IsVanillaMod`. The Weather pair and the Example mod keep the value of their source.

## Tests

The mod pipeline, the slices and the weather pair are covered in
`tests/DualFrontier.Modding.Tests`.

---
register_id: DOC-F-MODS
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
title: Mods directory index
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-22
last_review_event: 'REV_5B: rewritten in the short module-document form against the code.'
reviewer: Crystalka
---
