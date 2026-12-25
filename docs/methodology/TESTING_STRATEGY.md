---
register_id: DOC-B-TESTING_STRATEGY
project: Dual Frontier
category: B
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 2.4.8
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-06-11
title: Testing strategy
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'PATCH 2.4.7 -> 2.4.8 2026-12-24 (UI_2B1). The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
---

# Testing strategy — Dual Frontier

## §1 — Authority and why this document exists

Testing in Dual Frontier is an architectural discipline, not a collection of conventions. Tests exist so that the architectural guarantees — native ECS storage ownership, the ALC mod-isolation boundary, bus delivery semantics, the К-Lxx invariant series — are verified at every cascade closure rather than merely documented. This document is the project's standing test LAW: the single source of truth for test layers, census contracts, brief integration, and invocation reality.

**Briefs cite this document; they do not restate it.** From this cascade onward, every brief that specifies tests references `TESTING_STRATEGY.md §N` by section anchor for any pattern codified here. A brief that re-specifies a pattern inline duplicates law and is defective per §6.4.

### §1.1 — What this document governs

- The test-layer taxonomy (§3) and the layer assignment of every test in the repository.
- The census contracts for reserved surface, marker families, and waivers (§4) — what is counted, by which exact expression, and what a count change obligates.
- The mapping discipline between validation criteria and named tests (§5), including the prohibition on testing lying stubs.
- The division of labor between briefs and this document (§6).
- The closure-audit obligations every cascade owes (§7).
- The invocation commands that actually run the suites (§8).

### §1.2 — What this document does not govern

- Per-cascade test specifications — those live in the owning brief (Category D), in the §6.1 carry format.
- Source-code style, marker syntax, and commit discipline — `CODING_STANDARDS.md` (cited where load-bearing).
- The closure protocol itself — `DEVELOPMENT_SYSTEM.md` section 5 is canonical; §7 here extends it with test-law obligations and does not duplicate it.
- Architecture content — `KERNEL_ARCHITECTURE.md`, `ANALYZER_RULES.md`, and peers define what is true; this document defines how truth is verified.

When execution encounters a testing question this document does not answer, the response is: stop, propose an amendment per §9.1, obtain ratification — not improvise per file.

### §1.3 — Stack truth

The managed test stack is **xUnit 2.9.3 + AwesomeAssertions 9.6.0 + Microsoft.NET.Test.Sdk 18.13.0 + xunit.runner.visualstudio 4.0.2** (AwesomeAssertions is the Apache-2.0 community fork that replaced FluentAssertions 6.12.1 at the 2026-07-17 STACK_UPDATE cascade — the FluentAssertions package id is never used again; its 8.x line is paid-commercial), all version-resolved through Central Package Management (`Directory.Packages.props` at repo root). The analyzer-test project additionally references **Microsoft.CodeAnalysis.CSharp.Analyzer.Testing.XUnit 1.1.2** plus an explicit **Microsoft.CodeAnalysis.CSharp.Workspaces 5.9.0** override (the override forces the CPM-pinned Workspaces to win over the testing package's transitive 1.0.1 — without it MEF composition fails at first run; recorded in `tests/DualFrontier.Analyzers.Tests/DualFrontier.Analyzers.Tests.csproj`). The native test stack is a standalone C++ selftest executable built by CMake (§2.5).

CI truth: three workflows exist. `.github/workflows/governance.yml` runs `validate --armed`, the check that the derived register is what `sync` writes, and the governance test project. `.github/workflows/suite.yml` builds the native kernel, runs its selftest, builds the solution and runs the test projects with `Category!=Stress&Category!=Extreme` on a hosted runner with no GPU, on a virtual display and the software Vulkan driver; then it builds the kernel with the development bridge and runs the tests that need it; then it publishes the game (`distribution/MODULE.md`), starts copies of it outside the repository and compares a picture. It fails when a test was executed in none of its runs and is not on the list in its last step. Both run on every pull request and every push to `main`. `.github/workflows/gitleaks.yml` is the secret scan. The suite workflow is a required check for `main`, and no CI job runs the Stress or Extreme tests, the tests that need the Khronos validation layer or anything on a real graphics card. Acceptance is the local chain. The Gitleaks workflow scans the full reachable history for secrets on push, pull request and manual dispatch (`docs/SECRET_SCANNING.md`); it gates neither build nor tests. The Stress and Extreme tests, the tests that need the validation layer and every other gate named in this document are executed locally -- by the agents executing a cascade and at closure per section 7. Any further CI claim for build or tests must name its on-disk workflow artifact before it may appear here.

### §1.4 — Authority chain

This document derives from and interlocks with:

- `docs/methodology/DEVELOPMENT_SYSTEM.md` — section 5 closure protocol (canonical); section 3.3 brief-integration boundary (cross-document form of §6.3/§6.4).
- `docs/methodology/CODING_STANDARDS.md` — §5 «Marker family registry» (census expressions registered there), §5.3 DFK-WAIVER law, §8 atomic commit discipline.
- `docs/methodology/RESERVED_SURFACE_MUTABILITY.md` — the census-delta / `Skeleton revisions` commit-body law that makes §4 pin updates auditable.
- `docs/architecture/ANALYZER_RULES.md` — rule specifications the §3.5 analyzer-test convention will verify.
- `docs/ROADMAP.md` — §«Analyzer track» (open analyzer work); `docs/reports/ROADMAP_HISTORY_REPORT.md` (Phase β scope).
- `docs/LEDGER.md` -- the findings ledger (open defects, including section 2.6); its CLOSED rows are in `docs/LEDGER_ARCHIVE.md`.

## §2 — Test landscape truth

Re-surveyed 2026-11-21 against `main` at `54a9577`. Every fact below was measured against the working tree; the measuring command is named where a count appears. This section states what exists, not what is intended.

### §2.1 — dotnet-test-invocable projects

All live under `tests/`, are members of `DualFrontier.sln`, and target the section 1.3 stack. The set is measured, not remembered: `grep -l 'Microsoft.NET.Test.Sdk' tests/*/*.csproj` lists it. A run's counts are read from that run (section 2.7, section 8), not pinned here.

| Project | Role | Layer (section 3) |
|---|---|---|
| `DualFrontier.Core.Tests` | Managed ECS, bus, scheduler, math; carries the scheduler Stress/Extreme traits (section 3.7) and the opt-in load probes (section 2.6) | section 3.1, section 3.7 |
| `DualFrontier.Core.Interop.Tests` | P/Invoke boundary suite | section 3.2 |
| `DualFrontier.Modding.Tests` | ALC isolation, fixture projection, mod pipeline, EngineComposer integration, Weather and scenario gates; scene after scene in one process, and a start with chosen mods; the settings file; the choice of mods without a scene; the mod menu of the Launcher over the real controller, without a window | section 3.3, section 3.4 |
| `DualFrontier.Runtime.Tests` | Runtime and presentation substrate; carries the host-capability-gated tests (section 2.6 item 3) | section 3.1, section 3.3 |
| `DualFrontier.Application.Tests` | Application layer: bridge, loop, display | section 3.3 |
| `DualFrontier.Mod.ManifestRewriter.Tests` | Tooling suite for the manifest rewriter | section 3.1 |
| `DualFrontier.Persistence.Tests` | Persistence encoders; thin | section 3.1 |
| `DualFrontier.Systems.Tests` | Systems smoke and the native-world fixture; thin | section 3.1 |
| `DualFrontier.Analyzers.Tests` | Per-rule analyzer verifiers plus the census meta-tests | section 3.5, section 3.8 |
| `DualFrontier.DevBridge.Tests` | The development bridge over a real socket, with a session, with one after another and with none (bridge build only); that a normal build has neither its host nor its native export (every build) | section 3.3 |
| `DualFrontier.Distribution.Tests` | The distribution project: its root mods are those of the game manifest; what a publish refuses, deletes and fills, on a copy of the project. The published folders (section 2.6 item 4): their exact files, no development bridge, a start outside the repository, broken copies, an optional mod that goes in and out, the mod menu, pictures | section 3.1, section 3.3 |
| `DualFrontier.DevBridge.Client.Tests` | The bridge client, the rule of a verdict and the command line, against a fake engine and scripted processes; needs bash, setsid and `/proc`, no display | section 3.1 |
| `DualFrontier.DevBridge.Mcp.Tests` | The bridge server for agents as a process, spoken to over its pipes, against a fake engine; needs the same | section 3.1 |
| `DualFrontier.Governance.Tests` | The governance tool: gate failability fixtures, schema and cross-reference gates, authority surface, boundary ratchet | section 3.8 |

Run-reported totals exceed attribute-site counts where `[Theory]` rows expand and where host-gated attributes (section 2.6 item 3) replace `[Fact]`.

### §2.2 — Non-test executables under tests/ (2)

Two projects live under `tests/` but are **not dotnet-test-invocable** (`OutputType=Exe`, no test SDK wiring):

- `tests/DualFrontier.Core.Benchmarks` — BenchmarkDotNet 0.15.8 console executable. Run via `dotnet run -c Release`, never via `dotnet test`. Benchmarks measure; they do not gate — no regression-gate artifact exists (any future gate appears first as `Planned — see docs/ROADMAP.md`).
- `tests/DualFrontier.Runtime.SmokeTest` — standalone smoke executable for manual runtime verification.

A closure report that says "all tests pass" refers to the section 2.1 projects plus the native selftest (section 2.5); it makes no claim about these two executables unless it ran them and says so.

### §2.3 — Fixture mod projects

The `tests/Fixture.*` projects feed the Modding suite; `Fixture.FaultyMod` also goes into a copy of the published game. All are members of `DualFrontier.sln` (`ls -d tests/Fixture.*` is the measure):

- the named fixtures: `Fixture.SharedEvents`, `Fixture.PublisherMod`, `Fixture.SubscriberMod`, `Fixture.BadRegularMod`, `Fixture.BadSharedMod_WithIMod`, `Fixture.FaultyMod` (its system throws), `Fixture.VanillaMod_HotReloadOverride`, `Fixture.WeatherGateNegative`;
- the `Fixture.RegularMod_*` family (pulled when `DualFrontier.Modding.Tests` builds): `BadApiVersion`, `CyclicA`, `CyclicB`, `DependedOn`, `DependsOnAnother`, `DependsOnBadApi`, `DepsBadVersion`, `MissingOptional`, `MissingRequired`, `ReplacesCombat`, `ReplacesCombat_Alt`, `ReplacesProtected`, `ReplacesUnknown`.

The wiring is the **cross-ALC projection pattern**: `DualFrontier.Modding.Tests.csproj` references the fixtures and the mods with `<ReferenceOutputAssembly>false</ReferenceOutputAssembly>`, so their binaries are built and copied for the suite to load through real `AssemblyLoadContext` machinery while their types stay out of the test assembly's compile-time graph. This is what makes the isolation tests honest — the test project cannot accidentally hold compile-time references to what the ALC boundary is supposed to block.

`tests/Shared` is no project and no fixture: it holds the helpers that several test projects link as sources (repository
root, git, a bounded child process, the `dotnet` program, a temporary directory). How a project takes them in is in
`tests/README.md`.

### §2.4 — Mod projects

`mods/` holds the mod projects: `DualFrontier.Mod.Example`, the `DualFrontier.Mod.Vanilla.*` family (Combat, Core, Inventory, Magic, Pawn, Scenario, World), `DualFrontier.Mod.Weather` and `DualFrontier.Mod.Weather.Contracts`; all are solution members. They are production mod surface, not test fixtures; they appear here because analyzer sweeps include them (brief A'.9.1 §7.2 violation inventory counts `mod_violations` separately).

### §2.5 — Native selftest

`df_native_selftest` -- a CMake target in `native/DualFrontier.Core.Native`, source `native/DualFrontier.Core.Native/test/selftest.cpp`. It is a standalone executable running `DF_CHECK`-macro scenario functions; it prints `ALL PASSED` and exits 0 on success, or prints the failure count and exits 1. It is **not under `dotnet test`** and is invoked as a binary (section 8). The Linux build tree is single-config (Ninja): the binary is `native/DualFrontier.Core.Native/build/df_native_selftest`, with no per-configuration subdirectories.

### §2.6 -- Honesty register: known-failing and quarantined tests

As of 2026-12-22 no test fails deterministically in per-project isolation. Two groups of opt-in load probes,
one host-capability class and the tests of a published folder are declared here, so no cascade silently absorbs them.

1. Opt-in, managed marathon. `SchedulerExtremeTests` S2 (a long `ParallelSystemScheduler` steady state over a
   phase list built once). Its run time is minutes, so it does not belong in a default run.

2. Opt-in, bus ceiling probes. `SchedulerExtremeTests` S3, S4, S5a and S5b. Sharing a testhost with
   `SchedulerStressTests` they have crashed it in managed code; each passes with its class run alone.

Both groups carry `[ExtremeLoadFact]`, which skips them unless `DF_EXTREME_LOAD=1`. Opt in with a filter on
the class alone, so no other heavy class shares the testhost, and allow at least 15 minutes:

    DF_EXTREME_LOAD=1 timeout --kill-after=30s 15m dotnet test tests/DualFrontier.Core.Tests -c Release \
        --no-build --filter "FullyQualifiedName~SchedulerExtremeTests" > <log outside the tree> 2>&1

3. Host-capability skips -- skipped by design where the host lacks the capability, never failed. Tests
   carrying the capability-probing attributes of
   `tests/DualFrontier.Runtime.Tests/TestInfrastructure/PlatformFacts.cs` (`RequiresVulkanFact`,
   `RequiresVulkanTheory`, `RequiresDisplayFact`, `RequiresXcbFact`, `RequiresVulkanValidationFact`,
   `RequiresVirtualDisplayFact`, `RequiresVirtualDisplayTheory`) and `RequiresShaderCompilerFact` beside them
   probe the host -- a Vulkan loader, a reachable X display (an xcb connection is actually opened), the
   Khronos validation layer, an Xvfb for a display of the test's own, the shader compiler in the version of the
   committed one -- and skip with a stated reason when it is absent. On the reference host
   none skips. On the hosted runner those with `RequiresVulkanValidationFact` and `RequiresShaderCompilerFact` skip,
   because neither the validation layer nor that compiler is installed there. A skip of this
   class is a host fact, not a defect, and the closure report names it. Without a reachable `DISPLAY`
   the display-gated tests also skip, so the baseline of section 2.7 is only comparable from a session that
   has one.
4. Tests of a published folder. `[PublishedFact]` (`tests/DualFrontier.Distribution.Tests/Published/`) skips when
   `dist/` or `dist-devbridge/` is missing, of another commit or older than a source of the game, and names the
   command that makes it. Publish both, one after the other, before a full run; the hosted run does.

A quarantine names its ledger row in a `TODO(F-<n>): <what remains>` marker on the skipped test and states
the cause in its Skip reason without the id (`CODING_STANDARDS.md` section 5.2).

RESOLVED at the F-29 cascade (both were recorded here at 2.1.0). (a) The F-29(b) scale non-completers S1
(50k x 3k) and S7 (250k) now complete and are un-quarantined -- the O(N^2) graph rebuild is O(N+E)
index-keyed (system_graph.cpp); the "native mutex above ~90k" hypothesis was REFUTED (there is no lock
on the compute/tick path; the wall was pure compute). (b) The F-29(a) load-sensitive crash was a data
race across the lock-free scheduler-graph and wake-registry process-global singletons (NOT a "bus
TickBegin path"), closed by the shared-native-singleton xUnit collection (§2.8, serialising the
singleton-touching test classes) plus a native fail-loud concurrency detector on those two singletons;
SchedulerStressTests.NativeGraph_FiveThousandSystems_RandomDag_... passes.

The now-resolved F-10 members are in git history and the F-ledger (F-10 CLOSED): the three
CreateLoop_RunningLoop_* tests of the former GameBootstrapIntegrationTests (now
EngineComposerIntegrationTests) were flaky under xUnit intra-suite
parallelism and are fixed (serial GameLoopSerial collection + poll-until-condition, replacing fixed
Thread.Sleep windows); the shutdown "wedge" was root-caused as a stdout-pipe deadlock -- an invocation
hazard, not a test hang -- and is codified in §8.

### §2.7 — Grand total at survey

Suite baseline 1441 passed / 0 failed / 6 skipped. Measured across the section 2.1 projects (Release, `dotnet test DualFrontier.sln`, at the REV_0 closure on `032c587`; `src/`, `tests/` and `native/` are identical at the later `54a9577`). The six skips are the five section 2.6 probes (items 1-2) and the one host-gated validation-layer test (item 3). This number is a survey snapshot, not a pin: test counts move with every cascade and are tracked per-brief via the section 6.1 count delta.

### §2.8 — Shared-native-singleton test isolation

The native kernel exposes several process-global singletons — the system-scheduler graph, the wake
registry, the scheduling-policies registry, the event-type registry, and the native event bus. Their
design contract is single-threaded registration and compute; concurrent reads of already-computed,
immutable state are safe, but concurrent mutation or compute is undefined behaviour. Any test class that
mutates one of these singletons (including calling its Clear / reset for isolation) MUST join the single
shared xUnit collection reserved for them (`SharedNativeSingletonCollection`, name `"SharedNativeSingleton"`),
so that no two such classes ever run in parallel. An xUnit `[Collection]` serialises only its own members;
placing two singleton-touching classes in different collections lets them run concurrently and corrupt
shared native state — this was the F-29(a) race.

The law is enforced structurally on two on-disk fronts:

1. **The shared collection** prevents the parallel schedule. It additionally carries
   `DisableParallelization = true` so the collection — the project's heaviest suites — runs isolated from
   every other collection (the `GameLoopSerial` precedent), which also removes the thread-pool contention
   that otherwise failed the scheduler fan-out assertions.
2. **A native fail-loud concurrency detector** on the two genuinely lock-free singletons — the scheduler
   graph and the wake registry — returns a distinct violation code
   (`SystemGraphInterop.ComputeResult.ConcurrencyViolation`) rather than corrupting memory if concurrent
   entry ever occurs, so an incomplete collection surfaces as a loud, localised failure naming the
   offending path, not a silent heap corruption.

The native event bus is already internally synchronised (per-tier mutexes) and is designed for concurrent
multi-producer publish, so it is not detector-guarded (an acquire-or-fail detector there would reject
legitimate publishers); its cross-test disruption was a semantic issue fully closed by the shared
collection. The scheduling-policies and event-type registries are covered by the collection requirement;
extending the native detector to them is a candidate future hardening (an Analyzer-track candidate; see
`docs/ROADMAP.md` section Analyzer track).

## §3 — Layer taxonomy (DF-adapted)

Eight layers. Layer assignment is structural, not stylistic: the layer determines isolation requirements, invocation route, and which closure gate exercises the test. Every test a brief names carries a layer assignment from this list (§6.1).

### §3.1 — Managed unit

Pure managed logic in isolation: ECS value types, bus delivery semantics, dependency-graph math, spatial math, serialization. No native handles, no ALC loading, no disk beyond fixture input. Exemplars: `tests/DualFrontier.Core.Tests/ECS/EntityIdTests.cs`, `.../Math/SpatialGridTests.cs`. The default layer — anything that can be a unit test must be.

Forbidden in managed unit: P/Invoke or native handle acquisition (that is §3.2), `AssemblyLoadContext` loading (that is §3.4), booting the production composition (that is §3.3), filesystem writes. Reading a fixture file as parser input is permitted — the file is input, not I/O under test. A test whose setup needs any forbidden item is not a unit test and moves layer; relabeling instead of restructuring is the defect this rule exists to catch.

### §3.2 — Interop boundary

Tests that exercise the P/Invoke surface against the real native DLL: marshalling shape, handle lifetime, error-code propagation, span protocol. The suite is `DualFrontier.Core.Interop.Tests` -- the canonical pattern for any new `[DllImport]` surface. A new interop entry point without a boundary test in this suite is a review defect.

### §3.3 — Integration

Several real components composed through the real bus/bootstrap, no mocks of project-owned surfaces. Exemplar: `EngineComposerIntegrationTests` (`tests/DualFrontier.Modding.Tests/Loop/`) -- builds the real `EngineComposer` session through the production constructor chain and asserts cross-component behavior. Integration tests carry `[Trait("Category", "Integration")]` (§3.7 lists the measured trait census). The composition under test must be the production composition; a test passing against a wiring that production does not use verifies nothing.

### §3.4 — Modding-ALC isolation

The project's strongest suite: `DualFrontier.Modding.Tests` plus the fixture projection of §2.3. Verifies that `AssemblyLoadContext` boundaries actually hold: load/unload lifecycles, capability enforcement, dependency-graph resolution, hot reload, manifest validation, shared-ALC semantics. The one harness that builds a mod pipeline is `tests/DualFrontier.Modding.Tests/Pipeline/ApplyHarness.cs`: it is wired as `EngineComposer` wires it, and what a test needs otherwise is an option with a name and a reason. A test of the scheduler or the loop alone, without a mod, takes `Fixtures/SchedulerTestFixture.cs`. New mod-facing surface gets its isolation tests here, against real fixture mods, never against in-assembly stand-ins.

### §3.5 — Analyzer tests

**The convention is standing law and is realized in `DualFrontier.Analyzers.Tests`.**

Convention: every active analyzer rule (`DFK###`/`DFL###`/`DF999`, specified in `docs/architecture/ANALYZER_RULES.md`) receives, at the cascade that lands its detection logic, a per-rule verifier class in `DualFrontier.Analyzers.Tests` built on the `Microsoft.CodeAnalysis.CSharp.Analyzer.Testing.XUnit` harness, with at minimum:

- one **positive case** — a minimal code sample that MUST trigger the diagnostic, asserting ID, severity, and location;
- one **negative case** — the closest compliant sample that MUST NOT trigger it.

Rules with sub-cases (the underscore descriptor variants `DFK003_1`, `DFL025_A` — the dotted/hyphen forms were superseded by the Phase β descriptor-ID adjudication) get positive+negative pairs per sub-case. A Phase β commit that lands detection logic without the paired verifier tests is incomplete by definition of this section.

Convention shape (realized at Phase β across the rule suite; illustrative sample, modelled on the live `tests/DualFrontier.Analyzers.Tests/Rules/Architecture/DFK003StorageOwnershipTests.cs`, whose method names differ):

```csharp
// tests/DualFrontier.Analyzers.Tests/Rules/Architecture/DFK003StorageOwnershipTests.cs
// Harness: Microsoft.CodeAnalysis.CSharp.Analyzer.Testing.XUnit 1.1.2 (§1.3).
public sealed class DFK003StorageOwnershipTests
{
    [Fact]
    public async Task Positive_MinimalViolatingSample_ReportsDfk003()
    {
        // Minimal source that MUST trigger DFK003; asserts diagnostic ID,
        // severity, and span via the harness's expected-diagnostic markup.
    }

    [Fact]
    public async Task Negative_ClosestCompliantSample_ReportsNothing()
    {
        // The nearest-compliant variant of the same source; zero diagnostics.
    }
}
```

Current truth: every rule in the `ANALYZER_RULES.md` section 1.1 registry carries detection logic (§5.2), enforced at its shipped severity, and `DualFrontier.Analyzers.Tests` carries the per-rule positive/negative verifiers + harness + census meta-tests. The verifier classes are severity-transparent: expected severities derive from the descriptors, so a severity promotion is test-neutral by construction.

### §3.6 — Native selftest

`DF_CHECK` scenario functions in `native/DualFrontier.Core.Native/test/selftest.cpp`, compiled into the standalone `df_native_selftest` (§2.5). Native kernel invariants (storage ownership, pipeline state machine, mod-unload quiescence, etc.) are tested here, at the layer that owns them. A native-touching cascade adds its scenarios here and runs the binary at closure (`DEVELOPMENT_SYSTEM.md` section 5, `DEVELOPMENT_HYGIENE.md` section 3).

### §3.7 — Stress and extreme

Heavy tests are partitioned by xUnit traits so default runs stay fast and closure runs stay complete. Measured trait census (7f6d3110; instrument: attribute applications, `rg -n '^\s*\[(.*, *)?Trait\("Category", ?"<v>"\)' tests --type cs`):

| Trait value | Applications | Where |
|---|---:|---|
| `Stress` | 3 | `SchedulerStressTests.cs` (class), `ModDependencyGraphStressTests.cs` (class), `RandomExchangesTests.cs` (method: the many games; the few run by default) |
| `Extreme` | 1 | `SchedulerExtremeTests.cs` (class) |
| `Integration` | 4 | `M74BuildPipelineTests.cs` (x2), `ScenarioWaveGateTests.cs` (x1), `EngineComposerIntegrationTests.cs` (x1) |
| `ReservedStub` | 1 | `DFL025_AReservedStubInvocationTests.cs` (x1) -- inside a verifier-test source string, not a live trait; no real test carries it (section 5.3 item 2) |

These four are the only `[Trait("Category", …)]` values in the repository: `Stress`, `Extreme` and `Integration` partition heavy tests, and `ReservedStub` declares contact with reserved surface (section 5.3 item 2). Inclusion/exclusion is via `--filter` (§8). New heavy tests MUST carry `Stress` or `Extreme`; untagged heavy tests that slow the default sweep are review defects. New trait values are introduced only by amending this table (§9.1).

### §3.8 -- Meta (repo-discipline)

Tests whose subject is the repository itself: census pins, marker-family counts, waiver counts,
structural invariants (§4), and deployment shape. They read the source tree or the build output and
assert shape, not behavior.

Current state (2026-07-02): realized. CensusMetaTests (tests/DualFrontier.Analyzers.Tests/CensusMetaTests.cs,
landed at A'.9.1 Phase beta) asserts the §4 census pins -- reserved-surface (§4.1), the five marker
families (§4.2), and the DFK-WAIVER count (§4.3) -- from inside the compiled suite at every run; the
registered rg expressions remain the closure-audit cross-check (§7). Other ratchets stand beside it in the same project. `CommentLawMetaTests` pins the provenance families and
the debt-marker form of comments (`CODING_STANDARDS.md` sections 5.2 and 6.2). `StrongTypeContainerMetaTests`
holds the exact list of the strong containers of `Type` in `src/`, each with the reason it cannot keep an
unloaded mod's load context alive; a new one is made weak or is listed with its reason. `ConsoleMetaTests` lets nothing in `src/` but the engine log
name the console, and lists the exceptions. `HomeOfTheUserMetaTests` lets one file of `src/` name the
folders of a user, so that a test always hands in a folder of its own and no run reads or writes the home of the person at the machine. The fixture-deployment guard
(FixtureDeploymentTests, tests/DualFrontier.Modding.Tests/Sharing/, F-10 cascade) takes the fixtures from the references of the test project, asserts that no fixture project is missing there, and that each one is staged under Fixtures/ -- a fail-fast structural check that turns
a missing-fixture deployment gap into one clear failure instead of many cryptic assembly-load errors
(§2.3). (Supersedes the dated "NONE exist" record -- the pre-beta survey state, closed as F-28(a).)
The governance suite (`tests/DualFrontier.Governance.Tests`) is meta layer too: its subject is the
governance tool, and it carries the gate-failability fixtures and the engine-to-game boundary ratchet
(`BoundaryRatchetTests`).

Gate failability. The law is `FRAMEWORK.md` section 14.2 (the tool-law relation) and section 14.8 (the
deployment discipline): a machine gate of the governance tool is trusted only after a red result on a
synthetic violating fixture and a green result on a clean one, kept as tests; a gate that has never been
red is presumed vacuous. The test-layer home is this meta layer: `tests/DualFrontier.Governance.Tests`
holds the fixtures (a shared green baseline plus `_Red_`/`_Green_` pairs) for the governance gates.

Failability convention (additive; it is not a section 7 closure obligation):
a new gate, pin, ratchet or guard is watched red once by a deliberate break that reproduces the pre-fix state, then restored; both readings go in the commit body or report.
A green build under a newly added Error rule, or a green census test
under a newly set pin, is ambiguous until that break has been watched.

## §4 — Meta-test and census patterns

The core graft of v2.0.0. Each census below is a CONTRACT: an exact pin, a registered measuring expression, and a same-commit update obligation. Censuses keep the repository's declared debt honest — the point is not to prevent reserved surface, but to make its every change deliberate and recorded.

This section owns the census pins; `CODING_STANDARDS.md` section 5 registers the families and their expressions and points here for the values. The compiled meta-test `tests/DualFrontier.Analyzers.Tests/CensusMetaTests.cs` is the carrier of the live values: a value written in this section is the last audited reading, and where the two differ the meta-test is the truth and this section is corrected. Live pins (CensusMetaTests at 54a9577): ReservedStub 34/13, stub 51/20, deferred 86/53, TODO 132/51, not yet 10/9, Phase 6 23/11, waiver disables 3, SuppressMessage 0.

### §4.1 — Reserved-surface census pin

**Composition rule (canonical, quoted by briefs verbatim):** The reserved-surface census counts `[ReservedStub` attribute application sites in `src/**/*.cs` (rg --type cs), excluding the attribute definition file `src/DualFrontier.Contracts/Analyzer/ReservedStubAttribute.cs`, matching rg pattern `\[ReservedStub`; current pin: **32 application sites across 13 files**.

(Measured 2026-06-11; the definition file contributes 0 matches to the pattern, so the exclusion is currently vacuous but remains part of the rule.)

**The meta-test contract:**

1. A census meta-test asserts the **EXACT** pin — `32/13` today — not a bound.
2. Any commit that changes the count updates the pin **in the same commit**, with a `Skeleton revisions` / census-delta record in the commit body, per `RESERVED_SURFACE_MUTABILITY.md` and `CODING_STANDARDS.md §8`.
3. **Monotonicity is NOT asserted.** Reserved stubs close per-feature as consumers materialize (Lesson #25), and reserved surface may legitimately grow when a cascade ships new structural-ahead-of-implementation surface (Lesson #N12). EXACTNESS, not direction, is the invariant — a census that only forbids growth would incentivize hiding stubs; a census that pins exactly forces every delta through a recorded decision.

Contract shape of the compiled meta-test (realized at Phase β — `CensusMetaTests.ReservedSurfaceCensus_MatchesExactPin`; §3.8):

```csharp
[Fact]
public void ReservedSurfaceCensus_MatchesExactPin()
{
    // Count [ReservedStub application sites under src/**/*.cs per the §4.1
    // composition rule (definition file excluded).
    // Assert sites == 32 AND files == 13 — EXACT equality, not a bound.
    // Failure message instructs: update the pin AND record the census delta
    // (Skeleton revisions) in the same commit — per RESERVED_SURFACE_MUTABILITY.md.
}
```

**Implementation state (truth):** the compiled meta-test (`CensusMetaTests`, landed at Phase β) asserts the pin from inside the suite at every run; the rg expression above (registered in `CODING_STANDARDS.md §5`) remains the closure-audit cross-check (§7).

### §4.2 — Marker-family censuses

One census per doc-tag family registered in `CODING_STANDARDS.md §5.2`. Patterns verbatim; baselines registered 2026-06-11, `stub`/`deferred` refreshed 2026-07-01 (the F-25 owed fold — drift from the 2026-06-12 comment-citation pass), `TODO` and `deferred` refreshed 2026-08-22 to the values the compiled meta-tests have been carrying (`TODO` 136/53 → 132/51 at W3's stub deletion; `deferred` 82/51 → 87/54 across EQ_A2, W1, W2, W3 and ID_B); `deferred` refreshed 2026-11-21 to the value the compiled meta-test carries (87/54 -> 86/53). The compiled meta-tests remain the live carrier; this table is the registered expression plus its last audited value:

| Family | Census expression | Baseline (matches / files) |
|---|---|---|
| `stub` | `rg --count-matches -i '\bstub\b' src/ --type cs` | 37 / 17 |
| `deferred` | `rg --count-matches -i '\bdeferred\b' src/ --type cs` | 61 / 39 |
| `TODO` (case-sensitive) | `rg --count-matches '\bTODO\b' src/ --type cs` | 132 / 51 |
| `Phase 6` (literal) | `rg --count-matches 'Phase 6' src/ --type cs` | 23 / 11 |
| `not yet` | `rg --count-matches -i 'not yet' src/ --type cs` | 8 / 7 |

Same exactness-pin contract as §4.1: a commit that moves a family's count records the delta in its commit body (`CODING_STANDARDS.md §8`); the closure audit re-measures all five (§7). The baselines impose **no retroactive cleanup obligation** — existing sites are baseline-registered and brought to the forward rule when a landing edits their file (`CODING_STANDARDS.md` sections 5.2 and 6.3); the census exists so that drift is visible, not to manufacture work. Implementation state: compiled meta-tests assert all five families since Phase β; the rg expressions remain the closure-audit cross-check (§7). A comment rewritten in a touched file (`CODING_STANDARDS.md` section 6.3, touched-file rule) may move a family's count; the commit moves the pin and records the delta (section 4.1 rule 2) -- the pins track the tree, they do not protect the words.

Under `CODING_STANDARDS.md` section 5.2, the census family "Phase 6" is a counted LEGACY backlog: no new site; the pin only falls, through touched-file conversions, each with its census-delta.
The meta-test still asserts the exact pin (no direction, as in section 4.1 rule 3); "no new site" is held by review.

### §4.3 — DFK-WAIVER census

The census covers `src/` and `mods/`, where the analyzer runs.

**Baseline: 0** (2026-06-11). **Current pin: 3** since ID_B_ENTITY_VERSIONS (2026-08-22); it was 2 from the A'.9.1 Phase β triage — the two DFK001 waivers in `src/DualFrontier.Runtime/Graphics/ValidationLayer.cs` (К-L19-sanctioned Vulkan debug-messenger interop) — and ID_B added the third, a DFK022 waiver on `src/DualFrontier.Persistence/Compression/EntityEncoder.cs`'s `DecodeRanges` loop, which decodes persisted INDEX ranges where no world exists to supply a generation; the waiver names the A7 persistence contract as its retirement trigger, so the pin is expected to return to 2. All three are asserted by `CensusMetaTests.DfkWaiverCensus_MatchesPin`. The 2026-06-11 verification record:

- `rg '#pragma warning disable (DFK|DFL|DF9)'` over `.cs` → 0 matches;
- `[SuppressMessage]` over `src/` and `tests/` → 0 matches;
- no `GlobalSuppressions.cs` exists anywhere in the repository.

(Since Phase β the `tests/` tree contains `SuppressMessage` as string literals inside analyzer-test fixtures, so the `tests/` half of the second bullet no longer holds. What the compiled meta-test asserts is narrower than this record: `CensusMetaTests.SuppressMessageCensus_IsZero` requires the literal `SuppressMessage` to occur 0 times across the tracked `.cs` files under `src/` and `mods/` -- it looks nowhere else and does not check for a file named `GlobalSuppressions.cs`. The ban on that file is held by `DF999` in the `src/` and `mods/` projects (`ANALYZER_RULES.md` section 3) and by review elsewhere.)

Every increase requires the full waiver form and authority citation of `CODING_STANDARDS.md` section 5.3 (the waiver comment with that authority citation, immediately preceding a minimally-scoped disable/restore pair). The census runs at every cascade closure (§7); a waiver appearing without its §5.3 citation fails the closure audit. Phase β surfaced real diagnostics and moved the census exactly as designed — 0 → 2, both waivers carrying their §5.3 citations (the recorded-decision discipline held). ID_B moved it 2 → 3 the same way, with one difference worth noting: that waiver was ratified in the brief BEFORE the rule shipped, so the movement was a planned pin change rather than a triage discovery.

### §4.4 — S-LOCK → verification obligation

Every S-LOCK declared by an active brief names its **verifying artifact**: a test, a grep-gate (registered expression), or a build property. An S-LOCK whose verifying artifact does not exist on disk is a gap; gaps become F-ledger entries (`docs/LEDGER.md`) at the closure that detects them — never silent debt.

**2026-06-11 audit result (recorded):** the A'.9.1 S-LOCK set was audited against disk. All artifact-checkable locks verified: S-LOCK-4 — 17 rule files present under `tools/DualFrontier.Analyzers/Rules/`; S-LOCK-10 — no DFK010 file exists; S-LOCK-6/7/8/9/11/12 — required absences/presences confirmed on disk. No hard gaps. The `DualFrontier.Analyzers.Tests` gate is placeholder-level pending Phase β — **by design** (Phase α scoped it to assembly identity; §3.5 governs its population), so it is recorded here as known state, not as a gap.

### §4.5 -- Comment-law and type-container ratchets

Both follow the exactness contract of section 4.1, and both carry their values themselves: documents name
the test and not the numbers. `CommentLawMetaTests`: a commit that moves a count, up or down, sets the pin
in the same commit; the failure message prints the measured values. `StrongTypeContainerMetaTests`: an
entry that leaves the tree leaves the list in the same commit.

## §5 — Validation-criteria mapping

### §5.1 — One criterion → one named test

Every testable validation criterion a brief declares maps to **one named test** (a `Fact`/`Theory` whose name appears in the brief's §6.1 test list, or a named native selftest scenario). The mapping is mechanical: the closure audit can walk criterion → test name → green run. A criterion mapped to «covered by the suite generally» is not mapped.

Worked examples from the surveyed tree (real artifacts, all verified on disk 2026-11-21):

| Criterion | Named test | Layer (§3) |
|---|---|---|
| К-L18 — mod unload refused while pipeline holds a dispatched slot | `scenario_mod_unload_fails_when_pipeline_has_dispatched_slot` (`native/DualFrontier.Core.Native/test/selftest.cpp`) | §3.6 native selftest |
| К-L18 — unload succeeds once pipeline is quiescent after tail transition | `scenario_mod_unload_succeeds_when_pipeline_quiescent_after_tail_transition` (same file) | §3.6 native selftest |
| The running loop publishes tick-advanced commands through the presentation bridge | `EngineComposerIntegrationTests.CreateSession_RunningLoop_PublishesTickAdvancedCommandsThroughBridge` (`tests/DualFrontier.Modding.Tests/Loop/EngineComposerIntegrationTests.cs`) | section 3.3 integration -- locks the GameLoop -> PresentationBridge publishing path in the production composition |

### §5.2 — К-L invariants: machine-checkable vs architect-audited

К-Lxx invariants split by verification mode, and the split is stated explicitly — no fake coverage claims:

- **Machine-checkable (live since A'.9.1 Phase β/γ):** invariants with a specified analyzer rule in `docs/architecture/ANALYZER_RULES.md` section 1.1 (rule registry). Current truth: every rule in that registry detects and is **enforced at its shipped severity** over `src/` and `mods/` -- Error and Warning fail the build under `TreatWarningsAsErrors`; DFL025_A and DFL025_B, whose subject is a test method, reach no real test (section 5.3 item 2); DFL025_B is IDE-only (descriptor Info / `.editorconfig` `suggestion`). `AnalyzerReleases.Shipped.md` and `AnalyzerReleases.Unshipped.md` record the releases; the root `.editorconfig` restates the same severities; per-rule positive/negative verifier tests run in `tests/DualFrontier.Analyzers.Tests` (§3.5, severity-transparent). Meta-test census contracts (§4) are the second machine-checkable channel — the compiled census meta-tests assert the pins from inside the suite.
- **Architect-audited (now):** invariants not machine-checkable are verified by explicit architect audit with recorded evidence. The exemplar is `docs/architecture/K_L14_EVIDENCE_DASHBOARD.md` — К-L14 holds because each verification event is individually recorded with its outcome (including honest soft-halts), not because a test claims it. A document that says an invariant «is enforced» must name either the artifact (rule + verifier test, meta-test, build property) or the audit record; otherwise the claim is removed.

### §5.3 — The lying-stub law (Lesson #25 / Lesson #N12)

**Never test lying stubs.** A `[ReservedStub]` surface has no real behavior; a test that exercises it and passes is a lie that inflates coverage and masks the stub's eventual realization. Per METHODOLOGY.md Provisional Lessons #25 (implementation depth follows consumer materialization) and #N12 (defensive reserved-stub pattern, sub-patterns A/B):

1. **Default: do not test.** A reserved stub with no observable behavior carries the honest DO-NOT-TEST documentation pattern at the stub site («DO NOT TEST — stub has no observable behavior; tests would lie by passing trivially»), and no test touches it. Sub-pattern A stubs (test-only invocation paths, defensive `NotImplementedException` throw) need no passing test either — the throw is the guard.
2. **When a test class must touch reserved surface** (e.g. a composition test that transits a stub), the touching test carries `[Trait("Category", "ReservedStub")]` so the contact is declared and filterable. This is the **DFL025_A convention**; its analyzer detection (`DFL025_A`) landed at A'.9.1 Phase β and ships at Warning since Phase γ (Release 1.0), but `tests/` does not inherit the analyzer wiring (`CODING_STANDARDS.md` section 5.1), so the build checks no real test against it: the rule runs only inside its verifier tests (section 3.5), and the trait on a real test is held by review. The trait census is part of the §7 audit when such tests first appear. Current truth (re-verified 2026-07-02): zero tests carry this trait — the sole textual occurrence is fixture source inside the DFL025_A verifier tests, not a live trait.
3. When a stub gains real behavior, its realization commit brings the real tests and drops the trait — the census delta (§4.1) and the test-count delta (§6.1) record the closure together.

## §6 — Brief integration pattern

The mechanism by which briefs consume this law without duplicating it.

### §6.1 — What a brief CARRIES

For each commit that adds or modifies tests, the owning brief specifies:

1. **Test files created/modified** — explicit paths.
2. **Named test list** — every test as the `Fact`/`Theory` method name it will bear, one line each (native scenarios likewise by function name).
3. **Layer assignment per §3** — explicit, e.g. «4 interop boundary + 2 modding-ALC + 1 native selftest scenario». A test whose name implies one layer but is listed under another is a halt-grade brief defect.
4. **Coverage anchors** — which validation criteria, К-L invariants, S-LOCKs, or F-ledger entries the commit's tests cover (§5.1 mapping, stated per test or per group).
5. **1–2 representative test bodies** — full code for the trickiest case(s) only; the writing agent expands the rest from the named list using this document's layer patterns.
6. **Count delta** — «+N tests this commit; suite total before → after», making the closure count audit mechanical.

Mandatory carry format (per-commit, inside the brief's test section):

````markdown
**Test plan** (`<test file path>` — <§3 layer>, N tests):

1. <MethodName_Scenario_ExpectedOutcome>
2. <MethodName_Scenario_ExpectedOutcome>
   ... N. <MethodName_Scenario_ExpectedOutcome>

Representative test body — <name of the one critical test>:

```csharp
// full code of the trickiest case only; the writing agent expands the rest
// from the named list using the §3 layer patterns.
```

**Coverage anchors:** <К-L# / S-LOCK-# / Q-series criterion / F-# per test or group>
**Test count delta:** +N this commit; <project> total <before> → <after>.
````

The format makes test scope auditable per commit and makes the §7 count reconciliation mechanical. A brief whose test section cannot be read in this shape is returned for correction before lock.

### §6.2 — What a brief CITES (never restates)

- Layer definitions and isolation requirements — `§3`.
- Fixture/ALC harness construction and the cross-ALC projection pattern — `§2.3`, `§3.4`.
- The analyzer-test convention — `§3.5`.
- Census contracts and pin-update obligations — `§4` (and `CODING_STANDARDS.md §5` for the expressions).
- Waiver discipline — `§4.3` / `CODING_STANDARDS.md §5.3`.
- Invocation commands and filters — `§8`.
- Closure obligations — `§7` / `DEVELOPMENT_SYSTEM.md` section 5.

Citation is by section anchor (`TESTING_STRATEGY.md §4.1`), so renumber-stable wording («the reserved-surface census pin») accompanies the anchor.

### §6.3 — Boundary rule

**Reusable-across-cascades → this document. Cascade-specific → the brief. Doubt → refactor into this document.** A pattern that two briefs would both need is law and belongs here before the second brief is authored; patterns spreading across briefs without codification here is the failure mode this section exists to prevent.

### §6.4 — Anti-pattern rule

A brief that contradicts this document is **wrong by default**. Resolution: either the brief is corrected to comply, or this document is amended per §9.1 — **before the brief locks**. A locked brief executing a contradiction is a halt condition, not a precedent. `DEVELOPMENT_SYSTEM.md` section 3.3 carries the cross-document form of this rule (brief-vs-standing-law boundary); this section is its test-law instantiation.

## §7 — Closure-audit obligation

Every cascade closure includes, in its closure report, in addition to — extending, not replacing — the canonical protocol of `DEVELOPMENT_SYSTEM.md` section 5:

1. **Census table** — all §4 pins re-measured by their registered expressions: reserved-surface pin (§4.1), the five marker families (§4.2), waiver count (§4.3). Each row: expression, expected pin, measured value, delta disposition (unchanged | updated-in-commit-X with census-delta record).
2. **S-LOCK coverage check** (§4.4) — every S-LOCK active in the cascade's brief mapped to its verifying artifact, gaps filed as F-ledger entries.
3. **Waiver audit** (§4.3) — count plus, for any non-zero delta, the per-waiver authority citations.
4. **Test-suite runs** — per `DEVELOPMENT_SYSTEM.md` section 5 and `DEVELOPMENT_HYGIENE.md` section 3 (cited, not restated here). Known-failing F-ledger tests are re-verified and reported per §2.6's honest-statement form.
5. **Count reconciliation** — the brief's cumulative §6.1 count deltas against the measured suite totals; unexplained drift is a closure defect.

## §8 — Test invocation truth

Commands verified working on the reference host (Linux, bash). These exact strings are the law of invocation; briefs cite, sessions copy-paste. They assume the shell setup of `DEVELOPMENT_HYGIENE.md` section 6 (environment notes):

    export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$HOME/.dotnet:$PATH"
    export MSBUILDDISABLENODEREUSE=1

Build first (native before managed, `DEVELOPMENT_HYGIENE.md` section 3, build commands: `dotnet build DualFrontier.sln -c Release`); the test commands below use `--no-build`.

Which commits run the full suite is the per-commit duty by tier of `DEVELOPMENT_HYGIENE.md` section 3; this section is how it is invoked.

**Invocation safety -- never pipe dotnet test; redirect it to a file.**

Under load a testhost can linger in shutdown holding the write end of an inherited stdout pipe; a
`dotnet test ... | <consumer>` pipeline then blocks forever on an EOF that never arrives (observed as
a ~50-minute shell wedge on an all-passing suite -- no crash or hang required, F-10 recon 2026-07-02).
Persistent MSBuild node-reuse nodes inherit redirected pipes the same way; set
`MSBUILDDISABLENODEREUSE=1`. A test that spawns a child build starts it with `DotnetHost.Build`, which turns node reuse and the shared compiler off and keeps the settings of the outer build away (`DotnetHost.Command`, for a child that compiles nothing, leaves the compiler alone), and runs it with `BoundedChildProcess`, which bounds the wait for its end and for its output (`tests/Shared`). The durable
result is the TRX, written per test assembly and independently of stdout: a lost console loses no
verdict that a TRX holds, but an assembly that never finished has no TRX (completeness, below).

Standing rule: never pipe `dotnet test` into a consumer (`| tee`, `| grep`, `| tail`, `| head`). Run it
under `timeout` with stdout and stderr redirected to a file, and read the verdict from the exit code,
the per-assembly `Passed!`/`Failed!` lines of the log, and the TRX files counted against the test
assemblies (completeness, below). Verified-working shape (bash):

    RESULTS=<a directory outside the repository tree>
    timeout --kill-after=30s <duration> \
        dotnet test <project-or-sln> -c Release --no-build \
            --logger "trx;LogFilePrefix=<label>" --results-directory "$RESULTS" \
        > "$RESULTS/<label>.out.log" 2>&1
    rc=$?    # 0 green; 124 timed out (137 if the kill-after fired); anything else red --
             # every verdict is complete only with one TRX per test assembly (completeness, below)

`LogFilePrefix` writes one TRX per test assembly (`<label>_<tfm>_<timestamp>.trx`). `LogFileName` names a
single file, so over a solution every assembly overwrites it ("WARNING: Overwriting results file") and the
surviving TRX holds the last assembly only; it is lawful only for a run over one test project.

**Completeness.** An assembly's TRX is written when that assembly finishes. On a timeout or a kill, only
the assemblies that finished have a TRX; an assembly still running when the run is stopped has no TRX and
no `Passed!`/`Failed!` line, so its tests have no verdict anywhere. The verdict of a run is complete only
when its TRX count equals the count of test assemblies it ran (for the full solution, the section 2.1 set,
listed by that section's instrument). A shortfall is an INCONCLUSIVE run, never a clean one.

On a timeout, `pgrep -af testhost` names what was left behind; terminate only processes this run
started, by PID. After the run, `dotnet build-server shutdown`. This is invocation law: briefs cite section 8,
sessions copy the shape.

**Host dependence.** The baseline of section 2.7 needs a reachable X display and a Vulkan loader (`DISPLAY=:0`
on the reference host). Display-gated tests (section 2.6 item 3) skip, not fail, without one, so a headless
shell reports a larger skip count; closure reports name the skipped tests, not only the count. Without a
desktop, or to keep its windows away, set `VK_LOADER_DRIVERS_SELECT='*lvp*'`, unset `WAYLAND_DISPLAY` and put
`xvfb-run --auto-servernum --server-args="-screen 0 1280x720x24 -nolisten tcp -noreset"` in front of the shape
above. Without `-noreset` the display starts over when its last window closes, and a test can find none.

**Full solution:**

    timeout --kill-after=30s <duration> dotnet test DualFrontier.sln -c Release --no-build --logger "trx;LogFilePrefix=full" --results-directory "$RESULTS" > "$RESULTS/full.out.log" 2>&1

**Per-suite** (for a commit that owes only the test projects its file set reaches, `DEVELOPMENT_HYGIENE.md` section 3, per-commit duty by tier) -- the same shape with
one project path per section 2.1 project that is owed, e.g.
`dotnet test tests/DualFrontier.Core.Tests/ -c Release --no-build ...`.

Heavy-test exclusion (fast default sweep) and inclusion -- append to the shape above:

    --filter "Category!=Stress&Category!=Extreme"
    --filter "Category=Stress"
    --filter "Category=Extreme"

The fast default sweep excludes both Stress and Extreme (both are heavy). The S2,
S3, S4, S5a and S5b probes of `SchedulerExtremeTests` also skip unless `DF_EXTREME_LOAD=1` (section 2.6),
so a `Category=Extreme` run without it reports them as skipped. Trait values available for filtering are those
of section 3.7: `Stress`, `Extreme` and `Integration` are carried by real tests; `ReservedStub`, the
fourth value there, is carried by no real test (it occurs only inside a verifier-test source string).

**Native selftest** (standalone binary, not dotnet test):

    ./native/DualFrontier.Core.Native/build/df_native_selftest

Success criterion: prints `ALL PASSED`, exit code 0 (§2.5).

**Launcher dev smoke** is a closure gate but not a test run: the command and its pass criteria live in
`DEVELOPMENT_HYGIENE.md` section 3 (build commands).

**Benchmarks** (not a test run; §2.2): `dotnet run -c Release --project tests/DualFrontier.Core.Benchmarks`.

## §9 — Amendment protocol and change history

### §9.1 — Amendment protocol

Same shape as `CODING_STANDARDS.md §10`. Every amendment states:

1. **Surface** — which §/pin/table changes (census pin updates under their same-commit contract of §4 are the routine case; taxonomy or contract changes are the deliberative case).
2. **Rationale** — the driving decision, citing its authority (Q-series, К-L, F-entry, lesson, brief).
3. **Semver** — PATCH (pin/baseline refresh, cross-reference fix), MINOR (new layer, new census family, new convention — additive), MAJOR (contract change: pin semantics, boundary rule, closure obligations).
4. **Register update** -- bump `version`, `last_modified` and the review fields in this document's own frontmatter (the source of truth, `FRAMEWORK.md` section 14.1); regenerate the derived register with `dotnet run --project tools/DualFrontier.Governance -- sync` and run `-- validate --armed`; the cascade's closure record carries the audit-trail event.
5. **Propagation** — citing documents checked and updated. Known citers to check on amendment: active briefs (§6 consumers), `CODING_STANDARDS.md` (§5 census expression registry), `RESERVED_SURFACE_MUTABILITY.md` (census-delta law), `DEVELOPMENT_SYSTEM.md` (sections 3.3, 3.7 and 5 interlock), `BRIEF_TEMPLATE.md` and `RECON_KICKOFF_TEMPLATE.md` (sections 2.6, 4 and 6.1), `ANALYZER_RULES.md` (§3.5 convention consumer), `docs/ROADMAP.md` (Analyzer track), `docs/LEDGER.md` (F-ledger).

Census pins (§4.1–§4.3 values) are mutable surface under `RESERVED_SURFACE_MUTABILITY.md`: any cascade commit may update them with the same-commit census-delta record, PATCH-level, no separate ratification. Everything else in §4's contracts is immutable-or-adjudicate.

### §9.2 — Change history

**v2.4.8 -- 2026-12-24 -- UI_2B1 (PATCH).** Section 3.8 names `HomeOfTheUserMetaTests`. Section 2.1: what the tests of the mods and of the bridge cover now.

**v2.4.7 -- 2026-12-24 -- UI_2A (PATCH).** Section 3.7: `Stress` stands three times; the third is the long form of the random exchanges of mods.

**v2.4.6 -- 2026-12-23 -- UI_1 (PATCH).** Section 3.8 names `ConsoleMetaTests`. The version goes on from 2.4.5: the pins landing of GRAPH_B had set it back to 2.4.1, and its entry of that number stands in 2.4.5 now. Section 4.2 pins: `deferred` 63/41 -> 62/40. Section 2.1: the optional mod of the published game. Section 4.2 pins: `deferred` 62/40 -> 61/39. Sections 2.1 and 2.3: the mod menu of the published game, and a mod that breaks. Section 2.6 item 3: tests that need a virtual display or the shader compiler. Section 2.1: the mod menu in the mod tests.

**v2.4.5 -- 2026-12-23 -- GRAPH_B (PATCH).** Section 5.2: the rules run over `mods/` too. Section 4.3: so does the census of the waivers. Section 4.2 pins: `deferred` 62/41 -> 63/41. Section 2: the suite is a required check.

**v2.4.4 -- 2026-12-23 -- GRAPH_A (PATCH).** Sections 2.3, 3.4, 3.8 and 8: one harness for the mod pipeline, the list of fixtures from the project file, the shared sources of the tests. Section 8: `DotnetHost.Build` turns the shared compiler off as well.

**v2.4.3 -- 2026-12-23 -- DIST_1 (PATCH).** Section 2.3: the mod tests name the mods they load, not only the fixtures. Section 2.1 lists the tests of the distribution. Sections 1.3, 2.6 and 8: the hosted run draws on the software driver and tests the published game; what still skips.

**v2.4.2 -- 2026-12-23 -- LOST_BATCH (PATCH).** Section 4.2 pins: `deferred` 63/41 -> 61/40.

**v2.4.1 -- 2026-12-23 -- DEVBRIDGE_1 (PATCH).** Section 2.1 lists the three test projects of the development bridge. Section 1.3: the suite workflow tests the bridge too.

**v2.4.0 -- 2026-12-22 -- LEDGER_1 (MINOR).** Section 1.3 states the CI truth with `.github/workflows/suite.yml` in it. Section 4.2 pins: `not yet` 10/9 -> 9/8. Section 4.1 pin 34/13 -> 32/13. Section 4.2 pins: `stub` 51/20 -> 39/19, `deferred` 86/53 -> 80/48. Section 4.2 pins: `deferred` 80/48 -> 77/47, `not yet` 9/8 -> 8/7. Sections 2.6 and 8: the five load probes are opt-in through `DF_EXTREME_LOAD=1`; a child build is bounded. Section 4.2 pins: `deferred` 77/47 -> 74/44. Section 4.2 pins: `stub` 39/19 -> 38/18, `deferred` 74/44 -> 65/43. Section 4.2 pins: `deferred` 65/43 -> 64/42. Section 4.2 pins: `stub` 38/18 -> 37/17, `deferred` 64/42 -> 63/41. Sections 3.8 and 4.5: the comment-law and type-container ratchets.

**v2.3.5 -- 2026-12-22 -- REV_6 (CORPUS_REVISION_1) (PATCH).** The section 1.4 reference list cites
`docs/reports/ROADMAP_HISTORY_REPORT.md` for the Phase beta scope, which left `docs/ROADMAP.md`. Pointer
correction; no rule changes.

**v2.3.4 -- 2026-12-22 -- REV_4 (CORPUS_REVISION_1) (PATCH).** The closure protocol and the brief-integration
boundary moved to `DEVELOPMENT_SYSTEM.md`: sections 1.2, 1.4, 3.6, 6.2, 6.4, 7 and 9.1 rule 5 cite it
(sections 3.3 and 5) and, for which suites run, `DEVELOPMENT_HYGIENE.md` section 3. Section 8 cites `DEVELOPMENT_HYGIENE.md` section 3
for the per-suite route; section 9.1 rule 5 also names the two templates as citers. No pin, taxonomy or contract
changes. PATCH per section 9.1 rule 3.

**v2.3.3 -- 2026-12-22 -- CI_GOVERNANCE (PATCH).** Section 1.3 states the current versions of the test stack and the CI truth with `.github/workflows/governance.yml` in it: the governance test project runs in CI, every other test project locally. Section 2 names BenchmarkDotNet 0.15.8. No pin, taxonomy or contract changes. PATCH per section 9.1 rule 3.

**v2.3.2 -- 2026-11-22 -- REV_3 (PATCH).** The F-ledger left `docs/ROADMAP.md` for `docs/LEDGER.md` (live rows) and `docs/LEDGER_ARCHIVE.md` (CLOSED rows). The section 1.4 reference list names `docs/LEDGER.md` beside the ROADMAP Analyzer track; section 2.6 and section 4.4 name `docs/LEDGER.md` as the place a finding is recorded; the section 9.1 rule 5 citer list names it as the F-ledger's home; the 2.2.1 and 2.0.2 history records name the file that holds the row they cite (F-33 in the archive, F-28 in the live ledger). Pointer correction; no rule, pin or contract changes. PATCH per section 9.1 rule 3.

**v2.3.1 -- 2026-11-22 -- REV_2 (PATCH).** Section 4.3 told the reader that the compiled meta-tests assert both zero `SuppressMessage` attribute usage in `src/` and the absence of a `GlobalSuppressions.cs` file. The meta-test asserts only the first, and as a literal count over the tracked `.cs` files under `src/`; it does not look for the file and does not look outside `src/`. The sentence now says exactly that, notes that the `tests/` tree carries the literal in analyzer-test fixtures, and names the other holders of the ban (`DF999` in the `src/` projects, review elsewhere). Clarification only; no pin, taxonomy or contract changes.

**v2.3.0 -- 2026-11-21 -- REV_1 (CORPUS_REVISION_1), operator rulings 2026-11-21 (MINOR).** Section 8 is restated for the
Linux host: the no-pipe harness becomes a bash redirect-to-file shape under `timeout` with
`MSBUILDDISABLENODEREUSE=1` and the TRX set as the verdict, complete only at one TRX per test assembly,
the native selftest path is the single-config Ninja path, the host-dependence of the skip count
(display, Vulkan loader, validation layer) is stated, and the Launcher smoke is pointed at `DEVELOPMENT_HYGIENE.md` section 3. Section 1.3 states the CI truth:
the Gitleaks workflow is the only one, no CI job runs the build, the suite or `validate --armed` (F-92),
acceptance is the local chain. Section 2 (landscape -- ten test projects including
`DualFrontier.Governance.Tests`, fixtures and mods all solution members, selftest, honesty register item 3
host-capability skips, the 1441 / 0 / 6 baseline) is brought to the tree; the section 3 exemplars and
counts that named deleted artifacts are corrected (`EngineComposerIntegrationTests` replaces the deleted
`GameBootstrapIntegrationTests`); the section 3.7 trait census is re-measured by attribute applications;
section 3.8 names the governance suite and gains the gate-failability convention (additive, not a section
7 closure obligation). Section 4 names `CensusMetaTests` as the carrier of the live pins, refreshes
`deferred` 87/54 -> 86/53 (PATCH-class under section 9.1), records `Phase 6` as a counted legacy backlog
and states that a touched-file comment rewrite moves pins like any other edit; section 4.3 points at
`CODING_STANDARDS.md` section 5.3 for the waiver authority form. Section 9.1 item 4 follows the schema-2.0
inversion (frontmatter is the source, the register is derived). MINOR per section 9.1 rule 3 (new
invocation convention, additive). Section 8 also points at the per-commit duty by tier of `DEVELOPMENT_HYGIENE.md` section 3, which says which commits run the full suite.

**v2.2.3 -- 2026-08-22 -- ID_B_ENTITY_VERSIONS C7 (PATCH).** Per tools/briefs/ID_B_ENTITY_VERSIONS_BRIEF.md,
under this document's own §9.1 census-pin mutability clause. §4.3 waiver pin 2 -> 3: the third waiver is
DFK022 on src/DualFrontier.Persistence/Compression/EntityEncoder.cs's DecodeRanges loop, which decodes
persisted INDEX ranges with no world available to supply a generation; the A7 persistence contract is named
in the waiver as its retirement trigger, so the pin is expected to return to 2. §4.2 dated baselines
refreshed to the values the compiled meta-tests have been carrying: TODO 136/53 -> 132/51 (W3's stub
deletion) and deferred 82/51 -> 87/54 (EQ_A2, W1, W2, W3 and ID_B cumulatively; ID_B's own delta is 89/55 ->
87/54, retiring the K7 deferral at both surviving sites because the versions view IS the thing it waited
for). Pin/baseline refresh only; no taxonomy, contract, or pin-semantics change.

**v2.2.2 -- 2026-07-17 -- STACK_UPDATE Phase H doc census (PATCH).** Per the STACK_UPDATE cascade
(EVT-2026-07-17-STACK_UPDATE). §1.3 stack-truth mirror sentence updated to the landed test triad:
xUnit 2.9.2 -> 2.9.3, Microsoft.NET.Test.Sdk 17.11.1 -> 18.8.1, xunit.runner.visualstudio 2.8.2 -> 3.1.5,
and FluentAssertions 6.12.1 -> AwesomeAssertions 9.4.0 (the Apache-2.0 community fork; the FluentAssertions
package id is never used again -- its 8.x line is paid-commercial). Sole live site in this document; the
v1.0 changelog entry's stack mention stays as historical record. Cross-reference truth only; no taxonomy,
contract, or pin-semantics change.

**v2.2.1 -- 2026-07-15 -- CODEX_CLOSURE cascade (PATCH).** Per tools/briefs/CODEX_CLOSURE_BRIEF.md.
Census-pin refresh (§4.2): `not yet` 8/7 -> 10/9. The two new markers are the CX-06
(`Runtime.cs` present-family "not yet selected") and CX-21 (`TerrainKind.cs` "not yet
set") fix comments that landed at Codex `61f08ef` without a same-commit census-delta record
(operator-ruled FOLD of the Skarlet-gate H2b; recorded as ledger row F-33, now in `docs/LEDGER_ARCHIVE.md`). CensusMetaTests
green post-refresh. Pin-baseline refresh only; no taxonomy, contract, or semantics change.

**v2.2.0 -- 2026-07-04 -- F-29 native-scheduler cascade (MINOR).** Per tools/briefs/F29_NATIVE_SCHEDULER_BRIEF.md.
New shared-native-singleton test-isolation law (§2.8): singleton-touching classes join one shared xUnit
collection (DisableParallelization = true), enforced by a native fail-loud concurrency detector on the
lock-free scheduler graph + wake registry (the bus is mutex-synchronised, not detector-guarded). Honesty
register (§2.6) refreshed to the post-F-29 state: S1/S7 un-quarantined (F-29(b) O(N^2)->O(N+E) index-keyed
rebuild resolved), S2 re-pointed to F-30 (managed ParallelSystemScheduler marathon), the refuted "native
mutex above ~90k" hypothesis removed, F-29(a) closed (a scheduler + wake singleton race, not a bus
TickBegin path), and F-31 seeded (extreme-bus-load runtime-stress artifact -- S3/S4/S5 quarantined). §8
Category=Extreme count corrected (8 pass / 3 skipped -> 6 pass / 5 skipped). Additive law + honesty
refresh; no taxonomy, contract, or pin-semantics change.

**v2.1.0 -- 2026-07-02 -- F-10 isolation cascade (MINOR).** Per tools/briefs/F10_TEST_ISOLATION_BRIEF.md.
Added the invocation-safety (no-pipe / TRX-is-truth) law to §8 -- the stdout-pipe shutdown deadlock the
F-10 recon root-caused (a ~50-minute wedge on an all-passing suite; the "zombie testhost wedge" was an
invocation hazard, not a test hang) -- and the verified Start-Process + file-redirect + watchdog harness
(new invocation convention -> MINOR). §8 fast default sweep corrected to exclude both Stress and Extreme
(was Stress only; it would otherwise run the heavy Extreme suite, including the scale non-completers). §2.6
honesty register refreshed to the post-F-10 state: the RunningLoop family fixed (serial collection +
poll-until-condition), the Stress load-crash reclassified under F-29(a), the Extreme scale non-completers
S1/S2/S7 Skip-quarantined under F-29(b). §3.8 corrected from "NONE exist" to the realized meta layer
(CensusMetaTests since Phase beta + the new FixtureDeploymentTests) -- closes F-28(a). No taxonomy,
contract, or pin-semantics change.

**v2.0.2 — 2026-07-02 — A'.9.1 Phase δ rider (F-27(b) PATCH).** §5.3 item 2's stale forward-claim («analyzer detection is Phase β scope — today the convention binds by review») replaced with the realized tail: DFL025_A detection landed at Phase β and binds at Warning (build-breaking under `TreatWarningsAsErrors`) since Phase γ Release 1.0; rule-ID tokens underscore-normalized on the touched sentence; the zero-trait census re-verified 2026-07-02 (sole textual occurrence = DFL025_A verifier fixture source). The §3.8-consistency parenthetical dropped — §3.8's own «NONE exist» claim is superseded by the Phase β census meta-tests and is ledgered separately at this cascade's F-sweep (ledger row F-28, `docs/LEDGER.md`). No taxonomy, contract, or pin-semantics change.

**v2.0.1 — 2026-07-01 — A'.9.1 Phase γ propagation PATCH.** METHODOLOGY §12.7 step 9 (SYNTH-2) + the F-25 owed fold, per §9.1 PATCH class (pin/baseline refresh + cross-reference truth): §5.2 machine-checkable channel «non-detecting stubs / zero enforcement» → live Release 1.0 enforcement (11 Error + 5 Warning build-breaking under `TreatWarningsAsErrors`, DFL025_B IDE-only; `Shipped.md` + `.editorconfig` agreeing severity surfaces); §4.1/§4.2 «Planned — Phase β» compiled-meta-test wording → realized (`CensusMetaTests`, Phase β); §3.5 analyzer-test layer «placeholder / no such test exists» state claims → the realized 54-test suite (severity-transparent verifiers), sub-case ID examples → underscore forms per the Phase β adjudication; §4.2 `stub`/`deferred` baselines 48/18 → 51/20, 79/48 → 82/51 (F-25 — the ledger's 81/51 was the 2026-06-12 measure, 82/51 is the Phase β meta-test value); §4.3 waiver census current pin 2 (0-baseline kept as dated history; `SuppressMessage` string-literal precision note). No taxonomy, contract, or pin-semantics change.

**v2.0.0 — 2026-06-11 — Full rewrite to standing test law (MAJOR).** Per `tools/briefs/STANDING_LAW_CASCADE_BRIEF.md` (W2 deliverable). Replaced the v1.0 aspirational text with code-truth: the nine-project landscape with measured counts and verdicts (§2), the placeholder suite named as such, the known-failing-test honesty register (§2.6), the eight-layer DF taxonomy (§3), census pin contracts with 2026-06-11 baselines — reserved-surface 34/13, marker families 48/18 · 79/48 · 136/53 · 23/11 · 8/7, waivers 0 (§4), the S-LOCK verification obligation with the recorded A'.9.1 audit (§4.4), the validation-mapping and lying-stub law (§5), the brief-integration boundary (§6), the closure-audit extension of METHODOLOGY §12.7 (§7), and verified invocation commands (§8). Removed v1.0 phantom surfaces that never existed on disk: the builder-style `SchedulerFixture` API, `EvilMod`/`GoodMod` fixtures, `PerformanceGates.cs`, CI gates, and the four-project test layout (nine exist). Tier 1 LOCKED; owner Crystalka.

**v1.0 — 2026-05-12 — Initial authoring (historical).** Aspirational test strategy: xUnit + FluentAssertions stack statement, intended unit/integration/isolation/modding layers, intended CI gating. Superseded in full by v2.0.0; retained in git history.