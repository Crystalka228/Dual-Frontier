---
register_id: DOC-A-KERNEL_ARCHITECTURE
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.4.10
first_authored: 2026-07-15
last_modified: 2026-12-23
content_language: en
next_review_due: 2027-Q3
title: DualFrontier Kernel — Architecture (authored rework; sole К-L canon carrier)
supersedes:
- DOC-A-KERNEL
review_cadence: on-change+annual
last_review_date: 2026-12-23
last_review_event: 'UI_1 2026-12-23 -- PATCH 1.4.9 -> 1.4.10. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
requirements_authored:
- REQ-K-L1
- REQ-K-L2
- REQ-K-L3
- REQ-K-L4
- REQ-K-L5
- REQ-K-L7
- REQ-K-L7_1
- REQ-K-L8
- REQ-K-L9
- REQ-K-L10
- REQ-K-L11
- REQ-K-L12
- REQ-K-L13
- REQ-K-L14
- REQ-K-L15
- REQ-K-L15_1
- REQ-K-L16
- REQ-K-L17
- REQ-K-L18
- REQ-K-L19
provenance_note: 'Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION (checklist items [1]+[2]: Annex A approved; REQ-K-L1..K-L19 carried over from DOC-A-KERNEL at this cascade). Part 0 is the sole К-L canon carrier (consolidated verbatim from K_CLOSURE_REPORT §2, resolves session finding N-1; ratified К-L14 exception: full thesis stays in K_CLOSURE_REPORT §1.2 per Q-N-8-2). Successor of DOC-A-KERNEL per EVT-2026-07-15-CORPUS_REWORK_R1_KERNEL_CORE; predecessor preserved at docs/architecture/historical/.'
---

# DualFrontier Kernel — Architecture

The native ECS kernel contract: the К-L invariant canon (Part 0) plus the current-truth architecture of storage, identity, boundaries, and the C ABI between the C++23 kernel and the managed layers.

> **Ratified successor (LOCKED v1.0.0 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION, 2026-07-17).** Successor of `docs/architecture/historical/KERNEL_ARCHITECTURE.md` (DOC-A-KERNEL, now SUPERSEDED). Produced by the corpus rework of 2026-07-15 (session report: [ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)); content verified against code at HEAD `35364c2`.

## Status

| Field | Value |
|---|---|
| Role | normative (ratified successor) |
| Successor of | `docs/architecture/historical/KERNEL_ARCHITECTURE.md` (DOC-A-KERNEL, LOCKED v2.6.2, now SUPERSEDED) |
| Scope | К-L invariant canon (Part 0, sole carrier); two-phase bootstrap; NativeWorld storage + span/batch protocol; type-id registry; dependency rules 1–5; C ABI error conventions; threading summary |
| Non-goals | Scheduling/bus/mod-lifecycle/Vulkan mechanism detail; roadmap history; per-rule analyzer specs; performance budgets |
| Authority domains | **storage/memory** (NativeWorld SSoT, span/batch, component lifetime) · **entity-identity** (component type ids; EntityId law shared with IDENTITY_AND_ABI_CONTRACT.md draft) · **boundary/layering** (dependency rules 1–5, P/Invoke surface) · **error-handling** (C ABI status-code law, four-category managed rule) |
| Defers to | [SCHEDULER_ARCHITECTURE.md](./SCHEDULER_ARCHITECTURE.md) → scheduling detail · [EVENT_BUS.md](./EVENT_BUS.md) → bus semantics · [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) → mod lifecycle · [VULKAN_SUBSTRATE.md](./VULKAN_SUBSTRATE.md) → gpu · [THREADING.md](./THREADING.md) → threading |

---

## Part 0 — К-L invariant canon

**This Part is the sole canonical carrier of К-L texts** (consolidated from K_CLOSURE_REPORT §2, which remains the closure-evidence record). One ratified exception: the К-L14 full thesis resides in K_CLOSURE_REPORT.md §1.2 per Q-N-8-2 LOCKED; this Part carries К-L14's abbreviated form, as the predecessor did.

Series state: **23 invariants** — К-L1..К-L20 (К-L6 SUPERSEDED listed for traceability, excluded from the count) + sub-invariants К-L3.1/К-L7.1/К-L15.1 + К-L22 (AUTHORED at ID_B_ENTITY_VERSIONS); К-L21 reserved separately. (The Part 0 table carries 24 canonical-text rows — the 23 active plus the superseded К-L6, retained verbatim.) Departures require an explicit re-architecture milestone (К-extensions cascade or supersession event recorded in the register), never spec-level adjustment mid-implementation.

Per-invariant format: status/LOCK-history line → canonical text (verbatim blockquote) → falsifiability commitments → implementation artifacts corrected to the tree at HEAD `35364c2` → DF-rule row stating the shipped analyzer truth per [ANALYZER_RULES.md](./ANALYZER_RULES.md) §1.1 (no rule is claimed Active that does not exist on disk).

### К-L1 — Native language C++23

**Status / LOCK history**: LOCKED at К0 (2026-05-07; foundational — no candidate phase); amended C++20 → C++23 at the STACK_UPDATE cascade (2026-07-17, v1.1.0, FRAMEWORK §7.2 Tier-1 protocol, operator-ratified).

> Native language: C++23 (MSVC/GCC/Clang). Compiled native, modern features (concepts, ranges, modules where applicable), no third-party dependencies в production binary.

**Falsifiability**: production code regressing к pre-C++23 dialect; a third-party C++ library introduced без explicit deliberation; managed C# bypassing the kernel via an alternative native binding.

**Implementation artifacts**: `native/DualFrontier.Core.Native/CMakeLists.txt:4-5` (`CMAKE_CXX_STANDARD 23` + `CMAKE_CXX_STANDARD_REQUIRED ON`); the kernel tree `native/DualFrontier.Core.Native/{include,src}/` uses C++23 stdlib plus the Vulkan SDK link required by the V1 compute substrate (`CMakeLists.txt:12,99`); no other third-party dependency.

**Amendment record (STACK_UPDATE, 2026-07-17)**: honest toolchain status — MSVC ships no stable `/std:c++23` switch yet; on MSVC, C++23 compiles under **`/std:c++23preview`** (the stable switch arrives with Build Tools 14.52; Microsoft flags preview features as changeable and not guaranteed ABI-compatible across releases). Containment rationale (operator-accepted): the kernel's external boundary is the C ABI (`extern "C"`, [IDENTITY_AND_ABI_CONTRACT.md](./IDENTITY_AND_ABI_CONTRACT.md) §3) — C++ standard-mode ABI does not cross it, and the toolset is pinned by the installed VS. On GNU/Clang the mode is plain `-std=c++23` (no preview split; emitted flag verified empirically at amendment time — DOC-E-LINUX_SANDBOX_ENV_BASELINE_REPORT D6). The move to the stable switch waits for a Windows build to be chartered (F-44, accepted).

**DF rule**: **DFK001** — Error, enforcing (shipped Release 1.0). Suppression census: exactly 2 DFK-WAIVERs, both DFK001, `src/DualFrontier.Runtime/Graphics/ValidationLayer.cs` (К-L19-sanctioned VK_EXT_debug_utils interop), census-pinned by meta-test.

### К-L2 — Bindings via pure P/Invoke

**Status / LOCK history**: LOCKED at К0 (2026-05-07); verified through К0–К10 + А'.7.x.

> Bindings: pure P/Invoke к `DualFrontier.Core.Native.dll`. Zero third-party C# binding library в production binary. Mirrors Vulkan substrate L2 commitment (zero third-party Vulkan binding library — direct C ABI к Vulkan loader через P/Invoke).

**Falsifiability**: a third-party C# binding library in production; managed code bypassing the single-DLL P/Invoke boundary; `Core.Native.dll` splitting into multiple production DLLs (the А'.7.5 source split preserved the single binary).

**Implementation artifacts**: `src/DualFrontier.Core.Interop/NativeMethods.cs` + partials `NativeMethods.{Bus,Compute,Fields,PipelineSlot,Scheduler}.cs` and the wrapper-local declarations in `BackgroundQueueInterop.cs` / `EventTypeRegistryInterop.cs` / `ModUnloadInterop.cs` — the only kernel-DLL DllImport sites in the solution (verified census); `native/DualFrontier.Core.Native/` builds the single `DualFrontier.Core.Native.dll`. (Predecessor's `NativeMethods.{Bootstrap,Storage,Span,Batch}.cs` partial names never shipped.)

**DF rule**: **DFK002** — Error, enforcing. Federated interop model (A'.9.1 Phase β §8): sanctioned P/Invoke surface = `DualFrontier.Core.Interop` (kernel boundary) + `DualFrontier.Runtime.Native` (Vulkan К-L19 + Win32 Launcher surface), one `SanctionedInteropSurface` definition shared by DFK002 + DFK001.

### К-L3 — Component storage paths (Path α default, Path β opt-in)

**Status / LOCK history**: LOCKED at К0 (2026-05-07); amended by sub-invariant К-L3.1 (LOCKED А'.0, 2026-05-10).

> Component storage paths: **Path α** (`unmanaged struct` implementing IComponent, native-side `NativeWorld` storage, structure-of-arrays layout via NativeMap<K,V>/NativeSet<T>/NativeComposite<T> primitives) is default. **Path β** (managed `class : IComponent` with `[ManagedStorage]` opt-in, mod-side per-mod ManagedStore<T> storage, Dictionary-shaped lookup) is per-component opt-in.
>
> Decision criterion is **per-component architectural fit**: Path α applies when conversion to `unmanaged struct` is justified (performance, locality, blittable layout, К8.1 primitive coverage); Path β applies when conversion forces structural compromise (managed-only references not expressible as К8.1 primitives, lazy state graphs, runtime-only computed handles, complex object graphs not blittable).

**Falsifiability**: Path α universal mandate reintroduced; Path β components persisting through the save system (Q4.b runtime-only lock); cross-mod managed-path direct access enabled (ALC isolation broken).

**Implementation artifacts**: `src/DualFrontier.Contracts/Core/IComponent.cs`; `src/DualFrontier.Contracts/Modding/ManagedStorageAttribute.cs` (Path β opt-in marker); `src/DualFrontier.Core.Interop/NativeWorld.cs` (Path α `AcquireSpan<T>` + `BeginBatch<T>`); `src/DualFrontier.Application/Modding/RestrictedModApi.cs` (Path β per-mod store instantiation). (No `src/DualFrontier.Modding/` project exists — the modding surface splits between Contracts and Application/Modding.)

**DF rule**: **DFK003** — Error, enforcing.

### К-L3.1 — Path β bridge formalization (sub-invariant of К-L3)

**Status / LOCK history**: AUTHORED and LOCKED at А'.0 (2026-05-10). First sub-invariant precedent («sub-invariant LOCKs while the parent stays candidate»), later applied to К-L7.1 and К-L15.1.

> Path β is **first-class peer** к Path α (not «α default plus β tolerated as exception» per superseded К4 «Hybrid Path» framing). Author choice is recorded explicitly via `[ManagedStorage]` opt-in; absence implies Path α.
>
> Per-component architectural fit (Path α for blittable-shape data; Path β for managed-only references, lazy state graphs, runtime-only handles, complex object graphs). Path β components are **runtime-only** (Q4.b lock — not persisted by save system); managed-storage lives per-mod (mod assembly's `RestrictedModApi` instance), reclaimed deterministically on `AssemblyLoadContext.Unload` per [MOD_OS_ARCHITECTURE.md §9.5 unload chain](MOD_OS_ARCHITECTURE.md).
>
> Within-mod cross-path access supported via **dual `SystemBase` API** (Q3.i lock): `SystemBase.NativeWorld.AcquireSpan<T>()` for Path α, `SystemBase.ManagedStore<T>()` for Path β. Performance characteristics visible per-call (no opaque dispatch).
>
> Cross-mod managed-path direct access is **structurally impossible** by ALC isolation; cross-mod data flow uses event/intent contracts per [MOD_OS_ARCHITECTURE.md §6 three-level contracts](MOD_OS_ARCHITECTURE.md).

**Falsifiability**: a Path γ candidate superseding Path β (currently none); a cross-mod managed-path access mechanism; Path β persistence enabled.

**Implementation artifacts**: `src/DualFrontier.Contracts/Modding/ManagedStore.cs`; `src/DualFrontier.Application/Modding/RestrictedModApi.cs` (Path β registration surface); `src/DualFrontier.Core/ECS/SystemBase.cs` (dual API: `SystemBase.NativeWorld` guard + `ManagedStore<T>` accessor; predecessor's `Systems/SystemBase.cs` path corrected).

**DF rule**: **DFK003_1** — Error, enforcing (underscore descriptor form per the 2026-07-01 descriptor-ID adjudication; dotted `DFK003.1` is the superseded convention).

### К-L4 — Explicit type ID registry

**Status / LOCK history**: LOCKED at К0 (2026-05-07).

> Component type IDs: explicit per-mod registration. FNV-1a hash auto-generation prohibited (collision-prone). Per-mod registration ensures deterministic ID assignment + cross-mod isolation.

**Falsifiability**: hash-based type ID auto-generation introduced; a cross-mod type ID collision; compile-time id generation (loses per-mod registration determinism).

**Implementation artifacts**: `src/DualFrontier.Core.Interop/Marshalling/ComponentTypeRegistry.cs` (§3 below); `src/DualFrontier.Contracts/Modding/IModApi.cs` (`RegisterComponent<T>()`); the eager per-mod allocation site `src/DualFrontier.Application/Modding/ModIntegrationPipeline.cs` (`RegisterModComponents`, called from the Apply pass-[4] hook) and its ownership read `ModRegistry.cs` (`ComponentTypesOf`); the implicit-path guard `src/DualFrontier.Core.Interop/NativeWorld.cs` (`ResolveTypeId`). Scope note: К-L4 governs **component** ids; event type ids are a separate FNV-1a-of-FQN space owned by the bus ([EVENT_BUS.md](./EVENT_BUS.md)) — a different id space, not a violation.

**Amendment record (ID-A, 2026-08-20)**: the canonical text above is **byte-unchanged**, and all four pinned properties hold — explicit registration, no hash-derived ids, deterministic assignment, cross-mod isolation. What changed is the **key**. Component identity is now the owner-scoped stable NAME — `(owner, type FullName)`, where owner follows the ledger convention `kernel` / `mod.<modId>` ([MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) §3.3 (owner strings)) — and no longer the CLR `Type` object. The operating-system framing is the point: a type name is a file name, an owner is the directory it sits in, and two mods that both ship a `Weather.StateComponent` hold two distinct component types with distinct ids, exactly as two same-named programs are two processes. Cross-mod isolation thereby becomes **structural** rather than dependent on mod authors choosing distinct names.

Three consequences are load-bearing. (a) The `Type` object is demoted to a **resolution cache** (`ConditionalWeakTable`, `ComponentTypeRegistry.cs:91`) that holds no authoritative state; the identity maps hold no `Type` reference at all. (b) The **sanctioned implicit path** is now narrow: first-use auto-registration is available only to NON-collectible surface, under owner `kernel` — engine and test ergonomics preserved — while a type from a collectible load context with no registration is a **loud refusal** naming the `IModApi.RegisterComponent` remedy (`NativeWorld.cs`). Silently filing a mod's component under `kernel` was the alternative, and it would merge identities across owners, which is the isolation clause inverted. (c) **Eager per-mod allocation at Apply** (`ModIntegrationPipeline.cs`) is what makes "explicit per-mod registration" literally true: the previous mechanism allocated the id lazily inside a tick, at a site in `Core.Interop` that knows nothing about mods, so the canon's letter and the shipped mechanism had drifted apart (identity recon anomaly A3, resolved here).

Sequential allocation is untouched — vanilla still occupies ids 1–21 in source order — and re-registering an identity that already holds an id **re-adopts** it, which is what re-attaches a reloaded mod to its surviving native store; a component whose layout changed between mod versions is refused by native at the same id and surfaces as a typed load failure. Scope honesty: this amendment closes the identity half of finding F-60 (reload adoption). F-60's ALC-reclamation half was measured during ID-A to have a **different cause** — a root created on the tick path, not by this registry — and remains OPEN; nothing in К-L4 asserts otherwise.

**DF rule**: **DFK004** — Error, enforcing.

### К-L5 — Declarative bootstrap graph

**Status / LOCK history**: LOCKED at К0 (2026-05-07).

> Bootstrap orchestration: declarative graph, native, parallel where deps allow. Symmetric к runtime second graph (К-L12 native scheduler dependency graph). Explicit dependencies — no implicit ordering, no startup-order anti-pattern.

**Falsifiability**: implicit startup ordering reintroduced; managed-side bootstrap fragments duplicating the native graph; circular dependencies allowed in bootstrap.

**Implementation artifacts**: `native/DualFrontier.Core.Native/src/bootstrap_graph.cpp`; `src/DualFrontier.Core.Interop/Bootstrap.cs` (`Bootstrap.Run` → `df_engine_bootstrap`, atomic success-or-rollback); `src/DualFrontier.Application/Loop/EngineComposer.cs` (managed orchestration entry since W4, 2026-08-31; it replaced `Loop/GameBootstrap.cs`, whose vanilla-content knowledge was the reason the engine referenced the game's assemblies). The invariant forbids managed bootstrap FRAGMENTS duplicating the native graph; one composer is one entry, so the rename changes nothing it protects. The composer deliberately does NOT carry the `Bootstrap` suffix, because DFK005 permits exactly one such name outside `DualFrontier.Core.Interop` and that permission is what W4 retired.

**DF rule**: **DFK005** — Error, enforcing.

### К-L6 — Game tick scheduler: managed [SUPERSEDED by К-L12]

**Status / LOCK history**: LOCKED at К0 → SUPERSEDED by К-L12 at К10.1 (2026-05-18). Original canonical text, preserved for traceability:

> Game tick scheduler: managed C#. Sequential dispatch (no native scheduler). Rationale: «Vanilla = mods» preserved via single managed dispatch path — К-L9 priority over implementation tier.

**Supersession rationale** (К10.1, 2026-05-18): the К10 arc ratified that К-L9 «Vanilla = mods» does not require a managed scheduler — the invariant survives through the facade pattern while native authority owns kernel scheduling decisions (К-L12 kernel/user split). К-L6 no longer manifests in production; К-L12 carries the invariant forward.

**DF rule**: **DFK006** — never activates; reserved historical entry, no enforcement (ANALYZER_RULES §4 realized decision record).

### К-L7 — Span protocol (parent invariant)

**Status / LOCK history**: LOCKED at К0 (2026-05-07); sub-invariant К-L7.1 below.

> Span protocol: read-only spans + write command batching. Mutation semantics explicit through API surface (AcquireSpan<T>() returns SpanLease<T>; BeginBatch<T>() returns WriteBatch<T>). Race conditions structurally impossible within tick boundary через single-writer per-tick discipline + read-span immutability while held.
>
> К-L7 atomic-from-observer invariant: within single tick T, all reads of component type T see consistent snapshot (no torn reads, no mid-tick mutation visibility leaks).

**Falsifiability**: torn reads within a tick boundary; mutation visibility leaking mid-tick (batch flushed before the boundary); single-writer per-tick discipline broken.

**Implementation artifacts**: `src/DualFrontier.Core.Interop/NativeWorld.cs` (`AcquireSpan<T>` / `BeginBatch<T>`); `SpanLease.cs` (read-span lifetime); `WriteBatch.cs` (batched writes); native protocol in `native/DualFrontier.Core.Native/src/world.cpp` + `capi.cpp` (span acquire/release + mutation-rejection counter; predecessor's `span_native.cpp` never existed).

**DF rule**: **DFK007** — Error, enforcing.

### К-L7.1 — GPU compute pipeline slot binding (sub-invariant of К-L7)

**Status / LOCK history**: AUTHORED at К10.3 v2 (2026-05-20) → LOCKED at A'.8 closure (2026-05-23, Q-N-8-1 batch).

> GPU compute writes к RawTileField storage bound к **pipeline slot** (К-L16 pipeline-managed dispatches). Sim-thread reads of pipeline-managed fields see **slot-tail state** (sim tick T+D reads dispatched-at-(T+D-1) state). One-tick lag (D=1 default per К-L16) bounded и deterministic.
>
> К-L7 atomic-from-observer invariant preserved within pipeline slot boundary; cross-slot reads see different snapshots (each pipeline slot maintains its own snapshot through GPU fence completion). One-tick lag is **opt-in coexistence с V1 sync default**: per-field author choice per К-L9 «Vanilla = mods». V1 К-L7 sync dispatch_compute_field path orthogonal и preserved для existing FieldHandle consumers.

**Falsifiability**: slot cross-contamination (slot T snapshot leaking into slot T+1 reads); GPU fence completion violated (sim reads dispatched-but-uncompleted state); К-L7 sync-default coexistence broken (V1 consumers force-migrated).

**Implementation artifacts**: `native/DualFrontier.Core.Native/src/pipeline_slot.cpp` (slot state machine); `compute_dispatch.cpp` (V1 К-L7 sync path — blocks until VkFence signals; preserved); `phase_compute.cpp` (Item 35 Phase.Compute scheduler integration); managed mirrors `NativeMethods.Compute.cs` + `PipelineSlotInterop.cs`. (Predecessor's `dispatch_compute_field*.cpp` / `Scheduler/Phase.Compute.cs` names never shipped.)

**DF rule**: **DFK007_1** — Error, enforcing.

### К-L8 — Component lifetime (native owns storage)

**Status / LOCK history**: LOCKED at К0 (2026-05-07).

> Component lifetime: native owns storage; managed holds opaque `IntPtr` через NativeWorld handle. Single ownership boundary; managed holds handle only. No managed-side component pool, no managed-side component lifetime tracking.
>
> Post-К-L11 production manifestation: NativeWorld is single source of truth для production storage; ManagedWorld retained as test fixture and research artifact only. К-L8 + К-L11 combined establish complete native authority over production component lifetime.

**Falsifiability**: a managed-side component pool reintroduced; dual ownership boundaries (a component living managed and native simultaneously); production construction of the managed world.

**Implementation artifacts**: `src/DualFrontier.Core.Interop/NativeWorld.cs` (opaque handle; `Dispose`, `DisposeChecked`, the finalizer); `src/DualFrontier.Application/Loop/EngineComposer.cs` (`CreateSession` -- production construction through `Bootstrap.Run`); `src/DualFrontier.Application/Loop/EngineSession.cs` (`Dispose` -- deterministic disposal through `NativeWorld.DisposeChecked`, К-L20); `tests/DualFrontier.Core.Tests/Fixtures/ManagedTestWorld.cs` (fixture only).

**DF rule**: **DFK008** — outside Roslyn scope; process-invariant with a git pre-commit hook designated as the alternative mechanism (ANALYZER_RULES §4). No Roslyn rule exists or is scheduled.

### К-L9 — Mod parity («Vanilla = mods»)

**Status / LOCK history**: LOCKED at К0 (2026-05-07); preserved through the К-L12 facade pattern at К10.1.

> Mod parity: vanilla mods register components and systems through the same IModApi as third-party mods. «Vanilla = mods» enforced at architecture level. No vanilla privilege: Vanilla.{Core,Combat,Magic,Inventory,Pawn,World} mods use identical registration surface as third-party.
>
> Post-К-L12 manifestation: К-L9 preserved через managed scheduler facade (IModApi-exposed surface) routing к native scheduler authority через C ABI batched callbacks. Mod system execution bodies remain managed; vanilla AND third-party uniformly. К-L9 invariant is preserved при К-L6 supersession by К-L12.

**Falsifiability**: vanilla privilege introduced (special registration surface, scheduler authority, or bus access); vanilla mods bypassing the К-L12 facade; «Vanilla = mods» purity failing the Phase B M-cycle verification.

**Implementation artifacts**: `src/DualFrontier.Contracts/Modding/IModApi.cs` (v3 unified surface); `mods/DualFrontier.Mod.Vanilla.{Core,Combat,Magic,Inventory,Pawn,World}/` -- the vanilla domain mods register through the same surface as `mods/DualFrontier.Mod.Example/`; their csproj files reference Contracts and, for the five that are not Core, `Mod.Vanilla.Core` (§4 Rule 4; predecessor's `vanilla/Vanilla.*` layout corrected). No `ManagedSchedulerFacade.cs` exists — the facade role is carried by `ParallelSystemScheduler` (`src/DualFrontier.Core/Scheduling/`) plus `BusFacade` (`src/DualFrontier.Application/Bus/`).

**DF rule**: **DFK009** — DEFERRED to the К-L21 LOCK cascade; no rule on disk (predecessor "Error, Active" claim withdrawn — Annex A-4).

### К-L10 — Decision rule (§8 metrics authority)

**Status / LOCK history**: LOCKED at К0 (2026-05-07).

> Decision rule: §8 metrics (GC pause time / p99 frame latency / long-run drift on weak hardware) supersede §6 «20% mean speed» as primary decision criterion. §8 captures actual project value (responsiveness on weak hardware, long-haul stability) rather than synthetic peak-speed comparisons.
>
> §6 «20% mean speed» framing superseded due to research framework reframe: synthetic peak-speed metrics не correlate с player experience on target hardware tier. §8 metrics directly map к К-L19 hardware tier commitment.

**Falsifiability**: «20% mean speed» reintroduced for go/no-go decisions; synthetic benchmarks overriding §8 empirical observations; К-L14 evidence contradicting the §8 framing.

**Implementation artifacts**: `docs/methodology/PIPELINE_METRICS.md` (metrics dashboard); [PERFORMANCE.md](./PERFORMANCE.md) (decision-rule reference — note its enforcement layer is currently unimplemented; see the session report §3 C12).

**DF rule**: **DFK010** — PERMANENTLY DROPPED per Q-L-9 + PA-002 («без костылей»); enforcement is FRAMEWORK/METHODOLOGY documentation discipline only (predecessor "Error, Active" claim withdrawn — Annex A-4).

### К-L11 — Production storage backbone (NativeWorld single source of truth)

**Status / LOCK history**: AUTHORED at К7 (V3-dominance evidence) → LOCKED at К8.4 v2 closure (Solution A commitment).

> Production storage backbone: **NativeWorld single source of truth** (Solution A). ManagedWorld retained as test fixture (ManagedTestWorld) and research artifact only.
>
> К7 evidence (V3 dominates V2 by 4-32× across §8 metrics) + «no compromises» commitment (К-L14 default-inclusion bias precedent) ratified Solution A choice. Single ownership boundary, single mental model, single storage authority.

**Falsifiability**: production construction of the managed world; dual storage backbones reintroduced; К-L7/К-L8/К-L9 breaking under the completed migration.

**Implementation artifacts**: `src/DualFrontier.Core.Interop/NativeWorld.cs` (production storage authority); `tests/DualFrontier.Core.Tests/Fixtures/ManagedTestWorld.cs` (fixture only); `EngineComposer.CreateSession` through `Bootstrap.Run` (sole production construction path).

**DF rule**: **DFK011** — Error, enforcing.

### К-L12 — Full native kernel scheduling

**Status / LOCK history**: AUTHORED at the К10 arc (2026-05-17) → AUTHORED at К10.1 closure (2026-05-18) → LOCKED at A'.8 (2026-05-23, Q-N-8-1 batch).

> Native kernel scheduling: sovereign per-tick scheduling for kernel-space systems (Core) native. Managed scheduler scope reduced к user-space (mod) systems within mod ALCs.
>
> Kernel scheduling decisions made natively: dependency graph construction, runqueue maintenance, wake-up dispatch, phase composition, parallelism scheduling, priority arbitration, resource quota enforcement.
>
> Cross-layer communication uses C ABI with batched callbacks (managed adapter receives batched managed-system dispatches from kernel scheduler). К-L6 SUPERSEDED by К-L12 — managed scheduler facade preserved for К-L9 «Vanilla = mods» uniformity.

**Current/target wiring (2026-12-22).** CURRENT — `EngineComposer.CreateSession` builds both graphs from an empty core system set: the native registration loop runs zero times and `SystemGraphInterop.ComputeStaticGraph` runs over nothing. `ModIntegrationPipeline.Apply` rebuilds only the managed `DependencyGraph` with the mod systems, so the native `SystemGraph` is empty in production (ledger F-70). Production phases are planned by the managed `DependencyGraph` and executed via `Parallel.ForEach` (`ParallelSystemScheduler.ExecutePhase`); the batched-callback adapter is on disk and test-exercised only (`BatchedCallbackTests`).

> **FENCED (target / planned — not current truth):** TARGET — sovereignty per the canonical text above: native per-tick graph over the runnable subset drives dispatch through the batched-callback ABI; the managed `DependencyGraph` is deleted. Cutover gates and the `DependencyGraph` deletion trigger per EXECUTION_AUTHORITY_MATRIX.md §3; sequencing per [docs/ROADMAP.md](../ROADMAP.md).

**Falsifiability**: managed scheduler reclaiming sovereign authority; cross-layer dispatch deviating from the batched callback ABI (synchronous per-system callbacks); mods reaching the native scheduler directly past the К-L9 facade. **Falsifiability clauses bind the post-cutover end state; the pre-cutover wiring above is the sanctioned migration state, not a falsification.**

**Implementation artifacts (on disk; dispatch switch pending)**: `native/DualFrontier.Core.Native/src/system_graph.cpp` (static + per-tick Kahn graphs), `wake_registry.cpp`, `scheduling_policies.cpp`, `state_change_filter.cpp` (write-through wake hook), `managed_callback.cpp` (batched-callback ABI), `scheduler_trace.cpp`, `scheduler_intrinsics.cpp`, `thread_pool.cpp`; managed adapter `src/DualFrontier.Application/Scheduler/SchedulerAdapter.cs:22` + `ManagedSystemDispatcher.cs:75` (`[UnmanagedCallersOnly]` `OnBatch`). (Predecessor's `scheduler_native.cpp` / `scheduler_graph.cpp` / `scheduler_runqueue.cpp` / `scheduler_wake.cpp` / `ManagedSchedulerFacade.cs` never existed.)

**DF rule**: **DFK012_A** (Error) and **DFK012_B** (Warning), enforcing: declared access. **DFK012**, the facade boundary — DEFERRED to the К-L21 LOCK cascade; no rule on disk (predecessor "Error, Active" claim withdrawn — Annex A-4). Mechanism detail defers to [SCHEDULER_ARCHITECTURE.md](./SCHEDULER_ARCHITECTURE.md).

### К-L13 — On-demand system activation (five wake types)

**Status / LOCK history**: AUTHORED at the К10 arc → AUTHORED at К10.1 (2026-05-18) → LOCKED at A'.8 (Q-N-8-1).

> On-demand system activation: **five wake types** — Timer, Event, StateChange, Init, Explicit. Only runnable systems enter phase dispatch; per-tick dependency graph computed on runnable subset (NOT full system inventory).
>
> Real-OS process-blocking model: systems wait on wake conditions analogously к OS process blocking states. Sparse-world efficiency: empty colony regions skip system dispatch entirely (no useless work on dormant entities).
>
> Cache locality improvement: runnable subset is typically small (gameplay-state-dependent), improves CPU cache hit rates relative к full-inventory dispatch.

**Current-wiring note (2026-12-22)**: no production system is subscribed to the native wake registry: the composer's registration loop, the only production caller of `SubscribeTimer`, runs over an empty core set (F-70). The runnable set is selected managed-side by `TickScheduler.ShouldRun` from each system's `[TickRate]`. Marshalling `[TickRate]` and `[WakeOn*]` declarations into the native registry is a target; the runnable-subset machinery is native-side complete and selftest-exercised ([THREADING.md](./THREADING.md)).

**Falsifiability**: falsified if the wake type set expands without a principled К-extensions cascade; if full-inventory dispatch is reintroduced post-cutover; if cache locality degrades systematically (co-fires К-L14 criterion 1).

**Implementation artifacts**: `native/DualFrontier.Core.Native/src/wake_registry.cpp` (subscription tables + runqueue); `src/DualFrontier.Core.Interop/WakeRegistryInterop.cs`; `src/DualFrontier.Contracts/Scheduling/WakeAttributes.cs` + `WakeOnSlotTransitionAttribute.cs`; `Contracts/Attributes/TickRateAttribute.cs` (Timer subsumes `[TickRate]`). (Predecessor's `scheduler_wake.cpp` and `SystemBase.RegisterWakeSource` never shipped.)

**DF rule**: **DFK013** — Warning, enforcing (efficiency-not-correctness class).

### К-L14 — Performance derives from cleanness (meta-invariant)

**Status / LOCK history**: AUTHORED at the К10 arc → AUTHORED at К10.1 → LOCKED at A'.8 (Q-N-8-1); canonical text ratified per Q-N-8-2 LOCKED (2026-05-23).

> **Abbreviated form**: Performance derives from cleanness; architectural completeness causes performance; tactical heuristics inapplicable в research framework; default-inclusion bias for architectural items. See K_CLOSURE_REPORT.md §1.2 for canonical text.

Canonical-text location is the ratified Q-N-8-2 hybrid: the full thesis (Causality + Empirical + Falsifiability + Default-inclusion bias + Burden of proof sub-clauses) resides in [K_CLOSURE_REPORT.md §1.2](K_CLOSURE_REPORT.md) — the one К-L text this Part does not carry in full.

**Falsifiability** (tracked in [K_L14_EVIDENCE_DASHBOARD.md](K_L14_EVIDENCE_DASHBOARD.md), verification log through #14 at HEAD — 13 in active log, #10 vacated): six criteria — performance-ceiling decrease under К-extension cascades (NOT falsified; А'.7.x +45% confirming), systematic hard-halt trend (NOT falsified; 1 soft-halt honestly annotated, retroactively closed), alignment-maturity reversal (NOT falsified), atomic-discipline breakdown (NOT falsified), completeness cost exceeding long-horizon payoff (deferred — metric TBD post-Phase B), soft-halt rate over threshold (provisional, threshold TBD per Q-N-8-7).

**Implementation artifacts**: none direct (meta-invariant); manifests through the other invariants' surfaces and the evidence dashboard.

**DF rule**: **DFK014** — outside Roslyn scope; the evidence dashboard is the designated mechanism (ANALYZER_RULES §4). No Roslyn rule exists or is scheduled.

### К-L15 — Native bus authority + three-tier event dispatch (parent invariant)

**Status / LOCK history**: AUTHORED at the К10 arc → AUTHORED at К10.2 (2026-05-18) → LOCKED at A'.8 (Q-N-8-1); sub-invariant К-L15.1 LOCKED earlier at А'.7.x.

> Native bus authority: native kernel owns sovereign event routing для kernel-space and cross-layer events. Bus implementation native: type registry, subscriber registry, payload dispatch, wake firing, tier-based delivery semantics all native authority.
>
> Three-tier dispatch (fast / normal / background) with tier declared per event type:
> - **Fast tier**: subscriber callback latency ≤ 1ms (immediate synchronous callback)
> - **Normal tier**: subscriber callback latency ≤ 1 tick (batched callback ABI, dispatched at tick boundary)
> - **Background tier**: subscriber callback latency ≤ N ticks (background queue + idle-slot dispatch; coalescable)
>
> Managed bus facade preserved as IModApi-exposed surface (К-L9 uniformity); implementation routes through C ABI bridge к native bus. Fast/background event publish/subscribe requires per-FQN per-tier capability declarations.

**Current/target wiring (2026-12-22).** CURRENT — production events travel one managed `DomainEventBus`, held by `GameServices`; the two `IGameServices` genre getters return the same facade over it (`UnifiedGenreBus`). The native bus sits beside it: `BusFacade.UseNativeBusForDispatch` defaults `false` and no production code constructs a `BusFacade`. Live native touchpoints: the Background-tier drain each tick (`GameLoop.RunLoop` via `ManagedBusBridge.DrainBackgroundBatch`), the per-mod native unsubscribe at unload (vacuous — production registers no native subscribers) and `df_bus_clear` at shutdown (`ManagedBusBridge.Shutdown`, called by `EngineSession.Dispose`).

> **FENCED (target / planned — not current truth):** TARGET — sovereign native routing per the canonical text above; the facade flag flips and the managed dispatch path retires (the managed-to-native cutover, ledger F-57). Gates per EXECUTION_AUTHORITY_MATRIX.md §3; sequencing per [docs/ROADMAP.md](../ROADMAP.md).

**Falsifiability**: managed bus reclaiming sovereign authority; tier latency contracts violated (fast > 1ms; normal > 1 tick; background beyond its N-tick bound); mods reaching the native bus without capability declaration; К-L15.1 violation. **Falsifiability clauses bind the post-cutover end state; the pre-cutover wiring above is the sanctioned migration state, not a falsification.**

**Implementation artifacts (on disk; dispatch switch pending)**: `native/DualFrontier.Core.Native/include/bus_native.h` (single C ABI surface, unchanged through А'.7.x + А'.7.5); `bus_fast.cpp`, `bus_normal.cpp`, `bus_background.cpp`, `bus_common.cpp` (+ `background_queue.cpp`, `event_type_registry.cpp`); `src/DualFrontier.Application/Bus/BusFacade.cs` + `ManagedBusBridge.cs`.

**DF rule**: **DFK015** — DEFERRED to the К-L21 LOCK cascade; no base rule on disk (predecessor "Error, Active" claim withdrawn — Annex A-4). Sub-rule DFK015_1 is shipped — see К-L15.1. Bus semantics defer to [EVENT_BUS.md](./EVENT_BUS.md).

### К-L15.1 — Three-tier independence (sub-invariant of К-L15)

**Status / LOCK history**: AUTHORED and LOCKED at А'.7.x cascade #0 γ4 load-bearing commit `08d0bba` (2026-05-21; sub-invariant LOCKs while the parent stays candidate); compile-time layer materialized at А'.7.5 (2026-05-22).

> Each tier owns architectural isolation at **three structural layers**:
>
> **Layer 1 — State layer** (per-tier state struct): FastTierState / NormalTierState / BackgroundTierState с separate `std::mutex`, separate `next_seq` counter, separate subscriber map, separate pending queue where applicable. No shared mutable state between tiers.
>
> **Layer 2 — Runtime layer** (subscription ID disambiguation): Subscription ID space uses **high 8 bits = tier identifier + low 56 bits = per-tier sequential counter**. Cross-tier collisions structurally impossible. `df_bus_unsubscribe` dispatches via tier-bit; `df_bus_clear` acquires three tier mutexes in fixed `fast → normal → background` order for deadlock safety.
>
> **Layer 3 — Compile-time layer** (А'.7.5 materialization, source split bus_native.cpp → 4-file): Source-level translation unit separation per tier. `bus_fast.cpp` / `bus_normal.cpp` / `bus_background.cpp` host tier-specific implementations; `bus_common.cpp` hosts shared helpers + dispatch entry points (single C ABI surface preserved per К-L2). Compile-time enforcement: tier implementation cannot accidentally reach into another tier's state struct (translation unit boundaries enforce isolation at compile level).
>
> **Cross-tier publish semantics**: Fast subscriber callback MAY publish events к any tier — re-entrant safe through mutex isolation (post-А'.7.x); pre-А'.7.x single shared mutex prevented re-entrant publish и was a structural deadlock hazard. К-L15.1 closes the deadlock hazard.

**Falsifiability**: falsified if tier dependence returns at the state level (shared mutex), the runtime level (shared subscription counter, broken tier-bit disambiguation), or via cross-tier re-entrancy deadlock (regression of the S10 probe — `tests/DualFrontier.Core.Tests/Scheduling/SchedulerExtremeTests.cs`); or if the compile-time layer boundary is crossed.

**Implementation artifacts**: `native/DualFrontier.Core.Native/src/bus_fast.cpp` / `bus_normal.cpp` / `bus_background.cpp` / `bus_common.cpp`; internal header `src/bus_native_internal.h` (predecessor's `bus_internal.h` name corrected). Evidence at LOCK: 48-way contention closed (Bug #4); S10 PASS post-split; O(N²)→O(N) coalesce (Bug #3); +45% throughput.

**DF rule**: **DFK015_1** — Error, enforcing (three-tier mutex managed-facade discipline, NativeBoundary category).

### К-L16 — Simulation tick pipeline depth (D ≥ 1, configurable 1–3, default 2)

**Status / LOCK history**: AUTHORED at the К10 arc → AUTHORED at К10.3 v2 (2026-05-20) → LOCKED at A'.8 (Q-N-8-1).

> Simulation tick pipeline depth: **D ≥ 1** (configurable 1-3, default 2). Simulation thread runs D ticks ahead of display thread для pipeline-managed dispatches.
>
> Cross-layer async operations (GPU compute pipeline-managed via К-L7.1, network, disk I/O) have **full pipeline-depth window** к complete без blocking simulation thread. Display thread reads results from simulation tick (CurrentSimTick - D).
>
> Pipeline drain orderly at save/pause; pipeline refill orderly at load/resume.
>
> К-L16 establishes **display latency invariant** (D × tick_period); К-L15 fast tier latency invariant (subscriber response ≤1ms) preserved independently (orthogonal latency contracts).

**Falsifiability**: D < 1 (display reading ahead of simulation); D > 3 proving empirically necessary; drain/refill ordering violated (save/pause observes mid-pipeline state); К-L15 fast-tier contract degraded by К-L16.

**Implementation artifacts**: `native/DualFrontier.Core.Native/src/pipeline_slot.cpp` (D-slot state machine); `phase_compute.cpp` (per-tick dispatch coalescing to the async compute queue); `src/DualFrontier.Core.Interop/PipelineSlotInterop.cs:29,32,74` (`DefaultDepth = 2`, `MaxDepth = 3`, `Init(depth)`). Honesty note: the predecessor evidence record listed `SimulationLoop.cs` / `DisplayLoop.cs` / `PipelineDepthSetting.cs` — none exist. The managed loop today is the single fixed-step `GameLoop` sim thread plus the Launcher render thread ([THREADING.md](./THREADING.md)); the D-lookahead pair is carried by the slot machinery and depth constants, not dedicated loop classes.

**DF rule**: **DFK016** — Warning, enforcing (depth-constant discipline vs hardcoded D; Phase 0 «retain α» ratified per Q-L-16).

### К-L17 — Display composition multi-layer

**Status / LOCK history**: AUTHORED at the К10 arc → AUTHORED at К10.3 v2 (2026-05-20) → LOCKED at A'.8 (Q-N-8-1).

> Display composition multi-layer: Display tick T composites multi-layer state where layers carry **independent latency contracts**:
> - **SimState layer**: К-L16 pipeline tail (for pipeline-managed) либо current sim state (for К-L7 sync)
> - **Intent overlay**: current input state, ≤ 16ms latency (one render frame at 60Hz)
> - **CombatFeedback layer**: К-L15 Fast tier consumers, ≤ 17ms event-к-visible (fast tier callback ≤ 1ms + render frame budget ≤ 16ms)
> - **Static layer**: loaded assets (no latency contract — static for tick duration)
>
> **Composition order**: SimState rendered first, intent + combat overlays composited on top, static last.
>
> **Framework location**: `src/DualFrontier.Application/Display/` (Application layer above Rendering/IRenderer abstraction per S-LOCK-11 К10.3 v2). Renderer interfaces preserved unchanged (К10.3 v2 did not touch renderer abstraction).
>
> **Layer registration**: Mod-registered layers declare via `[Layer(LayerType.Intent | CombatFeedback)]` attribute (Contracts/Display) + capability tokens `kernel.layer.intent:{FQN}` / `kernel.layer.combat_feedback:{FQN}` (granular per FQN per tier per S3-Q5 + S8-Q3 pattern). Per К-L9 «Vanilla = mods», vanilla layers register through same attribute + capability pattern.

**Current-wiring note (2026-12-22)**: the layer descriptors the registry emits are `<owner>.layer.intent:{FQN}` and `<owner>.layer.combat_feedback:{FQN}`, not the `kernel.layer.*` the canonical text names, and a manifest cannot declare them ([MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) section 3.2). No production code constructs a `CompositionFramework` or registers a layer, and no production type carries `[Layer]`: the framework is exercised by tests only.

**Falsifiability**: composition order violated; layer latency contracts cross-coupled; vanilla layer privilege at registration; CombatFeedback rendering degrading the К-L15 fast-tier contract.

**Implementation artifacts**: `src/DualFrontier.Application/Display/{CompositionFramework,SimStateLayer,IntentOverlayLayer,CombatFeedbackLayer,Layer,ILayerRenderContext}.cs`; `src/DualFrontier.Contracts/Display/{LayerAttribute,LayerType}.cs`; layer-token scan `src/DualFrontier.Core/Modding/KernelCapabilityRegistry.cs`.

**DF rule**: **DFK017** — Error, enforcing.

### К-L18 — Mod lifecycle quiescent state precondition

**Status / LOCK history**: AUTHORED at the К10 arc → AUTHORED at К10.3 v2 (2026-05-20) → LOCKED at A'.8 (Q-N-8-1).

> Mod lifecycle quiescent state precondition: Mod load/unload operations require:
> - **Simulation paused state** (К10.2 sim-paused stub)
> - **Pipeline slots quiescent** (all fences completed; no concurrent compute dispatches in-flight)
>
> Precondition enforced at native unload primitive (К10.3 v2 Item 41 pipeline quiescence check via `df_pipeline_is_quiescent`).
>
> UI helper layer provides programmatic API: `PauseAsync` → `WaitForQuiescenceAsync(timeout)` → mod operation → `ResumeAsync`. К10.3 v2 §9.5 unload chain extended 8-step → 9-step с Step 3.6 V (Vulkan) resource cleanup placeholder (`df_vulkan_unload_mod_resources` C ABI primitive; К10.3 v2 lands managed wrapper returning vacuous success; full implementation V-cycle / К-extensions).
>
> **Helpers-only scope** (S-LOCK-12 К10.3 v2): full settings menu / preferences UI deferred к V-cycle / К-extensions.

**Falsifiability**: mod load/unload without the precondition check; a precondition bypass (helper API succeeding without verification); the Item 42 V-cleanup placeholder regressing.

**Implementation artifacts**: `native/DualFrontier.Core.Native/src/mod_unload.cpp` (+ `include/mod_unload.h` — T0–T7 sequence; no scheduler critical section is taken, and T4 to T7 are stubs); `include/pipeline_slot.h:117` (`df_pipeline_is_quiescent`); `src/DualFrontier.Application/Loop/SimulationStateController.cs` (helper API); `Application/Modding/ModMenuController.cs` (the hold of the loop through `ISimulationHold`; predecessor's `Application/UI/` path corrected); `Application/Bridge/VResourceCleanup.cs` (Step 3.6 V placeholder — managed-side; predecessor's native `vulkan_mod_cleanup.cpp` does not exist). Chain detail defers to [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md).

**DF rule**: **DFK018** — DEFERRED to the К-L21 LOCK cascade; no rule on disk (predecessor "Error, Active" claim withdrawn — Annex A-4).

### К-L19 — Hardware tier commitment (Vulkan 1.3 + async compute queue)

**Status / LOCK history**: AUTHORED at the К10 arc → LOCKED at V0.B closure (2026-05-18, pre-A'.8; full implementation backing operational).

> Hardware tier commitment: **Vulkan 1.3 + async compute queue family mandate**.
>
> **Target hardware tier**:
> - NVIDIA Turing+ (GTX 16xx / RTX 20-series и newer)
> - AMD RDNA 1+ (Radeon RX 5500 и newer)
> - Intel Arc Alchemist+ (Arc A380 и newer)
>
> **Queue family usage**:
> - Async compute queue family: compute-side pipeline depth dispatches (К-L16 К10.3 v2)
> - Graphics queue: display rendering
> - Copy/transfer queue: asset transfers
>
> Kernel mandates queue family availability at startup; failure to detect async compute queue is **fail-fast condition** с user-facing diagnostic message pointing к README hardware requirements section.
>
> Hardware exclusion of pre-Turing NVIDIA, pre-RDNA AMD, pre-Arc Intel, и most integrated GPUs accepted as architectural choice supporting clean implementation. By Dual Frontier release timeline, target hardware tier represents majority of gaming hardware.

**Falsifiability**: hardware-tier expansion becoming empirically necessary; Vulkan 1.3 proving insufficient; the fail-fast condition bypassed (silent graphics-queue fallback).

**Implementation artifacts**: `src/DualFrontier.Runtime/Graphics/HardwareCapabilityCheck.cs` (`ShortfallOf`, the one definition of the tier; fail-fast `HardwareCapabilityException`); `Graphics/VulkanDevice.cs` (choice of the device and of its queue families); `Graphics/VulkanInstance.cs` (`VerifyLoaderVersion`); `Runtime.cs` (`Runtime.Create` integration). Correction: the predecessor evidence record listed native `vulkan_device.cpp` / `hardware_capability_check.cpp` — device selection and capability checking are **managed** P/Invoke per the substrate L2 commitment; no device-ownership or rendering code exists in `native/`. The kernel does host the V1 compute-dispatch substrate (`compute_dispatch.cpp`, `compute_pipeline.{h,cpp}`, direct vk* calls; `CMakeLists.txt` links `Vulkan::Vulkan`) against an externally attached device (`VulkanAttachment`). Empirical baseline: AMD RX 7600S. Detail defers to [VULKAN_SUBSTRATE.md](./VULKAN_SUBSTRATE.md).

**DF rule**: **DFK019_A** — Warning, enforcing (static Vulkan API surface discipline). **DFK019.B** (hardware-tier runtime check) — DEFERRED to the hardware tier expansion cascade (audience-driven).

### К-L20 — Shutdown-transaction quiescence

**Status / LOCK history**: AUTHORED at EQ_A2 (Cascade B, 2026-07-18; D5 governance act, option B — seated into the К-L20 slot, with the Mod-API-forward-compatibility reservation relocated to К-L21).

> Shutdown-transaction quiescence: Process shutdown is a TRANSACTION. No native teardown step may execute while simulation work can still run. Order: QUIESCE (no new ticks admitted; deferred work drained or deliberately cleared) → FENCE (simulation thread joined within a named deadline; scheduler phase barrier passed) → TEARDOWN (steps in reverse acquisition order, ending with `df_world_destroy`). A failed fence ABORTS the transaction: record structured diagnostics and fail-fast WITHOUT native teardown. Generalizes К-L18's unload-quiescence principle from mod scope to process scope; К-L18 itself is unchanged.

**Falsifiability**: (a) an injected fence timeout must produce abort-not-teardown; (b) a teardown-order assertion must fail if any step runs before the fence passes.

**Implementation artifacts**: `src/DualFrontier.Application/Loop/EngineSession.cs` (`Dispose` = the transaction; the fence reuses the К-L18 `SimulationStateController` pipeline-quiescence gate; at EQ_A3 S7 tears down via the checked `NativeWorld.DisposeChecked`, routing a `WORLD_BUSY` refusal after a passed fence to Abort); the EQ_A3 checked-destroy ABI pair `df_world_active_span_count` / `df_world_destroy_checked` (`native/DualFrontier.Core.Native/src/capi.cpp`, `include/df_capi.h`); the C5 order/abort tests + the EQ_A3 routing test (`tests/DualFrontier.Modding.Tests/Loop/EngineSessionTransactionTests.cs`) and the real-native detection tests (`tests/DualFrontier.Core.Interop.Tests/CheckedDestroyTests.cs`).

**DF rule**: **DFK020** — no analyzer rule on disk (a managed lifecycle invariant, outside Roslyn scope); falsified by the C5 order/abort tests.

### К-L21 — Mod API forward-compatibility [RESERVED]

**Status / LOCK history**: RESERVED, pre-AUTHORED (target: Mod API lock milestone post-А'.9); text TBD at that deliberation (Bridge mechanism, manifest freeze, grace-period semantics, deprecation cadence). Relocated from the К-L20 slot at EQ_A2 (D5 option B); semantics unchanged.

> **FENCED (target / planned — not current truth):** post-LOCK manifestation: version-frozen `IModApi`, frozen manifest schema, a Bridge amendment mechanism, `MOD_API_CONTRACT.md` authored at that milestone (no such document exists today). The DFK021 family (~20 sub-rules) and DFK009/DFK012/DFK015/DFK018 activate in the same cascade — [docs/ROADMAP.md](../ROADMAP.md) «Analyzer track».

**DF rule**: **DFK021 family** — RESERVED; deferred to the К-L21 LOCK cascade.

### К-L22 — Entity identity honesty

**Status / LOCK history**: AUTHORED at ID_B_ENTITY_VERSIONS (identity family Cascade B, 2026-08-22; seated into the next free row per the ratified lean set, the [IDENTITY_AND_ABI_CONTRACT.md](./IDENTITY_AND_ABI_CONTRACT.md) §2 pointer having been corrected to К-L22 at ID_A). LOCK rides a later К-series closure, on the К-L20 precedent.

> Entity identity honesty: Span and batch ABI surfaces MUST surface true entity versions; managed code MUST NOT construct an `EntityId` whose `Version` it did not receive from the world. Version fabrication collapses generation validation to index-freshness and silently voids the ABA law (IDENTITY_AND_ABI_CONTRACT.md §1 note 1).

**Falsifiability**: (a) a shipped pair-iterator that fabricates a version; (b) a new `new EntityId(<expr>, <integer literal>)` production site outside the waiver census; (c) the versions view removed without a successor mechanism that still supplies true generations.

**Implementation artifacts**: the additive native pair `df_world_acquire_versions` / `df_world_release_versions` over the per-slot `versions_` table, with its own `active_version_views_` counter refusing table-GROWING `create_entity` calls plus `destroy_entity` / `flush_destroyed` while a view is held, the pending-destroy tombstone that keeps a not-yet-issued pair from reading alive, and the mutex serializing that family (`native/DualFrontier.Core.Native/{include/df_capi.h,include/world.h,src/world.cpp,src/capi.cpp}`); `SpanLease<T>.Versions` and the three pair-iterators that reconstruct through it — `SpanLease<T>.Pairs`, the `WriteBatch<T>` enumerator, `Sdk/SpanScope<T>.Pairs` (`src/DualFrontier.Core.Interop/{NativeWorld,SpanLease,WriteBatch}.cs`, `src/DualFrontier.Contracts/Sdk/SpanScope.cs`); the `EntityId.IsValid => Index > 0` alignment and its native mirror `entity_id.h::is_valid` (`src/DualFrontier.Contracts/Core/EntityId.cs`); the recycled-index round-trip proofs (`tests/DualFrontier.Modding.Tests/Sdk/SpanWriteRoundTripTests.cs`, `tests/DualFrontier.Core.Interop.Tests/SpanLeaseTests.cs`, `native/.../test/selftest.cpp` `scenario_versions_view_*`).

**DF rule**: **DFK022** — Error, enforcing (`tools/DualFrontier.Analyzers/Rules/NativeBoundary/DFK022EntityIdentityAnalyzer.cs`; `AnalyzerReleases.Unshipped.md`, transitions at the next release roll). Flags a compile-time constant in the `Version` position of `new EntityId(...)`; `DualFrontier.Core.Interop` internals and test namespaces exempt; `EntityId.Invalid` / `default` unreachable by construction. Suppression census: exactly 1 DFK022 waiver, `src/DualFrontier.Persistence/Compression/EntityEncoder.cs` (persisted index ranges; version truth is the A7 contract's, which is the waiver's retirement trigger), census-pinned by meta-test.

### Part 0 summary table

| К-L | Title | Status (LOCK cascade) | DF rule (shipped truth) |
|---|---|---|---|
| К-L1 | Native language C++23 | LOCKED (К0); amended v1.1.0 | DFK001 Error, enforcing |
| К-L2 | Pure P/Invoke bindings | LOCKED (К0) | DFK002 Error, enforcing |
| К-L3 | Storage paths (α default, β opt-in) | LOCKED (К0); sub К-L3.1 | DFK003 Error, enforcing |
| К-L3.1 | Path β bridge formalization | LOCKED (А'.0) | DFK003_1 Error, enforcing |
| К-L4 | Explicit type ID registry | LOCKED (К0) | DFK004 Error, enforcing |
| К-L5 | Declarative bootstrap graph | LOCKED (К0) | DFK005 Error, enforcing |
| К-L6 | Game tick scheduler (managed) | SUPERSEDED by К-L12 (К0 → К10.1) | DFK006 never activates |
| К-L7 | Span protocol | LOCKED (К0); sub К-L7.1 | DFK007 Error, enforcing |
| К-L7.1 | GPU pipeline slot binding | LOCKED (A'.8; AUTHORED К10.3 v2) | DFK007_1 Error, enforcing |
| К-L8 | Component lifetime | LOCKED (К0) | DFK008 outside Roslyn scope |
| К-L9 | Mod parity («Vanilla = mods») | LOCKED (К0) | DFK009 DEFERRED (К-L21 cascade) |
| К-L10 | Decision rule (§8 metrics) | LOCKED (К0) | DFK010 PERMANENTLY DROPPED |
| К-L11 | NativeWorld production backbone | LOCKED (К8.4 v2 / А'.5) | DFK011 Error, enforcing |
| К-L12 | Full native kernel scheduling | LOCKED (A'.8; AUTHORED К10.1) | DFK012_A Error, DFK012_B Warning, enforcing; DFK012 DEFERRED (К-L21 cascade) |
| К-L13 | On-demand activation (5 wake types) | LOCKED (A'.8; AUTHORED К10.1) | DFK013 Warning, enforcing |
| К-L14 | Performance derives from cleanness (meta) | LOCKED (A'.8; AUTHORED К10.1) | DFK014 outside Roslyn scope |
| К-L15 | Native bus authority + three tiers | LOCKED (A'.8; AUTHORED К10.2); sub К-L15.1 | DFK015 DEFERRED (К-L21 cascade) |
| К-L15.1 | Three-tier independence (3-layer) | LOCKED (А'.7.x; compile-time А'.7.5) | DFK015_1 Error, enforcing |
| К-L16 | Tick pipeline depth D≥1 (default 2) | LOCKED (A'.8; AUTHORED К10.3 v2) | DFK016 Warning, enforcing |
| К-L17 | Display composition multi-layer | LOCKED (A'.8; AUTHORED К10.3 v2) | DFK017 Error, enforcing |
| К-L18 | Mod lifecycle quiescent state | LOCKED (A'.8; AUTHORED К10.3 v2) | DFK018 DEFERRED (К-L21 cascade) |
| К-L19 | Hardware tier (Vulkan 1.3 + async compute) | LOCKED (V0.B) | DFK019_A Warning, enforcing; DFK019.B deferred |
| К-L20 | Shutdown-transaction quiescence | AUTHORED (EQ_A2) | DFK020 no rule on disk (C5 test-falsified) |
| К-L21 | Mod API forward-compatibility | RESERVED (post-Mod API lock) | DFK021 family RESERVED |
| К-L22 | Entity identity honesty | AUTHORED (ID_B) | DFK022 Error, enforcing |

The analyzer rules in force, with their severities, are in ANALYZER_RULES §1.1. The deferred families have **no implementation on disk**.

---

## §1 — Bootstrap flow (two-phase, per К-L5)

**Phase N — native bootstrap (one-shot, atomic).** `DualFrontier.Core.Interop.Bootstrap.Run(useRegistry: true)` (`src/DualFrontier.Core.Interop/Bootstrap.cs`) first reads `df_abi_version` and refuses a library that is missing, of another MAJOR, or without the entry point ([IDENTITY_AND_ABI_CONTRACT.md](./IDENTITY_AND_ABI_CONTRACT.md) §3.1). It then calls `df_engine_bootstrap`: the native side builds the declarative startup task graph (`bootstrap_graph.cpp`), Kahn-sorts it and executes it on a short-lived thread pool (`thread_pool.cpp`); no pool outlives the call. Single-entry atomic: a fully initialized world handle returns, or the native side rolls back completely and returns null → `BootstrapFailedException`. `useRegistry: true` (production default) constructs the `ComponentTypeRegistry` against the returned handle (§3).

**Phase M — managed composition.** Production entry point: `EngineComposer.CreateSession(PresentationBridge bridge, DistributionManifest manifest, string distributionRoot, ShutdownTransactionHooks? shutdownHooks = null)` (`src/DualFrontier.Application/Loop/EngineComposer.cs`). The mods root is derived from the distribution root rather than passed as a string, so no code path has to know the process working directory. Sequence:

1. `Bootstrap.Run` → `NativeWorld`, registry-bound. **No component is registered here.** The vanilla 21 arrive from the scenario mod through `IModApi.RegisterComponent<T>` during its `Initialize`, and the registry the world hands over is EMPTY until then.
2. `GameServices` + `TickScheduler`; `ModRegistry` receives the tick source, the presentation sink and the manifest's `ScenarioConfig`. There are NO domain-event → render-command bridge subscriptions: both ends of that round trip moved into the mod, which reports colonists by diffing a component span.
3. **No world content.** The nav grid, the pathfinding service, the spawn factories and the starting colony belong to `dualfrontier.vanilla.scenario`. Sizes and seeds are no longer hardcoded consts: they are declared in `game.manifest.json` and reach the mod as `ScenarioConfig`, which is the configuration contract session report N-20 recorded as absent (EAM R13 accordingly moves from ownerless to settled).
4. **The core system set is EMPTY by construction** (`Array.Empty<SystemBase>()`). The ten gameplay systems are registered by the mod.
5. **Dual scheduler registration**: the managed `DependencyGraph` is built empty and rebuilt with the real set by `ModIntegrationPipeline.Apply`; the native registration loop iterates the empty core set, so `SystemGraphInterop` receives NOTHING and `ComputeStaticGraph()` runs over nothing. Before W4 it held ten systems with empty access sets. That is a regression in К-L12's direction of travel and is ledgered as **F-70**, not sanctioned here.
6. Mod stack (`ModLoader`/`ModFaultHandler`/`SystemMetadataBuilder`); `ParallelSystemScheduler`; `ModIntegrationPipeline` + `DefaultModDiscoverer` + `ModMenuController`.
7. `ManagedBusBridge`, `GameLoop`, the hold of the menu (`LoopHold`) and `EngineSession`; the scheduler's `OnModQuarantined` is wired to `EngineSession.ReportDegraded`.
8. **Boot-time mod load** (`LoadRootMods`): the manifest's root mod ids are resolved through the discoverer; then the composer reads the references of the root mods from their metadata and refuses the start when an assembly is missing (`DistributionAssemblies`); then the mods are applied ONCE. A missing or refusing root mod is fatal, and the session is disposed before the throw escapes: a `CannotStartException` when a file is missing, unreadable or of a version that does not fit, an `InvalidOperationException` for every other refusal, which is a defect. `CreateSession` returns the `EngineSession`.

Mod (re)load happens post-bootstrap through `ModIntegrationPipeline.Apply` under the К-L18 quiescence protocol ([MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md)); the native bootstrap graph is startup-only and never rebuilds.

**Ownership and shutdown.** `EngineSession` owns the `NativeWorld`, the `ManagedBusBridge`, the `ModIntegrationPipeline`, `GameServices`, the `GameLoop` and the menu controller. `EngineSession.Dispose` is the shutdown transaction (К-L20): no native teardown runs before the simulation thread is joined and the pipeline is quiescent, a missed fence fails fast without teardown, and the world is destroyed through the checked `NativeWorld.DisposeChecked`. The finalizer is a backstop for a world that no code disposed. The release order is [RESOURCE_OWNERSHIP_AND_LIFETIME](./RESOURCE_OWNERSHIP_AND_LIFETIME.md) §4.1 (the eight steps).

## §2 — Storage model: NativeWorld, spans, batches

**Single source of truth.** All production component storage is `NativeWorld` (К-L11): a managed handle wrapper (`src/DualFrontier.Core.Interop/NativeWorld.cs`) holding an opaque `IntPtr` per К-L8. Path α components live natively in structure-of-arrays stores with the K8.1 primitives (`NativeMap<K,V>`, `NativeSet<T>`, `NativeComposite<T>`, `InternedString`); Path β components live mod-side in per-mod `ManagedStore<T>` (К-L3/К-L3.1). The managed world survives only as the `ManagedTestWorld` fixture.

**Read protocol.** `NativeWorld.AcquireSpan<T>()` (`NativeWorld.cs`) is two P/Invokes returning a `SpanLease<T>` (`IDisposable`) exposing `Span` (dense data), `Indices` (entity indices, dense-keyed), `Versions` (the world's per-slot version table, **entity-index-keyed** — not parallel to the other two) and `Count`; iteration is zero-P/Invoke. Multiple spans — including re-acquisition of one type — may be held concurrently. While any span is held, native mutation of that store is rejected (active-span counter, `world.cpp`) — the mechanical half of К-L7 atomic-from-observer. Since ID-B a lease also holds a **versions view** (`df_world_acquire_versions`). While one is held, a creation that would GROW the version table is rejected — the resize would reallocate the buffer the lease points into — while creating from the free list or into spare capacity is permitted, the guard being deliberately narrowed to the only path that can dangle a pointer. The refusal is raised as an exception by `NativeWorld.CreateEntity`, never returned as a silent `EntityId.Invalid`. The two native counters stay independent: creation under a plain component span, with no versions view, remains legal. A **negative** entry in `Versions` is a tombstone — the slot's entity is destroyed but its component row awaits `FlushDestroyedEntities`, and `IsAlive` rejects the slot, so an id reconstructed from it fails closed.

**Write protocol.** Mutations accumulate in `WriteBatch<T>` from `NativeWorld.BeginBatch<T>()` (`NativeWorld.cs`) and cross the boundary in one flush (auto-flush on dispose), applying only after affected spans release, in recorded order. Zero-allocation reads + batched writes are the published Path α performance contract; Path β publishes Dictionary-shaped lookup with no such guarantee — visible per-call via the dual `SystemBase` API (К-L3.1).

**Entity identity across the span surface — the versions-view idiom (К-L22).** `EntityId` is `readonly record struct (int Index, int Version)` (`EntityId.cs`); the native ABA guard is real — `is_alive` requires `id.version == versions_[id.index]`, `destroy_entity` bumps the version (`world.cpp`). A lease exposes the world's version table alongside the dense arrays, so a full `EntityId` is reconstructed from data the world supplied rather than invented:

```csharp
using SpanLease<HealthComponent> lease = world.AcquireSpan<HealthComponent>();
for (int i = 0; i < lease.Count; i++)
{
    ref readonly HealthComponent h = ref lease.Span[i];  // data access: zero-cost
    int entityIndex = lease.Indices[i];                   // an INDEX, dense-keyed
    var id = new EntityId(entityIndex, lease.Versions[entityIndex]);
    //                                 ^^^^^^^^^^^^^^ entity-index-keyed, NOT
    // parallel to Span/Indices. `lease.Versions[i]` would compile and silently
    // read an unrelated slot's generation.
    //
    // The id is now a true identity: usable as a write-batch key, and stale-safe
    // because it carries the generation the slot actually holds. Aliveness is
    // still the world's answer, not the id's:
    //     world.IsAlive(id)               // version-compared
    //     world.TryGetComponent<T>(id, …) // fails closed on stale versions
}
```

`SpanLease<T>.Pairs`, the `WriteBatch<T>` enumerator and the SDK-facing `Sdk/SpanScope<T>.Pairs` all perform exactly this reconstruction, so a `foreach` over `Pairs` is the same thing said shorter.

**History, kept because the failure mode is instructive.** The predecessor §1.7 taught `new EntityId(lease.Indices[i], 0)` and production followed it — a defect, not a convention (session verdicts C10/N-22). Fabricated version 1 (K5) matched no entity at all, so batched writes vanished silently; fabricated version 0 (W3) matched a never-recycled slot and nothing else, which collapsed generation validation to "this index was never recycled". ID-B shipped the fix specified at [IDENTITY_AND_ABI_CONTRACT.md](./IDENTITY_AND_ABI_CONTRACT.md) §2 — the additive `df_world_acquire_versions` view plus the `EntityId.IsValid` / native `is_alive` alignment — and seated the law as К-L22, enforced by DFK022 (Error). The rule it encodes is unchanged and now structural: **managed code must not construct an `EntityId` whose `Version` it did not receive from the world.**

**Fields.** Tile-field storage (`RawTileField`, K9) is a separate dense surface with its own string-id registry and span discipline (`src/DualFrontier.Core.Interop/{FieldRegistry,FieldHandle}.cs`, native `tile_field.cpp`) — contract in [FIELDS.md](./FIELDS.md); GPU-side writes bind to pipeline slots per К-L7.1.

## §3 — Component type-id registry

`ComponentTypeRegistry` (`src/DualFrontier.Core.Interop/Marshalling/ComponentTypeRegistry.cs`) is the К-L4 mechanism, one instance per `NativeWorld` (independent id spaces per world), constructed inside `Bootstrap.Run` and exposed as `NativeWorld.Registry` (`NativeWorld.cs`):

- **Identity is `(owner, type FullName)`** — `ComponentIdentity` (`ComponentTypeRegistry.cs:25`), owner being `kernel` or `mod.<modId>` per the ledger convention. The two authoritative maps are `identity → id` and `id → identity`; **neither holds a `Type` reference**.
- **`Type`-keyed resolution is a cache** — a `ConditionalWeakTable<Type, …>` whose keys are held weakly, so a mod's entry is collected with its load context. It is a lookup accelerator, never a source of truth.
- **Sequential ids** — 1, 2, 3, …; `_nextId = 1`, **0 reserved for invalid** (`ComponentTypeRegistry.cs:101`). Mutation of the authoritative maps is serialized by one lock; the cache-hit path takes no lock, which matters because dispatch runs system bodies through `Parallel.ForEach` ([THREADING.md](./THREADING.md)) and resolution is reachable from inside a system body.
- **Idempotent, and re-adopting** — re-registering the same identity returns the existing id. When a *different* `Type` object presents an identity that already holds an id — a reloaded mod's fresh load context — the id is **re-adopted** and re-asserted against native: idempotent at the same size, and **refused at a different size**, so a component whose layout changed between mod versions fails the mod's load cleanly instead of being reinterpreted over the surviving store. A failed native registration rolls the counter back and throws `InvalidOperationException` (construction category, §5).
- **Deterministic per mod load order** — auditable, no collisions (vs the rejected FNV-1a derivation); load order matters for id stability across runs, so ModLoader must process mods deterministically. Within one mod the order is imposed rather than inherited: `ModRegistry.ComponentTypesOf` (`ModRegistry.cs`) sorts by `Type.FullName`, because dictionary enumeration order carries no guarantee.
- **Registration surfaces** — vanilla: since W4 the 21 vanilla component types are registered by the `dualfrontier.vanilla.scenario` MOD through the ordinary `IModApi` path, so they take owner `mod.dualfrontier.vanilla.scenario` and mod-allocated ids, not owner `kernel` with ids 1–21. The engine registers no component type of its own, which the wave gate asserts by observing the registry EMPTY before apply. Mods: `IModApi.RegisterComponent<T>()` (`IModApi.cs`) records ownership, and the pipeline allocates the native id **eagerly at Apply**, under owner `mod.<modId>`, before the mod's first tick (`ModIntegrationPipeline.cs`). Path β classes go through `RegisterManagedComponent<T>` (`IModApi.cs`), which consumes no native id.
- **Implicit registration is fenced** — `NativeWorld.ResolveTypeId` (`NativeWorld.cs`) auto-registers only NON-collectible types, under `kernel`. A collectible-context type with no registration is a loud refusal naming the remedy, never a silent kernel-owned adoption.

Load-order-dependent numeric ids **must not cross the save boundary** — the save-side law (persist an FQN→id map, translate at load) is proposed in IDENTITY_AND_ABI_CONTRACT.md §1 note 2, jointly with PERSISTENCE_SNAPSHOT_CONTRACT.md (AUTHORED draft). Event type ids are a distinct FNV-1a-of-FQN space owned by the bus; subscription ids are the tier-bit `uint64` space of К-L15.1 — [EVENT_BUS.md](./EVENT_BUS.md).

## §4 — Dependency rules (Rules 1–5)

Verified against csproj truth at HEAD; the table under Rule 3 is the enforceable statement.

**Rule 1 — kernel standalone.** `DualFrontier.Core.Native` (C++) contains no project-specific business logic: pure ECS storage, scheduler/bus/field primitives, bootstrap graph, thread pool; C++23 stdlib plus the Vulkan SDK link required by the V1 compute substrate (`CMakeLists.txt:12,99`) — no other third-party dependency. It could compile and ship standalone.

**Rule 2 — federated P/Invoke surface.** All P/Invoke to `DualFrontier.Core.Native.dll` lives in `DualFrontier.Core.Interop`; all P/Invoke to OS/driver DLLs (vulkan-1, user32, kernel32) lives in `DualFrontier.Runtime.Native` (`VkApi.cs`, `Win32Api.cs`). No other project declares `[DllImport]` (verified census). This is the DFK002 federated model (A'.9.1 Phase β §8); the predecessor's single-surface wording predates the Runtime split.

**Rule 3 — strictly-downward references.** The project graph is acyclic and layered; each project references only what the table lists (csproj-verified):

| Project | References |
|---|---|
| Contracts | — (bottom; the mod-visible surface) |
| Core.Interop | Contracts |
| Components | Contracts, Core.Interop |
| Core | Contracts, Core.Interop |
| Events | Contracts, Components |
| Systems | Contracts, Core, Components, Events |
| AI | Contracts, Components |
| Persistence | Contracts, Components |
| Crypto.Future | — (reserved; no references) |
| Runtime | Core.Interop |
| Application | Contracts, Core, Core.Interop |
| DevBridge | Contracts, Core.Interop, Application (built only with `-p:DevBridge=true`) |
| Launcher | Application, Runtime (+ copies the native DLL); DevBridge only with `-p:DevBridge=true` |

Domain projects reach the kernel through Core.Interop wrapper types (`NativeWorld`, `SpanLease<T>`, `WriteBatch<T>`), never through raw `NativeMethods` (`internal`). The predecessor's "Domain projects don't know about Native existence — they see only `IGameContext`" is retired: no `IGameContext` type exists, and `Components → Core.Interop` is a legal, table-recorded edge (`InternedString`/`NativeMap` field types). Whether domain data structs *should* reference the interop assembly is an open design question (`Kernel.Abstractions` extraction, session report §8 AD-4), not a rule violation.

**Rule 4 — mods compile against Contracts only.** One project does not hold it (ledger F-100). As the csproj files stand, every mod references `DualFrontier.Contracts`; the five vanilla domain mods beside Core also reference `Mod.Vanilla.Core`, `Mod.Weather` references `Mod.Weather.Contracts`, and `Mod.Vanilla.Scenario` references Components, Systems and AI, which are game code under the composition law ([GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](./GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md)) that still lives in `src/`. Mods reach the kernel exclusively through `IModApi` (implementation: `RestrictedModApi`), and the mod ALC provides per-mod collectible isolation plus shared-ALC type identity — it does **not** police references (`ModLoadContext.cs:29-54`; no refusal list — MODDING.md §5); the Contracts-only surface is compile-time convention (ARCHITECTURE.md §2).

**Rule 5 — reverse-invocation discipline.** Native never invokes managed code except through the registered batched C ABI trampoline (`[UnmanagedCallersOnly]` `ManagedSystemDispatcher.OnBatch`, registered via `SchedulerAdapter.Register`) — the single sanctioned reverse path required by К-L12/К-L15 batched-callback dispatch. Ad-hoc reverse P/Invoke, synchronous per-system callbacks, and unregistered function pointers remain forbidden. (Replaces the predecessor's absolute "no callbacks к managed" Rule 5 and its Part 8 "never reverse P/Invoke" restatement, which contradicted Part 0 К-L12 with zero in-document reconciliation — Annex A row A-1. Anchors: `ManagedSystemDispatcher.cs:75`, `SchedulerAdapter.cs:22`.) The development bridge does not touch this rule: a managed host calls the native provider through a function pointer that native code gave it, which is a forward call, and native code never receives a managed one (IDENTITY_AND_ABI_CONTRACT section 3.7, the development bridge).

## §5 — C ABI conventions (error semantics)

The Interop layer has two surfaces: the C ABI (`df_capi.h`, `bus_native.h`, `event_type_registry.h`, `mod_unload.h`, `pipeline_slot.h` and peers; `df_devbridge.h` only in a library built with `DF_DEVBRIDGE` — the `DF_API` declarations of the `include/` headers) and the managed bridge wrappers.

**C ABI surface (immutable law).** Every `extern "C"` function returns a status code or sentinel — shipped convention: `0` = failure / not found, `1` = success / present, out-of-range inputs return 0 rather than crashing (`df_capi.h`, return codes) — and swallows all exceptions via `catch (...)` at the boundary. The ABI never propagates C++ exceptions across the DLL boundary; the managed side never relies on native exception propagation. Non-negotiable: an uncaught C++ exception across the boundary is undefined behaviour. Reverse-direction symmetry: `[UnmanagedCallersOnly]` callbacks absorb every managed exception before returning (`ManagedSystemDispatcher.OnBatch` catch-all).

**Managed bridge surface — the four-category rule.** Error semantics follows the abstraction's nature:

1. **Sparse** (lookup/contains — `NativeMap<K,V>.TryGet`, `NativeSet<T>.Contains`): return `bool` / `TryX`; a miss is an expected case, not an exception.
2. **Dense** (indexed, position-bound — `FieldHandle<T>.ReadCell`): throw; out-of-bounds on a dense structure is a programmer error, and `TryX` boilerplate would degrade hot iteration.
3. **Lifecycle** (Acquire/Release — `NativeWorld.AcquireSpan`, `WriteBatch`): throw on misuse (acquire-after-dispose, double-release) — always a bug; the throw signals it.
4. **Construction** (Register/Create — `NativeWorld`, registry `Register<T>`): return the handle or throw `InvalidOperationException`; a null handle would defer failure to the wrong level.

**Brief-authoring requirement** (any brief adding Interop wrappers): classify each new wrapper method sparse/dense/lifecycle/construction in its design section; match error semantics to the category; record any deviation as an explicit milestone decision. Falsifiable claim carried forward: zero unexplained departures; a wrapper fitting no category forces a fifth category or re-examination.

**Deeper protocol** — ABI version negotiation, blittable/layout law, buffer ownership, pointer validity windows, per-entry-point thread affinity, the `df_status` taxonomy (retryable / contract-violation / fatal-subsystem / fatal-process) — is specified in IDENTITY_AND_ABI_CONTRACT.md §3–§4, whose ratification expands this section; the shipped `1/0` convention stays frozen for shipped entry points either way.

## §6 — Threading summary

Kernel scheduling decisions (graph, runqueue, wakes, phase composition) are computed natively (`system_graph.cpp`, `wake_registry.cpp`); production dispatch today runs on the managed facade — `ParallelSystemScheduler` per-phase `Parallel.ForEach`, `MaxDegreeOfParallelism = max(1, ProcessorCount − 2)` (`ParallelSystemScheduler.cs`), the blocking join forming the implicit phase barrier, driven by the 30 Hz `GameLoop` sim thread (`GameLoop.cs`). The batched-callback dispatch switch is pending per Part 0 К-L12. Everything deeper — thread census, execution contexts, barriers, storage thread-safety — is owned by [THREADING.md](./THREADING.md); the predecessor's §1.4 "pool idle / single-threaded writes / managed-scheduler-only" claims are retired as pre-К10.1 text.

---

## Annex A — «было → стало»

Ratification-critical change register for this rework: what the predecessor said (было), what this document says (стало), why, and where the code stands. Rows are the scaffold-ratified annex, embedded verbatim.

| # | Target | Was (было — verbatim, source) | Becomes (стало) | Trigger | Code anchors |
|---|---|---|---|---|---|
| A-1 | Rule 5 (§1.5 dependency rules) | "**Rule 5**: Native side has no callbacks к managed. Direction unidirectional (managed → native always)." (old KERNEL_ARCHITECTURE.md:319); Part 8: "**Direction-discipline**: managed → native always, never reverse P/Invoke" (old :897) | "**Rule 5**: Native never invokes managed code except through the registered batched C ABI trampoline (`[UnmanagedCallersOnly]` `ManagedSystemDispatcher.OnBatch`, registered via `SchedulerAdapter.Register`) — the single sanctioned reverse path required by К-L12/К-L15 batched-callback dispatch. Ad-hoc reverse P/Invoke, synchronous per-system callbacks, and unregistered function pointers remain forbidden." Part-8-equivalent restated to match. | Session report §3 C3: Rule 5 vs К-L12 batched callbacks, zero in-doc reconciliation | src/DualFrontier.Application/Scheduler/ManagedSystemDispatcher.cs:75; SchedulerAdapter.cs:22 |
| A-2 | К-L12 row (Part 0) | Canonical text K_CLOSURE_REPORT.md:497-501 (three blockquote paragraphs: "Native kernel scheduling: sovereign per-tick scheduling…"; "Kernel scheduling decisions made natively: dependency graph construction, runqueue maintenance, wake-up dispatch, phase composition, parallelism scheduling, priority arbitration, resource quota enforcement."; "Cross-layer communication uses C ABI with batched callbacks… К-L6 SUPERSEDED by К-L12 — managed scheduler facade preserved for К-L9…"); "Production manifestation" list naming scheduler_native.cpp/scheduler_graph.cpp/scheduler_runqueue.cpp/scheduler_wake.cpp/ManagedSchedulerFacade.cs with no unwired caveat (K_CLOSURE:508-514) | Canonical blockquote preserved VERBATIM. Appended subsection "**Current/target wiring (2026-07-15)**": CURRENT — systems registered twice (in `GameBootstrap`, since removed); native SystemGraph receives empty read/write sets + TimerWake rate 1; phases planned by managed DependencyGraph; executed via Parallel.ForEach (ParallelSystemScheduler.cs); batched-callback adapter on disk, test-exercised only. TARGET — sovereignty per canonical text; cutover gates + DependencyGraph deletion trigger per EXECUTION_AUTHORITY_MATRIX.md §3. Falsifiability clauses bind the post-cutover end state; the pre-cutover wiring above is the sanctioned migration state, not a falsification. Artifact list relabeled "Implementation artifacts (on disk; dispatch switch pending)" and corrected to the real tree (system_graph.cpp, wake_registry.cpp, scheduler_intrinsics.cpp, thread_pool.cpp; SchedulerAdapter.cs/ManagedSystemDispatcher.cs). | Session report §3 C1 + §6.1 N-1 (K_CLOSURE §2.14 "Production manifestation" overstatement; THREADING truth) | `GameBootstrap` (since removed); ParallelSystemScheduler.cs; native/DualFrontier.Core.Native/src/system_graph.cpp |
| A-3 | К-L15 row (Part 0) | Canonical text K_CLOSURE_REPORT.md:577-584 (blockquote: "Native bus authority: native kernel owns sovereign event routing…"; three-tier fast/normal/background definitions; "Managed bus facade preserved as IModApi-exposed surface (К-L9 uniformity)…") + Production manifestation incl. BusFacade.cs (K_CLOSURE:592-600) | Canonical blockquote preserved VERBATIM. Appended subsection "**Current/target wiring (2026-07-15)**": CURRENT — production events travel the five managed DomainEventBus instances (GameServices.cs); `BusFacade.UseNativeBusForDispatch` defaults false and no production code constructs a BusFacade (BusFacade.cs); live native touchpoints today: Background-tier drain each tick (GameLoop.cs via ManagedBusBridge.DrainBackgroundBatch) and per-mod bulk unsubscribe at unload (vacuous — production registers no native subscribers). TARGET — sovereign native routing per canonical text; gates per EXECUTION_AUTHORITY_MATRIX.md §3. Falsifiability clauses bind the post-cutover end state. | Session report §3 C2 (authority-vs-traffic split; EVENT_BUS honesty) | GameServices.cs; BusFacade.cs; GameLoop.cs |
| A-4 | Part 0 metadata rows (non-invariant) | K_CLOSURE §2 per-invariant metadata claims "DF### rule: DF012 (Error, Active)" / "DF015 (Error, Active)" etc. | DF-rule status rows corrected to the shipped analyzer truth: 17 rules shipped per ANALYZER_RULES (DFK-namespace); DFK012/DFK015-base are DEFERRED (К-L21 LOCK cascade); Active claims removed where no rule exists on disk. Invariant texts untouched by this row. | Session report §6.4 N-26 (13 declared-not-implemented); analyzer registry census | tools/DualFrontier.Analyzers/Rules/ census; ANALYZER_RULES deferral tables |

---

## Cross-references

| Document | Relation | Note |
|---|---|---|
| [SCHEDULER_ARCHITECTURE.md](./SCHEDULER_ARCHITECTURE.md) | defers-to | Scheduling mechanism + cutover detail; К-L12/К-L13 texts stay here |
| [EVENT_BUS.md](./EVENT_BUS.md) | defers-to | Bus mechanics, tiers, diagnostics; К-L15/К-L15.1 texts stay here |
| [MOD_OS_ARCHITECTURE.md](./MOD_OS_ARCHITECTURE.md) | defers-to | Mod lifecycle chains, capabilities; К-L18 text stays here |
| [THREADING.md](./THREADING.md) | defers-to | Thread census, execution contexts, barriers |
| [VULKAN_SUBSTRATE.md](./VULKAN_SUBSTRATE.md) | defers-to | GPU substrate — the other half of the native foundation: the kernel knows nothing of rendering (no device ownership or rendering in `native/`; the kernel's Vulkan surface is the К-L7.1 compute-dispatch substrate over an attached device), the Runtime knows nothing of ECS, and the managed Application layer orchestrates both bridges |
| [ECS.md](./ECS.md) | constrains | Span teaching surface must follow §2's corrected identity example |
| [ARCHITECTURE.md](./ARCHITECTURE.md) | constrains | Umbrella layer map must match §4's csproj-verified table |
| [ANALYZER_RULES.md](./ANALYZER_RULES.md) | cites | Shipped rule registry backing every DF-rule row |
| [FIELDS.md](./FIELDS.md) | cites | Tile-field storage contract (К-L7.1 consumer surface) |
| [K_CLOSURE_REPORT.md](K_CLOSURE_REPORT.md) | cites | Closure-evidence record; Part 0 consolidation source; §1.2 remains the К-L14 carrier per Q-N-8-2 |
| IDENTITY_AND_ABI_CONTRACT.md | cites | Version-0 resolution + full ABI protocol/error taxonomy — ratification expands §2/§5 |
| EXECUTION_AUTHORITY_MATRIX.md | cites | Cutover gates + deletion triggers for К-L12/К-L15 target states |
| RESOURCE_OWNERSHIP_AND_LIFETIME.md | cites | Ownership, release order and shutdown law for the §1 ownership paragraph |
| [docs/ROADMAP.md](../ROADMAP.md) | cites | All forward-scheduled work (open K-series items, analyzer track, cutover sequencing) |
| [ROADMAP_HISTORY_REPORT](../reports/ROADMAP_HISTORY_REPORT.md) | cites | The K-series milestone record |

## Amendment protocol

Amendments per [FRAMEWORK.md](../governance/FRAMEWORK.md) §7.2 (Tier 1 protocol). К-L canonical texts change only through a К-extensions cascade or an explicit supersession event recorded in the register; current-architecture sections (§1–§6) re-verify against code at each amendment HEAD. Versioning: patch = cross-ref/correction, minor = new/superseded К-L or behavioral contract change, major = structural reorganization (Q-G-12 convention). No header chronicles — history lives in git and the register.

## Change history

| Version | Date | Change |
|---|---|---|
| 1.4.10 | 2026-12-23 | **PATCH -- UI_1.** К-L18 and Phase M: the mod menu holds the loop through `ISimulationHold`. Invariant text UNCHANGED. |
| 1.4.9 | 2026-12-23 | **PATCH -- GRAPH_B.** Part 0, К-L12: the rule line names `DFK012_A` and `DFK012_B`, which hold a system to its declaration. Invariant text UNCHANGED. Part 0 points at the registry of the analyzer and counts no rules. |
| 1.4.8 | 2026-12-23 | **PATCH -- GRAPH_A.** Annex A row A-2 names `GameBootstrap` as removed where it gave lines of it. |
| 1.4.7 | 2026-12-23 | **PATCH -- DIST_1.** Phase N and phase M step 8 say what refuses a start and with which exception; the anchors of K-L19 name members. |
| 1.4.6 | 2026-12-23 | **PATCH -- DEVBRIDGE_1.** Rule 5 says why the development bridge does not touch it; §5 names its header. Invariant text UNCHANGED. §4 lists the assembly of the bridge. |
| 1.4.5 | 2026-12-22 | **PATCH -- LEDGER_1.** The DF rule paragraph of К-L22 says constant where it said literal. Invariant text UNCHANGED. К-L17 gains a current-wiring note: the emitted layer descriptors carry the owner's name, and no production code composes a layer. The requirement entry of the superseded К-L6 is gone. §1 Phase N names the ABI version check; §1, §5 and §6 drop the pool modes and a count of exports. The К-L15 wiring note counts the `IGameServices` getters that remain. Line numbers into source files that moved are gone; files and members are named. |
| 1.4.4 | 2026-12-22 | **PATCH -- REV_6 (CORPUS_REVISION_1).** The cross-reference table sends the K-series milestone record to the ROADMAP history report and keeps forward work in ROADMAP. Invariant text UNCHANGED. |
| 1.4.3 | 2026-12-22 | **PATCH -- REV_5A (CORPUS_REVISION_1).** Outside the invariant texts and the summary table, the К-L8, К-L9, К-L11, К-L12, К-L13 and К-L15 artifact and wiring notes, the §1 sequence and its ownership paragraph, and §4 state what the tree holds: `EngineComposer`/`EngineSession` in place of the deleted composition root, the shutdown transaction, one managed `DomainEventBus`, an empty native scheduler graph, and the project references the csproj files carry. Invariant text UNCHANGED. |
| 1.4.2 | 2026-08-31 | **PATCH — W4_COMPOSITION_ROOT.** К-L5 implementation artifacts: `Loop/GameBootstrap.cs` → `Loop/EngineComposer.cs`. The invariant text is UNCHANGED — it forbids managed bootstrap FRAGMENTS duplicating the native graph, and one composer is still one entry. Recorded alongside it: the successor deliberately carries no `Bootstrap` suffix, because DFK005 permitted exactly one such name outside `DualFrontier.Core.Interop` and W4 retired that permission rather than transferring it. |
| 1.4.1 | 2026-08-22 | **PATCH — ID_B_ENTITY_VERSIONS, PR #51 review fixes.** К-L22's canonical text is **byte-unchanged**; its implementation-artifacts line and §2's read protocol are restated to the corrected mechanism. The versions view now TOMBSTONES a destroyed-but-unflushed slot, so an id a span reconstructs for the surviving component row fails closed rather than naming the pair a recycle will mint (an ID-B-introduced fail-open, caught in review). The create guard is narrowed to the table-GROWTH path and its refusal is raised as an exception, never a silent `EntityId.Invalid`. The mutation + view family is serialized by one mutex. |
| 1.4.0 | 2026-08-22 | **ID_B_ENTITY_VERSIONS** — Part 0 seats **К-L22 — Entity identity honesty** (AUTHORED): span and batch ABI surfaces must surface true entity versions, and managed code must not construct an `EntityId` whose `Version` it did not receive from the world. Series state 22 → 23 active, table rows 23 → 24, summary table row added, analyzer census 17 → 18 rules. §2's read protocol and its identity teaching example are rewritten from "there is no correct way to reconstruct a full `EntityId` from a span" to the shipped versions-view idiom `new EntityId(idx, lease.Versions[idx])`, with the entity-index-vs-dense-position trap called out inline; the fabrication history is retained as the cautionary record it is. Closes F-59. MINOR per the §Amendment-protocol convention (new К-L). |
| 1.3.0 | 2026-08-20 | **ID_A_COMPONENT_IDENTITY** — Part 0 К-L4 gains an **Amendment record** and §3 is rewritten to the landed shape. К-L4's canonical text is **byte-unchanged** and all four pinned properties hold; the **key** changed: component identity is the owner-scoped stable name `(owner, type FullName)` rather than the CLR `Type` object, the `Type`-keyed side is demoted to a `ConditionalWeakTable` cache holding no authoritative state, implicit first-use registration is fenced to non-collectible surface under `kernel` with a loud refusal for unregistered collectible types, and the mod pipeline allocates a mod's Path α ids eagerly at Apply under `mod.<modId>` — which makes "explicit per-mod registration" literally true and resolves identity-recon anomaly A3. К-L4 implementation-artifact line extended with the four new sites. Closes the reload/adoption half of F-60; its ALC-reclamation half was re-attributed to a tick-path root during the cascade and stays OPEN. MINOR per the §Amendment-protocol convention (behavioral contract change, no new or superseded К-L). |
| 0.1.2 | 2026-07-17 | HALT-1-ratified review corrections (CORPUS_CLOSURE_INVERSION_B, D1 R1-3..R1-10): К-L19/Rule-1/cross-ref Vulkan-in-native truth (kernel hosts the V1 compute-dispatch substrate; no device ownership/rendering); Rule 4 ALC-refusal claim retired (isolation + type identity, not reference policing); Rule 3 table corrected (AI → Contracts, Components) and completed (Persistence, Crypto.Future rows); 5 stale ANALYZER_RULES §-pointers retargeted (§4.1→§1.1, §7→§4); DF_API census 154→205 declarations; К-L14 log wording (13 active, #10 vacated); thread-pool Scheduler-mode arming qualified selftest-only; version-0 fabrication census ten→nine systems. |
| 0.1.1 | 2026-07-17 | SEED-1 / F-9 resolution per HALT-1 variant (b) (CORPUS_CLOSURE_INVERSION_B): Part 0 headline recomposed keeping the ratified count 21 — К-L6 SUPERSEDED listed for traceability, excluded from the count (restores K_CLOSURE_REPORT §Part-0-composition "−1 SUPERSEDED" convention the rework had inverted); 22-row table note added. Census "21 (invariant\|final)" delta: 0. |
| 0.1.0 | 2026-07-15 | Authored rework successor of DOC-A-KERNEL v2.6.2: Part 0 consolidated as sole К-L canonical carrier (from K_CLOSURE_REPORT §2) with corrected artifact lists and shipped DF-rule truth; §1–§6 rewritten to code truth at HEAD 35364c2; Annex A (было→стало) rows A-1..A-4 applied. |