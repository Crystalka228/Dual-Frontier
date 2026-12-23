---
register_id: DOC-C-ROADMAP
project: Dual Frontier
category: C
tier: 2
lifecycle: Live
owner: Crystalka
version: 2.2.0
first_authored: 2026-07-15
last_modified: 2026-12-23
content_language: en
next_review_due: 2027-Q2
title: Roadmap
supersedes:
- DOC-A-MIGRATION_PLAN
review_cadence: on-closure+quarterly
last_review_date: 2026-12-23
last_review_event: 'DIST_1 2026-12-23 -- MINOR 2.1.0 -> 2.2.0. DIST_1 is done; PROJECT_GRAPH enters the order before UI_1 (operator, 2026-12-23).'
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
| 1 | PROJECT_GRAPH, stage A: structure | nothing |
| 2 | PROJECT_GRAPH, stage B: resources and order, in the analyzer | stage A |
| 3 | UI_1 | the operator's answer to its opening question; it brings the input bridge with it |
| 4 | W5 | UI_1, and the answer to its open question |
| 5 | W6 | W5, and the K-L17 layer framework |
| 6 | W7 | W5, what is left of the RNG law (F-42), and ratification of the persistence contract |
| 7 | W8 | W6 and W7 |

Stage C of PROJECT_GRAPH (tests) goes beside UI_1.

Beside this line stands the engine work under
[Native foundation tracks](#native-foundation-tracks); only what a step above names is scheduled.
Dynamic map expansion was named part of the scope to ship; no wave holds it and it has no design yet.

## PROJECT_GRAPH

One graph of the project with four layers, derived from the code and the project files; people write only what these do not
say. Structural: who depends on whom, who can do what. Execution: who runs after whom. Resource: who reads and changes which
data, the shared state of the engine included. Test: which checks a change owes, and which must not run together.

- **Stage A, structure.** The link gate: a dead link and a line anchor beyond its file fail `validate --armed` (first improvement
  reading, proposal 2). A block in the module documents for what a module can do and which contracts it provides; one owner for
  each capability; a derived map with queries. The duplicated rules that already differ are repaired. A pilot on four modules
  decides whether it goes on: twelve fixed questions with and without the map.
- **Stage B, resources and order.** A rule that a system reads and writes what its `[SystemAccess]` declares, and that names what
  it declares and never uses. State that exists once in a process is named by its owner, and changing it without the right is an
  error. The phases, and why two systems stand apart, can be asked for.
- **Stage C, tests.** The graph proposes the tests a change owes; a test that reaches serial state stands in its collection; the
  tests that only read source move to the analyzer or to `validate`.

It comes before W5 because W5 rewrites the ten running systems, and stage B then watches each from its first line.

## UI_1

The mod menu as one vertical slice. It opens with a question to the operator: its charter.

- A second sprite renderer, a glyph atlas, the mod menu screen, protection of root mods.
- A contained mod fault becomes visible in the game: F-97.
- What V0 left open: text and UI primitives, a debug overlay with a frame timer, pause on focus loss, and input
  forwarding (see the input bridge below).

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
  They cover the dispatch switch, access-set marshalling and the wake wire-up.
- A subscriber registry for `[WakeOnSlotTransition]`
  ([THREADING](/docs/architecture/THREADING.md) section 2).
- An owner for the bounded-queue law
  ([CONCURRENCY_AND_MEMORY_MODEL](/docs/architecture/CONCURRENCY_AND_MEMORY_MODEL.md) section 9).
- Input bridge: drained input events reach the simulation
  ([TIME_AND_CONSISTENCY_MODEL](/docs/architecture/TIME_AND_CONSISTENCY_MODEL.md) section 7).
  UI_1 needs it.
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
follows is not built. The completeness of `[SystemAccess]` left this track for
[PROJECT_GRAPH](#project_graph), stage B: the attribute is stable, so its rule waits for no lock.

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
