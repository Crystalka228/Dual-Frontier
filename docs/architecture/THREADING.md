---
register_id: DOC-A-THREADING_V2
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.1.4
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-Q3
title: Multithreading (authored rework; absorbs the FEEDBACK_LOOPS engine cycle/snapshot rule)
supersedes:
- DOC-A-THREADING
last_modified_commit: ff24980
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'UI_2A 2026-12-24 -- PATCH 1.1.3 -> 1.1.4. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION (checklist item [1]). Successor of DOC-A-THREADING per EVT-2026-07-15-CORPUS_REWORK_R1_KERNEL_CORE; sole normative home of the engine cycle/snapshot rule (§7; gameplay residue in DOC-J-FEEDBACK_LOOPS).
---

# Multithreading

How Dual Frontier schedules and dispatches systems across the native kernel and the managed runtime — the К-L12 dependency graph, the managed dispatch facade that executes it today, execution contexts, tick rates, the feedback-cycle rule, and the async ban.

> **Ratified successor (LOCKED v1.0.0 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION, 2026-07-17).** Successor of `docs/architecture/historical/THREADING.md` (DOC-A-THREADING, now SUPERSEDED). Produced by the corpus rework of 2026-07-15 (session report: [ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)); content verified against code at HEAD `35364c2`.

## Status

| Field | Value |
|---|---|
| Role | normative (ratified successor) |
| Successor of | `docs/architecture/historical/THREADING.md` (DOC-A-THREADING) |
| Scope | Native `SystemGraph`/wake-registry/thread-pool; the managed dispatch facade (`DependencyGraph` + `ParallelSystemScheduler`); `[SystemAccess]`; execution contexts; tick rates; the feedback-cycle rule; the async ban |
| Non-goals | К-L invariant text (KERNEL_ARCHITECTURE.md Part 0); happens-before/lock-order model (CONCURRENCY_AND_MEMORY_MODEL.md); shutdown law (RESOURCE_OWNERSHIP_AND_LIFETIME.md); gameplay feedback-loop catalogue (FEEDBACK_LOOPS.md, Category J) |
| Authority domains | threading (dispatch mechanics, execution contexts, phase barrier, tick rates, async ban); descriptive authority over current wiring state only — the К-L12 text stays [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md)'s |
| Defers to | [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) К-L text · [EVENT_BUS.md](./EVENT_BUS.md) flush/tiers · [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) enforcement/fault lifecycle · [ECS.md](./ECS.md) storage · [CONCURRENCY_AND_MEMORY_MODEL.md](./CONCURRENCY_AND_MEMORY_MODEL.md)/[RESOURCE_OWNERSHIP_AND_LIFETIME.md](./RESOURCE_OWNERSHIP_AND_LIFETIME.md) concurrency and shutdown law |

## §1 Scheduling model overview

Scheduling is split across the kernel boundary the way an OS splits it: **kernel scheduling decisions are made natively** — dependency-graph construction, runqueue maintenance, wake dispatch, phase composition — per К-L12 (KERNEL_ARCHITECTURE.md Part 0) — that is the invariant's allocation; today's production wiring (§3) plans and dispatches on the managed side — while system execution bodies stay managed and dispatch from the managed side. On-demand activation (К-L13) means only runnable systems enter phase dispatch. Invariant wording is owned by KERNEL_ARCHITECTURE.md Part 0; this document describes the mechanism as it exists in code.

> **FENCED (target / planned — not current truth):** every "Planned" marker below describes scheduled work, not running code.

## §2 The native scheduler (К-L12)

The authoritative scheduler graph lives in the C++ kernel — `native/DualFrontier.Core.Native/src/system_graph.cpp` (`SystemGraph`, process-global `default_scheduler_graph()` singleton), exercised by `df_native_selftest` (`test/selftest.cpp:scenario_system_graph_*`). Each system registers a numeric id, FQN, read/write component-type id sets, priority class, and wake type, in two modes: **static graph** — Kahn's sort over all registered systems (`compute_static_graph`); **per-tick graph** — Kahn restricted to the runnable subset (К-L13, `compute_per_tick_graph`).

Edge semantics mirror the managed `DependencyGraph`: `A → B` means "B reads what A writes"; write-write conflicts return `-1` (`:269`); cycles return `-2` (`:348`); each BFS layer (`:303-335`) is a phase of mutually independent systems; `last_error()` carries diagnostics. Per-phase barrier type is configurable (`system_graph.h:47`): `Full` (0, default), `Partial` (1), `None` (2).

**Current-state note.** In production the native graph holds no systems: the composer registers over an empty core set and the pipeline's rebuild touches only the managed graph (§3; ledger F-70). The native scheduler therefore composes no phase, and phase composition and conflict detection are entirely the managed `DependencyGraph`'s job (§3).

The **wake registry** (`wake_registry.cpp`) holds per-type subscription tables for the five К-L13 wake types — Timer (subsumes `[TickRate]`), Event (bus publication), StateChange (write-through hook), Init (one-shot post-`SignalEngineReady`), Explicit (API-driven) — plus a runqueue of fired ids; `drain_runqueue` feeds `compute_per_tick_graph`. The kernel **thread pool** (`thread_pool.cpp`) serves the native bootstrap only: batched submission (`submit_batch`), a phase barrier (`wait_idle`), a work-stealing flag with no per-thread deques behind it; a thread count of 0 means `hardware_concurrency()`, fallback 4. No pool outlives `df_engine_bootstrap`.

Pipeline-slot transitions (`pipeline_slot.cpp`, К-L16) feed the wake machinery as a separate signal, not a sixth wake type: `FenceCompleted → ReadableAsTail` fires a wake hook with an observable fire counter (`df_pipeline_get_wake_fire_count`, `:328`). The `[WakeOnSlotTransition]` consumer attribute exists (`WakeOnSlotTransitionAttribute.cs`).

> **FENCED (target / planned):** subscriber-registry integration for `[WakeOnSlotTransition]` — [ROADMAP.md](../ROADMAP.md) §Native foundation tracks.

## §3 The managed layer — dispatch facade

`EngineComposer` (`src/DualFrontier.Application/Loop/EngineComposer.cs`) still contains the loop that registers every Core system **twice** at startup, but since W4 its core set is EMPTY and every production system is registered by a mod, reaching only the managed plane. What the loop would do, for the record:

1. With the **native graph**, via `SystemGraphInterop.RegisterSystem` + `WakeRegistryInterop.SubscribeTimer(id, 1)`, then `ComputeStaticGraph()` (the registration loop of `EngineComposer.CreateSession`) — empty read/write id sets, priority class Normal (`2`), TimerWake rate 1. Over the empty core set the loop registers nothing.
2. With the **managed `DependencyGraph`** (`src/DualFrontier.Core/Scheduling/DependencyGraph.cs`), which reads `[SystemAccess]` via reflection once at registration (`AddSystem`, `:36-63`), builds write-to-read edges over exact `System.Type` identity (`Build`, `:73-176`), rejects write-write conflicts and cycles, and groups systems into ordered `SystemPhase` lists.

> **FENCED (target / planned):** marshalling `[SystemAccess]` component ids into the native registry, so §2's graph carries real edges — [ROADMAP.md](../ROADMAP.md) §Native foundation tracks.

The production tick path runs through `ParallelSystemScheduler` (`src/DualFrontier.Core/Scheduling/ParallelSystemScheduler.cs`) — the **managed dispatch facade** retained at К10.1 closure when К-L6 ("game tick scheduler: managed") was superseded by К-L12. Per phase it runs due systems via `Parallel.ForEach` at `MaxDegreeOfParallelism = Math.Max(1, ProcessorCount − 2)`; the blocking join is the implicit phase barrier (`ExecutePhase`); after it, deferred events flush via `IDeferredFlush.FlushDeferred` ([EVENT_BUS.md](./EVENT_BUS.md)). `GameLoop` drives `ExecuteTick` on a `"SimulationLoop"` thread at a fixed 30 Hz step (`GameLoop.cs`).

The cross-layer **batched callback ABI** for native-driven managed dispatch (the К-L12 bridge) is on disk and test-exercised: `SchedulerAdapter.Register` (`SchedulerAdapter.cs:22`) registers `ManagedSystemDispatcher.OnBatch`, an `[UnmanagedCallersOnly]` reverse-P/Invoke entry point (`ManagedSystemDispatcher.cs:75`) — the single sanctioned reverse-callback path under Rule 5 (KERNEL_ARCHITECTURE.md §1.5). Its only callers today are `BatchedCallbackTests.cs`.

> **FENCED (target / planned):** production dispatch is planned to route through this adapter, gated per [EXECUTION_AUTHORITY_MATRIX.md](./EXECUTION_AUTHORITY_MATRIX.md) §3 cutover conditions; today dispatch runs exclusively through `Parallel.ForEach` above, the deletion trigger for the managed `DependencyGraph` is ratified law at EXECUTION_AUTHORITY_MATRIX.md §3 (fires when GATE-S1..S4 have held for one full release cycle — all four gates OPEN at ratification).

Mod systems are tracked for each load of a mod by `ModSubScheduler` (`ModSubScheduler.cs`): each mod ALC owns a sub-scheduler holding its registered systems, torn down when that load leaves; the native state of the mod goes only when no other load of it runs (MOD_OS_ARCHITECTURE.md §4.1 and §9.4; К-L12 kernel/user split).

## §4 `[SystemAccess]` declarations

Every system declares which components it reads and writes:

```csharp
// From src/DualFrontier.Systems/Pawn/ConsumeSystem.cs (verified at HEAD).
[SystemAccess(
    reads: new[]
    {
        typeof(NeedsComponent), typeof(JobComponent), typeof(MovementComponent),
        typeof(PositionComponent), typeof(WaterSourceComponent),
    },
    writes: new[] { typeof(ConsumableComponent) }
)]
[TickRate(TickRates.NORMAL)]
public sealed class ConsumeSystem : SystemBase { /* ... */ }
```

Conflict rules (identical in both graphs, per the shared contract in `system_graph.h`): two systems conflict if one writes what the other reads or writes; two systems writing **different** components don't conflict; two systems reading the same component don't conflict.

The attribute is read once via reflection at registration — no runtime reparse (`DependencyGraph.AddSystem`/`Build`; `ParallelSystemScheduler.BuildContext`, `:231-265`).

## §5 Execution contexts (К8.3+К8.4)

Each system runs under its own `SystemExecutionContext`, pushed before `Update` and popped in `finally` (`ExecutePhase`, `:149-164`), held in a `ThreadLocal<T>` slot per scheduler thread. It carries the active `NativeWorld`, the `IGameServices` aggregator, the system's `SystemOrigin`/`ModId` and the number of the load (`ModLoad`), the fault sink, and the Path β managed-storage resolver (MOD_OS_ARCHITECTURE.md, Path β section).

`[SystemAccess]` gates edge-building in `DependencyGraph` at registration. `DFK012_A` and `DFK012_B` check the calls of a system class against its declaration when `src/` and `mods/` are built; what the rule cannot see is in [ANALYZER_RULES.md](./ANALYZER_RULES.md) §1.1. A system written against the SDK is also held to its declaration when it runs, at the border, `SystemContextView` (MOD_OS_ARCHITECTURE.md §10.1).

## §6 Tick rates and wakes

`[TickRate]` sets the update period; constants per `TickRates` (`src/DualFrontier.Contracts/Attributes/TickRateAttribute.cs`):

| Tick     | Period      | Sample, from `src/DualFrontier.Systems` and `mods/` |
|----------|-------------|--------------------------------------------------------|
| REALTIME | every tick  | `ProjectileSystem`; also the default with no attribute |
| FAST     | 3 ticks     | `CombatSystem`, `DamageSystem`, `InventorySystem`, `SpellSystem` |
| NORMAL   | 15 ticks    | `ConsumeSystem`, `HaulSystem`, `ManaSystem`, `GolemSystem`, `WeatherSystem` (`mods/DualFrontier.Mod.Weather`) |
| SLOW     | 60 ticks    | `NeedsSystem`, `MoodSystem`, `EtherGrowthSystem` |
| RARE     | 3600 ticks  | `RaidSystem`, `TradeSystem`, `MapSystem` |

`TickScheduler` (`src/DualFrontier.Core/Scheduling/TickScheduler.cs`) keeps the monotonic tick counter and answers `ShouldRun` by `tick % ticksPerUpdate == 0` ; it holds nothing else, and the caller passes the cadence it read from the scheduler's metadata table. Native-side, the same period is the TimerWake type. The full К-L13 wake surface is declared by `[WakeOnEvent]`/`[WakeOnState]`/`[WakeOnInit]`/`[WakeOnExplicit]` (`WakeAttributes.cs`); in production no system is subscribed to the native wake registry (§3), and `TickScheduler.ShouldRun` selects the runnable set.

## §7 Feedback cycles and previous-tick snapshots

The dependency graph forbids cycles over the same components, or neither graph (§2, §3) can build phases. Game logic sometimes needs feedback anyway — one system writes a resource another reads to decide something, closing a cycle. The motivating case (a golem draining a mage's mana) is worked through in [FEEDBACK_LOOPS.md](../mechanics/FEEDBACK_LOOPS.md) (Category J); this section states the engine rule and mechanism the mechanic depends on.

**The rule** (carried over unchanged): any read that closes a cycle must go through a `_Previous` snapshot of the previous tick — the reader declares `reads: FooSnapshot` instead of `reads: FooComponent`, and something copies `FooComponent` into `FooSnapshot` once per tick. Both graphs build edges from exact `System.Type`/type-id identity (`DependencyGraph.Build`, `:79-96,202-224`; native `system_graph.cpp:217-222`), so a `FooSnapshot` reader simply cannot form an edge with `FooComponent`'s writer — no "Snapshot" name-matching exists in either graph. This is a modeling technique, not a scheduler feature. **Cost, if applied:** +1 tick latency (reader sees last tick's value); +1 O(N) copy pass per tick per participating component.

**DD-1, resolved false.** The predecessor self-flagged an unverified claim: `DependencyGraph` "marks every cycle and requires at least one side to use a `*Snapshot` component," throwing `IsolationViolationException` at registration otherwise. Checked against `DependencyGraph.cs` at HEAD: **false as stated.** `Build()` reports a cycle once, via `BuildCycleException` (`:239-260`) — a plain `InvalidOperationException` with no component-name inspection anywhere in the file. `IsolationViolationException` is thrown by nothing in the current tree; the type no longer exists as a throwable class — its only surviving mentions are past-tense doc comments (`SystemExecutionContext.cs`, `IModFaultSink.cs:12`, `SystemOrigin.cs:12`) describing the runtime guard deleted at К8.3+К8.4 (§5). The rule holds only because a distinct type structurally prevents the cycle, never because the graph recognizes "Snapshot" cycles specially — a real cycle fails the build like any other, regardless of naming.

**Not implemented.** No `*Snapshot` component exists anywhere in `src/DualFrontier.Components` (zero matches, repo-wide). The illustrating example is itself unbuilt — `GolemSystem.Update` is a `// TODO` no-op and `ReadPreviousTickManaState` throws `NotImplementedException` (`GolemSystem.cs:36-39,60-77`); `ManaSystem.Update` is likewise a stub — and no real cycle exists between them today: `ManaSystem` reads only `ManaLeaseOpenRequest`, so `GolemSystem` reading `ManaComponent` is a plain write→read edge, not a cycle. No generic snapshot-copy primitive exists in `NativeWorld` or the scheduler; a system using this rule must write its own copy. The predecessor's "Phase 5 — Feedback snapshot" anchor is stale — 2.0.0 removed the fixed five-phase scaffold (§3), and CONCURRENCY_AND_MEMORY_MODEL.md independently flags this as dangling (§9 item 4). If built, the correct anchor is the **tick boundary**, not a numbered phase — phase count is data-dependent (§2). Applicability, per the predecessor and unverified against running code: `GolemSystem`/`ManaSnapshot`, `EtherSurgeSystem`/`EtherSnapshot`, `ShieldBreakSystem`/`ManaSnapshot`. Gameplay detail: [FEEDBACK_LOOPS.md](../mechanics/FEEDBACK_LOOPS.md) (Category J).

## §8 Rule: async is forbidden

`async`/`await` are forbidden inside systems. `SystemExecutionContext` lives in `ThreadLocal`, bound to the current thread; `await` resumes on another thread where `SystemExecutionContext.Current` is `null`, so `SystemBase.NativeWorld`/`Services` throw `InvalidOperationException` (§5). Even with a context present, the write would happen outside the dependency graph's synchronization.

- **Law by convention** — [CODING_STANDARDS](../methodology/CODING_STANDARDS.md) §2.7 (no LINQ, no async in system/hot-path code); one named exception, `SimulationStateController.WaitForQuiescenceAsync`, a lifecycle controller, not a per-tick system.
- **Analyzer infrastructure is real, no longer non-detecting.** `DualFrontier.Analyzers` wires into every managed project under `src/` and `mods/` and ships the rules of [ANALYZER_RULES.md](./ANALYZER_RULES.md) §1.1. Since А'.9.1 (Phase β detection + Phase γ promotion, both 2026-07-01) they carry real detection; all but `DFL025_B` (IDE-only) break the build, and the census-pinned waivers are 2 for `DFK001` and 1 for `DFK022` ([ANALYZER_RULES.md](./ANALYZER_RULES.md) §1.4). This corrects the predecessor (2026-06-12, pre-Phase β/γ), which called the rules "non-detecting stubs" reporting zero diagnostics.
- **None of them is the async-ban rule**, though — they police native-boundary discipline, wake-type/pipeline-depth usage, and test discipline, not `async`/LINQ. CODING_STANDARDS.md §2.7 still says plainly: "no analyzer enforces it."

> **FENCED (target / planned):** detection of forbidden `async`/LINQ surfaces — [ROADMAP.md](../ROADMAP.md) §Analyzer track.

Instead of `async`: long-running work (pathfinding, serialization) goes through Application on a separate thread, results returned via event or command; waiting is unnecessary — the scheduler calls the system again next phase or tick.

## §9 Debugging conflicts

`DependencyGraph` throws `InvalidOperationException` with formatted diagnostics at `Build()` time (native: `last_error()`):

```
[SCHEDULER ERROR] Write conflict:
  DualFrontier.Systems.Combat.StatusEffectSystem writes HealthComponent
  DualFrontier.Systems.Combat.DamageSystem writes HealthComponent
Resolve: one of the systems must read instead of write, or be moved to a separate phase via a [Deferred] event.
```

```
[SCHEDULER ERROR] Cyclic dependency detected:
  CombatSystem → DamageSystem
  DamageSystem → CombatSystem
Resolve: break the cycle via a [Deferred] event.
```

An undeclared system fails immediately: `[SCHEDULER ERROR] System '…' has no [SystemAccess] attribute.` with the template to add (`DependencyGraph.AddSystem`, `:52-59`).

Runtime faults follow the origin split ([ENGINE_LIFECYCLE_AND_TRANSACTIONS.md](./ENGINE_LIFECYCLE_AND_TRANSACTIONS.md) §2.3): an unhandled **Core**-system exception propagates through `Parallel.ForEach` and crashes the process — a bug to fix. A **mod-origin** fault, from `Update` or from an event handler, is routed by `SystemExecutionContext.RouteFault` to the scheduler, which reports it to `ModFaultHandler`; the mod's systems are skipped until it is unloaded, and the mod is queued for unload at the next `ModIntegrationPipeline.Apply`. The core does not crash.

## §10 Shutdown

`EngineSession.Dispose` (`src/DualFrontier.Application/Loop/EngineSession.cs`) is the shutdown transaction (К-L20). It joins the simulation thread within a deadline (`GameLoop.TryStop`) and checks the pipeline quiescent before any teardown; a missed fence fails fast without native teardown. Mod systems get `OnDispose` when their mods unload (`ModSubScheduler.Teardown`), and the native world is destroyed through the checked destroy. The release order is [RESOURCE_OWNERSHIP_AND_LIFETIME.md](./RESOURCE_OWNERSHIP_AND_LIFETIME.md) §4.1 (the eight steps); the fence and abort rules are [CONCURRENCY_AND_MEMORY_MODEL.md](./CONCURRENCY_AND_MEMORY_MODEL.md) §6 (cancellation and shutdown). `GameLoop.Stop` (a 2-second join whose result is ignored) is not part of the transaction.

An exception out of the main loop takes the same order; one before it has none (ledger F-98).

## Cross-references

| Document | Relation | Note |
|---|---|---|
| [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) | defers-to | К-L invariant text; bootstrap; Rule 5 |
| [ECS.md](./ECS.md) | cites | `NativeWorld` span/batch protocol used inside a `SystemExecutionContext` |
| [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) | defers-to | Enforcement model, Path β resolver, mod fault lifecycle |
| [EVENT_BUS.md](./EVENT_BUS.md) · [VULKAN_SUBSTRATE.md](./VULKAN_SUBSTRATE.md) | cites | Deferred flush/bus tiers; fence-based GPU sync |
| [ANALYZER_RULES.md](./ANALYZER_RULES.md) | cites | Shipped rule registry and severities (§8) |
| [CONCURRENCY_AND_MEMORY_MODEL.md](./CONCURRENCY_AND_MEMORY_MODEL.md) / [RESOURCE_OWNERSHIP_AND_LIFETIME.md](./RESOURCE_OWNERSHIP_AND_LIFETIME.md) / [EXECUTION_AUTHORITY_MATRIX.md](./EXECUTION_AUTHORITY_MATRIX.md) | defers-to | Concurrency and shutdown law (§10); cutover gates (§3) |
| [FEEDBACK_LOOPS.md](../mechanics/FEEDBACK_LOOPS.md) / [COMPOSITE_REQUESTS.md](../mechanics/COMPOSITE_REQUESTS.md) / [COMBO_RESOLUTION.md](../mechanics/COMBO_RESOLUTION.md) (Category J) | cites | Gameplay applications for §7; multi-bus responses; `DamageIntent` ordering |

## Amendment protocol

Amendments surface to the owner (Crystalka) with rationale before landing — no default amendments to standing law. Semver: PATCH for correction, MINOR for additive sections, MAJOR for inverting described architecture; propagate to citing documents in the same change.

## Change history

| Version | Date | Change |
|---|---|---|
| 1.1.4 | 2026-12-24 | **PATCH -- UI_2A.** §3: a sub-scheduler belongs to one load of a mod, and the native state to the mod. §5: a context carries the number of the load. |
| 1.1.3 | 2026-12-23 | **PATCH -- GRAPH_B.** §5: a system written against the SDK is held to its declaration at the border. §5 and §8: the build checks a system class against its declaration. |
| 1.1.2 | 2026-12-23 | **PATCH -- GRAPH_A.** The analyzer item names `src/Directory.Build.props` without lines it does not have. §6: the tick rates stand in Contracts only. The analyzer item says every managed `src/` project where it gave a wrong number. |
| 1.1.1 | 2026-12-22 | **PATCH -- LEDGER_1.** §2 describes the native thread pool as built: it serves the bootstrap only and has no modes. §6: `TickScheduler` holds one counter and memoises nothing. §9 and §10 follow the code: a handler fault quarantines like a system fault, until the unload, and an exception out of the main loop takes the shutdown order. Line numbers into source files that moved are gone; files and members are named. |
| 1.1.0 | 2026-12-22 | **MINOR -- REV_5A (CORPUS_REVISION_1).** §10 describes the shutdown transaction that `EngineSession.Dispose` runs, in place of the known gap and its fenced target. §2, §3 and §6 state that the native graph and wake registry are empty in production; §4, §5, §6, §8 and §9 follow the code for the system declaration, the tick rates, the analyzer census and mod fault routing. |
| 0.1.1 | 2026-07-17 | HALT-1-ratified review corrections (CORPUS_CLOSURE_INVERSION_B, D1 R1-12/13/14): §1 К-L12 sentence gains the invariant-allocation-vs-production-wiring qualifier; §3 fence corrected to "no ratified deletion trigger" (EAM §3 names an advisory one); §8 waiver-census pointer §4→§1.4 and props anchor qualified to `src/Directory.Build.props` (the root file has unrelated content at those line numbers). |
| 0.1.0 (unreleased, AUTHORED) | 2026-07-15 | Successor of DOC-A-THREADING v2.0.0: new §7 absorbs the FEEDBACK_LOOPS cycle/snapshot rule (DD-1 resolved false); §8 corrected for reverse-stale analyzer claim; §2/§3 self-inconsistency fixed (native graph has zero edges in production); §10 adds the shutdown-gap pointer to the A1/A2 AUTHORED drafts. |