---
register_id: DOC-A-ENGINE_LIFECYCLE_AND_TRANSACTIONS
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.4.0
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-Q3
title: Engine Lifecycle & Transactions — prepare/validate/quiesce/commit/reclaim/recover vocabulary, transition inventory, fault taxonomy (the A3+A8 contract)
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24 -- MINOR 1.3.0 -> 1.4.0. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: 'Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-DRAFTS_RATIFICATION (item [6]). The A3+A8 transition/fault contract — seven-stage vocabulary, atomic-commit/best-effort-reclaim law, transition inventory, fault taxonomy; MOD_OS §9.1/§9.5 already carry its reconciliations (was N-8/N-9); the shutdown-transaction and Degraded-surface work orders are seeded in the ROADMAP engineering queue.'
---

# Engine Lifecycle and Transactions

**The A3 transition contract, plus the fault-and-recovery portion of A8.** One vocabulary for every state transition the engine performs, one law reconciling "atomic" with "best-effort", one fault taxonomy with named owners.

> **Status: RATIFIED-IN-FORCE as a forward contract (EVT-2026-07-17-DRAFTS_RATIFICATION).** The A3+A8 transition/fault contract, produced by the 2026-07-15 architecture decomposition session (report: [ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)). Authored against HEAD `6f39903`; code-truth re-verified at HEAD `48983c4`, 2026-07-17 (src/native unchanged). **Fold status:** the §1 commit/reclaim law was **already absorbed** into MOD_OS_ARCHITECTURE §9.1 during the corpus rework (which cites this contract by name); the §2.3 fault-timing and unload-chain reconciliations likewise landed in MOD_OS §9.5/§9.4 (was N-8/N-9). **Forward amendment queue** (folds NOT yet executed — recorded here; `docs/ROADMAP.md`, section Pending amendments, points here): §3 named state machines (`DesiredState`/`ReclamationState`) → MOD_OS §9.1; §2.5 swapchain transaction → VULKAN_SUBSTRATE; §2.6 shutdown transaction + §4 fault taxonomy / Degraded → MOD_OS §10-family (successor of the retired ISOLATION) or a standalone shutdown-law document. **Conflict carve-out:** of the §6 inventory, conflicts 1/2/6 are RESOLVED in the LOCKED successor; conflicts 3/4/5 remain open — until their named amendments land, the specific LOCKED texts (MOD_OS §9.4 best-effort semantics; §9.6 native quiesce) govern those points.

Scope: runtime state transitions of the engine process — mod apply/unload/fault, scheduler rebuild, swapchain recreation, world shutdown, save boundary. Register/governance lifecycle transitions (REGISTER.yaml states per FRAMEWORK.md §3.3) live on a different substrate (git) and are out of scope.

---

## 1. The transition vocabulary — seven stages

Every engine transition is described in terms of the same seven stages. A transition MAY omit stages, but must say which ones and why; it MUST NOT rename them or merge their outcome variables.

| # | Stage | Normative definition |
|---|---|---|
| 1 | **Prepare** | Build the *candidate* state off to the side. Live state is untouched; the candidate is invisible to every observer. Failure here is free: discard the candidate. |
| 2 | **Validate** | Prove the candidate: dependencies resolve, capacity exists, invariants hold. Produces an accept/reject verdict *before* anything live changes. |
| 3 | **Quiesce** | Reach an **acknowledged** boundary: simulation paused *and acknowledged*, pipeline slots quiescent (all slots `Empty` or `ReadableAsTail` — `PipelineSlotInterop.cs:35-51`, MOD_OS_ARCHITECTURE §9.6 (К-L18 quiescence)), no active spans or in-flight batches. A flag set is a *request*; quiescence is the *acknowledgment* (К-L18: "Mod load/unload operations require simulation paused state + pipeline slots quiescent"). Bounded by timeout; timeout aborts the transition before commit. |
| 4 | **Commit** | Single atomic publication of the *desired* state — one reference swap, one flag, one native call inside one critical section. Either the old desired state or the new one is observable; never a mixture. |
| 5 | **Reclaim** | Irreversible, best-effort cleanup of the *old* state (free memory, unload ALCs, destroy handles, drain queues). Reclaim failure NEVER blocks or reverts commit — the desired state is already published. |
| 6 | **Recover** | Response to reclaim failure: bounded retry of the failed reclaim step, or enter **Degraded** with a recorded reason. Never un-commits. |
| 7 | **Resume** | Release the quiescent boundary; simulation continues against the new desired state. |

### 1.1 The key law: atomic commit, best-effort reclaim

Two predecessor LOCKED sentences contradicted each other inside one document — **resolved: MOD_OS_ARCHITECTURE §9.1 (commit/reclaim split) now reconciles them, adopting this draft's §1 law by name**:

- predecessor MOD_OS §9 (quoted inside the resolved MOD_OS_ARCHITECTURE §9.1): "Transitions between states are atomic; failure mid-transition rolls back to the previous state."
- predecessor MOD_OS §9.5.1 (superseded; reconciled at §9.1): "There is no atomic-unload guarantee. `Unload` is conceptually irreversible".

Both sentences are *correct* — about **different stages**:

> **LAW.** "Atomic" applies to the **commit** of the desired state. "Best-effort" applies to the **reclaim** of the old state. They are different stages with **different state variables**: `DesiredState` (changed only by commit, atomically, roll-back-able before commit and never after) and `ReclamationState` (advanced only by reclaim/recover, monotonically, never atomically). Any display of a transition's status — UI, log, diagnostic API — MUST show both variables, e.g. "Disabled (reclaiming…)" / "Disabled (leaked — restart advised)", never a single word that conflates them.

§9's sentence is the commit-stage law; §9.5.1's sentence is the reclaim-stage law. The ratifying amendment rewrites §9's opening to say "state *commits* are atomic; *reclamation* of the previous state is best-effort per §9.5.1" — after which both LOCKED sentences survive verbatim, one per stage. (This amendment landed in the corpus rework: MOD_OS_ARCHITECTURE §9.1 carries exactly this split, citing this draft.)

Corollaries:

1. Reclaim MUST NOT begin before commit succeeds. (A transition that destroys old state before publishing new state has no rollback — see §2.5 swapchain, today's counter-example.)
2. Quiesce failure aborts the transition *entirely* — no stage after quiesce may run "best-effort anyway" (today's counter-example: MOD_OS_ARCHITECTURE §9.4 (unload chain — steps 3.6 onward proceed best-effort after a step-3.5 quiescence rejection); see §6 conflict 5).
3. Genuine prepare/commit already exists in the codebase and is the model: MOD_OS_ARCHITECTURE §8.3 (graph-rebuild atomicity — the commit guarantee: "`DependencyGraph` construction and `Build()` run on a **local variable**, and the scheduler installs a graph only after every system in it has initialized") and `historical/MIGRATION_PLAN_KERNEL_TO_VANILLA.md` §(atomic commit set / revert-as-unit) (delete lands "in the same milestone's atomic commit set"; "relocation commits and delete commits revert as a unit"; "Buildable at any commit"). This contract generalizes what those two places already do.

### 1.2 Stage ordering and omission rules

- **Order is fixed:** prepare → validate → quiesce → commit → reclaim → recover → resume. No stage begins until its predecessor's outcome is known: commit does not start until quiesce is *acknowledged*; reclaim does not start until commit has returned.
- **Prepare and validate run outside the boundary.** They touch only candidate state, so they SHOULD execute *before* quiesce, keeping the paused window as short as possible. (Mod Apply already does this: the graph is built and proven on a local variable while only a menu flag is held.)
- **Omission must be declared.** A read-only transition (save, §2.7) uses quiesce → observe → resume and omits the rest. A destruction-only transition (unload, shutdown) has vacuous prepare/validate. But **no transition may omit commit**: even pure teardown publishes a desired state first (mod leaves the active set; session enters `ShuttingDown`) — that publication is what the reclamation axis hangs off.
- **Quiesce is held minimally:** across commit and only those reclaim steps that touch shared live state (e.g. the native T0-T7 primitive). Long-running reclamation (the 10 s ALC pump) may outlive the boundary — its outcome lands in the reclamation state variable, not in the commit.
- **Recover never re-enters commit.** Its only moves are: retry a reclaim step (bounded), or record `ReclaimFailed` and raise a §4 class-4 Degraded reason.

---

## 2. Transition inventory

| Transition | Stages present today | Missing stages | Today's contradictions |
|---|---|---|---|
| Mod Apply (menu), an exchange of a mod included | prepare, validate, quiesce (acknowledged by the loop), commit, reclaim (what the commit replaced or took out), resume | recover | none — the conformant example (§2.1); a mod at fault leaves before it, in a transition of its own (§2.3) |
| Mod unload / disable | quiesce (К-L18 at step 3.5), commit (fused into chain), reclaim | prepare/validate (n/a); recover; *separated* commit vs reclaim state variables | §9 vs §9.5.1 "atomic" vs "irreversible" (§1.1); chain continues after quiesce rejection (§6-5) |
| Mod fault handling | commit (quarantine), reclaim (at the next `Apply`) | recover | none in the game; the fault is not kept over a restart (§2.3) |
| Scheduler graph rebuild | prepare, validate, commit | a quiesce of its own (three unfused pause surfaces, §2.4) | none doc-side; enforcement is a flag check |
| Swapchain recreation | quiesce (`WaitIdle`), prepare, commit, reclaim, resume | recover | none (§2.5) |
| World shutdown | commit (the session's closed flag), quiesce (the fence), reclaim | prepare/validate (n/a); recover; a session state value | a throwing teardown step leaves the rest unrun (§2.6; ledger F-98) |
| Save snapshot | quiesce (К-L16 drain) | everything else | deferred to PERSISTENCE_SNAPSHOT_CONTRACT.md draft (§2.7) |
| Register/governance transitions | — | — | out of scope (git substrate) |

### 2.1 Mod Apply — the conformant transition

`ModIntegrationPipeline.Apply` (`src/DualFrontier.Application/Modding/ModIntegrationPipeline.cs`) already implements the vocabulary. Mapping its steps (MOD_OS_ARCHITECTURE §8.1 (the Apply pipeline); predecessor record at `historical/MOD_PIPELINE.md`):

| MOD_PIPELINE step | Stage |
|---|---|
| [1] `ModLoader` reads manifest, creates collectible ALC | prepare |
| [2] `ContractValidator.Validate` (version + write-write) | validate |
| [3] `IMod.Initialize(RestrictedModApi)` — registration into the unit of this load | prepare (see caveat) |
| [4] `DependencyGraph.Reset()+AddSystems()+Build()` on a **local** graph | prepare + final validate (`Build` proves acyclicity) |
| [5] `ParallelSystemScheduler.Rebuild(phases)`, then the world seeders | prepare (contexts, `Initialize` of the new systems, all before the install), then the install of phases, metadata and contexts as one object; it can still be put back |
| [6] one assignment of the active set: the mods that stay, then the batch | **commit** |
| [7] what the commit has replaced or taken out is released, a dependent first, and its memory is waited for, unless a mod that stays still needs it | reclaim |

Quiesce is the `_isRunning` guard — `Apply` throws `InvalidOperationException("Pause the scheduler before applying mods")` (`ModIntegrationPipeline.cs`, MOD_OS_ARCHITECTURE §9.3 (pause-before-apply)). Reclaim is the unload chain for every mod that left with the commit (MOD_OS_ARCHITECTURE §9.4). It obeys corollary 1 of §1.1: a version that runs is not touched before the commit, and a refusal leaves it running with its state (MOD_OS_ARCHITECTURE §8.3). A commit that only takes out is an unload (§2.2). The drain of the mods at fault comes before the batch is loaded and is a transition of its own (§2.3). Resume is `ModIntegrationPipeline.Resume()`. The regular mods of a batch become active all or none; only a shared mod outlives a refused batch (MOD_OS_ARCHITECTURE §8.4 (pipeline result)). The commit guarantee is stated (MOD_OS_ARCHITECTURE §8.3: "After a refused `Apply`, whatever the stage, every mod that was active before still runs, in the same graph, and nothing the batch registered is left") and tested (`ApplyTransactionTests`, `ReplaceTransactionTests`, `LeavingModsTests`, `Pipeline_build_failure_leaves_old_scheduler_intact`).

Caveat (residual): the systems' `Initialize` and the seeders write the live world, and it is not rolled back (ledger F-58); the result says that it can have been written (`PipelineResult.WorldMayHaveChanged`). What a batch registers stands apart from what runs: each load has a unit of its own in the `ModRegistry` (MOD_OS_ARCHITECTURE §4.1), and its contracts, capability rows, handlers and faults carry the number of the load. A refusal closes the units of the batch, and those of the mods that run are kept whole. What is not kept apart is the bus: a synchronous event that a new version publishes while it starts reaches the handlers of the version that runs (ledger F-118). Quiesce is a flag for the pipeline: it cannot tell whether the loop stands still. The mod menu sees to that before it clears the flag (§2.4). Apply should adopt the К-L18 helper (`PauseAsync` → `WaitForQuiescenceAsync(timeout)` → op → `ResumeAsync`, К-L18; `src/DualFrontier.Application/Loop/SimulationStateController.cs`).

### 2.2 Mod unload / disable — commit vs reclamation, separated

This is the transition of a mod that leaves without anything coming in: a commit of the menu that only takes out, and the shutdown. It has nothing to prepare (§1.2). When something comes in with the same commit, the mod leaves by the reclaim stage of §2.1, and there commit and reclaim are apart.

Today the unload chain (MOD_OS_ARCHITECTURE §9.4 (the canonical chain); the predecessor's variant step order at `historical/MOD_PIPELINE.md`) fuses commit and reclaim into one linear sequence, and the successor keeps the fusion's consequence: "the mod is removed from the active set regardless of whether the assembly actually unloaded" (MOD_OS_ARCHITECTURE §9.4). That sentence *is* the desired-state commit — it just has no name.

Under this contract, unload is two machines:

- **Desired-state commit (atomic):** mod leaves the active set; graph rebuilt without it; scheduler swaps. Mod's desired state: `Active → LogicallyDisabled`. This either happens or it doesn't.
- **Reclamation (best-effort, monotonic):** the chain steps 1-3.6 (unsubscribe, revoke contracts, remove systems, native T0-T7 primitive, V resource cleanup), then `ALC.Unload()` + the WeakReference GC pump (100 × 100 ms = 10 s, MOD_OS_ARCHITECTURE §9.4 (reclamation pump); `ModIntegrationPipeline.cs`). The pump is left out while a mod that stays still needs this one (MOD_OS_ARCHITECTURE §9.4, step 7). Reclamation state: `LogicallyDisabled → Reclaiming → Reclaimed | ReclaimFailed(leaked)`.

`ReclaimFailed(leaked)` is the named terminal for today's "the mod is marked as a leaked reference and the user is advised to restart" (MOD_OS_ARCHITECTURE §9.4). Recover stage today: none (no pump retry, no Degraded); §3.1 adds it. The native step does not yet obey the commit law: `df_scheduler_unload_mod_native_state` refuses before it touches anything when the K-L18 precondition fails, then clears the bus tiers one mutex at a time, and its capability, shared-memory, wake and access-declaration steps are stubs (SCHEDULER_ARCHITECTURE §4.3 (native unload primitive)).

### 2.3 Mod fault handling — resolving the three-way timing conflict

The same event — "a mod system throws at runtime" — was specified three incompatible ways by the predecessor corpus. **Resolved: MOD_OS_ARCHITECTURE §9.5 (single code-verified fault path, was session finding N-8)** — code queues at fault time and runs the chain at next `Apply`; the MOD_PIPELINE and ISOLATION variants are retired to `historical/`:

1. **predecessor MOD_OS §10.1** (survives as the code-verified path, MOD_OS_ARCHITECTURE §9.5/§10.3): "the mod is queued and unloaded via the §9.5 chain **at the next menu open** (`ModIntegrationPipeline.Apply` drains the faulted set)".
2. **`historical/MOD_PIPELINE.md` §ModFaultHandler** (retired): the chain runs **now**, but "Step [7] (DependencyGraph rebuild) is deferred… the mod's systems are marked `Disabled` in the scheduler, and the graph is rebuilt the next time the mod menu is opened."
3. **`historical/ISOLATION.md` §"ModFaultHandler — lifecycle on a mod fault"** (retired): an **immediate** "strict sequence" of all six steps — log, unsubscribe, evict from scheduler, `IMod.Unload` with timeout ("the call is aborted when the timeout elapses"), ALC unload, publish `ModDisabledEvent`.

Code truth: `ParallelSystemScheduler.ExecutePhase` catches around each system's `Update` and routes the exception through `SystemExecutionContext.RouteFault`. A core-origin fault is written to standard error and rethrown, which ends the process. `DomainEventBus` delivery routes a subscriber fault through the same method, under the context the subscriber captured. A mod-origin fault from either site goes to the scheduler, the sink of every context it builds: it reports to `ModFaultHandler.ReportFault`, which keeps the first report of each load of a mod, counts the rest and writes one line to standard error, and it adds the mod to `ModQuarantine`, so its systems are skipped until the mod is unloaded and the session has a Degraded reason (§4.1). A throw from a system's `Initialize` or from a world seeder during `Apply` refuses the batch (§2.1).

The reported set is drained by the next `ModIntegrationPipeline.Apply`, which unloads each mod in it; the unload ends the quarantine, the fault and the Degraded reason. A mod at fault is not kept beside a new version: it leaves first, and a refusal of the new one does not bring it back. A fault belongs to one load. While a mod is exchanged, a fault of the old version ends with its release and does not stop the new one, and the fault of a refused version ends with it and leaves the one that runs as it was; the quarantine and the Degraded reason go by the id and end with the last fault of it (`FaultsOfALoadTests`). After boot only a commit of the mod menu applies, and it does so for the mods at fault alone too. `ModLoader.HandleModFault` has no caller in `src/`; it reports the fault and degrades the session without a quarantine. The game shows a fault by a mark and in the menu (MOD_OS_ARCHITECTURE §9.5).

**The resolution** (stage-split, like §2.2):

- **Fault → immediate quarantine = commit.** Built, for a fault in `Update` and in an event handler: the skip-set is consulted before each system run, so the mod's desired state commits `Active → LogicallyDisabled(faulted)` with no graph rebuild mid-tick.
- **Queued reclamation at the next `Apply` = reclaim.** The MOD_OS_ARCHITECTURE §9.4 chain (including `IMod.Unload` and the ALC pump) runs when `Apply` drains the reported set.

**Targets not built** (ledger F-101): unsubscribing the mod at fault time, a `ReclaimFailed` state for a failed reclaim, and a fault that keeps the mod off over a restart. .NET offers no safe mid-call abort, so no step aborts `IMod.Unload` on a timeout; a throw in it is caught, becomes a warning, and the chain goes on (MOD_OS_ARCHITECTURE §9.4).

### 2.4 Scheduler graph rebuild

The shared sub-transition of Apply, unload, and fault-drain. Prepare/validate/commit are exemplary (§2.1; MOD_OS_ARCHITECTURE §8.3 (graph-rebuild atomicity)). Gap: quiesce. Three pause surfaces exist and are not fused — `ModIntegrationPipeline._isRunning` (menu flag), the hold of the engine on the pause of `GameLoop` (`SetPaused`, a bit the sim thread checks between ticks; `LoopHold` posts work behind it, and once that has run the in-flight tick has ended), and the К-L18 `SimulationStateController` sim-paused flag + slot poll. The menu opens its session only behind the acknowledgement of the second; the third alone looks at the pipeline slots. Contract: rebuild's quiesce = К-L18 helper; the boolean flags become implementation details behind it.

### 2.5 Swapchain recreation — prepare before reclaim

On an out-of-date acquire or present, `LauncherRenderer` calls `VulkanDevice.WaitIdle()` → `Swapchain.Recreate(w,h)` → `Runtime.RecreateFramebuffersForSwapchain()` and `PerImageSemaphores.Resize(imageCount)` (`src/DualFrontier.Launcher/LauncherRenderer.cs`). A failed `WaitIdle` throws before prepare. The stage order is **quiesce** (`WaitIdle`) → **prepare** → **commit** → **reclaim** → **resume**.

`VulkanSwapchain.Recreate` (`src/DualFrontier.Runtime/Graphics/VulkanSwapchain.cs`) prepares a new swapchain and per-image views into locals (with `oldSwapchain` as the recreation hint), commits them onto the instance in one assignment step that cannot fail, then reclaims the old views and the old swapchain. `Runtime.RecreateFramebuffersForSwapchain` (`src/DualFrontier.Runtime/Runtime.cs`) does the same for the framebuffer list through the all-or-nothing `PrepareBeforeReclaim.Build`, which rolls back the partial set on a mid-prepare failure and leaves the old list in place. This satisfies §1.1 corollary 1. A recover stage is not built. VULKAN_SUBSTRATE §2.3 (swapchain recreation) carries the substrate side; the device-free ordering proof is `tests/DualFrontier.Runtime.Tests/Graphics/PrepareBeforeReclaimTests.cs`.

### 2.6 World shutdown — the transaction

World shutdown is `EngineSession.Close` (`src/DualFrontier.Application/Loop/EngineSession.cs`; `Dispose` calls it), the invariant К-L20 (KERNEL_ARCHITECTURE Part 0). The order of its steps is RESOURCE_OWNERSHIP_AND_LIFETIME §4.1 (the eight steps).

**It ends one session.** A process can run sessions one after another, never two at a time, and each is the first one over again: `EngineComposer` clears the native system graph, the wake registry and the pipeline slots before it builds one, and no load context of a session outlives it unless something still refers to it (`ScenesInARowTests`). The Launcher runs one session.

**What begins it.** `Program.Main` calls `Dispose` when the main loop has ended, by the closing of the window or by an exception (`Program.RunThenRelease`). `EngineComposer.CreateSession` calls it when the boot-time root-mod load throws, and when a chosen mod was refused after its code had the world; then it makes another session without that mod (MOD_OS_ARCHITECTURE §9.7). A second call does nothing and gives the answer of the first. In a build with the development bridge a tool can end the main loop too: `Program` leaves it at the next frame once the reply is out.

**Stages.** Prepare and validate are vacuous. Commit is the session's closed flag, set before any other step; the §3.2 state value is not built. Quiesce is the fence: a checked join of the simulation thread, then the К-L18 pipeline-quiescence gate; the two share one deadline (`EngineSession.DefaultFenceDeadline`, 5 s). Reclaim is the teardown; it blocks on each unloading mod's reclamation pump, which is bounded per mod (§2.2). There is no recover stage.

**What aborts it.** A missed fence, or a checked world destroy that refuses after a passed fence because a span or write batch is still outstanding.

**The development bridge lets go first.** A host that goes on without the scene calls `DevBridgeHost.Detach` before the end; the Launcher closes the bridge after the last frame and before `Dispose`. It waits for its own threads, about a second and a half at most, and never for the simulation, so a step in progress is ended by the fence like any tick.

**What is guaranteed.** No teardown step runs before the fence passes. The transaction destroys the native world only through `NativeWorld.DisposeChecked`, on the thread that passed the fence. The session is disposed before the renderer and the runtime, so the world is gone before the GPU, also when an exception left the main loop. That exception is written to standard error before the transaction and rethrown after it. A completed transaction ends with one line on standard error: the dropped events, the unloaded mods and the warnings; each warning has a line of its own. `Close` returns the same as a `SessionEnd`, and in it the mods whose memory did not come back, for whoever starts the next session.

**What is not guaranteed.** A failing step inside a mod's unload chain becomes a warning (§2.2), and so does a failing release of the shared load context, but a teardown step that throws outside it is not caught: the remaining steps do not run, and a second call does not retry. A start that this computer or this folder does not allow (`CannotStartException`) is written to standard error in one line before anything is released, in the filter of the catch in `Program.TryStart`; then `EngineComposer.CreateSession` disposes the session, or `Runtime.Create` what it had built, and `Main` releases the atlas and the runtime; the exit code is 1. Any other exception before the main loop is a defect and the process ends with it. No order is promised for it: the runtime writes the exception first, and may then run the `finally` blocks on the way, so parts may be released, or a release may hang. The same checks can be asked without a session (`EngineComposer.Probe`), so that a host need not open a window first; the Launcher does not ask yet. The exit code does not reflect what was dropped or warned about, and no host reads the `SessionEnd` (ledger F-98). The terminal state `Terminated` is a §3.2 target.

**Abnormal exit (abort) — owned here (D10).** A missed fence is a class-1 fault (§4): the transaction records structured diagnostics and fails fast via `Environment.FailFast` WITHOUT any native teardown, and the refused world destroy takes the same route. This is deliberate — dismantling native state under a possibly-live simulation thread is worse than leaking on abort, so the world/bus/scheduler are left for process reclamation. The exit is abnormal (WER / the event log), distinct from a clean return from `Main`; the abort diagnostics never route through `Console.WriteLine`. CONCURRENCY_AND_MEMORY_MODEL §6.2 carries the bounded-join-abort rule and cross-references this paragraph.

### 2.7 Save snapshot

A save is a *read* transaction: **quiesce** (К-L16: "Pipeline drain orderly at save/pause") → snapshot at the acknowledged boundary → **resume**. No commit/reclaim of engine state. Snapshot content, `(modId, modVersion)` recording (MOD_OS_ARCHITECTURE §9.8 (save-game implications)), and versioning are deferred to the companion draft [PERSISTENCE_SNAPSHOT_CONTRACT](./PERSISTENCE_SNAPSHOT_CONTRACT.md) (A7); this document only fixes that a save boundary IS a quiesce in the §1 sense.

---

## 3. State machines

### 3.1 Mod lifecycle — desired-state axis + reclamation axis

The §9.1 states are preserved exactly (MOD_OS_ARCHITECTURE §9.1 (mod lifecycle states)): `Disabled → Pending → Loaded → Active → Stopping → Disabled`. They become the **desired-state axis**, whose transitions are commits — atomic, per §9.1's commit law, now true by construction. A second, orthogonal **reclamation axis** carries what the §9.4 chain (predecessor §9.5/§9.5.1) describes:

```
Desired axis   (atomic commits):   Disabled → Pending → Loaded → Active → Stopping → Disabled
                                                                    │ fault (quarantine commit)
                                                                    ▼
                                                          LogicallyDisabled(faulted)

Reclamation axis (monotonic, best-effort), entered on any leave-Active commit:

        ┌───────────────┐   §9.4 steps 1-3.6 + ALC pump   ┌───────────┐
        │ NotReclaiming │ ───────► Reclaiming ───────────► │ Reclaimed │
        └───────────────┘              │                   └───────────┘
                                       │ pump timeout / step failure exhausts recover
                                       ▼
                              ReclaimFailed(leaked)  → engine session gains Degraded(reason)
```

Rules: the desired axis never waits for the reclamation axis ("removed from the active set regardless", MOD_OS_ARCHITECTURE §9.4). `Recover` may retry the ALC pump a bounded number of times before `ReclaimFailed`. A mod may not re-enter `Pending` (re-enable) while its reclamation state is `Reclaiming`; re-enable from `ReclaimFailed` is refused with "restart required" (same user surface as today's `ModUnloadTimeout` advice, MOD_OS_ARCHITECTURE §9.4). **Degraded** is not a sixth desired state — it is the session-level annotation produced by `ReclaimFailed` (and by §4 class 4 generally). `EngineHealth` represents it (§4.1); its producers today are faults of mods, and `ReclaimFailed` is not built.

### 3.2 Engine session lifecycle

`EngineSession` represents the running session: `EngineComposer.CreateSession` builds it and `Program.Main` holds it. It carries no state value, and the state machine below is not built (ledger F-101). Proposed:

```
  Boot ──ok──► Running ◄──────► Paused ──shutdown request──► ShuttingDown ──► Terminated
   │                 (pause/resume)  │                            ▲
   └─boot failure──► fail-fast       └───shutdown request─────────┘ (from Running too)
```

| Transition | Trigger | Notes |
|---|---|---|
| `Boot → Running` | bootstrap + `Loop.Start()` succeed | a computer or folder that cannot run the game = one line and exit code 1 (§2.6); a defect = fail-fast with diagnostic |
| `Running → Paused` | user/menu via К-L18 helper | *acknowledged*: `PauseAsync` + `WaitForQuiescenceAsync(timeout)`; a set flag alone is `PauseRequested`, not `Paused` |
| `Paused → Running` | `ResumeAsync` | resume stage of any enclosing transition |
| `Running/Paused → ShuttingDown` | window close / quit / fatal fault escalation | one-way; refuses new transitions |
| `ShuttingDown → Terminated` | §2.6 reclaim sequence completes (or bounded-timeout fail-fast) | the §2.6 transaction runs; no state value records it |

Mod transitions (§2.1-§2.3 reclaim phase) are legal **only** in `Paused` (acknowledged) — this is К-L18 restated at session level. `Degraded` is an orthogonal annotation (`Running + Degraded{reasons}`), not a state — the machine stays five-state.

---

## 4. Fault taxonomy and recovery owners

| # | Class | Example | Decision owner | Response | User-visible effect |
|---|---|---|---|---|---|
| 1 | Contract violation (a bug) | core system throws; illegal lifecycle transition; teardown under a live thread | origin dispatch (MOD_OS_ARCHITECTURE §10 (fault origin split); predecessor table at `historical/ISOLATION.md`) | core origin → **crash** (fail-fast); mod origin → class 3 | crash report / mod banner |
| 2 | Transient resource failure | swapchain out-of-date; file lock; allocation hiccup | owning subsystem | declared bounded **retry policy** (count + backoff), then escalate to class 4; out-of-date swapchain retries via §2.5 protocol | none if retry wins; Degraded reason otherwise |
| 3 | Mod fault | unhandled exception from a mod ALC (MOD_OS_ARCHITECTURE §10); isolation breach report | `ModFaultHandler` | **quarantine (commit) + queued reclaim** per §2.3 | today a mark over the game and the reason in the mod menu; target: disabled on the next start (MOD_OS_ARCHITECTURE §9.5, fenced) |
| 4 | Subsystem degradation | `ReclaimFailed(leaked)` ALC; background drain starved; retry budget exhausted | engine session | enter **Degraded(reason)** — the queryable `EngineHealth` annotation (§4.1); only a fault of a mod produces it today | persistent status indicator; restart advice |
| 5 | Process-fatal kernel corruption | native invariant breach — cycle despite Kahn check, RT-class quota violation (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md` §panic path) | native kernel | **fail-fast** — no best-effort continuation over corrupt state | crash with native diagnostic |
| 6 | Device-lost / platform | `VK_ERROR_DEVICE_LOST` (defined `src/DualFrontier.Runtime/Native/Vulkan/VkEnums.cs:14`; classified at the 5 wrapper sites by `DeviceLost.ThrowIfLost`, EQ_A4) | **RESOLVED by D1 (EQ_A4; §6 OQ-3 CLOSED)** | fail-fast v1: a detected loss throws `DeviceLostException`, caught at the render-loop boundary (`DeviceLossBoundary`) → `Environment.FailFast` with a structured diagnostic; NO recovery in v1 (device re-creation is a separate epic) | crash with diagnostic (v1) |
| 7 | Quota exceedance | `[CpuQuota]` budget exceeded (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 7 (CpuQuota)) | native scheduler → configured handler | mod system → class 3 ("ModFaultHandler invoked, system unloaded per existing pipeline"); core system → logged/throttled = a class-4 Degraded reason, never silent | mod banner / Degraded indicator |

> **LAW.** Every `#if DEBUG`-throw / RELEASE-silent fork MUST be justified against this table, per class. Silent RELEASE handling is legal only for a class whose row already names an owner, a counter, and a user-visible surface. Counter-example to eliminate: `historical/OWNERSHIP_TRANSITION.md` §"Transition table" closing rule — "attempting one throws `InvalidOwnershipTransitionException` in DEBUG and is silently ignored in RELEASE (with an error counter increment for diagnostics)". (Content relocated: the doc is superseded by DOC-J-GOLEM_OWNERSHIP; the pattern's canonical statement is preserved in the historical file.) An illegal transition is class 1 (a bug); class-1 faults get the same response in both configurations — a bug does not become acceptable because the build is RELEASE.

### 4.1 Making Degraded real

Classes 2, 4 and 7 all terminate in "enter Degraded". The contract:

- A session-scoped `EngineHealth` value owned by the §3.2 session machine: `Normal | Degraded(reasons)`, where each reason is structured — `(source, faultClass, tickId, advice)`.
- Entered only through the recover stage or a §4 class-2/4/7 escalation; **exited only by the action named in the advice** (usually restart; a successful retry removes its own reason).
- Queryable by UI and diagnostics; every entry/exit emits a §5 lifecycle event. A `Degraded` session refuses transitions whose safety assumptions the reason invalidates (e.g. `ReclaimFailed(leaked)` refuses re-enabling that mod, §3.1).

This is deliberately *not* a sixth mod state or a sixth session state — it is an annotation, so the LOCKED five-state diagrams survive ratification untouched.

**Realized — EQ_A2 / Cascade B (2026-07-18).** `EngineHealth` (`Normal | Degraded(reasons)`, each reason `(source, faultClass, tickId, advice)`) is `src/DualFrontier.Application/Loop/EngineHealth.cs`, owned by `EngineSession` — `Health` (queryable snapshot), `HealthChanged` (the entry/exit lifecycle event), `ReportDegraded` / `ClearDegradedForMod`. A quarantined mod (the EQ_A1 skip-set) is linked in as a structured Degraded reason via `ParallelSystemScheduler.OnModQuarantined` → `EngineSession.ReportDegraded`, and so is a mod whose fault a host reported (`ModLoader.OnModFaultReported`). The transition-REFUSAL clause depends on the §3.2 session state machine (not yet built); this cascade lands the queryable annotation, the quarantine link, and the lifecycle event (no UI). The reason ends when the mod is unloaded (`ModIntegrationPipeline.OnModReleased` → `ClearDegradedForMod`), which is what its advice says.

---

## 5. Enforcement and observability

**Lifecycle event stream.** Every transition emits structured events: `(TickId, transition, stage, outcome)` — one event at stage entry, one at stage exit; `outcome ∈ {ok, failed(reason), timeout}`. `TickId` comes from the tick counter already threaded through the loop (`GameLoop.cs`). Reclamation MUST emit a terminal event (`Reclaimed` or `ReclaimFailed`) — the 10-second ALC pump today ends in a warning string (`ModIntegrationPipeline.cs`); it becomes a first-class event. Destination: diagnostics log now; the native observability surface (KFNS Item 19) later.

**Test law.** Each transition ships three tests: (a) *commit atomicity* — induced failure before/at commit leaves old state observable (existing model: `Pipeline_build_failure_leaves_old_scheduler_intact`, `historical/MOD_PIPELINE.md` §tests); (b) *reclaim failure isolation* — injected reclaim-step failure does not disturb the committed state (existing partial model: `tests/DualFrontier.Modding.Tests/Pipeline/M72UnloadChainTests.cs`); (c) *quiesce refusal* — the operation is rejected when the boundary is not acknowledged (existing model: `M71PauseResumeTests.cs`).

Coverage today, per transition:

| Transition | (a) commit atomicity | (b) reclaim-failure isolation | (c) quiesce refusal |
|---|---|---|---|
| Mod Apply | **exists** (`ApplyTransactionTests`, at each stage; `ReplaceTransactionTests` for an exchange; `Pipeline_build_failure_leaves_old_scheduler_intact`) | **exists** for a throw behind the commit and a commit that is given up there (`ReplaceTransactionTests`); the drain at fault: its waits (`LeavingModsTests`), no throwing step | **exists** (`M71PauseResumeTests.cs`; throw at `ModIntegrationPipeline.cs`) |
| Mod unload | **exists** (`Pipeline_unload_removes_mod_systems_from_scheduler`) | **exists** (`M72UnloadChainTests.cs` step-throw seams) | **exists** (throw at `ModIntegrationPipeline.cs`) |
| Mod fault | **exists** (`SchedulerFaultDispatchTests`, `FaultRecordTests`: quarantine after a fault in a system and in a handler) | partial (`ModFaultLifetimeTests`: the fault ends with the unload) | n/a (fault arrives mid-tick by definition; quarantine takes effect from the next run) |
| Graph rebuild | **exists** (`SchedulerRebuildTests`; shared with Apply) | n/a | flag-check only |
| Swapchain recreation | **exists** (device-free — `PrepareBeforeReclaimTests`, EQ_A4) | device-dependent (real-GPU run) | n/a (`WaitIdle` quiesce) |
| World shutdown | missing (no session state to observe, §3.2) | missing (no test injects a throwing teardown step) | **exists** (`EngineSessionTransactionTests`: an injected fence miss aborts without teardown) |
| Save snapshot | deferred with A7 | — | — |

**Today's gaps**, in test-law terms:

- `UnloadAll` runs in production inside the shutdown transaction (`EngineSession.Close`).
- Shutdown is covered by `EngineSessionTransactionTests` (recorded step order, abort on a missed fence, idempotence, abort on a busy checked destroy, what `Close` reports), `CheckedDestroyTests` (the native refusal) and `ScenesInARowTests` (twenty scenes in one process are equal and leave no load context). The order assertions read recorded step names, not the effect of each call, and no test makes a real join time out.
- The fault path has the per-system catch and its tests (`SchedulerFaultDispatchTests`, `BusFaultIsolationTests`, `FaultRecordTests`, `ModFaultLifetimeTests`).
- Swapchain recreation's transaction ordering is now covered device-free (`PrepareBeforeReclaimTests`, EQ_A4 — a mid-prepare failure rolls back and leaves the old set intact); real-handle leak-clean under validation layers is verified by the Cascade-D real-GPU run rather than a unit test (§2.5).

---

## 6. Open questions and LOCKED-doc conflicts

**Open questions:**

- **OQ-1** Quarantine granularity -- **CLOSED by EQ_A1:** the skip-set is consulted before each system run, so a quarantine takes effect from the mod's next run, with no mid-tick graph change.
- **OQ-2** Does `ReclaimFailed(leaked)` force session-level `Degraded`, or remain per-mod with only the restart advisory? (Proposed: session-level, since a leaked ALC affects the whole process.)
- **OQ-3** Device-lost: is fail-fast v1 (§4 class 6) acceptable to ratify, with device re-creation as a separate epic? **CLOSED by D1 (EQ_A4, 2026-07-18): yes — fail-fast v1 ratified and Realized (§4 class 6; `DeviceLossBoundary` → `Environment.FailFast`, no recovery in v1); device re-creation is a separate future epic.**
- **OQ-4** Retry policies for class 2: per-subsystem constants or a config surface? (No config layer exists anywhere today.)
- **OQ-5** Shutdown quiesce timeout -- **CLOSED by К-L20:** a missed fence fails fast in both configurations.
- **OQ-6** Where do lifecycle events live long-term — managed log only, or the native observability API (`historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 19)?
- **OQ-7** A registry of its own for the candidates of an Apply -- **CLOSED by UI_2A:** the unit of a load is that registry, one mod at a time (§2.1). What a batch registers is held in its units and never mixed with that of a mod that runs, and a refusal closes them. The world stays outside of it (ledger F-58).

**Explicit LOCKED-doc conflicts this contract resolves (or exposes):**

1. **RESOLVED in-corpus.** The predecessor's "atomic / rolls back" vs "no atomic-unload guarantee" contradiction is reconciled at MOD_OS_ARCHITECTURE §9.1 (commit/reclaim split), which adopts this draft's §1.1 law by name: atomic = commit, best-effort = reclaim.
2. **RESOLVED in-corpus (was session finding N-8).** Mod fault-unload timing is canonicalized at MOD_OS_ARCHITECTURE §9.5 (queue at fault, chain at next `Apply`); the MOD_PIPELINE and ISOLATION variants are retired to `historical/`. The §2.3 quarantine-at-fault commit is built, and so is the user surface but for what lasts over a restart.
3. `historical/ISOLATION.md` step-4 abort-on-timeout ("the call is aborted when the timeout elapses") vs the best-effort `try/catch` that makes a warning of a throw (MOD_OS_ARCHITECTURE §9.4) — no safe abort primitive exists; the quarantine amendment rewrites it to bounded-wait-then-`ReclaimFailed`. **(Open — the abort wording survives only in the historical record; the live §9.4 discipline governs.)**
4. MOD_OS_ARCHITECTURE §9.1 has no mod-state enum; a quarantined mod shows as a session Degraded reason and as a fault in the mod menu. Resolved by the §3.1 quarantine commit + reclamation axis **(open until that amendment lands)**.
5. `historical/KERNEL_FULL_NATIVE_SCHEDULER.md` Item 41: the native primitive "returns error code if violated (does not perform partial teardown)" vs MOD_OS_ARCHITECTURE §9.4: after step 3.5 rejects for quiescence violation, steps 3.6 onward proceed best-effort — the managed chain keeps reclaiming after the native side refused the transition. Under §1.1 corollary 2, a quiesce rejection aborts the whole transition before any reclaim step runs; §9.4's sentence must change when that corollary lands (MOD_OS §9.6 fences to this draft). **(Open.)**
6. **RESOLVED in-corpus (was session finding N-9).** MOD_OS_ARCHITECTURE §9.4 canonicalizes one ordered, code-verified chain; `ModDisabledEvent` was proven nonexistent; the MOD_PIPELINE 8-step variant is retired to `historical/`.

Until each item above is ratified per the preamble, the LOCKED texts stand as written and this document yields.

---

## Change history

| Version | Date | Change |
|---|---|---|
| 1.4.0 | 2026-12-24 | **MINOR -- UI_2B1.** §2.6: the transaction ends one session, and a process can run one after another; `Close` says what was dropped; a refused chosen mod can cost a session; the checks of a start without a session. §2 and §5 follow. |
| 1.3.0 | 2026-12-24 | **MINOR -- UI_2A.** §2, §2.1, §2.2 and §5: a change that brings a mod in is one transaction, and an old version is reclaimed only behind the commit. §2.1 and §6: the unit of a load answers the caveat on the registry and OQ-7. §2.3: a fault belongs to a load. |
| 1.2.1 | 2026-12-23 | **PATCH -- UI_1.** §2, §2.1, §2.3, §2.4, §3.1 and §4: the mod menu waits for the tick in progress before it changes the mods, and a commit takes out the mods at fault. A reported fault degrades the session. §2, §2.3, §4 and §6: the game shows a fault. §6: where a quarantined mod shows. |
| 1.2.0 | 2026-12-23 | **MINOR -- DIST_1.** §2.6 and §3.2: a start that cannot succeed has an order, a line and an exit code. |
| 1.1.3 | 2026-12-23 | **PATCH -- DEVBRIDGE_1.** §2.4 names the pause as it is held now. §2.6: the development bridge closes first. |
| 1.1.2 | 2026-12-22 | **PATCH -- LEDGER_1.** §2.5 names the per-image semaphores and the failed wait of a swapchain recreation. §2.1, §2.3 and §5 follow `Apply` as one transaction: the graph is installed after every system has initialized, and the commit is the entry into the active set. §2, §2.3, §2.6, §4, §4.1, §5 and §6 follow the fault path and the shutdown as built: a handler fault quarantines like a system fault, the unload ends the quarantine, the fence shares one deadline, an exception out of the main loop takes the ruled order, and shutdown reports on standard error. §1.1 and §2.1 quote MOD_OS_ARCHITECTURE §8.3 as it stands and call a batch all or nothing. Line numbers into source files that moved are gone; files and members are named. |
| 1.1.1 | 2026-12-22 | **PATCH -- REV_6 (CORPUS_REVISION_1).** The forward amendment queue is recorded in this document; `docs/ROADMAP.md`, section Pending amendments, points here. No queue entry changes. |
| 1.1.0 | 2026-12-22 | **MINOR -- REV_5A (CORPUS_REVISION_1).** §2.6 states world shutdown as the built transaction (what begins it, what aborts it, what is guaranteed) and points at RESOURCE_OWNERSHIP_AND_LIFETIME §4.1 (the eight steps) for the order. §2.3 and §2.5 state the built fault path and swapchain protocol; §2, §3, §4, §5 and §6 follow them. |