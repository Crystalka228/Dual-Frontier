---
register_id: DOC-A-EXECUTION_AUTHORITY_MATRIX
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.3.1
first_authored: 2026-07-15
last_modified: 2026-12-23
content_language: en
next_review_due: 2027-Q3
title: Execution Authority Matrix — sole-authority map, cutover gates, deletion triggers (the A0 contract)
last_modified_commit: b4bcfa4
review_cadence: on-change+annual
last_review_date: 2026-12-23
last_review_event: 'UI_1 2026-12-23 -- PATCH 1.3.0 -> 1.3.1. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: 'Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-DRAFTS_RATIFICATION (item [6]). The A0 cross-cutting contract — sole-authority matrix, cutover gates GATE-S1..S4/GATE-B1..B4, deletion triggers; ratified standalone with the fold path recorded as a forward amendment queue (ARCHITECTURE §2-fold, KERNEL Part 0 §3-annotations, FRAMEWORK §14.7 §4-amendment).'
---

# Execution Authority Matrix (the A0 contract)

> **Document class: LOCKED law (standalone).** Ratified authored-proposal → LOCKED v1.0.0 on 2026-07-17 by the DRAFTS_RATIFICATION cascade (EVT-2026-07-17-DRAFTS_RATIFICATION), per FRAMEWORK.md §7 (ratification protocol) / §7.2 (Tier-1 amendment-milestone protocol). This document is the A0 cross-cutting contract — the sole-authority map, the cutover gates and deletion triggers (§3), and the precedence proposal (§4). It joins the FRAMEWORK.md §14.7 (authority-surface predicate) surface as a Tier-1 LOCKED document.

**Status of the cutover claims.** Every "today" claim was authored against HEAD `6f39903` (2026-07-15) and re-verified against ratification HEAD `48983c4` (`= 2309f9b`) by this cascade: all code anchors held EXACT; all cross-document anchors were re-homed to the post-rework LOCKED successors and now cite by stable section + topic per CODING_STANDARDS.md §6.1 (citation form). At ratification all eight cutover gates (§3 GATE-S1…S4, GATE-B1…B4) were confirmed OPEN.

**Conflict rule (in force).** Where this document's §2 names the sole authority for a domain, that authority's document governs that domain (subject to §4, which is ADVISORY — see below). This document's own recorded conflicts with standing LOCKED law (§6.1) are an honest inventory to be closed by the named amendments, not a grant of precedence to this document over any LOCKED text; three of the originally-recorded conflicts were already resolved in-corpus by the 2026-07-15 KERNEL_ARCHITECTURE.md rework (§6.1 records their disposition).

**Deferred fold path (forward amendment queue — NOT executed by this cascade).** The DRAFTS_RATIFICATION cascade ratifies this document **standalone**; it does **not** execute the section folds below. They are recorded as a forward amendment queue, each to be carried by its own amendment protocol when scheduled (this table is the record; `docs/ROADMAP.md`, section Pending amendments, points here):

| Section | Deferred destination | Carrying protocol |
|---|---|---|
| §2 The matrix | [ARCHITECTURE.md](./ARCHITECTURE.md) — normative "who decides what" section | FRAMEWORK.md §7.2 (MINOR, additive) |
| §3 Cutover gates + deletion triggers | [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) Part 0 — К-L12/К-L15 row annotations + chronicle entry | FRAMEWORK.md §7.2 |
| §4 Precedence rule (P1–P3) | [FRAMEWORK.md](../governance/FRAMEWORK.md) §14.7 amendment | FRAMEWORK.md §7.2 schema-amendment |
| §1, §5, §6 | remain standalone here | — |

Until the §4 fold lands as a FRAMEWORK.md §14.7 amendment, **§4 P1–P3 remain ADVISORY** and conflicts between §14.7 surface members remain formally unarbitrable (§4 already states this — preserved unchanged). Until the §2/§3 folds land, ARCHITECTURE.md and KERNEL_ARCHITECTURE.md continue to cite this document as the cutover-gate authority (their citations upgraded from draft-qualified to LOCKED at ratification).

---

## 0. Why this document exists

The engine currently runs **two authority planes for the same decisions**:

- **Scheduling.** K-L12 (LOCKED) claims "Kernel scheduling decisions are made natively: dependency graph construction, runqueue maintenance, wake-up dispatch, phase composition, parallelism scheduling, priority arbitration, resource quota enforcement" (KERNEL_ARCHITECTURE.md Part 0 К-L12 (native kernel scheduling)). In production, at HEAD `6f39903`:
  - phases are built by the managed `DependencyGraph` (empty at `src/DualFrontier.Application/Loop/EngineComposer.cs`, rebuilt with the real set by `ModIntegrationPipeline.Apply`) and executed via `Parallel.ForEach` (`src/DualFrontier.Core/Scheduling/ParallelSystemScheduler.cs`);
  - the native graph is registered with "empty read/write component-id sets" (THREADING.md §3 (dual registration — empty native access sets); `EngineComposer.cs`) and a blanket Timer wake at rate 1 — and since W4 that loop iterates an EMPTY core set, so no production system reaches the native graph at all;
  - the batched-callback adapter is on disk but "Production per-phase dispatch does not yet route through it — the switch is `Planned`" (THREADING.md §3 (managed dispatch facade)).
- **Event routing.** K-L15 (LOCKED) claims "Native kernel owns sovereign event routing for kernel-space and cross-layer events" (KERNEL_ARCHITECTURE.md Part 0 К-L15 (native bus authority)). In production:
  - one managed `DomainEventBus` behind the `IGameServices` genre getters carries every production event (EVENT_BUS.md §1 (one generic router), §4 (division of labor today));
  - `BusFacade.UseNativeBusForDispatch` defaults to `false` (`src/DualFrontier.Application/Bus/BusFacade.cs`) and "No production code constructs a `BusFacade`" (EVENT_BUS.md §4 (BusFacade dormant, not constructed in production));
  - the live native touchpoints are the Background-tier drain, the (vacuous) per-mod bulk unsubscribe and the bus clear at shutdown (EVENT_BUS.md §4 (division of labor today)).

No existing document names a cutover gate or a deletion trigger for the managed side of either plane. FRAMEWORK.md §14.7 defines *which documents* are authoritative (`lifecycle == Live` OR (`lifecycle == LOCKED` AND `tier ∈ {1, 2}`), FRAMEWORK.md §14.7 (the authority-surface predicate)) but no precedence rule *between* them — two surface members that disagree about one domain are unarbitrable today. Two whole domains (persistence, entity identity) have no named owner at all.

This document is the missing contract: one matrix that names the sole authority per decision domain, the honest de-facto owner, the cutover terms for every split row, and the arbitration rule for conflicting documents.

## 1. The rule

**One decision domain → one sole authority → any number of facades and adapters.**

Definitions used by the matrix:

- **Authority** — the component (or document, in §4) that *decides*: it holds the mutable state of record for the domain and its verdicts are final. Two authorities for one domain is a defect, even while they happen to agree — agreement is a runtime accident, not a contract.
- **Facade / adapter** — *translates* between the authority and a consumer: marshals, batches, re-shapes, forwards. A facade may not reorder, veto, filter, or originate decisions. The moment it does any of those, it has silently become a second authority.
- **Declarer** — *states intent* and decides nothing: attributes (`[SystemAccess]`, `[TickRate]`, `[EventTier]`, `[Deferred]`), manifests, capability lists. A declaration is input to exactly one authority. A declaration consumed by two authorities independently — as `[SystemAccess]` is meant to be by both graphs, and `[TickRate]` is by the managed `TickScheduler` today and native TimerWake rates tomorrow (THREADING.md §6 (tick rates and wakes)) — is a latent fork: the two consumers can drift in how they interpret the same text.

A component may hold authority in one row and be a facade in another (the kernel is storage authority in R1 but decides nothing about mod load order in R4). What it may never be is both authority and facade *in the same row*.

## 2. The matrix

Column semantics: **Sole authority (target)** is the ratification-target owner. **De-facto owner (today)** is code truth at 2026-07-15 — where the two columns disagree, §3 names the cutover. **Forbidden second authority** names the specific thing that must never (again) decide in this domain.

| # | Decision / state | Sole authority (target) | De-facto owner (2026-07-15 truth; re-verified 2026-07-17 at HEAD `48983c4`, DRAFTS_RATIFICATION; R5, R6 and R9 re-read at `1ada0ef`) | Facades / adapters | Forbidden second authority |
|---|---|---|---|---|---|
| R1 | Entity / component / field state | Native kernel `NativeWorld` storage (K-L11, KERNEL_ARCHITECTURE.md Part 0) | **Same** — native since the K8.3+K8.4 cutover 2026-05-14 | `NativeWorld` handle + `SpanLease<T>`/`WriteBatch<T>` (Core.Interop, K-L7); Path β per-mod `ManagedStore` is a declared carve-out, not a fork (K-L3.1) | The managed `World` (already demoted to test fixture `ManagedTestWorld` per K-L11) |
| R2 | System hazards, execution order, wakes (scheduling *decisions*) | Native `SystemGraph` + wake registry (K-L12/K-L13, KERNEL_ARCHITECTURE.md Part 0) | **Managed `DependencyGraph`** builds the production phases — but since W4 the composer builds it EMPTY (`EngineComposer.cs`) and `ModIntegrationPipeline.Apply` rebuilds it with the real, mod-registered set. The native graph consequently holds NOTHING: the dual-registration loop (`EngineComposer.cs`) iterates the empty core set, so no production system reaches the native plane at all. Before W4 it held ten systems with empty access sets and Timer-1 wakes. That is a regression in К-L12's direction of travel and is ledgered as F-70, not accepted here | `SchedulerAdapter` + `ManagedSystemDispatcher.OnBatch` (`src/DualFrontier.Application/Scheduler/`, test-exercised only per THREADING.md §3 (managed dispatch facade)) | Managed `DependencyGraph` in production planning after the §3.1 cutover |
| R3 | Managed system invocation (dispatch of execution bodies) | Native scheduler dispatching batches over the K-L12 batched-callback ABI | `ParallelSystemScheduler.ExecutePhase` → `Parallel.ForEach`, MaxDoP = N−2 (`ParallelSystemScheduler.cs`), driven by `GameLoop` | `ParallelSystemScheduler` as pure batch executor (see note below — today it exceeds facade rights) | Any managed component composing phases or arbitrating priority post-cutover |
| R4 | Mod package dependencies & load order | Managed Mod OS: `ModIntegrationPipeline` + `ContractValidator` (`src/DualFrontier.Application/Modding/`; MOD_OS_ARCHITECTURE.md §0 (topological load order), §2.2 (manifest `dependencies` field)) | **Same** — managed, by design | Native per-mod unload primitive (executes teardown; decides nothing) | The native kernel — K-L12 owns per-tick *system* scheduling, not package ordering |
| R5 | Event routing, subscriptions, queues | Native three-tier bus (K-L15, KERNEL_ARCHITECTURE.md Part 0) | **One managed `DomainEventBus`** behind the `IGameServices` genre getters (`GameServices`; EVENT_BUS.md §1, §4), with the native bus beside it: `BusFacade.UseNativeBusForDispatch = false`, `BusFacade` not constructed in production (EVENT_BUS.md §4 (BusFacade dormant)). The managed-to-native cutover is open (F-57) | `BusFacade` (dormant), `ManagedBusBridge` (Background drain and the shutdown clear), `RestrictedModApi` (capability check, then publish) | The managed `DomainEventBus` as a second router after the §3.2 cutover |
| R6 | Event delivery invocation (when handlers actually run) | Per K-L15: publisher-thread sync (Fast), phase-boundary batched callbacks (Normal), idle-slot budget drain (Background) | On the one managed `DomainEventBus` behind the genre getters: `Publish` delivers sync, `IDeferredFlush.FlushDeferred` delivers after each phase barrier (EVENT_BUS.md §2 (deferred delivery; captured-context)). On the native bus beside it, the one live delivery is `GameLoop.RunLoop`'s Background drain each tick | `GameServices` aggregator (`IDeferredFlush`) | Two flush drivers for the same queue class; a facade that re-times delivery |
| R7 | Vulkan resources, queues, swapchain | `DualFrontier.Runtime` composition — `Runtime.Create` owns `VulkanInstance`/`VulkanDevice`/`Surface`/`Swapchain` (`src/DualFrontier.Runtime/Runtime.cs`), K-L19 fail-fast at `Runtime.cs` | **Same** — Runtime, per VULKAN_SUBSTRATE.md §2 | `LauncherRenderer` (Launcher); `df_vulkan_unload_mod_resources` K-L18 Step 3.6 placeholder (vacuous success today) | The C++ kernel DLL — `DualFrontier.Core.Native` owns zero GPU objects |
| R8 | Window & input pump | Launcher main thread — `runtime.Window.PumpMessages()` (`src/DualFrontier.Launcher/Program.cs`) | **Same**; input is routed by `InputRouter` to the open screen, else dropped | `InputQueue` (Runtime) | A second message pump anywhere; the simulation thread touching the window |
| R9 | Engine lifecycle & composition | `EngineSession` (`src/DualFrontier.Application/Loop/`), built by `EngineComposer.CreateSession`: composition and the shutdown transaction | **Same** for the session root and the shutdown transaction: `Program.Main` calls `EngineComposer.CreateSession` and disposes the returned `EngineSession`, under ENGINE_LIFECYCLE_AND_TRANSACTIONS.md and RESOURCE_OWNERSHIP_AND_LIFETIME.md. The session state machine (ENGINE_LIFECYCLE_AND_TRANSACTIONS.md §3.2) is an open target: no type represents it | `Program.Main` | A second composition root; subsystems self-composing at static-init time |
| R10 | Simulation time & tick | `GameLoop` fixed-step, `TargetTps = 30f` (`GameLoop.cs`) + `TickScheduler` monotonic counter | **Same** — managed; the native side holds no tick counter authority | Render loop reads via `PresentationBridge`; K-L16 slot tail defines the *display's view* of time, not its owner | The render loop ticking the sim (`Program.cs` step-3 comment already forbids); any second tick counter |
| R11 | Identity registries (entity / component-type / event-type / field / mod ids) | IDENTITY_AND_ABI_CONTRACT.md — the **LOCKED umbrella authority** (ratified 2026-07-17, citable as law) | Fragmented across five minting rules (see note below) — the mint implementations converge on the umbrella as its §1/§2 amendments land (§2 shipped, see [IDENTITY_AND_ABI_CONTRACT](./IDENTITY_AND_ABI_CONTRACT.md) §2) | n/a | A second mint for any of the five id spaces |
| R12 | Persistence snapshot (what is saved, when, by whom) | **Contract skeleton at PERSISTENCE_SNAPSHOT_CONTRACT.md (AUTHORED, held).** An implementation owner must still be named before any save cascade | Nobody (see note below) | Snapshot records exist unused (`src/DualFrontier.Persistence/Snapshots/`) | Everything, until an owner is named — two snapshot formats emerging independently is the failure this row exists to forbid |
| R13 | Configuration constants | **SETTLED at W4** — the distribution manifest | `game.manifest.json` + `DistributionManifestLoader` -> `ScenarioConfig` (`src/DualFrontier.Contracts/Distribution/ScenarioConfig.cs`) | The manifest (L4) | Per-subsystem config files introduced piecemeal beside the manifest |
| R14 | Packaging: which files are the game, and where in its folder each lies | The distribution project (`distribution/DualFrontier.Distribution.csproj`), from the root mods that `game.manifest.json` names and the optional mods it marks itself (GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md section 2, rule B-5) | **Same** -- `dotnet publish distribution -c Release` makes `dist/` | `mods/Directory.Build.targets` (`GetRuntimeModFiles`: what one mod gives) and the publish list of the Launcher, which report and decide nothing; the copies beside the Launcher in `bin/` serve a development build | A copy rule in a mod project or in the Launcher that ships a file past the distribution project; a folder gathered from `bin/` |

Reading rule: a row where target = de-facto and an owner is named is **settled** (R1, R4, R7, R8, R9, R10, R13, R14; for R9 the session state machine stays an open target). A row where they differ is **split** and demands §3 (R2, R3, R5, R6). R11 is **doc-owned, implementation pending** — the authority document is LOCKED while the code-side owner remains unbuilt (the versions surface shipped, F-59 in [LEDGER_ARCHIVE](../LEDGER_ARCHIVE.md); the owner did not). A row marked TBD/ownerless is **vacant** and demands an ownership decision before any feature lands in it (R12).

### 2.1 Row notes (the honest fine print)

- **R2 (split).** The native graph cannot decide anything today: with `ReadOnlySpan<uint>.Empty` reads/writes (`EngineComposer.cs`) it has no edges — THREADING.md §2 (native scheduler) records the same truth ("both modes sort an empty edge set") — and Timer-1-for-everything reduced K-L13's five wake types to "run everything every tick". Since W4 the split is wider still: the composer's core set is empty and mod-registered systems reach only the managed plane, so the native graph holds no systems whatever. The predecessor scheduling doc (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md`, now SUPERSEDED) self-reported "native scheduler live" — installed is not deciding.
- **R3 (split).** THREADING.md §3 (facade retained at К10.1) names `ParallelSystemScheduler` "the **managed dispatch facade** retained at К10.1 closure", but a facade that consults `TickScheduler.ShouldRun` per system (`ParallelSystemScheduler.cs` ff.) is *selecting* the runnable subset — a scheduling decision, K-L13's job. Under §1 definitions it is today a second authority wearing a facade label.
- **R5/R6 (split).** Observability is inverted: the dormant native path carries a full diagnostic ABI while "The managed `DomainEventBus` keeps no counters" (EVENT_BUS.md §7 (observability is inverted)), and `FastTierContractMonitor` polices a tier with zero production subscribers. K_CLOSURE_REPORT.md §2.17 keeps the source wording of К-L15 as a record; Part 0 carries the text (see §4 P3).
- **R9 (settled for the session root and the shutdown transaction).** `EngineSession.Dispose` runs the transaction: a bounded, checked join of the simulation thread and a pipeline-quiescence wait (fail-fast without teardown on a miss), the drop of deferred events, `ModIntegrationPipeline.UnloadAll`, the native scheduler and bus clears, then `NativeWorld.DisposeChecked`. `EngineSessionTransactionTests` and `CheckedDestroyTests` pin the order, the abort and the refusal. Open target: the session state machine of ENGINE_LIFECYCLE_AND_TRANSACTIONS.md §3.2 (F-101).
- **R11 (doc-owned, implementation pending).** The five spaces: `EntityId(Index, Version)` minted by `NativeWorld` (`src/DualFrontier.Contracts/Core/EntityId.cs:21`); component-type ids via the explicit `ComponentTypeRegistry` (K-L4, "Sequential IDs (1, 2, 3, ...) deterministic per mod load order", KERNEL_ARCHITECTURE.md §1.10 (component-type registry)); event-type ids minted by FNV-1a in `BusFacade` (EVENT_BUS.md §4 (BusFacade FNV-1a mint)) — the К-L4 rationale scopes its "FNV-1a collision-prone" rejection to component ids and names the event-type space separate (KERNEL_ARCHITECTURE.md Part 0 К-L4); field ids as interned strings; mod ids manifest-declared. The version-0 idiom survives at exactly ONE site since W4 deleted the composition root that carried the other (`new EntityId(start + j, 0)`, `src/DualFrontier.Persistence/Compression/EntityEncoder.cs:97`), where it is the tree's one sanctioned version fabrication under `DFK-WAIVER(DFK022)` (К-L22): a save carries index ranges and no versions, and there is no world to ask. Where it is NOT waived it collapses generation validation to "hope the index was never reused".
- **R12 (vacant).** `DualFrontier.Persistence` is referenced by no production assembly (tests only); "SaveSystem currently stub (NotImplementedException)" (`src/DualFrontier.Core.Interop/PipelineSlotInterop.cs:202`); Path β components are "not persisted by save system" (KERNEL_ARCHITECTURE.md Part 0 К-L3.1); Item 31 (historical/KERNEL_FULL_NATIVE_SCHEDULER.md) defers background-queue persistence. Meanwhile the kernel's Background queue already ships save-integrated serialization at the C ABI level — versioned wire format, К10.2 schema v1 (`background_queue.cpp:209`, `df_background_queue_serialize/deserialize` `:242/:275`; EVENT_BUS.md §6 (Background-tier capacity); save-boundary owner: PERSISTENCE_SNAPSHOT_CONTRACT.md) — a second snapshot format is already latent.
- **R13 (settled at W4).** The eleven scenario tunables that were hardcoded in the composition root — map extent, four seeds, and five starting counts — are declared in `game.manifest.json`, read by a strict typed loader that refuses an unknown key, a missing field, a negative count or a map with no area, and handed to the seeding mod as `IModApi.Scenario`. The engine reads none of them; it carries them. What remains ownerless is smaller and engine-side: `TargetTps = 30f` (`GameLoop.cs`), MaxDoP = N−2 (`ParallelSystemScheduler.cs`), priorityClass 2 / wakeType 0 / Timer rate 1 (`EngineComposer.cs`), window 1280×720 (`Game.cs`). Those are engine constants, not content, and the manifest is deliberately not the place for them. One carried-over constant changed meaning: `itemFactorySeed` (43 in the shipped manifest) no longer reproduces the pre-W4 item arrangement, because `ScenarioSeeder` excludes colonist tiles from the item pool by its own rule (`mods/DualFrontier.Mod.Vanilla.Scenario/ScenarioSeeder.cs:244`) where the deleted `ItemFactory` did not; colonist placement is bit-identical. The disjointness is deliberate and pinned by `ScenarioWaveGateTests.NoTwoStartingEntitiesShareATile`.

### 2.2 What the matrix does NOT decide

Scope boundaries, to prevent this document being over-read:

- It does not choose *implementations* — R2's authority column says the native `SystemGraph` decides, not how Kahn's sort is coded. Implementation truth stays with the subsystem docs (THREADING, EVENT_BUS, VULKAN_SUBSTRATE).
- It does not schedule the cutovers — §3 defines *what must be true*, never *when*. Sequencing is ROADMAP territory ("Architecture documents answer 'what is'; the roadmap alone answers 'what's next'", ARCHITECTURE.md §6 (where the truth lives)).
- It does not resolve the vacant row — R12 records that a decision is missing (making it is a deliberation, not an edit to this file); R11 carries a ratified doc-owner whose code-side implementation is ROADMAP work, and R9's session state machine is an open target; neither is a missing decision.
- It does not govern gameplay-protocol documents (COMBO_RESOLUTION, RESOURCE_MODELS, FEEDBACK_LOOPS) except where they touch a row's domain (e.g. deterministic ordering claims eventually collide with R2/R10).

## 3. Cutover contract for the split rows

### 3.0 What a cutover contract must contain

A split row is tolerable *only* under a contract with three mandatory elements:

1. **Named gate conditions** — checkable predicates, each independently falsifiable;
2. **An equivalence-proof obligation** — the two planes demonstrated equivalent on the *production* workload before the switch, recorded as evidence;
3. **A DELETION TRIGGER** — the event upon which the losing plane leaves production, named in advance.

Today none of the three exist anywhere for R2/R3 or R5/R6. The closest artifact was a code comment in the composition root, which went with `GameBootstrap` at W4 and two `Planned — see docs/ROADMAP.md` pointers (THREADING.md §3 FENCED (planned pointer); EVENT_BUS.md §4 FENCED (planned pointer)) — a roadmap pointer is a direction, not a gate.

### 3.1 Scheduling (R2 + R3): managed `DependencyGraph` → native `SystemGraph`

Gate conditions (all must hold):

- **GATE-S1 — real access sets.** The native registry receives the `[SystemAccess]`-derived component-type ids instead of empty spans (`EngineComposer.cs`), so the native graph actually has the edges K-L12 assumes. Since W4 the gate is open twice over: the spans are empty AND the loop is fed an empty system set.
  - *Open while:* any production `RegisterSystem` call passes `ReadOnlySpan<uint>.Empty`.
- **GATE-S2 — phase-composition equivalence on the production set.** For the production system set, the systems the root mods register (the core set is empty; not selftest synthetics), managed `DependencyGraph.GetPhases()` and native `compute_static_graph` + per-tick graphs produce equivalent phase partitions over N ≥ 1000 consecutive ticks. Today the only native-graph exercise is `df_native_selftest` with synthetic systems (`native/DualFrontier.Core.Native/test/selftest.cpp` ff.); no managed-vs-native equivalence test exists under `tests/` (the repo's only "equivalence" suite is GPU diffusion, `V1DiffusionEquivalenceTests.cs`), and the K-L14 evidence dashboard carries bus verification rows but zero scheduler-cutover rows.
  - *Open while:* no test under `tests/` compares the two planes' phase partitions on the production system set.
- **GATE-S3 — dispatch switch.** Production per-phase dispatch routes through `ManagedSystemDispatcher.OnBatch` via `SchedulerAdapter`, with mod-ALC lifecycle context surrounding the call sites (the K10.2 clause; its recital lived in the composition root W4 deleted and has no successor anchor — the clause itself is unchanged).
  - *Open while:* `SchedulerAdapter` has zero production call sites (its current state per THREADING.md §3 (managed dispatch facade)).
- **GATE-S4 — wake surface used beyond Timer-1.** The `[TickRate]` census maps to real TimerWake rates (not rate 1 for everything), and at least one non-Timer wake type (Event / StateChange / Init / Explicit) carries a production system — otherwise K-L13 is dead law.
  - *Open while:* the only production wake subscription is the blanket `SubscribeTimer(i, 1)` (`EngineComposer.cs`), which since W4 subscribes nobody.

**Equivalence-proof obligation:** an N-tick lockstep harness asserting equal phase partitions and equal per-tick runnable subsets, recorded as a K-L14 evidence entry and as dashboard verification rows (matching the three the bus already has).

**DELETION TRIGGER:** when S1–S4 have held for one full release cycle, the managed `DependencyGraph` **leaves production planning** — removed from the composer (`EngineComposer.cs`) and from the pipeline's rebuild, demoted to test oracle or deleted; `ParallelSystemScheduler` either reduces to a pure batch executor (no `ShouldRun` consultation, no phase-list ownership) or is deleted per the K10.1 Item 14 clause it was retained under ("may remain as managed scheduler adapter facade or be deleted"). The equivalence tests carry a second-order deletion gate: once the managed planner is gone they compare against a deleted implementation and must be retired in the same cascade — a zombie oracle is its own kind of debt.

### 3.2 Event routing (R5 + R6): managed `DomainEventBus` → native bus

Gate conditions (all must hold):

- **GATE-B1 — production construction.** `BusFacade` is constructed in the production composition root; every production event type is registered in the native type registry at startup; `UseNativeBusForDispatch` is set there, not in tests.
  - *Open while:* `BusFacade` has zero production constructor call sites (EVENT_BUS.md §4 (BusFacade dormant)).
- **GATE-B2 — dispatch equivalence.** For N ≥ 1000 ticks, the same publication set yields the same handler invocations at the same phase boundaries with the flag on vs off — including preservation of the captured-`SystemExecutionContext` law (handlers run under the *subscriber's* identity, EVENT_BUS.md §2 (captured-context law)) across the batched-callback ABI, and of `[Deferred]` snapshot re-entrancy semantics (EVENT_BUS.md §2 (snapshot re-entrancy)).
  - *Open while:* no flag-on/flag-off lockstep harness exists under `tests/`.
- **GATE-B3 — capability enforcement live.** Fast/Background per-FQN per-tier capability declarations (K-L15 row, KERNEL_ARCHITECTURE.md Part 0) are checked against at least one real mod manifest on the native path — the enforcement must have a non-vacuous population before it can be called sovereign.
  - *Open while:* production registers zero native subscribers (EVENT_BUS.md §4 — the bulk unsubscribe is "vacuously today").
- **GATE-B4 — observability parity.** The production path has counters *before* it switches (closing the EVENT_BUS.md §7 observability gap). Cutting over must not mean flying blind for the first time on the busiest path.
  - *Open while:* `DomainEventBus` exposes no publication/delivery counters.

**Equivalence-proof obligation:** the flag-on/flag-off lockstep run above, plus the existing S10 cross-tier re-entrancy probe (`SchedulerExtremeTests.cs`, cited in the K-L15 row) kept green, recorded as dashboard rows.

**DELETION TRIGGER:** the managed-to-native cutover (F-57): the managed `DomainEventBus` subscriber tables and `ConcurrentQueue` deferred queue leave production; an `IGameServices` getter that still exists then (an engine-internal bridge that retires with the genre markers at W5) is a facade over the native router; `IDeferredFlush` re-targets to the Normal-tier batch drain; `FastTierContractMonitor` gains a real population or is deleted; and the `UseNativeBusForDispatch` flag itself is deleted — a permanent runtime flag choosing between two routers is a standing second authority.

### 3.3 Interim coexistence rules (in force while any row stays split)

Until a split row's deletion trigger fires, the duplicate planes must at least not drift apart silently:

1. **Dual registration stays mandatory — and W4 left this rule FAILING.** Every production system is supposed to register with both graphs; the composer's loop (`EngineComposer.cs`) still does so for its core set, but that set is empty and every production system now arrives from a mod, which reaches the managed plane only. every production event type remains representable in both bus vocabularies. A system or event visible to only one plane makes GATE-S2/GATE-B2 untestable.
2. **The declarer stays single.** `[SystemAccess]`, `[TickRate]`, `[EventTier]`, `[Deferred]` remain the only sources both planes derive from — neither plane may grow a private side-channel declaration (a native-only priority table, a managed-only tier override).
3. **No new consumers of the losing plane's internals.** New code may consume the *surfaces* (`IGameServices`, `SystemBase`) but not `DependencyGraph` phase lists or `DomainEventBus` queue internals directly — every such consumer is one more edge the deletion trigger has to cut.
4. **Semantics changes land on both planes in one commit** or not at all: a delivery-mode tweak implemented managed-only widens the equivalence gap the gates must later close.

### 3.4 The debt rule (PA-003 refinement)

PROJECT_AXIOMS.md PA-003 §3.4 cites the "Three-graph + two-scheduler architecture" as justified complexity ("Simpler architectures (single scheduler / single graph) were considered and rejected", PROJECT_AXIOMS.md §3.4 (three-graph + two-scheduler application)). This document proposes the refinement:

> **Duplicate authority is justified complexity only while a named cutover gate and deletion trigger exist. Duplicate authority without them is architectural debt** — precisely the "hidden coupling that will require unwinding в 6 months" that PA-003 §3.3 instructs against, wearing soundness clothing.

Adopting this refinement touches PA-003's anchor text and therefore requires the PROJECT_AXIOMS §5 amendment protocol (Crystalka-surfaced, never default-amended).

## 4. Precedence rule for the §14.7 authority surface (proposal)

FRAMEWORK.md §14.7 admits a document to the authority surface (`lifecycle == Live` OR (`lifecycle == LOCKED` AND `tier ∈ {1, 2}`), FRAMEWORK.md §14.7 (the authority-surface predicate)) but says nothing about two admitted documents disagreeing. Proposed arbitration, in order:

1. **P1 — matrix wins on named domains.** For any domain with a row in §2, the document named in that row's authority column is the governing text for that domain; other surface members yield *for that domain only*. Example: scheduling semantics — KERNEL Part 0 (K-L12) + THREADING govern; ARCHITECTURE.md's one-line summary (§3, scheduling story) yields.
2. **P2 — specificity wins on unnamed domains.** Absent a row, the more specific subsystem document (THREADING, EVENT_BUS, VULKAN_SUBSTRATE, MOD_OS_ARCHITECTURE, ECS) beats the umbrella (ARCHITECTURE.md); the umbrella beats orientation/README text. Worked example: mods' reference surface — ARCHITECTURE.md §2 (layer table) says mods reference "**only** Contracts" while MOD_OS_ARCHITECTURE.md §5.4 admits "other shared mods"; under P2 MOD_OS governs and the umbrella needs a PATCH. (Pre-rework example; the umbrella since clarified §1.4 — mods additionally reference the shared mods they depend on — so the standoff is largely resolved; the example is retained as the P2 shape.)
3. **P3 — evidence-class documents never win.** Reports, dashboards, recon documents, and closure reports that are not LOCKED never override a surface member, whatever their tier. KERNEL_ARCHITECTURE Part 0 is the sole carrier of the К-L texts. One text stays outside it by its own exception: the full thesis of К-L14, in K_CLOSURE_REPORT.md §1.2, an EXECUTED record off the §14.7 surface. Until that thesis is rehomed, where the two differ the row of Part 0 governs.

**Adoption note:** §14.7 is "tunable law: it is stated here, and a change to it is an amendment of this section" (FRAMEWORK.md §14.7 (tunable-law self-amendment clause)). P1–P3 therefore cannot be adopted by this document or by ARCHITECTURE.md — they require a FRAMEWORK §14.7 amendment through the §7.2 schema-amendment protocol. Until that amendment lands, conflicts between surface members remain formally unarbitrable and this section is advisory.

## 5. Observability of authority

An authority claim nobody can catch being violated is decoration. Where violations of each row are detectable today:

| Row | Analyzer rule | Test / runtime check | Honest status |
|---|---|---|---|
| R1 storage | DFK011 (Error, enforcing) + DFK003/DFK003_1 (ANALYZER_RULES.md §1.1 (shipped rule registry)) | Span/batch suites; native selftest | Enforced |
| R2 scheduling decisions | **DFK012 deferred to the K-L21 LOCK cascade** (ANALYZER_RULES.md §4 (deferred registry)) | `df_native_selftest scenario_system_graph_*` (synthetic systems only, `selftest.cpp` ff.); zero scheduler-cutover dashboard rows | **Unenforced today** — nothing detects the managed planner deciding |
| R3 dispatch | none | `EngineComposerIntegrationTests` smoke | Unenforced today |
| R4 mod load order | none (DFK021 family deferred to K-L21) | `ContractValidator` Phases A–H at load time (MOD_OS_ARCHITECTURE.md §2.3 (validation — Phases A–H)) — a *runtime* gate, the right shape here | Enforced at load time |
| R5 event routing | **DFK015 deferred to the K-L21 LOCK cascade** (ANALYZER_RULES.md §4 (deferred registry)) | Native path exercised only by scheduler stress/extreme suites (EVENT_BUS.md §4) | **Unenforced today**, observability inverted (live path counter-less, EVENT_BUS.md §7) |
| R6 delivery invocation | none | S10 cross-tier re-entrancy probe (`SchedulerExtremeTests.cs`); `FastTierContractMonitor` — polices a tier with no production subscribers | Partially observed |
| R7 Vulkan | DFK019_A (Warning, enforcing) | `HardwareCapabilityCheck.Verify` fail-fast (`Runtime.cs`); `V1DiffusionEquivalenceTests` | Enforced |
| R8 window/input | none | none — there is no input→sim contract to violate yet | Unenforced today (vacuous) |
| R9 lifecycle | none | `EngineSessionTransactionTests`, `CheckedDestroyTests` | Teardown order, fence abort and checked destroy are tested; the session state machine is unbuilt |
| R10 tick | none | single-writer by convention only | Unenforced today |
| R11 identity | DFK004 (Error, enforcing) covers the component-type registry only | Generation checks defeated wherever the version-0 idiom appears | Partially enforced (one of five id spaces) |
| R12 persistence | none | none | Unenforced (nothing to enforce — ownerless) |
| R13 configuration | none | `DistributionManifestLoader` strict load at boot (refuses an unknown key, a missing field, a negative count, a map with no area); `DistributionManifestLoaderTests` | Settled; partially enforced -- the manifest's shape is checked at load, a second configuration source beside it is not detected |
| R14 packaging | none | `RootModListTests` (the mods of the project are those of the manifest), `DistributionFolderTests`, `GatheredFilesTests`, `RefusedPublishTests` (what a publish refuses, deletes and fills), `Published/FolderContentTests` (the exact files, no development bridge), `Published/PlayerStartTests` and `Published/PictureTests` (it starts, and says what is missing) | Settled; enforced on the hosted run, which publishes first. Locally the tests of a folder skip until somebody publishes |

The pattern is exact and worth stating: **the two split rows (R2, R5) are also the two whose analyzer rules were deferred** (DFK012 / DFK015, plus DFK018 quiescence — ANALYZER_RULES.md §4 (deferred registry)). The domains with duplicate authority are precisely the domains where no tooling would notice the duplicate deciding. Any ratified version of this matrix should treat "split row" as an automatic priority argument for the corresponding deferred rule.

## 6. Open questions and conflicts with current LOCKED texts

### 6.1 Conflicts this proposal has with standing LOCKED law

1. **Rule 5 vs K-L12 batched callbacks — RESOLVED in-corpus.** KERNEL_ARCHITECTURE.md §4 Rule 5 (reverse-invocation discipline) + Annex A-1 amend the predecessor's unidirectional Rule 5 to sanction the batched-callback reverse path; no outstanding conflict. (The pre-rework text survives only as Annex A-1 "было" record.)
2. **KERNEL §1.4 pre-K10 stratum — RESOLVED.** KERNEL_ARCHITECTURE.md §6 (threading summary) retires the predecessor §1.4 "pool idle" text; the Part-4 "Native event bus … не planned" open question is gone (К-L15 LOCKED).
3. **PA-003 §3.4 three-graph example.** Presently readable as indefinite tenure for graph coexistence; §3.4 above narrows it to gated tenure. Requires the PROJECT_AXIOMS §5 protocol. **(Still standing — the sole open conflict of this inventory.)**
4. **KFNS self-status — RESOLVED by retirement.** The scheduling-liveness overstatement lived in KERNEL_FULL_NATIVE_SCHEDULER.md, now SUPERSEDED (`historical/`); SCHEDULER_ARCHITECTURE.md is the successor and THREADING.md §2 carries the "installed ≠ deciding" truth.
5. **K-L4 vs FNV-1a event ids — RESOLVED.** KERNEL_ARCHITECTURE.md Part 0 К-L4 now scopes the FNV-1a prohibition to component ids and names the event-type id space as a separate, non-violating space owned by the bus.

### 6.2 Open questions (not resolvable by this session; need deliberation)

- **Q1:** Does the R5 cutover require the K-L21 Mod API lock first, given that GATE-B3's capability grammar is manifest-coupled and DFK015 was deferred to that same cascade?
- **Q2:** Who owns R12 — Application, the Persistence assembly, or the kernel (whose Background queue already carries save-integrated serialization, `background_queue.cpp:209` / EVENT_BUS.md §6 (Background-tier capacity))? Two save formats are already latent.
- **Q3:** Is `TickScheduler` part of the R2 scheduling authority (dies with the managed planner at GATE-S4) or a legitimate declarer-facade over TimerWake rates?
- **Q4:** Must the version-0 `EntityId` idiom (`EntityEncoder`; the composition-root site went with `GameBootstrap` at W4) be outlawed before R12 gains an owner, since persisted index-only ids make generation validation unrecoverable?
- **Q5:** Where does the input→sim contract live when input shall reach a system (`InputRouter` gives it to screens only) — a new matrix row, or an extension of R8?
- **Q6:** Does the §4 precedence amendment ride the register-inversion Cascade B (FRAMEWORK §14.9) or a standalone §14.7 amendment?

---

*End of document. Every "today" claim was authored against HEAD `6f39903` and was re-verified against HEAD `48983c4` at ratification (DRAFTS_RATIFICATION, 2026-07-17): all code anchors held EXACT; all doc anchors were re-homed to the post-rework LOCKED successors.*

## Change history

| Version | Date | Change |
|---|---|---|
| **1.3.1** | 2026-12-23 | **PATCH -- UI_1.** Row R14: the distribution project also ships optional mods, which are not started. Row R8 and Q5: input goes to the open screen. |
| **1.3.0** | 2026-12-23 | **MINOR -- DIST_1.** Row R14, packaging: the distribution project decides which files are the game. |
| **1.2.2** | 2026-12-22 | **PATCH -- LEDGER_1.** Line numbers into source files that moved are gone; files and members are named. |
| **1.2.1** | 2026-12-22 | **PATCH -- REV_6 (CORPUS_REVISION_1).** The amendment queue is recorded in section "Deferred fold path"; `docs/ROADMAP.md` points here. The two citations of EQ-b name what shipped, where it is recorded. P3 of section 4 and the R5/R6 note follow the move of the К-L texts into KERNEL_ARCHITECTURE Part 0 and the closing of K_CLOSURE_REPORT as an EXECUTED record; the rule of P3 is the same. No row of the matrix changes its authority. |
| **1.2.0** | 2026-12-22 | **MINOR -- REV_5A (CORPUS_REVISION_1).** R9 is settled for the session root and the shutdown transaction, the session state machine stays open; R5, R6 and section 3.2 state one managed `DomainEventBus` behind genre getters with the native bus beside it, the open target being the cutover (F-57); the Mod API law is K-L21 and its analyzer family DFK021; section 5 names the tests that exist; GATE-S2 names the production set the root mods register. |
