---
register_id: DOC-A-ARCHITECTURE_V2
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.1.5
first_authored: 2026-07-15
last_modified: 2026-12-23
content_language: en
next_review_due: 2027-Q3
title: Dual Frontier architecture (umbrella; authored rework)
supersedes:
- DOC-A-ARCHITECTURE
last_modified_commit: f5c5e97
review_cadence: on-change+annual
last_review_date: 2026-12-23
last_review_event: 'DIST_1 2026-12-23 -- PATCH 1.1.4 -> 1.1.5. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION (checklist item [1]). Successor of DOC-A-ARCHITECTURE per EVT-2026-07-15-CORPUS_REWORK_R1_KERNEL_CORE; predecessor preserved at docs/architecture/historical/ as historical reference.
---

# Dual Frontier architecture

Dual Frontier is a colony simulation built as a native C++ kernel under a managed C# shell; this page is the orientation map — subsystem detail lives in the documents §6 points to.

> **Ratified successor (LOCKED v1.0.0 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION, 2026-07-17).** Successor of `docs/architecture/historical/ARCHITECTURE.md` (DOC-A-ARCHITECTURE, now SUPERSEDED). Produced by the corpus rework of 2026-07-15 (session report: [ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)); content verified against code at HEAD `35364c2`.

| Field | Value |
|---|---|
| Role | normative (ratified successor) |
| Successor of | `docs/architecture/historical/ARCHITECTURE.md` (DOC-A-ARCHITECTURE, now SUPERSEDED) |
| Scope | Cross-cutting orientation: project census, layer boundaries, csproj-verified dependency graph, runtime thread shape, pointers to subsystem authorities |
| Non-goals | Scheduling/bus mechanics (SCHEDULER_ARCHITECTURE.md, THREADING.md, EVENT_BUS.md); mod capability grammar (MOD_OS_ARCHITECTURE.md, MODDING.md); contract evolution rules (CONTRACTS.md); domain-authority precedence beyond citing the matrix |
| Authority domains | Project census; inter-assembly reference legality; layer-boundary rule; Presentation/Domain crossing rule |
| Defers to | KERNEL_ARCHITECTURE.md → К-L law · SCHEDULER_ARCHITECTURE.md → native scheduler design · THREADING.md → managed dispatch · EVENT_BUS.md → bus mechanics · MOD_OS_ARCHITECTURE.md → mod lifecycle/ALC · CONTRACTS.md → contract rules · EXECUTION_AUTHORITY_MATRIX.md → cutover gates |

## §1 Layer map (the real assembly set)

Thirteen managed `src/` projects (`git ls-files "src/*/*.csproj"`) plus the C++ kernel.

| Layer | Projects |
|---|---|
| Presentation | `Launcher` — window + render loop, single production renderer; `Runtime` — Vulkan substrate (`vulkan-1.dll` via pure P/Invoke) |
| Application | `Application` — EngineComposer/GameLoop, the distribution manifest and its loader, Mod OS (loader, registry, capability model, fault handling), PresentationBridge command queue, display composition. Since W4 it names no component, event, system or AI type: the game arrives through the mod pipeline. `DevBridge` — the development bridge, a socket through which a tool looks at a running engine; built on request only |
| Domain | `Systems` · `Components` · `Events` · `AI` · `Persistence` — game rules; multithreaded; renderer-agnostic |
| Infrastructure | `Core` — domain buses, scheduling dispatch facade; `Core.Interop` — P/Invoke bridge, NativeWorld handle, span/batch protocol; `Crypto.Future` — reserved FHE surface |
| Native kernel (C++23) | `Core.Native` — NativeWorld storage SSoT (К-L11), scheduler graph + wake registry (К-L12/К-L13), three-tier event bus (К-L15), GPU pipeline slots (К-L16) |

`DualFrontier.Contracts` sits beside the stack, referenced by every managed layer ([CONTRACTS.md](./CONTRACTS.md)). The Core row places "domain buses" inside managed Infrastructure — not a layering error, but it collides with a claim about *authority* over routing; §3 resolves that as one story.

## §2 Dependency rules

Verified against every `ProjectReference` in `src/*/*.csproj` at HEAD.

The Application row is the one W4 changed, and it is the wave's headline result: the four
engine→game edges are CUT, and `BoundaryRatchetTests` now measures an EMPTY set of such edges. The
previous version of this table listed those four edges under this same stamp after the cut had
landed, which made the corpus assert the exact opposite of the result — corrected here rather than
ledgered, because a stale row under a verification stamp is a false certification, not a residue.

| Assembly | References |
|---|---|
| Contracts | nothing (`Contracts.csproj` has no `ProjectReference`) |
| Core.Interop | Contracts; P/Invokes `DualFrontier.Core.Native.dll` (`BackgroundQueueInterop.cs:22`) |
| Components | Contracts, Core.Interop |
| Events | Contracts, Components |
| AI | Contracts, Components |
| Persistence | Contracts, Components |
| Core | Contracts, Core.Interop |
| Systems | Contracts, Core, Components, Events (Core internals via `InternalsVisibleTo`) |
| Application | Contracts, Core, Core.Interop (W4: the Components / Events / Systems / AI edges are cut; ratchet baseline 0) |
| DevBridge | Contracts, Core.Interop, Application (internals via `InternalsVisibleTo`; built only with `-p:DevBridge=true`) |
| Runtime | Core.Interop |
| Launcher | Application, Runtime (Application internals via `InternalsVisibleTo`); DevBridge only with `-p:DevBridge=true` |
| Crypto.Future | nothing (reserved surface) |
| Mods | Contracts **only**, and the shared mods a mod depends on; `Vanilla.Scenario` departs from this with Components, Systems and AI (F-100; mechanism below) |

**The mods row is held by a test, not by the compiler or the loader.** *Compile-time:* every shipped mod's `.csproj` references Contracts and at most the shared mod it depends on, except `mods/DualFrontier.Mod.Vanilla.Scenario`, which also references `Components`, `Systems` and `AI`; `ExampleModReferenceRatchetTests` reads the project file of every mod and holds each to it, with the references of Scenario as its one listed departure (an analyzer candidate is deferred — ANALYZER_RULES.md). *Load-time:* the per-mod collectible `ModLoadContext` does **not** filter assembly names — its `Load` override returns a shared-ALC-cached assembly when one exists and otherwise `null`, deferring to the default context (`ModLoadContext.cs:29-54`; no blocklist — the predecessor's "refusal list" never existed in code, see MODDING.md). What the ALC actually provides is per-mod collectible isolation and shared-ALC type identity, not reference policing.

Every edge runs downward or laterally within a layer — never upward, never circular — sharper than "strictly downward." Two shapes beyond simple downward: lateral edges inside one layer (Events/AI/Persistence → Components, Domain; Core → Core.Interop, Infrastructure) and a layer-skip (`Runtime`, Presentation, references `Core.Interop`, Infrastructure, directly). The standing carve-out is Presentation → Domain: never direct; render-relevant domain events cross the `PresentationBridge` queue, dispatched render-side per frame (`RenderCommandDispatcher`).

### §2.1 InternalsVisibleTo

An `InternalsVisibleTo` grant from an engine assembly to a game assembly falls under boundary law B-1 ([GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md](./GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md)). The one sanctioned grant is `DualFrontier.Core` → `DualFrontier.Systems`; it is in use (the seeded draws of `MovementSystem`) and goes in W5, and `BoundaryRatchetTests.EngineToGame_InternalsVisibleTo_EqualFrozenBaseline` (`tests/DualFrontier.Governance.Tests/`) fails on any other from the engine assemblies it names. A grant between engine assemblies does not cross that boundary, and the `.csproj` files are the list of them. Grants to `*.Tests` and `*.Benchmarks` are test access.

## §3 Scheduling and event routing: one story, not two

Per К-L12 (KERNEL_ARCHITECTURE.md Part 0): native kernel scheduling is sovereign — "dependency graph construction, runqueue maintenance, wake-up dispatch, phase composition, parallelism scheduling, priority arbitration, resource quota enforcement." Per К-L15 (KERNEL_ARCHITECTURE.md Part 0): the native three-tier bus is sovereign event-routing authority — "native kernel owns sovereign event routing для kernel-space and cross-layer events... type registry, subscriber registry, payload dispatch, wake firing, tier-based delivery semantics all native authority." Both are LOCKED law today. Component storage is the one leg already achieved in production — `NativeWorld` has been the sole storage backend since the K8.3+K8.4 cutover (К-L11).

Scheduling and event routing have not cut over. Today, in production:

- **Scheduling.** Phases are planned by the managed `DependencyGraph` — built EMPTY at composition (`EngineComposer.CreateSession`) and rebuilt with the real system set by `ModIntegrationPipeline.Apply` since W4 — and executed via `Parallel.ForEach` (`ParallelSystemScheduler.ExecutePhase`; the `ParallelSystemScheduler` constructor sets MaxDegreeOfParallelism = ProcessorCount − 2). The dual-registration loop in `EngineComposer.CreateSession` that also installs systems in the native `SystemGraph` is fed an empty core set, so the native graph holds no systems in production (F-70); what the loop would register is empty read/write component-id sets and a Timer wake at rate 1. The reverse-P/Invoke bridge that would let native dispatch drive managed execution (`ManagedSystemDispatcher.OnBatch`, `[UnmanagedCallersOnly]`; registered via `SchedulerAdapter.Register`) is on disk and exercised only by `BatchedCallbackTests.cs` — zero production call sites.
- **Event routing.** Every production event travels the one managed `DomainEventBus` behind `GameServices` (`src/DualFrontier.Core/Bus/GameServices.cs`, constructed in `EngineComposer.CreateSession`); the two `IGameServices` getters are bridges to it ([EVENT_BUS.md](./EVENT_BUS.md) §1). `BusFacade.UseNativeBusForDispatch` defaults `false`; no production code constructs a `BusFacade`. The native bus is touched in production by the Background-tier idle-slot drain each tick (`GameLoop.RunLoop`, via `ManagedBusBridge.DrainBackgroundBatch`), the per-mod unsubscribe of the unload chain, and the bus clear at shutdown (EVENT_BUS.md §4).

> **FENCED (target / planned — not current truth):** the cutover to native sovereignty is gated, not scheduled — no date, only conditions. Gate conditions, the equivalence-proof obligation, and the deletion triggers for the managed `DependencyGraph` and the managed `DomainEventBus` internals are specified in [EXECUTION_AUTHORITY_MATRIX.md](./EXECUTION_AUTHORITY_MATRIX.md) §3. Until those gates close, dual registration — every system in both graphs, every event representable on both bus vocabularies — is mandatory per that document's §3.3; a system or event visible to only one plane would make the equivalence gates untestable.

## §4 Governed vs ungoverned subsystems

- **`DualFrontier.AI`** is production-consumed but ungoverned. Only `Pathfinding` is: the Scenario mod references it (`ScenarioMod`, `ScenarioSeeder`, `ScenarioTerrain`), and its `.csproj` is the only one under `src/` or `mods/` that references `DualFrontier.AI`; neither `Systems` nor `Application` does (`MovementSystem` takes the Contracts `IPathfindingService`). `BehaviourTree` and `Jobs` have zero consumers outside `DualFrontier.AI` itself — a dormant surface shipping with the distribution. No architecture document owns `DualFrontier.AI`.
- **`DualFrontier.Persistence`** is production-orphaned. No `src/` or `mods/` project references it; its sole consumer anywhere is `tests/DualFrontier.Persistence.Tests`. The `SaveSystem` stub (`src/DualFrontier.Application/Save/SaveSystem.cs`, `NotImplementedException`) is deliberate and does not reference it, so the whole assembly is disconnected from the running game.

## §5 Runtime shape

One process, several thread populations:

- **Render main thread** — Launcher's window/render loop; consumes `PresentationBridge` commands each frame.
- **Simulation thread** — `GameLoop` runs the fixed-step tick (`TargetTps = 30f`, `GameLoop.cs`) on a dedicated background thread.
- **Managed scheduler workers** — `Parallel.ForEach` per phase, capped at `ProcessorCount − 2` (`ParallelSystemScheduler.cs`; see [THREADING.md](./THREADING.md)).
- **Native bootstrap pools** — the startup graph runs on them, and none outlives `df_engine_bootstrap`; while the engine runs there is no native worker thread.

Mods load into per-mod `AssemblyLoadContext`s in the same process; a mod whose system throws in `Update` or in an event handler is contained: its systems are skipped until it is unloaded and the core keeps running. The other fault paths, contained and not, are [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) §9.5.

## §6 Where the truth lives

| Doc | Owns |
|---|---|
| [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) | Part 0 К-L invariants, module purposes, two-phase bootstrap, interop patterns |
| [SCHEDULER_ARCHITECTURE.md](./SCHEDULER_ARCHITECTURE.md) | native scheduler design: work items, wake registry, cutover detail (successor of the former native-scheduler deliberation record) |
| [THREADING.md](./THREADING.md) | managed-side scheduling: dispatch facade, tick rates, async ban |
| [EVENT_BUS.md](./EVENT_BUS.md) | managed domain buses, native three-tier bus, intent and lease models |
| [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) | manifests, capability model, ALC lifecycle, unload chain, enforcement/fault model (folds in former MOD_PIPELINE.md + ISOLATION.md) |
| [VULKAN_SUBSTRATE.md](./VULKAN_SUBSTRATE.md) | GPU substrate: device/queue model, compute pipelines, shader toolchain |
| [ECS.md](./ECS.md) | storage access protocol |
| [CONTRACTS.md](./CONTRACTS.md) | marker interfaces, the one-router bus contract history, mod-to-mod contracts, evolution rules |
| `docs/mechanics/` (e.g. [COMBO_RESOLUTION.md](../mechanics/COMBO_RESOLUTION.md)) | gameplay-mechanic design intent (combo resolution, composite requests, resource models, golem ownership, feedback loops) — Category J, non-normative for engine authority |
| [docs/ROADMAP.md](../ROADMAP.md) | forward state — architecture answers "what is", the roadmap alone answers "what's next" |

## Cross-references

| Doc | Relation | Note |
|---|---|---|
| KERNEL_ARCHITECTURE.md | defers-to | К-L law, bootstrap, interop patterns |
| SCHEDULER_ARCHITECTURE.md | defers-to | native scheduler design |
| THREADING.md | defers-to | managed dispatch facade, tick rates |
| EVENT_BUS.md | defers-to | bus delivery mechanics |
| MOD_OS_ARCHITECTURE.md | defers-to | mod lifecycle, capability, ALC |
| MODDING.md | cites | ALC resolution truth (no refusal list) + mod-author guide |
| VULKAN_SUBSTRATE.md | defers-to | GPU substrate |
| ECS.md | defers-to | storage access protocol |
| CONTRACTS.md | cites | sibling umbrella document |
| EXECUTION_AUTHORITY_MATRIX.md | constrains | §3 cutover gates and deletion triggers |
| docs/ROADMAP.md | cites | forward state |

## Amendment protocol

Tier 1, LOCKED — amendments via FRAMEWORK.md §7.2 protocol. Amendment: surface the change to the owner (Crystalka); semver per FRAMEWORK.md §7.2 (PATCH correction, MINOR additive, MAJOR layer-map/dependency-rule inversion); propagate to citing documents.

## Change history

| Version | Date | Change |
|---|---|---|
| **1.1.5** | 2026-12-23 | **PATCH -- DIST_1.** §2: a test holds the references of every mod, not only of the Example mod. |
| **1.1.4** | 2026-12-23 | **PATCH -- IMPROVEMENT_1.** §2.1: the grant from Core to Systems is in use and goes in W5. |
| **1.1.3** | 2026-12-23 | **PATCH -- DEVBRIDGE_1.** §2 lists the assembly of the bridge. §1 gives the bridge its place in the layers. |
| **1.1.2** | 2026-12-22 | **PATCH -- LEDGER_1.** The event routing line counts the `IGameServices` getters that remain. The thread list says the same of the native pools as SCHEDULER_ARCHITECTURE §2.5. The §5 fault sentence covers event handlers and ends the skip at the unload. Line numbers into source files that moved are gone; files and members are named. |
| **1.1.1** | 2026-12-22 | **PATCH -- REV_5A (CORPUS_REVISION_1).** §2 Systems and mods rows, §3 scheduling and event routing, §4 `DualFrontier.AI`, the §5 fault sentence and the §6 CONTRACTS row describe the tree: one managed `DomainEventBus`, no AI reference from Systems or Application. §2.1 states the grant rule and the test that holds it in place of a census; §4 places the `SaveSystem` stub. |
| 0.1.1 | 2026-07-17 | HALT-1-ratified review correction (CORPUS_CLOSURE_INVERSION_B, D1 R1-1): §3 К-L15 quotation restored to canon fidelity — "для" reinstated inside the verbatim quote (the rework had silently anglicized it). |
| **0.1.0** (AUTHORED, pending ratification) | 2026-07-15 | Corpus rework: one current/target story for scheduling + event routing (§3); corrected mods-row mechanism (§2); added IVT census (§2.1) and governed/ungoverned census (§4); repointed §6 to the post-rework corpus. |
| 1.0.0 | 2026-06-12 | Predecessor's last LOCKED version (Architecture Truth Cascade rewrite). See `historical/ARCHITECTURE.md` for its full change history. |