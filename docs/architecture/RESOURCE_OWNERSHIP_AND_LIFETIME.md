---
register_id: DOC-A-RESOURCE_OWNERSHIP_AND_LIFETIME
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 2.0.8
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-Q3
title: Resource Ownership & Lifetime — ownership tree, per-resource lifetime table, dispose law (the A2 contract)
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24 -- PATCH 2.0.7 -> 2.0.8. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: 'Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-DRAFTS_RATIFICATION (item [6]). The A2 ownership/lifetime/dispose contract — the ownership tree, per-resource lifetime table, lease law, shutdown law S1–S8, deferred-reclamation split; §7.1-1 already resolved in-corpus (MOD_OS §9.1 adopted the logical/physical split); the G1–G6 shutdown-gap family is the seeded engineering work order.'
---

# Resource Ownership and Lifetime (A2)

This document says who releases every resource that outlives one function call, when, and what happens if the release is wrong. It states the law and the code as it stands. A target that is not built is called a target (§7). Code is cited by file and member.

Related contracts that legislate part of the same ground, and that this one composes:

- **К-L8** (KERNEL_ARCHITECTURE.md Part 0): native owns component storage, managed holds an opaque `IntPtr`.
- **К-L18** and **К-L20** (same place): mod-lifecycle quiescence and the shutdown transaction.
- [FIELDS](./FIELDS.md) §3-§7, §9: field buffers, spans, identity and handles.
- [EVENT_BUS](./EVENT_BUS.md) §10: subscription lifecycle; a missing `Unsubscribe` is a leak.
- [MOD_OS_ARCHITECTURE](./MOD_OS_ARCHITECTURE.md) §5.2 (the shared load context), §9.1 (commit and reclaim), §9.4 (the unload chain).
- [VULKAN_SUBSTRATE](./VULKAN_SUBSTRATE.md) §5.3-§5.4: frame synchronisation and `waitIdle`.

### Definitions

These terms are used normatively throughout:

- **Owner** — the unique holder responsible for calling a resource's release primitive. Ownership is exclusive; it can be *transferred* (documented, single handoff) but never shared.
- **Borrowed reference** — any non-owning handle. A borrower may use but never release, and must be prepared for the owner to declare the resource dead (via the idempotent dispose state, never via dangling memory).
- **Lease** — a time-bounded borrow that *pins* some capability of the parent while held (a `SpanLease<T>` pins world mutation; a `WriteBatch<T>` pins destroy-flush). Leases have a mandatory release horizon (§3.2: the phase boundary).
- **Quiesce point** — a proven global state in the shutdown sequence after which a class of activity can no longer occur (Q1: no simulation mutator runs; Q2: no native→managed callback can fire). Steps after a quiesce point may rely on it unconditionally.
- **Logically released / physically reclaimed** — the two halves of an asynchronous release (§5). Logical release cuts all ownership edges and is what commits bind to; physical reclamation returns the memory/handles and is best-effort, budgeted, observable.
- **Hard fault** — deliberate fail-fast with diagnostics (§6.2). The alternative being prevented is undefined behavior, which is never an accepted outcome of any lifetime race.
- **Idempotent dispose** — law 4 of §1: second and later Dispose calls are no-ops; use-after-dispose throws; finalizers never substitute for the deterministic path.

## §1 The ownership tree

There is one composition root, `Program.Main` (`src/DualFrontier.Launcher/Program.cs`). Every resource has an owner under it or is declared process-lifetime (R23). Anything else is leaked.

```mermaid
flowchart TD
    MAIN["Program.Main"]
    MAIN --> RT["Runtime: window + Vulkan tree"]
    MAIN --> TEX["atlas SpriteTexture"]
    MAIN --> PB["PresentationBridge"]
    MAIN --> REN["LauncherRenderer: sync objects, command buffer"]
    MAIN -.->|"DevBridge builds only"| DB["DevBridgeHost: socket, threads, GCHandle"]
    MAIN --> ES["EngineSession"]
    ES --> LOOP["GameLoop: sim thread, scheduler, TickScheduler"]
    ES --> PIPE["ModIntegrationPipeline: ALCs, registry, contracts, subscriptions"]
    ES --> SVC["GameServices: DomainEventBus"]
    ES --> BR["ManagedBusBridge: GCHandles"]
    ES --> WORLD["NativeWorld"]
    WORLD --> CH["spans, batches, fields, component types, strings, maps, compute pipelines"]
    PROC["native process singletons (process lifetime)"]
```

`EngineSession` (`src/DualFrontier.Application/Loop/`) is built by `EngineComposer.CreateSession` and names engine types only. The renderer borrows the runtime, the bridge and the atlas; the loop borrows the bus bridge.

Four laws define the tree:

1. **Parent owns child.** Exactly one owner per resource. The owner is whoever must call the release primitive; every other holder has a borrowed reference. This is the К-L8 pattern generalized: native owns the storage, the managed side holds a handle it did not create and must not free twice.
2. **Child never outlives parent.** A child handle surviving its parent is a *law violation*, not a tolerated state: a `FieldHandle<T>` cached past a mod reload (FIELDS §4), a subscription outliving its subscriber (EVENT_BUS §10), a span outliving its world (§6). `FieldRegistry`, `FieldHandle<T>` and `ComponentTypeRegistry` hold the raw world handle. It is a borrow that must not outlive the world, and nothing checks it.
3. **Dispose closes the tree in reverse creation order.** Children first, then the parent, within each subtree and for the session as a whole (§4). `Runtime.Dispose` is the model: it walks `Runtime.Create` backwards. `ModIntegrationPipeline.UnloadAll` unloads a mod before what it depends on, otherwise the last loaded first.
4. **Dispose is an idempotent state machine.** `Created -> Live -> Disposed`. A second Dispose is a no-op; a member of a disposed resource that can touch freed memory throws `ObjectDisposedException`; there is no resurrection.

`NativeWorld`, the `SpanLease<T>` accessors, `WriteBatch<T>` recording and flushing, and the `Initialize` and `RenderFrame` members of `LauncherRenderer` meet the use-after-dispose half of law 4. These do not:

| Type | What is not checked |
|---|---|
| `FieldRegistry`, `FieldHandle<T>`, `ComponentTypeRegistry` | no disposed state; they use the raw world handle |
| `FieldSpanLease<T>` | `Span` does not check that the lease was released |
| `NativeMap<,>`, `NativeSet<>`, `NativeComposite<>` | raw pointers into world-owned objects |
| `SpanLease<T>`, `WriteBatch<T>` | each checks its own state, not the world's (§6.1) |
| `EngineSession` | no member throws after `Dispose`; `Controller` still reaches the pipeline, whose `Apply` uses the component registry of a destroyed world |
| `Runtime` | the two compute factory members throw; the record and recreate members do not check |

## §2 Per-resource lifetime table

"S" numbers are the shutdown steps of §4.1. "Unload N" is a step of the mod unload chain (MOD_OS §9.4). "Second" is what a second release does. Row numbers are identifiers, not an order.

### §2.1 Session and simulation

| # | Resource | Owner and creation | Touched by | Released | Failed construction; second | Pinned by |
|---|---|---|---|---|---|---|
| R15 | `EngineSession`, one scene; one at a time in a process | `Program.Main`; `EngineComposer.CreateSession` | main thread; workers call `ReportDegraded`; any thread reads through `EngineProbe` | `Close`, which `Dispose` calls: S1-S5, S7 | §4.2; a second call gives the answer of the first, or throws its exception again when a step threw; the flag is set first | `EngineSessionTransactionTests`; `ScenesInARowTests`; `EngineComposerIntegrationTests` (refusals, not disposal) |
| R16 | `SimulationLoop` thread, its `CancellationTokenSource` and the queue of posted work | `GameLoop`; `Start` | main thread | thread joined at S2, the queue closed at S1; the source is never disposed, `GameLoop.Dispose` has no caller | never started counts as joined; `TryStop` repeats | `Dispose_OnFenceTimeout_AbortsWithoutTeardown` (fence overridden); `GameLoopCancelTests`; `SimulationWorkTests`; `WorkThatWaitsAtTheShutdown_IsRefusedBeforeTheFencePasses` |
| R6 | `DependencyGraph` phases, `ParallelSystemScheduler` | `GameLoop`; composer, rebuilt by `Apply` and unload 4 | sim thread; main thread only while no tick runs | garbage collection; the core system set is empty | nothing held; nothing to release | `UnloadMod_RebuildsSchedulerWithoutModSystems_Step4_5` |
| R8 | deferred domain events | `GameServices` (`DomainEventBus`) | systems publish; the scheduler flushes after each phase | delivered by the flush, dropped with the load of the mod that published them (unload 6), or dropped at S3 | those of a refused batch are dropped with it; a second drop returns 0 | `DropDeferredTests`, `HandlersOfALoadTests`, `ReplaceTransactionTests` |
| R9 | `PresentationBridge` queue | `Program.Main` | the sim thread and its workers enqueue, the main thread too when a mod unloads; `RenderFrame` drains | never: leftovers die with the process. A start that makes its session anew empties it first (§4.2) | none; none | `StartWithChosenModsTests.ARefusalBehindTheStartOfItsSystems_GivesANewSession_WithAnEmptyQueue` |

`DomainEventBus` routes a faulting handler the same way in sync and deferred delivery: a mod-origin fault is contained, a core-origin fault is rethrown.

### §2.2 The native world

The world is not thread-safe, except for the string pool and the tables of maps, sets and composites (CONCURRENCY_AND_MEMORY_MODEL §3.1), and no entry point declares thread affinity (LEDGER F-61, F-43).

| # | Resource | Owner and creation | Touched by | Released | Failed construction; second | Pinned by |
|---|---|---|---|---|---|---|
| R1 | `NativeWorld` | `EngineSession`; `Bootstrap.Run` in the composer | sim thread and workers; main thread for load | S7 `DisposeChecked` | §4.2; no-op. The finalizer destroys unchecked and reports nothing | `CheckedDestroyTests`; `NativeWorldTests.Disposed_world_throws_on_use` |
| R2 | `SpanLease<T>`, `WriteBatch<T>` | the acquiring scope; `AcquireSpan`, `BeginBatch` | the acquiring system | `using`, before the phase ends (§3.2) | `AcquireSpan` releases the span if the versions view fails; no-op. A batch flushes on Dispose and finalization; a lease has no finalizer | `SpanLeaseTests.Span_throws_after_dispose`; `WriteBatchTests.Dispose_AutoFlushesIfNotExplicitlyHandled` |
| R3 | field storage, `FieldHandle<T>`, `FieldSpanLease<T>` | the world (`NativeWorld.Fields`); `FieldRegistry.Register` | as the world | with the world. No unload step unregisters a field | a refused registration stores nothing; a second `Unregister` is a no-op | `FieldRegistryTests.Unregister_RemovesField`; `FieldHandleTests.WriteCell_DuringActiveSpan_Throws` |
| R4 | component type rows | the world's `ComponentTypeRegistry`; `RegisterModComponents`, and implicit kernel registration | `Apply`, spans | with the world. A row survives mod unload | a failed `Apply` withdraws the rows it created, unless the systems of the batch have begun to initialize; none | `FailedApply_WithdrawsComponentIdentitiesTheBatchCreated`, `ApplyTransactionTests.ComponentRowsAreWithdrawn_UnlessCodeOfTheBatchHasHadTheWorld` |
| R20 | string pool, keyed maps, composites, sets | the world; its factory members and `ISystemContext` | as the world | with the world. `BeginModScope` and `ClearModScope` have no caller in `src/` | none; none | contents only, no lifetime test |
| R21 | entity slots, pending-destroy queue | the world | as the world | with the world. `FlushDestroyedEntities` has no production caller | none; none | `Destroyed_entity_components_persist_until_flush` |
| R22 | world-attached compute pipelines | the world; `RegisterComputePipeline` | as the world | `World::~World` at S7. No production caller attaches Vulkan | released with the world only | none |

`IModApi.Fields` is not wired in production: `ModIntegrationPipeline.Apply` builds `RestrictedModApi` without a `FieldRegistry`, so it is null, and no production path reaches `Register` or `Unregister`.

### §2.3 Mods and buses

| # | Resource | Owner and creation | Touched by | Released | Failed construction; second | Pinned by |
|---|---|---|---|---|---|---|
| R12 | load contexts: collectible per regular mod, one shared | `ModLoader` under the pipeline | main thread | unload 6 and 7: at S4, in a commit that takes the mod out, and for the version that an exchange replaced, behind its commit; the shared context at the end of S4, with the session (MOD_OS §5.2) | a failed `Apply` unloads the batch; an unknown id is a no-op | `M73Step7Tests`, `M73Phase2DebtTests`, `ApplyTransactionTests.ARejectedOnDiskMod_ReleasesItsLoadContextAndItsTokens`, `WeatherWaveGateTests.Unload_AfterTicking_ReleasesTheModAlc_TickPathHoldsNoTypeKey`, `ReplaceTransactionTests` (fifty exchanges, fifty refusals); at the end of a session `ScenesInARowTests` and `CrossAlcTypeIdentityTests.TheSharedContext_LivesAsLongAsTheSession_AndIsGoneAfterIt` |
| R17 | mod system instances, component claims | the `ModSubScheduler` of the load, kept by `ModRegistry`; `RegisterSystem`, `RegisterComponent` | the scheduler | the unit is closed at unload 3: claims gone, systems in no further graph; `OnDispose` runs at unload 3.5, in a context of the load | a rejected batch disposes them like an unload; no-op, a system is disposed once | `SdkSystem_Unload_FiresOnDispose_ThroughSubSchedulerTeardown`, `ModRegistryUnitsTests` |
| R7 | domain-bus subscriptions made through `IModApi` or `ISystemContext` | the `RestrictedModApi` of the load; `Subscribe` | publisher and flush threads | unload 1 | a rejected batch drops them, by load; no-op | `UnloadMod_DropsBusSubscriptions_Step1` |
| R26 | domain-bus subscriptions a `SystemBase` makes itself through `SystemBase.Services`: `NeedsSystem`, `MovementSystem`, `JobSystem`, `InventorySystem` | `DomainEventBus`, by the mod and the load of the captured context | publisher and flush threads | unload 1, `DropHandlersOf`, and again behind unload 6 | a refused batch drops them, by load; no-op | `ScenarioUnloadTests`, `HandlersOfAModTests`, `HandlersOfALoadTests` |
| R27 | `DevBridgeHost`: the socket and its file, the accept, read and reply threads, the `GCHandle` of the managed table; `LogTee` over `Console` (bridge builds, with the flag) | `Program.Main`; `LauncherDevBridge.Open` after the renderer, before `GameLoop.Start` | its own threads; the sim thread and the main thread run its requests; it borrows the world inside posted work only, and a scene from `Attach`, before its loop starts, to `Detach` | `Close`, after the last frame and before S1; it lets go of the scene too. The handle goes with the last call that runs | a refused socket throws before a thread exists; no-op | `HostTests`, `BridgeSocketTests`, `ModUnloadTests` |
| R7 | native-subscription `GCHandle`s | `ManagedBusBridge`; `Subscribe*` | no production subscriber | S5 `Shutdown` | a refused subscription is not tracked; `Shutdown` repeats | none for the handles |
| R13 | Path β `ManagedStore<T>` | `RestrictedModApi`; `RegisterManagedComponent` | that mod's systems | unload 3 | a rejected batch drops them; no-op | `ApplyTransactionTests` |
| R14 | mod contracts, each of one load | `ModContractStore`; `PublishContract` | mods | unload 2; hidden while the mod is to leave, but for the loads that leave with it | revoked by a failed `Apply`, which shows the hidden ones again; no-op | `UnloadMod_RevokesContracts_Step2`, `ContractStoreLoadsTests` |
| R18 | capability-ledger owner rows, each of one load | the pipeline; at load | `Apply`, capability checks | unload 2.5; hidden while the mod is to leave; shared owners never | removed by rollback, which shows the hidden ones again; no-op | `WeatherWaveGateTests.OwnershipLifecycle_SharedPersistsAcrossRegularUnload`, `.ValidationFailureRollback_LeavesNoPhantomRegularOwnership` |
| R19 | the API of a load, its queued world seeders | the `ModSubScheduler` of the load | `Apply`, `ISystemContext` | API at unload 3; seeders run once inside `Apply` | a rejected batch drops both; no-op | `ApplyTransactionTests`, `PendingSeederRollbackTests` |

### §2.4 GPU, window and process

| # | Resource | Owner and creation | Touched by | Released | Failed construction; second | Pinned by |
|---|---|---|---|---|---|---|
| R10 | Vulkan instance, device, swapchain, pipelines, memory; what the views are drawn with, from the first view on | `Program.Main`; `Runtime.Create` | main thread | S6, `Runtime.Dispose` | `Create` disposes what it built; no-op | `RuntimeCompositionTests.Dispose_idempotent_safe_to_call_twice` (needs a display), `PrepareBeforeReclaimTests`, `DeviceLostTests`; `StartRefusalTests.ARefusedRuntime_IsReleasedAfterTheCallerHasHeardWhy` (needs a display) |
| R10 | renderer semaphores, fence, command buffer | `LauncherRenderer`; `Initialize` | main thread | S6, `Shutdown` | a partial `Initialize` releases nothing; no-op | none |
| R24 | window: Win32 class and `GCHandle`, or XCB connection | `Runtime`; `PlatformWindow.Create` | main thread | S8, last in `Runtime.Dispose` | the constructor rolls back; guarded by zeroed handles | `RuntimeCompositionTests` (needs a display) |
| R25 | atlas texture | `Program.Main` | main thread | after S6 begins, before `Runtime.Dispose` | the image has no owner if the sampler constructor throws; no-op | none |
| R28 | `PlanetBackdrop`: the picture of the planet, its pass, two pipelines, a descriptor set | the caller of `Runtime.CreatePlanetBackdrop`; no production caller yet | main thread | `Dispose` with the device idle, before `Runtime.Dispose`; its memory goes with the runtime | the constructor releases what it made; no-op | `PlanetBackdropTests` (needs a display) |
| R11 | pipeline slots; the list of compute dispatches (`PhaseComputeInterop`) | native process singleton | the composer only: `PipelineSlotInterop.Init` has no production caller | never; both are reset at each composition, because a slot left in flight would fail the fence of the next session | none; a reset repeats | `PipelineSlotInteropTests.IsQuiescent_K_L18_Precondition`, `ScenesInARowTests.ASceneThatLeftASlotInFlight_DoesNotSpoilTheNext`, `ScenesInARowTests.ASceneThatLeftAComputeDispatch_DoesNotGiveItToTheNext` |
| R5 | native system graph, wake subscriptions, managed callback | process singletons; the composer registers into the first two | the composer | S5; the graph and the wake registry are cleared again at the next composition | left for the next composition; clearing repeats | `Dispose_RunsTeardownStepsInReverseAcquisitionOrder` (step order only) |
| R29 | `SettingsStore`: the settings file of the player | whoever makes it, with a folder or with none; no production caller yet | one thread | nothing to release: no handle is kept between two calls | a file that cannot be read gives the defaults and a warning; none | `SettingsStoreTests` |
| R23 | other native singletons: scheduling policies, shared memory, trace, intrinsics, state-change filter, event-type registry, pipeline slots | the process | - | never, neither by managed shutdown nor by a mod unload | none; none | none |

The native system graph holds nothing in production, because the core system set is empty and `Apply` does not mirror into it (LEDGER F-70). Nothing registers the managed callback in production.

## §3 Lease and pinning law

### §3.1 What pins

- A **component span** raises `active_spans_`; a live **write batch** raises `active_batches_`. While either is nonzero, `World` refuses add, remove, destroy and destroy-flush (`world.cpp`). A span also counts on its own component store, and the flush of a write batch asks only that store: the systems of one phase run in parallel, so a span of another component does not refuse it.
- A **versions view**, which every `SpanLease<T>` holds, also refuses destroy, destroy-flush and growth of the entity table.
- A **field span** raises a per-field counter; `write_cell`, conductivity, storage flag and buffer swap are refused (`tile_field.cpp`). Compute dispatch is not gated by it (FIELDS §10).

The C ABI catches the refusal. Most managed mutators return nothing, so the rejection is silent. `WriteBatch<T>` throws from `Flush` and from `Dispose`, and a refused batch has applied nothing. `CreateEntity` throws when growth is refused, and `ISystemContext.DestroyEntity` throws while a span is live (a live batch is not detected there).

### §3.2 Leases release before the phase ends

A caller disposes a lease before issuing mutations. **A lease that crosses a phase boundary is a defect**: it holds the world's write path shut into a phase that expects to mutate.

Nothing enforces the horizon. At a boundary `ParallelSystemScheduler.ExecutePhase` flushes deferred events only; a batch applies on its own `Flush` or `Dispose`.

### §3.3 What a leak does

The pin is enforced natively; the release rests on the `using` idiom and review. A leaked `SpanLease<T>` has no finalizer, so its counter stays up: component writes and destroys are refused for the life of the world, and S7 refuses to destroy it and fails fast. `NativeWorld.ActiveSpanCount` shows the span count and nothing names the holder. A release without an acquire is clamped to zero, so pairing bugs are masked.

The gameplay "Lease model" of EVENT_BUS §9 (mana reserve-then-consume) is a different layer. This section governs storage leases only; [RESOURCE_MODELS](../mechanics/RESOURCE_MODELS.md) owns the gameplay rules.

## §4 Shutdown law

Shutdown is the ownership tree closing, with two quiesce points. К-L20 makes it a transaction, **quiesce -> fence -> teardown**: no native teardown step runs while simulation work can still run. К-L20 generalizes К-L18, the same principle for one mod, to the process.

### §4.1 The eight steps

The labels are names. The run order is **S1, S2, S3, S4, S5, S7, S6, S8**. `EngineSession.Close`, which `Dispose` calls, runs S1 to S5 and S7 on the calling thread; that is the К-L20 transaction, and it ends with the world destroyed. It runs once for each session. S6 and S8 belong to the Launcher.

A build with the development bridge closes it before S1, so no tool can post work to a loop that is stopping.

- **S1 -- Stop intake.** `GameLoop.TryStop` closes the queue of posted work, answers what waits as refused, and cancels the loop. The loop reads the token before every tick, also inside a step, so at most the tick or the work item in progress still runs; S2 waits for it. The main loop has ended, so the main thread admits nothing more.
- **S2 -- The fence: bounded and checked.** Join the sim thread, then poll until the pipeline slots are quiescent (vacuously true while no pipeline is initialised). The deadline, `EngineSession.DefaultFenceDeadline` (5 s), covers both waits: the second gets what the first left, and the pipeline is asked at least once. A missed wait **aborts**: `Environment.FailFast` ends the process with the report as its message and no teardown. **Q1: the simulation is stopped.**
- **S3 -- Drop deferred events.** `GameServices.DropDeferred`; no handler runs after Q1. К-L20 lists deferred work under quiesce; the code clears it here, behind the fence. The count goes to the closing line (S7). Pending native events are cleared at S5 without a count; the presentation queue is left alone.
- **S4 -- Unload mods.** First the native flag "the simulation is paused" is set, which is true behind the fence: the native part of an unload refuses without it, and other code of the process can have left it in any state. The window can close between two steps of a commit of the mod menu, so that one is given up first (`ModMenuController.Abandon`): before its commit what it had begun to load leaves, behind it what it has replaced or taken out is still released, without the wait for the memory. Then `Pause`: it clears the pipeline's running flag, which the mod menu sets again on every commit or cancel and which would make `UnloadAll` refuse. `UnloadAll` then takes each active regular mod, a dependent before what it depends on, through: unsubscribe what `RestrictedModApi` recorded and every other handler of the mod (1), revoke contracts (2), drop the capability owner (2.5), remove systems and Path β stores (3), native mod state and `OnDispose` (3.5), Vulkan mod resources, a placeholder (3.6), graph rebuild and scheduler swap (4), `IMod.Unload` and context unload (6), removal from the active set, then the reclamation pump (7). The pump blocks the caller for about 10 s per mod at most. Behind the last regular mod `ModIntegrationPipeline.ReleaseShared` gives the shared load context back; a throw there is a warning. Then `ModIntegrationPipeline.NameThoseStillInMemory` looks once more at every mod that left during the session or was refused behind its load: a commit that was given up, a refusal and a mod that another one held by right have not waited, and a static field of a shared mod can have held one until now. All together get a moment, about 0.1 s and the time of the collections. One that is still in memory has a warning and stands in `SessionEnd.ModsThatKeptTheirMemory`; the warning of the pump about one that is gone by then is dropped. Each warning is written to standard error. The world is alive during `OnDispose`.
- **S5 -- Clear the native scheduler and bus.** `SystemGraphInterop.Clear`, `WakeRegistryInterop.Clear`, `SchedulerAdapter.ClearCallback`, then `ManagedBusBridge.Shutdown`: `df_bus_clear` takes the tier locks fast, normal, background, and every tracked `GCHandle` is freed. **Q2: no native path calls back into managed code.**
- **S7 -- Destroy the native world.** `NativeWorld.DisposeChecked`, once, on the thread that observed quiescence (§6.2). Then the closing line goes to standard error: deferred events dropped, mods unloaded, warnings. An aborted transaction does not write it.
- **S6 -- Release the GPU.** `LauncherRenderer.Shutdown`: `WaitIdleForTeardown`, render-finished semaphores, frame fence, image-available semaphore, command buffer. Then `Main` releases the atlas texture and calls `Runtime.Dispose`, which goes in reverse construction order. A failed wait other than device loss is written to standard error and the release goes on.
- **S8 -- Window, then process.** The window is released last inside `Runtime.Dispose`. `Main` returns 0. The exit code does not reflect the closing line of S7.

**Why the world goes before the GPU.** `World::~World` releases the world's compute pipelines and dispatch resources through the Vulkan device it was attached to, so the device has to be alive. The device belongs to the host and outlives the session.

`Close` returns what the closing line says, with the warnings and the mods whose memory did not come back (`SessionEnd`).

A step that throws inside `Close` leaves the later steps unrun, and there is no retry: the flag is already set, and a second call throws the same exception again.

### §4.2 Paths other than the normal one

- **Composition.** `Runtime.Create` disposes what it built, in a `finally`. `EngineComposer.CreateSession` cleans up nothing before its `try`, so the world is left to the finalizer; a root-mod load that fails inside it disposes the whole session, in a `finally` too. So does a chosen mod that is refused after its code had the world, or at which another mod broke, and one whose folder held another mod by the time it was loaded: the presentation queue is emptied then, and another session is made without the mod (MOD_OS_ARCHITECTURE §9.7). What such a session did not give back stands in the `StartReport` of the next one. When its `Close` throws behind an exception of the start, that one reaches the caller and the other goes to the log. So the caller can say why in the filter of its catch before the release begins. For an exception that nobody catches nothing is promised: the runtime writes the exception first, and may then run the `finally` blocks on the way, so parts may be released, or a release may hang.
- **A failed `Apply`.** At every stage the graph from before is put back and the batch is taken out by the steps of the unload chain, in reverse load order (MOD_OS_ARCHITECTURE §8.3). Nothing of a mod that was to leave has been released by then, so it runs on. Component rows are withdrawn unless the systems of the batch have begun to initialize: from then on its code can have written the world. The mods join the active set only after the seeders.
- **Device loss.** Inside `RenderFrame`, `DeviceLossBoundary.RunGuarded` fails fast, so no release step runs. `LauncherRenderer.Shutdown` and `Runtime.Dispose` sit outside that boundary: a loss reported by their `WaitIdleForTeardown` propagates, and they release nothing.
- **An exception out of the main loop.** `Program.RunThenRelease` writes it to standard error with its stack, runs `EngineSession.Dispose` and `LauncherRenderer.Shutdown` in that order, and rethrows it. It is written first because S2 can end the process. The atlas and the runtime are left to the process. Before the main loop `Program.TryStart` catches `CannotStartException` only: it writes one line before any release, and then the session, the atlas and the runtime go in this order, and `Main` returns 1. Any other exception there ends the process, and no order is promised for it.

### §4.3 What is never released

The loop's `CancellationTokenSource`; the presentation queue; the resolver `DistributionAssemblyProbe.Install` adds to the default load context; the native singletons of R11 and R23. The singletons are process-lifetime.

### §4.4 The transaction in code

The law is §4.1. `EngineSession.Close` implements it; `Dispose` calls that, and `Program.Main` calls it before `renderer.Shutdown` (`Program.RunThenRelease`, pinned by `MainLoopExitTests`). `EngineSessionTransactionTests` asserts the recorded `ShutdownStep` sequence, the abort on a missed fence and on a busy world, and idempotence. It reads the step record, so a removed clear call whose `Step` stays would still pass. `SessionFaultAndShutdownLogTests` pins the shared deadline and the log.

## §5 Deferred reclamation

Some releases cannot complete synchronously. The law separates two states: a resource is **logically released** when its owner has cut every edge to it (removed from registries, unsubscribed, unload initiated), and **physically reclaimed** when the memory and handles actually return. Commit decisions bind to the first state only; the second is best-effort, budgeted, and observable.

| Resource | Logically released when | Physically reclaimed when | Reported |
|---|---|---|---|
| regular-mod load context | unload 1-6 done and the mod is out of the active set, whatever the assembly did | the `WeakReference` dies under the GC pump, 100 x 100 ms | a `ModUnloadTimeout` warning; nothing for a mod that one which stays still needs (MOD_OS_ARCHITECTURE §9.4, step 7); a per-mod record is a target |
| the mod's native bus subscriptions | unload 3.5 is accepted | in the same call; a К-L18 refusal leaves residue | warnings on refusal |
| GPU mod resources | unload 3.6, a placeholder today | target: after the fences complete (VULKAN_SUBSTRATE) | - |

1. **A commit never waits on physical reclamation.** The commit is the removal and the scheduler swap; the pump runs after it, inside its budget. Shutdown may block on the pump, bounded per mod.
2. **Both states are surfaced.** Target: a queryable record per mod.
3. **Deferred never means forgotten.** Target: every pending reclamation keeps an owner record, and S8 writes the pending set to the exit log.

## §6 Destruction during active leases

### §6.1 What each destroy path does

| Path | Check |
|---|---|
| `NativeWorld.DisposeChecked` (`df_world_destroy_checked`), used by S7 | refuses with `WORLD_BUSY` while `active_spans_` or `active_batches_` is nonzero, and reports both |
| `NativeWorld.Dispose` and the finalizer (`df_world_destroy`) | none: the world is deleted |

After an unchecked destroy, a live `SpanLease<T>` points into freed storage, and a `WriteBatch<T>` disposed or finalized later flushes its commands into a freed world. Field spans are not counted by either path.

### §6.2 The rule: refuse, then fail fast

1. The world is destroyed only after Q1.
2. The destroy refuses while a span or batch is live. It does not wait.
3. A refusal after a passed fence means a borrow survived proven quiescence. `EngineSession` aborts: fail fast, never a retry, never a forced destroy. Losing one mod is survivable; a dangling world is not.
4. The finalizer is not a teardown path. It exists as a backstop against a leak.

The same rule is owed to field teardown, and is not built: `World::unregister_field` erases with no span check (§7).

## §7 Not built

Targets, all owned by LEDGER F-98. None of them is in the code.

- The released/reclaimed record of §5, and an exit code that reflects drops and warnings.
- A DEBUG assert of zero spans at each phase boundary; a lease registry naming holder, system and tick; a rejected-mutation counter; an assert on release without acquire.
- A check that no scheduler still references a world being destroyed; field-span counters in the checked destroy; a lease dump on abort.
- A span check in field unregistration; a finalizer that reports a leaked world.
- A thread dump on a missed fence; an assert that the native singletons are clean when the next session is built.
- A `WeakReference` leak test for the session object. Its load contexts have one (`ScenesInARowTests`).

One conflict stays open: ECS and FIELDS do not state what happens to a world destroyed under a lease; §6 is the statement. One question is open for persistence: whether an exit save forces a deferred flush before Q1 ([PERSISTENCE_SNAPSHOT_CONTRACT](./PERSISTENCE_SNAPSHOT_CONTRACT.md)).

## §8 Boundaries with sibling contracts

- [CONCURRENCY_AND_MEMORY_MODEL](./CONCURRENCY_AND_MEMORY_MODEL.md) owns threads and happens-before; this document owns what Q1 and Q2 let be freed.
- [EXECUTION_AUTHORITY_MATRIX](./EXECUTION_AUTHORITY_MATRIX.md) owns who decides; this document owns who frees.
- [ENGINE_LIFECYCLE_AND_TRANSACTIONS](./ENGINE_LIFECYCLE_AND_TRANSACTIONS.md) defines commit; §5 says what may still be pending after it.
- [TIME_AND_CONSISTENCY_MODEL](./TIME_AND_CONSISTENCY_MODEL.md) owns when effects become visible; §3.2 shares its phase boundary.
- [IDENTITY_AND_ABI_CONTRACT](./IDENTITY_AND_ABI_CONTRACT.md) owns identity and the ABI, including the checked-destroy exports.

## Change history

| Version | Date | Change |
|---|---|---|
| 2.0.8 | 2026-12-24 | **PATCH -- UI_2B1.** §2.3, R27: the bridge borrows one scene after the other. §2.4: row R28, the planet; row R29, the settings file. R9, R11, R12, R15, S4, §4.1 to §4.4 and §7: one session after another in a process; `Close` and what it reports; the shared load context goes with its session. |
| 2.0.7 | 2026-12-24 | **PATCH -- UI_2A.** §2.3, R14, R17 and R19: what a mod registered is held for each load, in one unit. R7, R8, R12, R14, R17, R18, R26, S4 and §4.2: an old version is released behind the commit of its exchange, by load, and its queued events with it. R14: which loads a hidden contract still answers. §5: which mod's memory nobody waits for. |
| 2.0.6 | 2026-12-23 | **PATCH -- UI_1.** §4.1, S4: a half-done commit of the mod menu is given up before the unload. R10 names what the views are drawn with. Law 2, law 3, R26 and S4: the unload of a mod takes all its handlers off the bus. |
| 2.0.5 | 2026-12-23 | **PATCH -- GRAPH_B.** §2.2: what of the world may be used from any thread. |
| 2.0.4 | 2026-12-23 | **PATCH -- DIST_1.** §2, §4.1 and §4.2: `Main` releases by name and not by `using`; a refused start has an order. |
| 2.0.3 | 2026-12-23 | **PATCH -- LOST_BATCH.** §3.1: a write batch is refused only by a span of its own component, and the refusal throws. |
| 2.0.2 | 2026-12-23 | **PATCH -- DEVBRIDGE_1.** Rows R15 and R16 and S1 name the queue of posted work; the order does not change. Row R27 and section 4.1: the host of the development bridge. |
| 2.0.1 | 2026-12-22 | **PATCH -- LEDGER_1.** S6 and the device-loss note name the wait of teardown and what a failed one does. §2.3 and §4.2 follow the transaction of `Apply`: a refused batch leaves nothing registered. §1, §2.1, §4 and §7 follow the shutdown as built: reverse load order, a cancel before every tick, one deadline for the fence, the warnings and the closing line on standard error, and the ruled order for an exception out of the main loop. §2.2 and §4.2: the component rows of a refused batch stay once its systems have begun to initialize. |
| 2.0.0 | 2026-12-22 | REV_5A (CORPUS_REVISION_1), MAJOR: rewritten from the engine that ships. The tree and table are re-measured, resources the table lacked are added, the shutdown order is S7 before S6, and unbuilt work is listed in §7. The forward queue that folded rows into ECS, FIELDS, MOD_OS and VULKAN is dropped; this document stands alone. Closes LEDGER F-72. |
