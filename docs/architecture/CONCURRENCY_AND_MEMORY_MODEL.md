---
register_id: DOC-A-CONCURRENCY_AND_MEMORY_MODEL
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.4.2
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-Q3
title: Concurrency & Memory Model — owner threads, happens-before catalog, lock order, shutdown semantics (the A1 contract)
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24 -- PATCH 1.4.1 -> 1.4.2. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: 'Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-DRAFTS_RATIFICATION (item [6]). The A1 concurrency/memory model — thread census, owner-thread table, resource×operation matrix, 12-edge happens-before catalog, lock-order law, shutdown quiesce law, fault-crossing symmetry; §9.1/§9.3 conflicts already resolved in-corpus; the deferred-catch asymmetry and shutdown-fence items are the seeded engineering work orders.'
---

# Concurrency and Memory Model (the A1 contract)

> **Document class: RATIFIED-IN-FORCE forward contract (EVT-2026-07-17-DRAFTS_RATIFICATION).** The A1 concurrency/memory model, produced by the Architecture Decomposition & Contracts session 2026-07-15 ([docs/reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)). Authored against HEAD `6f39903`; code-truth re-verified at HEAD `48983c4`, 2026-07-17 (src/native unchanged). If an edge is not in the §4 catalog, cross-thread visibility is not guaranteed — that rule is now law. Where a specific point still conflicts with a LOCKED doc, the carve-out below governs.

**Forward amendment queue** (recorded here; `docs/ROADMAP.md`, section Pending amendments, points here; folds NOT executed by this cascade):

| Section | Deferred destination |
|---|---|
| §3 Resource × operation matrix, §4 Happens-before catalog | [THREADING.md](./THREADING.md) — the concurrency authority gains its missing formal core (MAJOR) — note §4 edge 4 is re-homed to THREADING §7, already the rule's normative owner |
| §2 Vulkan external-synchronization rows, §6 fence/teardown steps | [VULKAN_SUBSTRATE.md](./VULKAN_SUBSTRATE.md) — queue thread-affinity and shutdown-fence law (MINOR: additive) |
| §1 census, §2 owner table (non-Vulkan), §5 lock order, §6-§9 | Remain standalone here |

**Conflict carve-out (re-verified at ratification):** §9.1 (KERNEL §1.4) and §9.3 (FIELDS "non-blocking") are RESOLVED — the LOCKED successors already retired/corrected those texts. §9.4's dangling snapshot anchor is re-homed to THREADING §7 (mechanism still unbuilt). Genuinely open — the named LOCKED texts govern until amended: §9.2 dual-executor (К-L12 cutover), §9.6 bounded-queue ownership, §9.7 C-ABI per-entry thread affinity (A6). §9.8 (production native teardown) is RESOLVED.

Why A1 exists: the corpus has **no** formal concurrency/memory model — zero corpus-wide hits for happens-before / memory model / lock order / data race vocabulary at HEAD `6f39903`. What exists is fragments: the implicit phase barrier and the N−2 rule (THREADING §3 (phase barrier)), the native fixed mutex order (EVENT_BUS §3 (К-L15.1 lock order)), the span mutation-rejection counters (KERNEL_ARCHITECTURE §1.7; FIELDS §5 (span-lifetime law)), the declaration-based no-concurrent-writes rule (K-L11), and a pending TLA+ item (historical/KERNEL_FULL_NATIVE_SCHEDULER.md Item 18). This document composes those fragments into one model and names every edge the fragments leave implicit. Invariant wording for K-L7/K-L7.1, K-L11, K-L12, K-L15/K-L15.1, K-L16, K-L18 remains owned by [KERNEL_ARCHITECTURE](./KERNEL_ARCHITECTURE.md) Part 0.

---

## §1 Thread population census (current truth)

Every thread the production process runs today, verified against code:

| # | Thread(s) | Created by | Role |
|---|-----------|------------|------|
| T1 | **Main thread — which IS the render thread** | OS entry / `Program.Main` | Composition root; window message pump; input, to the open screen or dropped (`InputRouter`); one step of the mod menu (`Program.BetweenFrames`); per-frame bridge drain + Vulkan record/present; shutdown sequencing |
| T2 | **"SimulationLoop"** — one dedicated background thread | `GameLoop.Start` | Fixed-step 30 Hz driver: `ExecuteTick`, bridge enqueue, Background-tier drain within the remaining tick budget; between two ticks, the work that other threads posted (`GameLoop.Post`) |
| T3 | **TPL workers** — `MaxDegreeOfParallelism = max(1, ProcessorCount − 2)` | `Parallel.ForEach` per phase | System `Update` bodies inside a phase; the blocking join is the phase barrier |
| T4 | **Native bootstrap pools** — one of at most 4 threads, one of `hardware_concurrency()` | native bootstrap graph | Startup tasks only; both are gone when `df_engine_bootstrap` returns, so no such thread is in play while the engine runs |
| T5 | **GC / finalizer threads** | CLR | Two backstops: the destroy of a `NativeWorld` that no code disposed (`~NativeWorld`), and the flush of a leaked `WriteBatch<T>` (`~WriteBatch`), which writes to the live world outside any phase. The production teardown runs on T1 (`EngineSession.Dispose`) |
| T6 | Transient `Task` pool threads | `SimulationStateController` | `PauseAsync` / `WaitForQuiescenceAsync` / `ResumeAsync` (K-L18 helpers) — lifecycle-only, never per-tick; no production caller today (MOD_OS_ARCHITECTURE §9.6 (quiescence)) |
| T7 | "EngineLog" | `EngineLog` | One while there is something to write; it ends after ten idle seconds. A second one runs only while a stream is stuck. It puts out every line of the engine and of the mods and touches no engine state. Who writes a line that can be a last word waits for it at most 100 ms. At the end of the process the wait is 100 ms, in which the lines keep their order, and then at most two seconds more, in which the lines of the engine go before those of mods that still wait, of which the newest stay. A timer of the thread pool gives a stuck stream up; it runs only while a line waits behind one that is being put out |
| T8 | "DevBridgeAccept", "DevBridgeRead", "DevBridgeReplies" | `DevBridgeHost` | Only in a build with the development bridge and with its flag. They move messages between the socket and two queues. The reader answers the operations of any thread from `EngineProbe` and the log; none of them touches the world. When the scene changes, T1 waits for the readers that entered before the change, and for no others; a reader touches no socket meanwhile |
| T9 | One pool thread at the start | `UiRenderer.BeginLoading` | Reads the glyph atlas and two shaders and touches nothing but the files. `LauncherRenderer.Initialize` waits for it on T1, before the loop starts |

Anchors: T1 — `src/DualFrontier.Launcher/Program.cs` (main loop), VULKAN_SUBSTRATE §(render-thread merge) ("a single render thread merged with the OS message pump — in production this is the `DualFrontier.Launcher` main thread"). T2 — `src/DualFrontier.Application/Loop/GameLoop.cs` (thread creation, `Name = "SimulationLoop"`, `IsBackground = true`), `TargetTps = 30`, the fixed-step inner loop. T3 — `src/DualFrontier.Core/Scheduling/ParallelSystemScheduler.cs` (MaxDoP), per-phase ForEach; THREADING §3 (phase barrier). T4 — `native/DualFrontier.Core.Native/src/thread_pool.cpp`; THREADING §2 (native pool). T5 — `~NativeWorld` (`src/DualFrontier.Core.Interop/NativeWorld.cs`). T6 — `src/DualFrontier.Application/Loop/SimulationStateController.cs`.

Census implications, stated once:

- The simulation **never** runs on the main thread; the main thread **is** the render thread. No prior document states both halves in one sentence.
- Peak concurrency touching engine state = T2 + (N−2) T3 workers + T1 draining the bridge. T5 runs `df_world_destroy` only for a world that no code disposed (§6), and flushes a leaked `WriteBatch<T>` into a live world at any time; nothing prevents that race.
- If the K-L12 cutover ever adds a native pool for per-tick dispatch while TPL stays, the process oversubscribes: (N−2) + N + T1 + T2 threads on N cores (§9.2).

### 1.1 Context vocabulary

The tables below use *contexts*, not raw thread ids, because T3 workers are fungible:

- **Phase-legal context** — a T3 worker executing a system whose `[SystemAccess]` declaration covers the touched component/field/bus (THREADING §4 (SystemAccess declaration law)), with its `SystemExecutionContext` pushed. The declaration graph, not a lock, is what makes two simultaneous phase-legal writers safe (K-L11: they can never target the same component type).
- **Driver context** -- T2 between phases and between ticks: the only context allowed to run `FlushDeferred`, `TickScheduler.Advance`, the Background drain, and slot acquisition. Work posted through `GameLoop.Post` runs here, in the gap between two ticks, also while the loop is paused. It releases every span and batch before it returns, and it does not touch the world while the engine holds the pause.
- **Menu path** -- T1 while the engine holds the pause and the tick in progress has ended: the context that runs mod load/unload and `Rebuild` during play. `ModMenuController` goes on once in each frame (`Program.BetweenFrames`), between the input and the picture. It takes the hold and opens no session before `LoopHold.IsStill`, which work posted behind the pause makes true (§4 edge 13). A commit is done in steps between frames, and the hold lasts over all of them. The world is T1's for that time. The boot path runs `Apply` once, on T1, before the loop thread is started, and the shutdown transaction runs the unload chain on T1 after the fence (§6).
- **Render context** — T1 inside the frame loop: bridge drain, `SceneState`, all graphics-queue Vulkan calls.

## §2 Owner-thread table

"Owner" = the only context that may mutate the object without further synchronization. "Others" = every additional permitted toucher plus the primitive that legalizes the touch. Rows marked ⚠ carry a current-truth defect inventoried in §3/§6/§9.

### 2.1 Kernel-side objects (native)

| Object | Owner | Who else may touch it, and how |
|---|---|---|
| `dualfrontier::World` (entity index, component stores, string pool, keyed maps/sets/composites, field registry) | T2 during play — created on T1 in `EngineComposer.CreateSession` and seeded on T1 by the boot-time `Apply`, **before** `Loop.Start()`; ownership transfers at `Start`, and T1 takes it back after the shutdown fence to destroy it (`EngineSession.Dispose`, §6) | T3 workers within a phase, legalized by the declaration-based graph — K-L11: no two systems write the same component type concurrently (К-L11, KERNEL_ARCHITECTURE.md Part 0; §1.4) — plus the span/batch atomic gates (§3.1). The string pool and the tables of maps, sets and composites have locks of their own (§3.1) |
| Native system graph + wake registry (process singletons) | T1: `EngineComposer.CreateSession` clears both, registers over the empty core set and computes the static graph; `EngineSession.Dispose` clears both | Mod load and unload register nothing in the graph (F-70); per-tick reads by whoever drives dispatch (today: exercised by selftests, not production — THREADING §3 (dual registration; managed dispatch facade)) |
| Native bus tiers Fast / Normal / Background | Kernel (K-L15) | Any thread may publish/subscribe under the owning tier's `std::mutex`; tiers share **no** mutable state (K-L15.1 state layer — `bus_native_internal.h:57-74`); Background tier drained by T2 each tick (`GameLoop.cs`) |
| Background queue policy (size cap, strategy, saturation counter) | — | Own config mutex + relaxed atomic counter (`background_queue.cpp:118-137,199-201`) |
| Pipeline slots (K-L16, depth D=2 default) | T2 acquires and dispatches | GPU signals the fence; fence polling transitions `Dispatched → FenceCompleted`; display/sim read the `ReadableAsTail` slot. State machine `pipeline_slot.h:47-50`; acquire returns null when all D slots are in flight (backpressure) |
| Per-mod native state (bus subscriptions, wake entries, quotas) | Kernel | `df_scheduler_unload_mod_native_state` removes the bus subscriptions, one tier mutex at a time; the capability, shared-memory, wake and access-declaration steps are stubs, and no step covers quotas (SCHEDULER_ARCHITECTURE §4.3 (native unload primitive)). Only under `sim_state == Paused && pipeline_slots_quiescent()` (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 41) |

### 2.2 Managed simulation objects

| Object | Owner | Who else may touch it, and how |
|---|---|---|
| `SpanLease<T>` | The acquiring system's T3 worker | Nobody. The pointer is valid only until `Dispose`; the lease must not escape its phase (KERNEL_ARCHITECTURE §1.7; FIELDS §5 states the same window for field spans) |
| `WriteBatch<T>` | The opening system's T3 worker | Nobody; record and `Flush` on the owner thread only. Managed guards throw on misuse (`WriteBatch<T>.ThrowIfNotActive`) |
| `DependencyGraph` / installed phase list | T1 at composition (`EngineComposer.CreateSession`, empty since W4) and at the boot `Apply`; menu path for later `Rebuild` | T2 reads `_graph` every tick (`ParallelSystemScheduler.ExecuteTick`). `Rebuild` is legal **only** while the loop stands still under the hold of the engine (`ModMenuController`), before it starts, or after the shutdown fence. ⚠ Convention only; no runtime check |
| `TickScheduler` | T2 (`Advance` after the last phase) | T3 workers call `ShouldRun` inside phases (read-only: one counter that only `Advance` writes) |
| `GameServices` + its one `DomainEventBus` | Constructed on T1 in `EngineComposer.CreateSession`; held by `EngineSession` | Subscriber lists guarded by `lock (list)` (`Subscribe`, `Unsubscribe`, `DeliverSync`, `FlushDeferred`); `Publish` from any in-phase T3 worker; `FlushDeferred` from T2 only, at the phase boundary (`ParallelSystemScheduler.ExecutePhase` → `GameServices.FlushDeferred`); on T1 `DropHandlersOf` and `DropDeferredOf` for each load of a mod that leaves (menu path and shutdown, simulation stopped), and `DropDeferred` after the shutdown fence |
| Deferred queue (one, in the single bus) | — (MPSC by convention) | `ConcurrentQueue<DeferredItem>` (`DomainEventBus`): many T3 producers, single T2 consumer while the simulation runs. While it stands still T1 is the only one at the queue: the code of a mod that starts or leaves can publish into it, and `DropDeferredOf` takes the events of one load out and puts the others back. That is right only because nobody else publishes meanwhile. ⚠ Unbounded |
| `_modeCache` of the `DomainEventBus` instance (delivery mode per event type) | — | `ConditionalWeakTable` (weak keys), read-mostly (`DomainEventBus`) |
| `SystemExecutionContext` current-context slot | The thread it is pushed on | `ThreadLocal<T>` per scheduler thread (THREADING §(execution context)); push/pop strictly scoped in `finally` (`ParallelSystemScheduler.cs`). The async ban exists because `await` breaks this affinity (THREADING §8 (async ban)) |
| `GameLoop` control: `SimulationRequests` (pause bits of the four owners, the "work waits" bit, the queue) and `_speedMultiplier` | -- (any thread asks) | One `volatile` word that T2 reads in each gap between ticks; the bits change by `Interlocked`. The queue has a leaf lock (§5.1), taken only when there is work. The engine, the development bridge, the focus of the window and a screen over the scene each release their own hold alone |
| `EngineProbe` | T1 opens it and refreshes its copy of the active mods | Any thread reads tick, pause, health, mods and systems: locked state, one `volatile` copy, or the installed graph, which is replaced as a whole. The tick is an eventually-consistent diagnostic off T2. The world is lent to posted work only |
| `EngineSession` (world, bus bridge, mod pipeline, `GameServices`, loop, menu controller) | T1 | `ReportDegraded` is called on the thread of the fault (T3 in a phase, T2 in a flush, T1 in an `Apply`) and `ClearDegradedForMod` on T1 at an unload; both are serialized by the session's health lock; `Dispose` runs the shutdown transaction (§6; RESOURCE_OWNERSHIP_AND_LIFETIME §4.1 (the eight steps)) |

### 2.3 Presentation & GPU objects

| Object | Owner | Who else may touch it, and how |
|---|---|---|
| `PresentationBridge` queue | — (MPSC by design: "many writers, one reader") | `ConcurrentQueue<IRenderCommand>` (`PresentationBridge.cs:21`); producers = T2 (`TickAdvancedCommand`), T3 (sprite and tint calls of mod systems) and T1 (`OnDispose` at unload); sole consumer = T1 per frame; `QueueDepth` is an eventually-consistent diagnostic. ⚠ Unbounded |
| `SceneState` | T1 exclusively | Written by `RenderCommandDispatcher` during drain, read by `LauncherRenderer` in the same frame — both on T1 by construction (`Program.cs`, S-LOCK-10) |
| `InputQueue` | T1 (the pump of the window and the development bridge fill it, `InputRouter` empties it) | Nobody else today; nothing forwards input to the Domain |
| Vulkan objects: instance, device, swapchain, graphics queue, per-frame semaphores/fences, sprite/atlas resources, what the views are drawn with, the frame capture and its buffer | T1 | **Vulkan external synchronization**: a `VkQueue` and most `Vk*` handles admit one owning thread at a time. Graphics queue = T1 only. **Async compute queue = native side, driven from T2** via `df_world_field_dispatch_compute` (VULKAN_SUBSTRATE §5.1 (async-compute affinity)). The two queues must never swap threads without an explicit handoff fence. `vkDeviceWaitIdle` policy per VULKAN_SUBSTRATE §5.4 (the successor's census: shutdown-path calls plus swapchain recreation; no save path exists yet) (`LauncherRenderer.cs`) |
| Compute pipeline registry + Vulkan attachment inside `World` | T2 (attach, register, dispatch) | Read by the native dispatch path; gated by `has_vulkan_attached` (`world.cpp:41-43`) |

### 2.4 Mod & lifecycle objects

| Object | Owner | Who else may touch it, and how |
|---|---|---|
| ALCs (shared + per-mod collectible) | T1: menu path and shutdown | Load/unload only under K-L18 quiescence (К-L18); unload chain per MOD_OS_ARCHITECTURE §9.4 (`ModIntegrationPipeline.cs`); step 7 observes finalization by polling a `WeakReference` |
| `ModRegistry`, `ModSubScheduler`, recorded mod subscriptions | T1: menu path and shutdown | Read by scheduler/buses during play; mutation while un-paused is a violation (same rule as `Rebuild`) |
| `ManagedBusBridge` (GCHandles, reverse-P/Invoke callback registrations) | T1 at construction (`EngineComposer.CreateSession`); `EngineSession` owns it and `GameLoop` borrows it | `DrainBackgroundBatch` called from T2 (`GameLoop.RunTick`); `Shutdown` (`df_bus_clear`, then the `GCHandle`s are freed) called from T1 by `EngineSession.Dispose` after the fence |
| `DevBridgeHost` queues and connection | -- | One lock. T2 and T1 begin a request and leave its reply under it; neither writes to the socket. T1 changes the scene under it, and a reader takes the scene for its request in the moment the request enters |
| `EngineLog` | -- | Any thread writes and reads. One lock; the write to a stream runs outside it, so no writer waits for a reader of the console. What waits is bounded by the whole line and a constant for each entry |
| `ModFaultHandler`, `ModQuarantine` | — (written on the thread of the fault, cleared on T1 at an unload) | The handler has one lock. The quarantine is copy on write behind a volatile field, so the phase workers read it before each mod system without a lock |

## §3 Resource × operation matrix

Format: resource | operation | allowed context | synchronization primitive | on violation **today** (throw / UB / silent). The violation column is current truth; the normative rule follows the tables.

### 3.1 World storage: spans, batches, structural mutation

| Resource | Operation | Allowed context | Primitive | On violation today |
|---|---|---|---|---|
| Component stores | `add/remove_component`, `destroy_entity`, `flush_destroyed`, `add_components_bulk` | One phase-legal writer (K-L11 declaration graph); **no** active spans or batches | `active_spans_` / `active_batches_` atomics, acq/rel (`world.h`) | Native `std::logic_error` (`world.cpp`) → swallowed at the C ABI (`catch (...)`, KERNEL:759) → status 0 → managed `void` wrapper drops the status → **silent no-op** (`NativeWorld` documents that the refusal is silent on the managed side) |
| Component stores | `acquire_span` / `release_span` | Phase-legal reader; multiple concurrent readers explicitly allowed (KERNEL §1.7:426) | Two atomic counters: one of the world, one of the store (`World::acquire_span`, `RawComponentStore::open_span`). A span of a component without a store is kept by type id, and the store starts with it | A release too many is clamped to 0 without a word — double-release is masked |
| `WriteBatch<T>` | record Add/Remove/Destroy | Owner thread, batch open | Single-owner handle | Managed throw: `ObjectDisposedException` / `InvalidOperationException` (`WriteBatch<T>.ThrowIfNotActive`) |
| `WriteBatch<T>` | `Flush` (or dispose auto-flush) | Owner thread; **no open span of the same component**. Spans of other components do not matter, because the systems of one phase run in parallel. The first `Add` of a component that has no store needs a world without spans | The span count of the store, asked once before the first command (`World::store_for_batch`) | Nothing is applied; ABI -1 → managed `InvalidOperationException` from `Flush` and from `Dispose`. The flush of a leaked batch by its finalizer (T5) cannot report |
| Entity index | `create_entity` | Same single-writer discipline as mutation (not span-gated) | `World::mutation_mutex_`, shared with destroy, flush and the versions view | No native data race within that family; no `[SystemAccess]` declaration covers the entity table (F-61). Growth while a versions view is held is refused and surfaces as a managed exception |
| All const accessors | `is_alive`, `get/has_component`, bulk get, counts | Any context | Generation check gates every accessor (`world.cpp:74-78,89-218`) | Dead or stale id → `false` / zero-fill — silent **by design** (sparse-category semantics, KERNEL Part 7:763) |
| String pool | intern, resolve, generation, counts | Any thread | The mutex of the pool (`StringPool`). Content is copied out under it; no pointer into the pool leaves the class | None between these calls. A stale generation resolves to `null` |
| String pool | begin, end, clear of a mod scope | T1 with no system running; no production caller today | The same mutex. The open scope is one per pool, not one per thread | No race, but a wrong owner: what another thread interns meanwhile belongs to the open scope. A clear between the two calls of `NativeWorld.InternString` can pair the id with a later string |
| Keyed maps, sets, composites: the tables | get-or-create by id | Any thread | `World::primitives_mutex_`. The object never moves and lives as long as the world; the managed id counters are `Interlocked` | None. Another element size for a known id is refused → managed `InvalidOperationException` |
| Keyed maps, sets, composites: the elements of one object | every call that takes a handle | As the component that holds the id: its one phase-legal writer, or its readers. No check sees a breach, because the call names no component | None | Concurrent change of one object = **data race / UB** |

### 3.2 Field storage (K9)

| Resource | Operation | Allowed context | Primitive | On violation today |
|---|---|---|---|---|
| Tile field | `write_cell`, `set_conductivity`, `set_storage_flag`, `swap_buffers` | Phase-legal writer; no active field spans | Per-field `active_spans_` atomic (FIELDS §5 (span-lifetime law)) | `std::logic_error` caught at the ABI, reported as return 0 (FIELDS §5) — visible only if the caller checks |
| Tile field | `acquire_span` (read) | Phase-legal reader | Same counter; pointer valid until release or a failed mutation (FIELDS §5) | — |
| Tile field | `dispatch_compute` | T2 only | GPU fence — **not** `active_spans_` (FIELDS §10 (CPU/GPU exclusion)); the K-L7 sync path blocks until the fence signals | Dispatch from any other thread races the async compute queue — **UB** (Vulkan external synchronization) |

### 3.3 Event buses

| Resource | Operation | Allowed context | Primitive | On violation today |
|---|---|---|---|---|
| Managed bus | `Publish` (sync / `[Immediate]`) | Any in-phase system context | `lock (list)` snapshot, handlers invoked outside the lock (`DomainEventBus.cs`) | A mod-origin subscriber fault is reported to the `IModFaultSink` and delivery continues; a core-origin one is rethrown (§7) |
| Managed bus | `Publish` (`[Deferred]`) | Any in-phase system context | `ConcurrentQueue.Enqueue` | None — queue unbounded, no backpressure |
| Managed bus | `FlushDeferred` | T2 at the phase boundary **only** | Convention (sole call site `ParallelSystemScheduler.cs`) | No check on the caller. Handler faults route as in the sync row (§7) |
| Managed bus | `Subscribe` / `Unsubscribe` | Any context (systems: `OnInitialize`/`OnDispose` — EVENT_BUS §(subscription lifecycle)) | `lock (list)`, delegate value-equality dedupe (`DomainEventBus.cs`) | — |
| Native bus | `df_bus_publish_fast` | Any thread | Fast mutex for subscriber snapshot only; callbacks fire on the publisher's thread outside any mutex (EVENT_BUS §3 (fast-tier delivery)) | ≤1 ms subscriber budget unenforced by the bus; `FastTierContractMonitor` is advisory |
| Native bus | publish normal / background | Any thread | Owning tier mutex (EVENT_BUS §3) | — |
| Native bus | `df_bus_drain_normal_batch`, `df_background_queue_dispatch_idle_slot` | The driving thread (T2 today) | Queue swap + subscriber snapshot under the tier mutex, dispatch outside it (`background_queue.cpp:145-152`) | Budget exhaustion → remainder correctly requeued |
| Background queue | publish path size control | — | ⚠ **The 10 MB drop-oldest cap is applied only inside `force_coalesce` (`background_queue.cpp:312-332`), never on publish or idle-slot dispatch**; BACKPRESSURE / EXPAND strategies are accepted as parameters but unimplemented | Silent unbounded growth until someone calls `force_coalesce` |
| Background queue | save serialize / deserialize (Item 31 wire format) | Save path — must run under quiescence (no concurrent publish is *excluded* only by the tier mutex per call, not across the size+write pair) | Tier mutex per ABI call (`background_queue.cpp:229-310`) | `compute_save_size` and `serialize` are two lock acquisitions — a publish between them makes `serialize` return 0 (honest failure, caller must retry under quiescence) |

### 3.4 Pipeline slots and presentation

| Resource | Operation | Allowed context | Primitive | On violation today |
|---|---|---|---|---|
| Pipeline slot | acquire (`Empty/ReadableAsTail → Dispatched`) | T2 at pipeline-managed tick start | Slot state machine (`pipeline_slot.h:47-50,78-79`) | All D slots in flight → null (K-L16 backpressure — correct refusal, not error) |
| Pipeline slot | `check_fences` (`Dispatched → FenceCompleted`), tail publish (`→ ReadableAsTail`) | Fence-polling driver | VkFence + transition wake hook (THREADING §2 (fence-transition wake)) | Out-of-order transitions unrepresentable by construction |
| `PresentationBridge` | `Enqueue` | Any domain thread (T2, T3 and T1 today, §2.3) | `ConcurrentQueue` | Null command → `ArgumentNullException` (`PresentationBridge.cs:29`); no depth cap |
| `PresentationBridge` | `DrainCommands` | T1 only ("Called ONLY from the main thread of the active render backend") | Convention | No check — a second drainer would silently interleave |
| Scheduler | `Rebuild` phase-list swap | Menu path, loop paused | Convention + K-L18 for the mod path | Undetected race on `_graph` if violated |

**Normative rule for the silent rows.** Every "silent" cell above is a latent-bug factory. Target semantics on ratification: the C ABI keeps status codes and `catch (...)` — that convention is immutable (KERNEL_ARCHITECTURE §5 (C ABI conventions)) — but **every managed wrapper must surface a failed status as a throw** (lifecycle category per the four-category rule, KERNEL_ARCHITECTURE §5), never drop it. `NativeWorld.AddComponent`/`RemoveComponent`/`DestroyEntity`/`FlushDestroyedEntities` returning `void` over a dropped status is the first amendment target.

## §4 Happens-before catalog (normative edges)

Notation: *A ➜hb B, established by M*. If an edge is not in this catalog, cross-thread visibility is **not guaranteed** and no code or document may assume it.

1. **Phase barrier.** Every system `Update` in phase P ➜hb everything sequenced after P — established by the `Parallel.ForEach` join blocking T2 (`ParallelSystemScheduler.cs`; THREADING §3 "the blocking semantics of `Parallel.ForEach` form the implicit phase barrier"). Native mirror: per-phase barrier semantics, `Full` by default (THREADING §2 (barrier types)).
2. **Deferred flush after the barrier.** A `[Deferred]` publish during phase P ➜hb its handler invocation — established by edge 1 plus `FlushDeferred` running on T2 strictly after the join (`ParallelSystemScheduler.cs`); the `ConcurrentQueue` enqueue/dequeue pair supplies the memory edge. Handlers run under the subscriber's captured context (EVENT_BUS §2 (captured-context law)); events published from inside a drain are delivered on the **next** flush (snapshot re-entrancy — `DomainEventBus.cs`).
3. **Batch flush → next-phase visibility.** Commands recorded in a `WriteBatch` ➜hb component reads in the next phase — established by `Flush` on the owner thread before the phase ends (`WriteBatch<T>.Flush`), then edge 1. Within the *same* phase the batch is invisible until its flush.
4. **Tick finalization → snapshot copy → next-tick read.** Tick-N writes to a cycle-closing component ➜hb tick-N+1 reads of its snapshot — established by the previous-tick snapshot mechanism defined normatively in THREADING §7 (feedback cycles and previous-tick snapshots) — "any read that closes a cycle must go through a `_Previous` snapshot of the previous tick" — plus edge 1. Gameplay applications only: FEEDBACK_LOOPS (Category J, mechanics) §2/§6. ⚠ The establishing copy pass is unbuilt — §9.4.
5. **Fence signal → span read of GPU results.** A compute dispatch's device writes ➜hb subsequent CPU reads — established on the K-L7 sync path by blocking until the fence signals (VULKAN_SUBSTRATE §5.1: "the К-L7 sync path returns after the fence signals, so a subsequent `FieldHandle<T>.ReadCell` sees the dispatched result"); on the opt-in K-L7.1 pipeline path by the `FenceCompleted → ReadableAsTail` slot transition, yielding slot-tail state with a bounded one-tick lag (К-L7.1/К-L16; `pipeline_slot.h:47-50`). Cross-slot reads see different snapshots — the atomic-from-observer invariant holds only within a slot boundary (K-L7.1).
6. **Bridge enqueue → render drain.** `PresentationBridge.Enqueue` on any producer thread ➜hb that command's dispatch inside T1's `DrainCommands` — established by `ConcurrentQueue` (`PresentationBridge.cs:27-52`). Composed with program order in `GameLoop.RunTick` (`ExecuteTick`, then `Enqueue(TickAdvancedCommand)`), tick N's completed simulation state ➜hb the render thread observing `TickAdvancedCommand(N)`. A step returns after its last tick, so its answer (edge 13) also comes after the command of that tick.
7. **Subscription add → next publish (snapshot semantics).** `Subscribe` ➜hb the first `Publish`/`FlushDeferred` whose subscriber snapshot is taken after the subscribe — established by `lock (list)` in both `Subscribe` and the snapshot copies (`DomainEventBus.cs`). A publish racing a subscribe may legitimately miss the new subscriber. **No stronger guarantee is offered, and none may be assumed.**
8. **ALC unload → finalization.** All per-mod detachment — recorded managed unsubscribes, `ModSubScheduler` removal, native per-mod teardown (the bus tiers, one mutex at a time) — ➜hb `AssemblyLoadContext.Unload` ➜hb collection/finalization of mod state — established by the §9.4 chain order (`ModIntegrationPipeline.cs`; MOD_OS_ARCHITECTURE §9.4) executing under the K-L18 precondition `sim_state == Paused && pipeline_slots_quiescent()` (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 41), with step 7's `WeakReference` poll as the finalization observation (`ModIntegrationPipeline.cs`). The queued events of the load, and handlers its last code left, are dropped right behind the call and before the first poll of step 7.
9. **Native tier publish → drain callback.** A tier publish ➜hb its subscriber callback — established by the tier mutex around enqueue and the drain's locked queue swap (EVENT_BUS §3; `background_queue.cpp:145-152`).
10. **Bootstrap publication.** Everything constructed in `EngineComposer.CreateSession` on T1 — including, since W4, everything the boot-time `Apply` registers — — world population, graph, subscriptions made in `InitializeAllSystems` (`ParallelSystemScheduler.cs`) — ➜hb T2's first tick — established by `Thread.Start` (`GameLoop.cs`), which is a full publication edge in the .NET memory model. Corollary: post-`Start` construction on T1 has **no** edge to T2; the composition root must not mutate simulation state after `Loop.Start()` (`Program.cs`).
11. **Tick counter.** `TickScheduler.Advance` on T2 after the last phase (`ParallelSystemScheduler.cs`) ➜hb every `ShouldRun` in the next tick's phases — established by the `Parallel.ForEach` fork. The counter needs no interlocking *because* this is its only writer and the fork/join brackets every reader.
12. **Control word (visibility-only, no ordering).** `SetPaused`/`SetSpeed` writes ➜visible-to T2's next read of them, for the pause in the next gap between two ticks -- but this is *not* a happens-before with the tick body: a tick in progress runs to its end. Anything needing tick-boundary certainty posts work (edge 13) or, for pipeline slots, uses the K-L18 quiescence wait (`SimulationStateController.WaitForQuiescenceAsync`).
13. **Posted work.** Everything sequenced before `GameLoop.Post` ➜hb the work item on T2 ➜hb the sender's observation of its `Completion` -- established by the queue lock and by the task. The item runs between two ticks, so tick N ➜hb an item that runs after it ➜hb tick N+1. A pause taken by such an item is therefore acknowledged by its answer: no tick runs, and none starts but by a step.
14. **Interned string and primitive tables.** An intern ➜hb every later resolve, and a get-or-create ➜hb every later get of that id, by the mutex of the pool or of the tables. It orders the pool and the tables only: the handle itself, and the elements of the object, travel by edges 1 to 3.

## §5 Lock-order law

### 5.1 Lock inventory and global order

A thread holding a level-*n* lock may acquire only locks of level > *n*. Never the reverse, never sideways within a level (except the fixed tier order).

| Level | Lock | Module | Notes |
|---|---|---|---|
| 1 (leaf, managed) | `DomainEventBus` subscriber-list locks (`lock (list)`) | `DomainEventBus.cs` | **Leaf**: nothing may be acquired under them; no user code may run under them |
| 1 (leaf, managed) | `SimulationRequests` queue lock | `SimulationRequests.cs` | **Leaf**; no work item and no answer runs under it |
| 1 (leaf, managed) | `EngineLog` gate | `EngineLog.cs` | **Leaf**. Nothing is put out and no code of a caller runs under it |
| 1 (leaf, managed) | `DevBridgeHost` gate, `LogLines` lock | `DevBridgeHost.cs`, `LogLines.cs` | **Leaf**. No provider, no socket call and no console write runs under them |
| 1 (leaf, managed) | `ModFaultHandler`, `ModQuarantine` (writers) and `EngineSession` health locks | `ModFaultHandler.cs`, `ModQuarantine.cs`, `EngineSession.cs` | **Leaf**, never nested; callbacks and the log write run outside |
| 2 (native) | Tier mutexes, fixed order **fast → normal → background** when multiple are needed | К-L15.1 (KERNEL_ARCHITECTURE.md Part 0); `df_bus_clear` per EVENT_BUS §3 (К-L15.1 lock order) | Single-tier operations take only their own mutex |
| 3 (native) | Background policy config mutex | `background_queue.cpp:315-326` nests tier → config | Also legal standalone |
| 3 (leaf, native) | `StringPool` mutex, `World::primitives_mutex_` | `string_pool.cpp`, `world.cpp` | **Leaf**: nothing is locked and no managed code runs under them; never held together |
| — | Native per-mod unload (`df_scheduler_unload_mod_native_state`) | the three bus tier mutexes, one at a time | Entered only under K-L18 quiescence; by construction no bus/world lock is held around it |

Lock-free primitives sit **outside** the order and may be touched at any level: the `ConcurrentQueue`s (deferred, bridge), `ConcurrentDictionary` caches, the span/batch atomics, the saturation counter, and the `volatile` loop control word. They grant only the §4 edges explicitly listed for them — being "thread-safe" does not make the surrounding protocol safe (the §3.3 cap hole and §4.12 are both lock-free and both defective/limited).

### 5.2 Laws

- **No callback while holding a lock.** Both live delivery paths already conform — managed: snapshot under `lock`, invoke outside (`DomainEventBus.cs`); native fast tier: snapshot under mutex, invoke on the publisher's thread outside it (EVENT_BUS §3 (fast-tier delivery)). This graduates from implementation detail to law: any future dispatch path that invokes a subscriber under a bus lock is a violation, whatever its tier.
- **Forbidden: publishing while holding a subscriber-list lock.** Same-list re-entry survives only via `Monitor` reentrancy; cross-bus publish chains under a held list lock are a deadlock topology.
- **Forbidden: P/Invoke into the kernel while holding any managed lock that a native→managed callback can retake.** The batched callback ABI (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 15; `ManagedSystemDispatcher.OnBatch`, THREADING §3 (managed dispatch facade)) re-enters managed code from native frames. A managed lock held across `df_bus_drain_normal_batch`, idle-slot dispatch, or future scheduler dispatch is a cross-boundary lock inversion that will only manifest after the K-L12 cutover.
- **Cross-tier re-entrancy stays legal** (a Fast subscriber may publish to any tier — EVENT_BUS §3 (cross-tier re-entrancy)) precisely *because* of the no-callback-under-lock law; the pre-А'.7.x single shared mutex is the recorded counterexample.

## §6 Cancellation & shutdown semantics

### 6.1 What the shutdown path guarantees

`Program.Main` leaves the frame loop when the window closes or a frame throws, calls `EngineSession.Dispose` and then `LauncherRenderer.Shutdown`; `Main` releases the atlas texture and the runtime after that; after a thrown frame both are left to the process. `EngineSession.Close`, which `Dispose` calls, is the shutdown transaction (К-L20); its release order is [RESOURCE_OWNERSHIP_AND_LIFETIME](./RESOURCE_OWNERSHIP_AND_LIFETIME.md) §4.1 (the eight steps). For threads it guarantees:

- **A checked fence.** `GameLoop.TryStop` cancels the loop and joins T2 within `EngineSession.DefaultFenceDeadline` (5 s). The pipeline-quiescence wait that follows gets what is left of the same deadline. The pipeline gate passes vacuously while no production code initialises the pipeline slots.
- **No posted work is lost.** `TryStop` first closes the queue and answers everything that waits as refused, then cancels. What is posted later is refused at once. The senders react on other threads, so the fence does not wait for them.
- **No teardown without the fence.** If either wait fails, the session records a `ShutdownAbortReport` and calls `Environment.FailFast`, and no native state is dismantled ([ENGINE_LIFECYCLE_AND_TRANSACTIONS](./ENGINE_LIFECYCLE_AND_TRANSACTIONS.md) §2.6).
- **One thread tears down.** Teardown runs on T1. The native world is destroyed there through `NativeWorld.DisposeChecked`, which refuses while a span or write batch is outstanding. The renderer and the runtime are released after it, so GPU teardown does not overlap a running simulation.

It does not guarantee the following:

- An order for a defect before the main loop. A refused start has one (ENGINE_LIFECYCLE_AND_TRANSACTIONS §2.6).
- Deterministic destruction of a world whose composition threw before the root-mod load. Such a world is left to the finalizer, which calls the unchecked `df_world_destroy` and reports nothing (a leak report is a target).
- Thread affinity of native calls: nothing checks it (ledger F-43).

`GameLoop.Stop` (a 2-second join whose result is ignored) remains for `GameLoop.Dispose`, which no production code calls.

### 6.2 The law: quiesce → fence → teardown

1. **Quiesce.** Stop request → posted work that waits is refused → T2 finishes the in-flight `ExecuteTick` *including* the deferred flush and the Background drain, or the work item in progress (a step ends after its current tick), then exits `RunLoop`. The join has a named deadline (К-L20), and its expiry is a **fail-fast process abort with diagnostics** — never silent continuation past a live simulation thread. (The abnormal-exit contract — fail-fast WITHOUT native teardown, leak-on-abort — is owned by ENGINE_LIFECYCLE_AND_TRANSACTIONS §2.6, D10.)
2. **Fence the pipeline.** Pipeline slots quiescent — every slot `Empty` or `ReadableAsTail`, the same predicate K-L18 uses (`df_pipeline_is_quiescent`; К-L18; `pipeline_slot.h:24-25`). The device wait (`vkDeviceWaitIdle`, VULKAN_SUBSTRATE §5.4) belongs to renderer and runtime teardown, which follows the world: the world releases its compute pipelines while the device is alive.
3. **Teardown order.** Reverse acquisition order, ending with the world destroy, executed **deterministically on the thread that observed quiescence**; renderer and device come after the session. The step list is RESOURCE_OWNERSHIP_AND_LIFETIME §4.1 (the eight steps).
4. **Abandoned-thread prohibition.** No thread that can reach `NativeWorld`, field storage, or a native queue may exist past step 3's world destroy. The finalizer is a backstop, not a teardown path; a finalizer-run `df_world_destroy` in a healthy shutdown is itself a defect.

`SimulationStateController.PauseAsync → WaitForQuiescenceAsync → ResumeAsync` is the K-L18 template for mod operations; shutdown is the same protocol with teardown substituted for resume.

## §7 Exception & fault crossing rules

- **Native → managed (exists, keep).** No C++ exception crosses the DLL boundary: every `extern "C"` returns a status code or sentinel and swallows via `catch (...)` (KERNEL_ARCHITECTURE §5 (C ABI conventions) — "immutable"; `capi.cpp` throughout, including the targeted `catch (const std::logic_error&)` at `capi.cpp`).
- **Managed → native (normative, symmetric).** No managed exception may unwind through a reverse-P/Invoke frame: every `[UnmanagedCallersOnly]` entry point (`ManagedSystemDispatcher.OnBatch`, bus drain callbacks) must catch-all and convert to status before returning to native. UB otherwise.
- **Subscriber fault isolation MUST be symmetric across delivery modes, and is.** Law: each subscriber is isolated in both modes, and a mod-origin fault routes to the `IModFaultSink` in both. `DomainEventBus.DeliverSync` and `InvokeDeferred` both catch per subscriber and route through `SystemExecutionContext.RouteFault`: a mod-origin fault is reported to the `IModFaultSink` and delivery continues, and the mod is quarantined as for a fault in `Update`; a core-origin fault, or one from a subscription without a context, is rethrown. A handler that a mod subscribed through its API is never without one (MOD_OS_ARCHITECTURE §4.2). Core-origin fault policy is the recorded decision **D2** (ratified 2026-07-18; `EVT-2026-07-18-EQ_A1_FAULT_SYMMETRY`): catch, record with full context (origin, system/subscriber identity, exception) on the existing logging surface — no new sink abstraction — then **rethrow**; fail-fast preserved. A half-executed core handler leaves undefined sim state, so masking it is forbidden. The record is a line of the engine log on standard error and a second one with the stack, in every build and once for each context, and the managed bus keeps no counters (EVENT_BUS §7 (observability)).
- **System faults cross at the scheduler under the same policy.** `ParallelSystemScheduler.ExecutePhase` catches around each `Update` and routes through `SystemExecutionContext.RouteFault`: a mod-origin fault is reported and the mod is quarantined (ENGINE_LIFECYCLE_AND_TRANSACTIONS §2.3 (mod fault handling)) while the phase and its flush complete; a core-origin fault is recorded and rethrown.
- **Native-side subscriber callbacks** are user code on publisher/kernel threads: batched-callback adapters isolate per batch and report status; the Fast tier's ≤1 ms budget stays advisory-monitored (`FastTierContractMonitor`, EVENT_BUS §3/§7) until a fault-handler consumer lands.

## §8 Verification obligations

Which rows of this model get which instrument, and what exists today:

| Model element | Instrument | Today |
|---|---|---|
| §3.1 span/batch vs mutation exclusion; §3.4/§4.5 slot state machine; §5 tier independence; §6 K-L18/shutdown quiescence precondition; scheduler deadlock/starvation/priority inversion | **TLA+** — `historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 18: 12 invariants (K-L3/4/5/7/7.1/8/11/12/13/15/16/18), safety CI gate (~1-2 h) + liveness models for K-L7.1 fence completion, K-L12 progress, K-L16 drain | **Pending** (K10.4 per ROADMAP; `docs/formal/` does not exist) |
| §1 context affinity (async ban); §2 span/batch escape past phase or thread; §5.2 publish-under-lock, callback-under-lock, P/Invoke-under-managed-lock; missing `Dispose` on leases/batches | **Roslyn analyzer rules** | Today: the analyzer is live, not stubbed — `DualFrontier.Analyzers` ships the rules of ANALYZER_RULES §1.1, and `DFK012_A` holds a system to the components it declares. **Gap:** none of them covers async-context-affinity, span/batch escape, or missing-Dispose — those model elements stay unenforced (a coverage gap, not a non-detecting-stub state) |
| §5.2 cross-tier re-entrancy | **Stress test** | Exists — S10 probe, `tests/DualFrontier.Core.Tests/Scheduling/SchedulerExtremeTests.cs` (EVENT_BUS §3) |
| §6 fence abort and teardown order; §7 deferred-handler fault; §3.3 Background publish-path growth past the cap; §2.3 bridge/deferred queue growth under render stall | **Tests** | Partial: `EngineSessionTransactionTests` (injected fence miss, step order, busy-destroy refusal), `CheckedDestroyTests`, `BusFaultIsolationTests` (sync and deferred handler faults). **Missing:** a join that times out on a real long tick; the two queue-growth cases |
| §3.1 string pool and primitive tables | **Selftest, tests** | `scenario_string_pool_concurrent_use`, `scenario_primitive_tables_concurrent_use`, `NativeWorldConcurrencyTests`. The locks of `intern`, of the clearing of a scope and of the three tables show by a crash when they are missing. The others, that of `resolve` among them, show only in a build with `-fsanitize=thread`, which CI does not have |
| All of the above | **CI** | `.github/workflows/governance.yml` runs `validate --armed`, the derived-register check and the governance tests; `gitleaks.yml` scans for secrets; `suite.yml` builds the kernel and the solution and runs the native selftest and the suite, so the tests this table names, without the Stress and Extreme categories. The other rows stay manual |

Open from the priority list set at ratification: TLA+ Item 18, with the §3 rows as the invariant source. The deferred-handler fault symmetry (§7) and the shutdown fence (§6) are built.

## §9 Open questions & conflicts with LOCKED texts

1. **KERNEL §1.4 staleness — RESOLVED.** KERNEL_ARCHITECTURE §1.4 no longer carries the pool-idle / single-threaded-writes claims: the LOCKED successor retired them as pre-К10.1 text (KERNEL_ARCHITECTURE §6 (threading summary)) and delegates thread-safety to THREADING. §1-§2 here match the successor's truth; no live conflict remains.
2. **Dual-executor ambiguity (Item 15).** In-batch execution is specified as "via TPL … Or sequential within batch if managed-side parallelism better dispatched at native level" (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 15 (dual-executor)). Unresolved: after the K-L12 cutover, who owns parallelism — TPL at N−2 or the native pool at hardware_concurrency? Both live = oversubscription (§1). This document cannot resolve it; it makes the collision countable.
3. **FIELDS vs VULKAN visibility model — RESOLVED.** The FIELDS successor §10 (CPU/GPU exclusion — sync-dispatch fence semantics) corrected "non-blocking" to "Sync dispatch blocks; it does not return early", matching the K-L7 sync path (VULKAN_SUBSTRATE §5.1); §4.5 and the successor agree. The predecessor wording survives only at `historical/FIELDS.md`.
4. **Dangling snapshot anchor (re-homed).** The predecessor's "Phase 5 — Feedback snapshot" anchor is retired; THREADING §7 now owns the rule and confirms no `*Snapshot` component and no scheduler copy-pass exist (`ParallelSystemScheduler.ExecuteTick`). Edge §4.4 is normative-only until the copy pass is built or the rule re-anchored — THREADING §7 independently flags the same dangling state, citing this draft §9 item 4.
5. **Version fabrication -- RESOLVED (К-L22).** `SpanLease<T>.Pairs` reconstructs true versions from the world's version table, so `is_alive` compares the generation the slot holds. The one waived `Version = 0` construction is `EntityEncoder`, a persistence decoder.
6. **Backpressure is vocabulary, not behavior.** Bridge and deferred queues are unbounded (§2.2-2.3); the Background 10 MB cap fires only on `force_coalesce` (§3.3); BACKPRESSURE/EXPAND are accepted-but-unimplemented (`background_queue.cpp:124-130`). A bounded-queue law needs an owner (K-extensions, per the K10.2 scope note in the same file).
7. **Per-entry-point thread affinity of the C ABI is undeclared** (the A6 gap): nothing today stops `AcquireSpan` or `write_cell` from the render thread. §2-§3 propose the affinities; the A6 ABI contract must stamp them per function.
8. **Production native teardown -- RESOLVED.** `EngineSession.Dispose` clears the native graph, the wake registry and the managed callback, calls `df_bus_clear` through `ManagedBusBridge.Shutdown` and destroys the world through `NativeWorld.DisposeChecked` (К-L20; §6).

## See also

- [THREADING](./THREADING.md) — phase barrier, N−2 rule, async ban, fault origin split (§4/§5/§7 fold target).
- [EVENT_BUS](./EVENT_BUS.md) — managed delivery modes, native tiers, K-L15.1 lock order.
- [KERNEL_ARCHITECTURE](./KERNEL_ARCHITECTURE.md) — Part 0 invariants, §1.4 threading model, §1.7 span protocol, Part 7 error semantics.
- [KERNEL_FULL_NATIVE_SCHEDULER](./historical/KERNEL_FULL_NATIVE_SCHEDULER.md) — Items 15 (batched callback ABI), 18 (TLA+), 32 (T0-T7 teardown).
- [VULKAN_SUBSTRATE](./VULKAN_SUBSTRATE.md) — render-thread merge, fence sync, `waitIdle` policy (§2/§6 fold target).
- [FIELDS](./FIELDS.md) · [FEEDBACK_LOOPS](../mechanics/FEEDBACK_LOOPS.md) · [ISOLATION](./historical/ISOLATION.md) · [MOD_OS_ARCHITECTURE](./MOD_OS_ARCHITECTURE.md) §9.4 · [EXECUTION_AUTHORITY_MATRIX](./EXECUTION_AUTHORITY_MATRIX.md) (the A0 contract).

## Change history

| Version | Date | Change |
|---|---|---|
| 1.4.2 | 2026-12-24 | **PATCH -- UI_2B1.** §1 T8 and §2.4: the development bridge changes its scene, and what the main thread waits for then. §2.2: the fourth owner of the pause. §6.1: `Close`. |
| 1.4.1 | 2026-12-24 | **PATCH -- UI_2A.** §2.2: what T1 does with the handlers and the queued events of a mod that leaves, while the simulation stands still. §4 edge 8: what of them is dropped behind the unload call. |
| 1.4.0 | 2026-12-23 | **MINOR -- UI_1.** §1 T7, §2.4 and §5.1: one engine log, with one thread and a leaf lock, puts out every line. §7: the record of a core fault is two lines of it. §1.1, §2.2 and §2.4: the menu path begins only when the tick in progress has ended, and runs in steps between frames. §1 T1, §1.1, §2.2 and §2.3: input goes to the open screen, the frame goes on with the mod menu, and the focus holds the pause too. §1 T9 and §2.3: a pool thread reads the files of the views at the start. §1 T7 and §2.4: the last word of the engine, and a stuck stream without another write. §1 T7: the two waits at the end of the process. |
| 1.3.0 | 2026-12-23 | **MINOR -- GRAPH_B.** §3.1, §4, §5.1, §8: strings, and the tables of maps, sets and composites, may be used from any thread; the elements of one object belong to the component that holds it. §8 counts no rules. |
| 1.2.4 | 2026-12-23 | **PATCH -- GRAPH_A.** The snapshot item drops a line anchor that named no file. |
| 1.2.3 | 2026-12-23 | **PATCH -- DIST_1.** §6: `Main` releases the runtime by name; a refused start has an order. |
| 1.2.2 | 2026-12-23 | **PATCH -- LOST_BATCH.** §3.1: a write batch is refused by a span of its own component only, whole, and never in silence. |
| 1.2.1 | 2026-12-23 | **PATCH -- MOD_HANDLER_FAULT.** §7 says that a handler of a mod always has a context. |
| 1.2.0 | 2026-12-23 | **MINOR -- DEVBRIDGE_1.** The Vulkan row names the frame capture. Posted work (§1.1, §4 edge 13), two owners of the pause (§2.2, edge 12), the refusal at the shutdown (§6). §1 T8, §2.4 and §5.1: the threads and the lock of the development bridge. |
| 1.1.2 | 2026-12-22 | **PATCH -- LEDGER_1.** The ownership table loses the row of the deleted intent batcher and says that `TickScheduler` holds one counter. No rule changes. The thread inventory says that the native pools live only during the bootstrap. §1, §2, §5.1, §6.1 and §7 follow the fault path and the shutdown as built: the `ModFaultLog` thread, the fault state and its leaf locks, one deadline for the fence, and the written core record. §2.2 and §3.4 name the installed graph by its field, `_graph`. The delivery-mode memory of the bus is weak. Line numbers into source files that moved are gone; files and members are named. Section 8 names the workflow that runs the suite. |
| 1.1.1 | 2026-12-22 | **PATCH -- REV_6 (CORPUS_REVISION_1).** The forward amendment queue is recorded in this document; `docs/ROADMAP.md`, section Pending amendments, points here. No queue entry changes. |
| 1.1.0 | 2026-12-22 | **MINOR -- REV_5A (CORPUS_REVISION_1).** §6.1 states what the shutdown transaction guarantees, and §6.2 is law that is built: a bounded fail-fast join, the device wait after the world, the step list by pointer. §1-§3 name `EngineSession` and `EngineComposer`, one managed bus and the entity-table mutex; §7 states the symmetric fault routing without the closed asymmetry; §8 and §9 follow the code (CI workflows, analyzer census, tests, teardown, entity versions). |
| 1.0.1 | 2026-07-18 | EQ_A1_FAULT_SYMMETRY (Cascade A): §7 records the ratified D2 core-origin policy (catch → record with full context on the existing logging surface → rethrow, fail-fast preserved; `EVT-2026-07-18-EQ_A1_FAULT_SYMMETRY`) and adds the "Realized" note — the symmetric-isolation law is now implemented at all three managed fault-crossing points (M1 + M4). **PATCH** on the LOCKED 1.0.0 baseline (the 0.1.4 content was ratified LOCKED → 1.0.0 on 2026-07-17 per `EVT-2026-07-17-DRAFTS_RATIFICATION`, a lifecycle bump carrying no separate content row). |
| 0.1.4 | 2026-07-17 | DRAFTS_RATIFICATION Phase B (C3): R4-8 re-homing (snapshot rule → THREADING §7), R4-9 analyzer-truth correction, §9.1/§9.3 re-marked RESOLVED, §6.1 citation reform, historical/ KFNS prefixes. **PATCH.** |
| 0.1.3 | 2026-07-15 | R4 mechanics corpus rework (`0145f1b`): see-also link `FEEDBACK_LOOPS` → `../mechanics/` (Category J reclassification). Citation-only; no normative change. **PATCH.** (Row backfilled at DRAFTS_RATIFICATION per R4-12.) |
| 0.1.2 | 2026-07-15 | R2 platform corpus rework (`6888246`): see-also link `ISOLATION` → `./historical/` (MOD_OS merge retired it). Citation-only. **PATCH.** (Backfilled per R4-12.) |
| 0.1.1 | 2026-07-15 | R1 kernel-core corpus rework (`fe27fbe`): see-also link `KERNEL_FULL_NATIVE_SCHEDULER` → `./historical/` (retired to SUPERSEDED). Citation-only. **PATCH.** (Backfilled per R4-12.) |
| 0.1.0-draft | 2026-07-15 | Initial authored proposal (the A1 contract): thread census, owner-thread table, resource × operation matrix, happens-before catalog (12 edges), lock-order law, shutdown quiesce law, fault-crossing symmetry rule, verification obligations, LOCKED-conflict inventory. Produced by the Architecture Decomposition & Contracts session; **unratified** — see the preamble for the ratification path. |