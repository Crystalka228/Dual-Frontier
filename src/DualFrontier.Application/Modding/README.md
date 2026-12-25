# Application / Modding

## Purpose

Loads, validates, registers and unloads mods. `ModIntegrationPipeline` is the production path;
`ModMenuController` is the editing session over it, and the mod menu of the
[Launcher](../../DualFrontier.Launcher/ModMenu/MODULE.md) opens it.

## Boundaries

- A mod works through `IModApi` and Contracts
  ([MOD_OS_ARCHITECTURE](../../../docs/architecture/MOD_OS_ARCHITECTURE.md) sections 1 and 4).
- The mod load context does not wall anything off: whatever is not a shared mod assembly resolves
  from the default context. What keeps engine internals out of reach is what a mod project
  compiles against and C# visibility (section 1.4 of that law;
  [KERNEL_ARCHITECTURE](../../../docs/architecture/KERNEL_ARCHITECTURE.md) section 4, Rule 4).
- The pipeline knows no game type.

## What the code does not show

- `Apply` and unload refuse while the pipeline's running flag is set. That flag is not the loop.
  `ModMenuController` clears it only when the tick in progress has ended: it asks an `ISimulationHold`
  ([Loop](../Loop/README.md)) and opens the session in the `Update` that finds the simulation still.
- A change of the mods has two forms with one body: at once (`Apply`, `UnloadMod`, `Commit`) and in steps
  (`BeginApply`, `UnloadInSteps`, `BeginCommit` with an `Update` in each frame), so that the thread that draws
  can do it. While one in steps runs, every other is refused. A step is not bounded: the code of a mod in it
  runs whole.
- `ILoadedMods` is what a choice asks about the mods that are loaded; the pipeline answers it for a scene, and
  `NothingLoaded` where none runs.
- The screen of the mods asks `IModMenu`. Over a scene that is `ModMenuController`; where none runs it is
  `StartChoiceController`, whose commit changes no mod and hands over what the player has switched on, for the next
  start. No host makes one yet. It reads the mods folder at its opening only and shows no mark of a newer version.
- `StartChoice.Resolve` says which mods a start makes of that. It asks the same `ModChoice` as the menu without a scene, and
  `StartCalculation` works out the start for both, so the two agree. `StartCalculation` decides which mod goes; what a
  mod needs and what stands in its way it asks `ModChoice` through `IStartRules`. There a choice holds what the player switched on, and what comes along is found anew after each
  switch. A mod that cannot start stays chosen; the choice names it with the reason (`ModLeftOut`). A root mod is always
  in, and an error with one is put down to the other mod. Groups overlap on purpose: each can start without the others.
- The menu tries a change on a copy of the choice and has the manifests of the whole judged (`ModChoice`,
  `ManifestRules`). While one change is tried, it remembers the mods that cannot come in: asked for on every way that
  leads to them, they would double the work with each mod. For a switch an optional dependency counts as needed when it is the one that gives a
  capability the mod requires. Whenever a mod is loaded, put in or reloaded, every running mod that names it is loaded
  anew with it, because each can hold what the version before gave; one that may not reload is an obstacle.
  `ModChoice` keeps the marks of the player apart from those that came along, so that taking one
  away takes along only what came with it. The obstacles are data (`SwitchObstacle`), for a screen in any language. The pipeline judges the
  batch again, and names a mod that it cannot load by its path; `CommitResult` names it by its id.
- The pipeline judges the manifests before it unloads or loads anything, by the same rules. So a refusal that can
  be known leaves everything as it was, the mods at fault included.
- `Apply` is one transaction. A batch that fails at any stage, a throwing system `Initialize` or
  world seeder included, is a failed result: the graph from before runs again and nothing the batch
  registered stays ([MOD_OS_ARCHITECTURE](../../../docs/architecture/MOD_OS_ARCHITECTURE.md)
  section 8.3).
- Nobody waits for the memory of a mod that has left while an active mod still names it as a dependency, because that
  one holds its objects by right. The same goes for what it names through a mod that has left and is still in memory;
  the pipeline keeps the ids and a weak reference of such a mod. Mods that came with the same change do not count:
  they never met it.
- What a refused batch does leave: its shared mods, the world data that its systems (in `Initialize`)
  and its seeders wrote together with the component ids of that data (`WorldMayHaveChanged`), and events it had
  already published synchronously. What it had queued is dropped.
- Mods can leave with an `Apply`, also for another version of themselves (`BeginApply` with `leaving`). What comes is
  started beside what runs; the commit is one assignment; only behind it is what left released, a dependent first,
  and then its memory waited for. Until the commit a mod that leaves is only hidden from what comes, in the contract
  store, the claims and the ledger. Its handlers stay on the bus.
- `ApplyRun` has two parts, each an iterator of its own. The first ends with the commit or a refusal, and is let go
  before the second one releases and waits: a local of an iterator would keep an old version in memory.
- A commit of the menu that brings a mod in is one such `Apply`. One that only takes out unloads mod by mod.
- The unload of faulted mods at the start of `Apply` is a transition of its own. A refusal of the
  batch does not bring them back. Their memory is waited for at the end.
- A batch is validated together with the active mods. A dependency may be active already, and a mod
  that is active cannot be applied again.
- Every load of a mod has a unit of its own (`ModSubScheduler`): its systems, component claims, queued
  seeders and API (section 4.1 of the same law). The registry, the contract store and the capability ledger
  can hold two loads of one mod and hide the one that is to leave; the bus tells them apart and hides none.
  A question to the contract store names the load that asks: a hidden one still runs, and gets what was there before the change.
  The loader numbers the loads and holds a new version beside the loaded one until the commit. Load 0 is a shared
  mod, or a mod of a test that nobody has numbered.
- The four ways out of a mod (unload, drain at fault, release behind a commit, discard of a refused batch) share
  `ReleaseRegistrations` and `UnloadCode`, by load. The native state of a mod is known by its id, so an exchange
  leaves it alone.
- `OnDispose` and `IMod.Unload` run in a context of their load, so that the bus knows whose event they queue. The
  queued events of the load are dropped after both, and its handlers once more. A throw in either becomes a warning
  that names the mod, the code and the text; only words are kept, because the exception can be of a type of the mod.
- `ModRegistry` by id means the one unit that is neither hidden nor closed, and refuses the question when
  there are two. `RemoveMod` and `RemoveSubScheduler` take every unit of the id.
- A unit closes before it is torn down: closing takes out what the load registered, and teardown runs
  `OnDispose` of its systems, once.
- `ModFileStamp` holds the hashes of the bytes that were loaded, not of what lies on the disk now.
  `ModIntegrationPipeline.StampOf` gives that of an active mod, regular or shared.
- `DiskVersions` compares it with the disk while the player chooses in the menu, one mod a frame and each at most
  once a second. It reads a file only when its length or time is new and has stood still between two looks, on the
  thread that draws. Another manifest is a newer version by itself, also without the assembly of before. All questions
  to the disk go through `IModFiles`, so a test can count them. An open menu that
  sees no change allocates nothing.
- An open menu reads the mods folder again when `DiskVersions.Revision` moves and after a refused commit, and at no
  other time. `ModChoice.Refresh` keeps what the player has chosen: what a new version needs joins the choice, but
  for a running mod that the player has taken out; a mod that runs well loses at most its mark, and keeps it when the
  version that runs would go on without what it needs; only one that does not run and cannot come in leaves. What the
  disk forbids since stands in `EditableModInfo.LoadObstacles`, which is empty as a rule. A chosen mod whose folder is
  gone for a while has no row and stays chosen until the player takes it out (`ChosenButNotOnDisk`); when it is back, the running mods that name it are marked with it again. A mod that was to
  be reloaded and has no folder any more refuses the commit, because it would be taken out for nothing.
- One id names one mod, across regular and shared mods, because a dependency, a capability and the identity of a
  component name a mod by its id alone (section 1.5 of the same law). A shared mod holds its id for the session.
- Two directories with one id: discovery offers neither. The start refuses the folder; the menu goes on without
  both, and `ModMenuController.DiscoveryProblems` names them, as it names a manifest that cannot be read.
- `ManifestParser` refuses an id that no dependency could name (small letters, digits and dots, at least one
  dot), and a version that cannot be read, in any field. A manifest object that code builds itself is not checked.
- A regular mod with types that do not load is refused, and the error names them. Only with an absent optional
  dependency is it loaded without them, with a warning; the loader, the validator and the ledger then pass them
  over alike (`LoadableTypes`). A shared mod is refused for an exported type that does not load.
- The assemblies of mods are loaded from memory (`ModAssemblyFile`), never by path: a mapped file that somebody
  writes over ends the process. So `Assembly.Location` of a mod is empty, and what needs the place asks the loader.
- `ManifestJson.cs` is also compiled into the build tool `DualFrontier.Mod.ManifestRewriter`.
- A mod registers while its `Initialize` runs. After its release, before the first unload step, its API
  accepts nothing more; what its last code puts on the bus past it is dropped behind it (section 4.1).
- `FailedModIds` lists the whole refused batch. `Errors` says which mod is at fault.
  `ValidationError.FileAtFault` marks what a file causes: missing, unreadable, no assembly, a version that
  does not fit, an absent dependency. The kind does not say it, and what is not marked is a defect. A game
  assembly that is missing is not marked, because it shows only when code of a mod runs. For the root mods the composer has asked before (see
  [Loop](../Loop/README.md)); a mod from the menu is not asked for.
- World seeders run once, outside the graph, after the systems are initialized and before the mods
  count as active.
- The shared context lasts as long as the session: `ReleaseShared` gives it back behind `UnloadAll`. A resident shared mod is reused on the next `Apply`.
- A manifest with no capabilities at all may publish and subscribe, with only a console warning.
- The first fault of a load of a mod, in a system or in an event handler, is kept as data (`ModFault`) and written once
  to standard error; later ones are counted. No exception and no type is kept: it would keep the mod loaded.
  `EngineSession.ReadFaults` also gives the fault of an unloaded mod until it is active again. From then on the scheduler skips the systems
  of the mod, but its event handlers stay subscribed until the unload.
- A fault ends with its load. A question by id gets that of the newest load at fault, and the quarantine, which goes
  by the id, ends with the last one.
- A faulted mod is unloaded at the next `Apply`, and a commit of the menu makes one for it alone. The mods
  that need it stay. The unload ends the skip and the fault, so the same id can run again.
- Unload is best effort: each step turns a throw into a warning. A context that is not collected
  within ten seconds is reported, not reclaimed.
- An unload that cannot build the next graph, because a replaced core system throws or conflicts when
  it comes back, takes the systems of the mod out of the graph in force.
- `UnloadAll` unloads a dependent before what it depends on, whatever was loaded first.
- Nothing throws `ModIsolationException` or calls `HandleModFault`, which reports a fault and
  degrades the session but does not skip the mod. No production code uses `SubscriberContractValidator`.
- The Vulkan resource step of unload is a placeholder that always succeeds.

## Tests

`tests/DualFrontier.Modding.Tests`, under `Pipeline`, `Menu`, `Sharing`, `Validator` and `Sdk`; the screen over
the menu under `Screen`.

---
register_id: DOC-F-SRC-APPLICATION-MODDING
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-20
last_modified: 2026-12-24
content_language: en
next_review_due: null
title: Application Modding submodule
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24: the choice of mods where no scene runs, and what a start makes of it; the shared context goes with the session.'
---
