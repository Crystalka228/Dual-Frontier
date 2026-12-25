---
register_id: DOC-C-ROADMAP
project: Dual Frontier
category: C
tier: 2
lifecycle: Live
owner: Crystalka
version: 2.7.0
first_authored: 2026-07-15
last_modified: 2026-12-25
content_language: en
next_review_due: 2027-Q2
title: Roadmap
supersedes:
- DOC-A-MIGRATION_PLAN
review_cadence: on-closure+quarterly
last_review_date: 2026-12-25
last_review_event: 'UI_2B1 2026-12-25 -- MINOR 2.6.0 -> 2.7.0. Part B1 of stage 2 of UI_1 is done; B2 and C are left.'
reviewer: Crystalka
---

# Roadmap

This file says what will be done, why it waits, and where the detail lives. It holds nothing else.

- Findings are in [LEDGER](/docs/LEDGER.md). A row is named here by its id; its text is not copied.
  An open row that is not named here has no step yet.
- The detail of the vanilla waves is in the
  [separation plan](/docs/architecture/VANILLA_SEPARATION_MIGRATION_PLAN.md).
- Finished work, and every section this file used to carry, is in
  [ROADMAP history](/docs/reports/ROADMAP_HISTORY_REPORT.md). Code comments that cite a Phase or an
  M section of this file mean the sections of that report.

## Order of work

| # | Step | Waits for |
|---|---|---|
| 1 | UI_1, stage 2: the main menu, parts B2 and C | nothing |
| 2 | W5 | UI_1, and the answer to its open question |
| 3 | The lock of the Mod API (K-L21) | W5 |
| 4 | EQ-c: the native scheduler, then the native bus | the lock of the Mod API, and a measurement |
| 5 | W6 | W5, and the K-L17 layer framework |
| 6 | W7 | W5, what is left of the RNG law (F-42), and ratification of the persistence contract |
| 7 | W8 | W6 and W7 |

Stage C of PROJECT_GRAPH (tests) goes beside UI_1.

Beside this line stands the engine work under
[Native foundation tracks](#native-foundation-tracks); only what a step above names is scheduled.
The size of the map becomes dynamic later than UI_1 (operator, 2026-12-23): it was named part of the scope to ship, no wave holds it and it
has no design yet. Until then no menu offers a size. F-104 is one place that assumes one.

## PROJECT_GRAPH

What the project holds about itself, checked by programs: which data a system touches, what may not run together, which tests a
change owes. Stage A, the structure, is done: the link gate stands, and the rules that were written twice and differed have one
home. Its map of the modules was built, measured and taken back: twelve fixed questions cost an agent the same with it and
without it (event GRAPH_A in `AUDIT_TRAIL.yaml`). So nothing below may lean on a map or on a list that people keep.

Stage B, resources and order, is done: a system touches the components it declares. The build holds `src/` and `mods/` to it, the border
of the SDK holds every mod to it, and strings and composites, which no declaration can name, have a lock.

- **Left of stage B, before W5.** The handler of an event without `[Deferred]` is seen by no declaration: F-112 asks for a rule. The
  entity table and the table of component stores are F-61 and F-111.
- **Stage C, tests.** A test that reaches serial state stands in its collection; the tests that only read source move to the
  analyzer or to `validate`. The selftest of the kernel runs with ThreadSanitizer in the hosted run, because most locks show in no
  other way. Which tests a change owes stays the rule of DEVELOPMENT_HYGIENE section 3 until a way without a map is found.

W5 rewrites the ten running systems, and each is held to its declaration from its first line.

## UI_1

Stage 1, the mod menu, is done: text and shapes over the game, keyboard and mouse, F10, two languages, and the fault of a mod shown in the
game.

Stage 2, the main menu, has four parts, each merged by itself. There is no game yet: what starts is the test scene, and the stage is measured by
what it proves and gives to the engine and by its use for development (operator, 2026-12-23).

- **Part A, the change of the mods, is done.** A change of the mods is one transaction: the old version of a mod runs until the new one is proven.
  A key and a button restart a mod from the disk, the menu marks a newer version that lies there, and a mod says in its manifest what it does.
- **Part B1, what the engine gives, is done.** One process runs scene after scene, and a scene starts with the mods that the player chose and
  names those it left out. The mods can be chosen without a scene, the settings are kept in a file, the planet is a live shader, and the
  bridge serves a program without a scene. The Launcher uses none of it yet and starts as before.
- **Part B2, the application and its screens.** Main menu, pause, settings, the mods without a session, transitions, the pace of the frames. The
  settings file of the player holds language, transitions and the choice of mods (F-113).
- **Part C, the asset baker.** It turns pictures, fonts and frames of an animation into what the card reads, outside the game, and takes over the
  script that bakes the glyph atlas.

Also open:

- A debug overlay with a frame timer.
- Particles, light and glow of the world come with the layer framework, at W6.

## Vanilla-separation track (W0-W8)

The engine becomes a simulation OS, the game its first distribution, game code lives only as mods.
The law is [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](/docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md);
the waves, their gates and the decisions BD-1 to BD-10 are in the
[separation plan](/docs/architecture/VANILLA_SEPARATION_MIGRATION_PLAN.md). W0 to W4 are done
([history](/docs/reports/ROADMAP_HISTORY_REPORT.md)). The B-2 freeze on new gameplay nouns in engine
assemblies stays in force. The boundary ratchet test holds the engine-to-game references until the
B-6 analyzer replaces it.

### W5 -- slice replacement

Each slice is written clean in its mod and the `src/` original is deleted (BD-5, BD-6). The old M8,
M9 and M10 content is in the plan, section 8. Combat and Magic need each other, so their order is
open.

Decided by the operator on 2026-12-23: the wave rewrites the systems that run today and deletes the stubs, the
faction systems among them, so no faction mod is made now. The Mod API lock (K-L21) comes after the wave,
which is the first real use of that API.

What the 17 stubs stood for is work to be designed, each subject by itself (operator, 2026-12-24); the wave moves none of it. Combat and magic are
designed together. The commit is the one that last changed the file, so `git show <commit>:<path>` gives the stub also when W5 has deleted it. The
paths are under `src/DualFrontier.Systems/`, and the plan is the separation plan, section 8.

| Subject | Stubs | Last commit | Design |
|---|---|---|---|
| Combat (6) | `Combat/CombatSystem.cs` | `351d6235` | plan, "W5 -- Combat"; [COMPOSITE_REQUESTS](/docs/mechanics/COMPOSITE_REQUESTS.md), [COMBO_RESOLUTION](/docs/mechanics/COMBO_RESOLUTION.md) |
| | `Combat/ComboResolutionSystem.cs`, `CompositeResolutionSystem.cs`, `DamageSystem.cs`, `ProjectileSystem.cs`, `StatusEffectSystem.cs` | `6b0b7d62` | the same |
| Magic (5) | `Magic/ManaSystem.cs` | `351d6235` | plan, "W5 -- Magic"; [RESOURCE_MODELS](/docs/mechanics/RESOURCE_MODELS.md), [GOLEM_OWNERSHIP](/docs/mechanics/GOLEM_OWNERSHIP.md), [COMBO_RESOLUTION](/docs/mechanics/COMBO_RESOLUTION.md), [FEEDBACK_LOOPS](/docs/mechanics/FEEDBACK_LOOPS.md) |
| | `Magic/EtherGrowthSystem.cs`, `GolemSystem.cs`, `RitualSystem.cs`, `SpellSystem.cs` | `6b0b7d62` | the same |
| Factions (3), no mod yet | `Faction/RaidSystem.cs`, `RelationSystem.cs`, `TradeSystem.cs` | `6b0b7d62` | plan, "W5 -- World", the last point |
| Craft | `Inventory/CraftSystem.cs` | `6b0b7d62` | plan, "W5 -- every slice" (`RecipeDef`); no design of its own |
| Skills | `Pawn/SkillSystem.cs` | `6b0b7d62` | plan, "W5 -- Pawn"; no design of its own |
| Map | `World/MapSystem.cs` | `6b0b7d62` | plan, "W5 -- World" |

Open: the SDK has no map or set primitive for `StorageComponent` (F-77).

The `InternalsVisibleTo` grant from Core to Systems, the last engine-to-game edge, goes with the SDK member of
F-42: `MovementSystem` draws through it.

Rows the wave owns or must check: F-42 (the SDK member), F-91, F-100, F-102, F-103, F-104.

### W6 -- presentation, input, assets

- Layer and slot ids owned by the engine, game presentation in mods (BD-9).
- The layer model absorbs `SetAmbientTint` and the three sprite effects of `ISystemContext`
  ([CONTRACTS](/docs/architecture/CONTRACTS.md)).

### W7 -- generic persistence

- Engine snapshot plus mod-owned sections (BD-7), after ratification of
  [PERSISTENCE_SNAPSHOT_CONTRACT](/docs/architecture/PERSISTENCE_SNAPSHOT_CONTRACT.md).
- The missing-mod policy of [MOD_OS_ARCHITECTURE](/docs/architecture/MOD_OS_ARCHITECTURE.md)
  section 9.8 gets its first consumer.
- Save and load of the native background queue and of field state in its canonical CPU form
  (contract sections 2 and 6). Whether slot metadata is saved is open: VULKAN_SUBSTRATE section 7.1
  says yes, the contract says no.
- A mod cannot reclaim its world state at unload: F-58.

### W8 -- reuse proof

A foreign distribution runs on unchanged engine binaries. The last transitional bridges go.

## Native foundation tracks

The engine work. Only what a step above names is scheduled.

### K-series and engine work

K0 to K10.3 are closed, except K8.5 ([history](/docs/reports/ROADMAP_HISTORY_REPORT.md)).

- World mutation under parallel dispatch and the empty native graph, designed together with
  GATE-S1: F-61, F-70.
- K10.4, the TLA+ verification of the native scheduler and bus.
- The native bus becomes the authority: F-57.
- EQ-c, the cutover gates GATE-S1 to S4 and GATE-B1 to B4
  ([EXECUTION_AUTHORITY_MATRIX](/docs/architecture/EXECUTION_AUTHORITY_MATRIX.md) section 3).
  They cover the dispatch switch, access-set marshalling and the wake wire-up. What exists twice, in C# and in C++, is in the queue
  (operator, 2026-12-23): after W5 and the lock of the Mod API, the scheduler first and then the bus. Before it a measurement: what a tick costs with the managed and with the
  native one, by batches and not by single calls, at 50 to 100 000 entities. The managed scheduler does not go whole: the native one takes
  the order between the mods, and inside a mod a small managed one keeps order, priority and parallelism (K-L12).
- A subscriber registry for `[WakeOnSlotTransition]`
  ([THREADING](/docs/architecture/THREADING.md) section 2).
- An owner for the bounded-queue law
  ([CONCURRENCY_AND_MEMORY_MODEL](/docs/architecture/CONCURRENCY_AND_MEMORY_MODEL.md) section 9).
- Input bridge: drained input events reach the simulation
  ([TIME_AND_CONSISTENCY_MODEL](/docs/architecture/TIME_AND_CONSISTENCY_MODEL.md) section 7).
  Input reaches screens since UI_1, and no system.
- One code owner for the five identity registries: EXECUTION_AUTHORITY_MATRIX row R11, after the
  section 1 amendments of
  [IDENTITY_AND_ABI_CONTRACT](/docs/architecture/IDENTITY_AND_ABI_CONTRACT.md).
- The Mod API lock (K-L21), after W5 (operator, 2026-12-23). The grammar of capability tokens then takes the rule for mod ids.
- The SDK member and the analyzer ban of the RNG law: F-42. Thread affinity, the status space and the ABI analyzer rules:
  F-43.
- An exit code and the teardown checks of the shutdown: F-98.
- K8.5, preparation of the mod ecosystem for migration.
- Unassigned K10 extensions, with no design: NUMA, hot patching, real-time guarantees, and the
  migration of Core deferred to K11 or later.

### V substrate

Design authority: [VULKAN_SUBSTRATE](/docs/architecture/VULKAN_SUBSTRATE.md). V0 and V1 are done
([history](/docs/reports/ROADMAP_HISTORY_REPORT.md)).

- V2, the wave primitive (section 4.4). Its amendment comes before its code.
- V close, after V2: several fields run together without interference and within the memory and time
  budget. The exact criteria are set with the V2 amendment.
- The layer framework of K-L17 reaches the Launcher path (section 2.6); W6 builds on it.
- The mod-facing compute surface: `ComputePipelines` returns null, and no production
  `FieldRegistry` is wired into the pipeline. The release of a mod's GPU resources at unload comes
  with it. It waits for a mod that needs it.
- M-V demonstrations, after that surface and mod content: M-V1 mana, M-V2 electricity, M-V5
  projectile, M-V7 movement, M-V8 local avoidance. M-V7 and M-V8 also wait for V2. A mod that
  spans both tracks carries the compound mark `M-K{N} / M-V`
  ([composite namespace](/docs/architecture/COMPOSITE_NAMESPACE_DELIBERATION_STATE.md)).
- Deferred: the Domain B projectile pattern (G5) and the eikonal upgrade (G9).

## Analyzer track

The shipped rules are specified in [ANALYZER_RULES](/docs/architecture/ANALYZER_RULES.md). What
follows is not built.

**The K-L21 lock family.** DFK009, DFK012, DFK015, DFK018, the DFK021 family, DFC001.A and DFC001.B
(the table is in ANALYZER_RULES section 4). It waits for the lock of the Mod API (K-L21): a rule
against a moving surface is a crutch. It starts after the lock deliberation of
[K_CLOSURE_REPORT](/docs/architecture/K_CLOSURE_REPORT.md) section 9.5 (which numbers the law
K-L20), likely in several stages. It
opens the `DFC` namespace and the `DualFrontier.ModSurface` category and writes
`MOD_API_CONTRACT.md`, which does not exist yet.

**Candidates.**

- Ownership symmetry: every `RegisterOwner` of a regular mod has its `RemoveOwner` on every exit.
  Only tests hold it.
- The B-6 boundary analyzer, which retires the ratchet test.
- A rule against LINQ and `async` in systems
  ([CODING_STANDARDS](/docs/methodology/CODING_STANDARDS.md) section 2.7).
- The native reentry detector extended to the scheduling-policy and event-type registries
  ([TESTING_STRATEGY](/docs/methodology/TESTING_STRATEGY.md) section 2.8).
- M3.4, an analyzer for `[ModCapabilities]` honesty, with the K-L21 family (ANALYZER_RULES
  section 5).
- M3.5, `[FieldAccessible]` in the capability registry and a consistency rule for the two
  component storage paths.
- Per-rule detail pages (ANALYZER_RULES section 7).

**Rule refinements pending:** none. A waiver of the false-positive class names its entry here.

**PublicApiAnalyzers** (excluded by Q-L-13,
[CODING_STANDARDS](/docs/methodology/CODING_STANDARDS.md)) comes back on any of: third-party
developers consuming the public API; a stability commitment to external consumers; a brief that asks
for it.

## Hardware tier expansion cascade

DFK019_B, a runtime capability check, and, if needed, a runtime customization API for the DFK016
pipeline depth. It waits for an audience on more than one hardware tier. The same
decision covers a lower tier floor and a CPU execution path for fields (VULKAN_SUBSTRATE sections
0.1 and 6.1).

## Backlog

Debts that are open in the code, each with the step that pays it.

- A mood break has no consequence: nothing subscribes to `MoodBreakEvent`. W5.
- Colonists are seeded with no health, race, faction, social, mana or ether data. W5.
- An idle colonist wanders while its job reads `Idle`. W5.
- The launcher draws no colonist detail and no tick label; the reporter sends only the top skills.
  UI_1.
- No item and no obstacle is drawn. W6.
- Colonists are drawn as generated tiles, not sprites. W6.
- There is no render command for a projectile or a spell, and no alert, build or inspector UI. W6.

## Maximum engineering refactor

A parallel track, opt-in, that does not block shipping
([brief](/docs/methodology/MAXIMUM_ENGINEERING_REFACTOR.md)): formal verification of one isolation
property (track A), architecture rules held by the type system and analyzers (track B, partly
realized), and a replication kit for the methodology (track C, which needs a stable baseline).

## Pending amendments

These documents carry their own queue of amendments, in the text before their first section:

- [CONCURRENCY_AND_MEMORY_MODEL](/docs/architecture/CONCURRENCY_AND_MEMORY_MODEL.md)
- [ENGINE_LIFECYCLE_AND_TRANSACTIONS](/docs/architecture/ENGINE_LIFECYCLE_AND_TRANSACTIONS.md)
  (its state machines are F-101)
- [EXECUTION_AUTHORITY_MATRIX](/docs/architecture/EXECUTION_AUTHORITY_MATRIX.md)
- [IDENTITY_AND_ABI_CONTRACT](/docs/architecture/IDENTITY_AND_ABI_CONTRACT.md)
- [TIME_AND_CONSISTENCY_MODEL](/docs/architecture/TIME_AND_CONSISTENCY_MODEL.md)

Candidate for [MOD_OS_ARCHITECTURE](/docs/architecture/MOD_OS_ARCHITECTURE.md) section 9.2, where
the code does more than the text says:

- The menu pauses two things, the pipeline's run flag and `GameLoop`; the text names one.

## Beyond ship

Candidate ideas for after the first ship are in [IDEAS_RESERVOIR](/docs/IDEAS_RESERVOIR.md). An idea
there is not a commitment. One is already under contract:
[FHE_INTEGRATION_CONTRACT](/docs/architecture/FHE_INTEGRATION_CONTRACT.md) binds now, and its
activation waits for the conditions of its section D1.

## Findings ledger (F-series)

Live rows are in [LEDGER](/docs/LEDGER.md), closed rows in
[LEDGER_ARCHIVE](/docs/LEDGER_ARCHIVE.md). The row form and the rule for a new id are in the ledger
itself.

## See also

- [ARCHITECTURE](/docs/architecture/ARCHITECTURE.md) -- what is; this file says what is next.
- [DEVELOPMENT_SYSTEM](/docs/methodology/DEVELOPMENT_SYSTEM.md) -- how a step is run and closed.
- [KERNEL_ARCHITECTURE](/docs/architecture/KERNEL_ARCHITECTURE.md) -- the kernel invariants.
