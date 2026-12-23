# Dual Frontier

A falsifiable test of LLM-augmented systems engineering at one-person scale.

---

## Claim under test

The hypothesis is that a single developer, in the role of contract architect,
can build a non-trivial systems-software artifact through structured work with
a tiered LLM pipeline, where the LLMs operate as executors inside contract
boundaries rather than as substitutes for engineering judgement.

The claim is operationalized as the production of a moddable simulation engine
with declared invariants — a multithreaded ECS, capability-based mod isolation,
and a native C++ core — built solo, with measured pipeline throughput
and a recorded defect rate. The colony-simulator content sits on top of the
engine as a realistic load; the engine exists to stress-test the methodology
under non-trivial workload.

## Status

Pre-release. There is no download for players. One command assembles a folder one can play from
([below](#a-folder-to-play-from)).

What exists: the native C++ kernel, the managed engine, the mod system, the Vulkan renderer, a
Launcher that draws the colonists, and the mods under [mods/](/mods/README.md). The domain mods
(World, Pawn, Inventory, Combat, Magic) hold no mechanics yet. The Vanilla.Scenario mod seeds the
colony and registers the simulation systems, whose code still lives in `src/DualFrontier.Systems`.
What comes next is in [docs/ROADMAP.md](/docs/ROADMAP.md).

## Build and run

The development host is Linux. You need the .NET SDK 10.0.405 or a later 10.0 SDK
([global.json](/global.json)), a C++23 compiler, CMake, Ninja and the Vulkan headers and loader.
The window needs an X display (XWayland works), `libxcb`, `libxkbcommon` and
`libxkbcommon-x11`.

```sh
cmake -S native/DualFrontier.Core.Native -B native/DualFrontier.Core.Native/build -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build native/DualFrontier.Core.Native/build
dotnet build DualFrontier.sln -c Release
dotnet run --project src/DualFrontier.Launcher -c Release
```

Keep that order. Without the native library the managed build succeeds and fails at run time.
Build the whole solution, or the Launcher finds no mods. The verified commands and the shell
setup are in [DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md) sections 3 and 6.
Before running tests, read [TESTING_STRATEGY](/docs/methodology/TESTING_STRATEGY.md) section 8.

### A folder to play from

After the two `cmake` commands above:

```sh
dotnet publish distribution -c Release
dist/DualFrontier.Launcher
```

`dist/` can be copied anywhere and started there. The computer needs the .NET 10 runtime, a Vulkan
driver and the X libraries named above. With `-r linux-x64 --self-contained` the folder brings its own .NET runtime. Each
publish empties `dist/` first. The other forms and the limits are in
[distribution/MODULE.md](/distribution/MODULE.md).

## Falsifiability conditions

The claim is rejected if any of the following hold over a sustained
development window:

1. **Defect rate.** The shipped artifact accumulates production-class defects
   that the contract-and-test infrastructure was supposed to prevent.
   Current state: nothing has been released, so there is no production defect
   rate yet. Every finding is a row in [docs/LEDGER.md](/docs/LEDGER.md) (open)
   or [docs/LEDGER_ARCHIVE.md](/docs/LEDGER_ARCHIVE.md) (closed).
2. **Architectural integrity.** The architecture drifts under sustained
   activity — locked specifications stop reflecting the code, contracts
   weaken to accommodate executor limitations, or isolation guarantees erode.
   Current state: the law is in [docs/architecture/ARCHITECTURE.md](/docs/architecture/ARCHITECTURE.md),
   [docs/architecture/MOD_OS_ARCHITECTURE.md](/docs/architecture/MOD_OS_ARCHITECTURE.md) and the
   other LOCKED documents. Known gaps between that law and the code are rows of
   [docs/LEDGER.md](/docs/LEDGER.md).
3. **Pipeline economics.** The pipeline cannot sustain its own throughput
   under a fixed monthly subscription and spills into pay-as-you-go API
   consumption to keep moving. Current state: two consecutive weekly windows
   under different operational profiles converge on the same headroom band.
   Those readings date from the v1.x pipeline (2026); they are recorded in
   [docs/methodology/PIPELINE_METRICS.md §3](/docs/methodology/PIPELINE_METRICS.md#3-subscription-headroom).

Each condition has a documented source of truth; the present README does not
restate the numbers.

## Pipeline

The pipeline configures N agents in an architect-executor split with rigid contracts at boundaries: a human as direction owner; one or more LLM instances operating as architect (deliberation, brief authoring, QA review) and executor (mechanical application against authored briefs). The architect-executor split with contracts at boundaries is invariant across configurations; specific N, the boundary type between architect and executor (model-tier boundary, session-mode boundary, agent boundary, or mixed), and tier mix vary by pipeline configuration.

In v1.x and v1.6 the agents did not communicate directly: LOCKED documents in the repository and the human as session router tied them together. In v2 the architect dispatches the agents and reads their patches and reports.

**Current configuration (v2, from 2026-11-21).** The operator gives direction and ratifies; one orchestrating architect session writes the brief and dispatches recon, unit, integrator and lens agents. Boundary type: agent. The rules are [docs/methodology/DEVELOPMENT_SYSTEM.md](/docs/methodology/DEVELOPMENT_SYSTEM.md).

The configuration before it (v1.6, from 2026-05-10) had N=2: Crystalka (direction owner) plus a unified Claude Desktop session that switched between deliberation mode (chat interface, architectural decision recording per K8.0 / K-L3.1 / A'.0.7 precedent) and execution mode (Claude Code agent, autonomous tool-loop per A'.0.5 precedent). Boundary type: session-mode.

v1.x era (Phase 0–8, ending 2026-05-09) used model-tier boundary с N=4 (local quantized Gemma executor + cloud Sonnet prompt-generator + cloud Opus architect + human direction owner). Empirical record preserved in [docs/methodology/PIPELINE_METRICS.md](/docs/methodology/PIPELINE_METRICS.md) с per-metric transferability annotations.

Full pipeline configuration, empirical task metrics, subscription headroom data, and reproducibility requirements documented in [docs/methodology/PIPELINE_METRICS.md](/docs/methodology/PIPELINE_METRICS.md). Full methodology documented in [docs/methodology/METHODOLOGY.md](/docs/methodology/METHODOLOGY.md). The methodology and deeper documents are authored under **agent-as-primary-reader assumption** — readers unfamiliar с the project's cross-reference density should use AI tooling for navigation through the documentation corpus.

If a contract is rigid enough that an executor produces correct code under it on the first build at a measurable rate (target <30% requiring second execution), the contract will hold under any stronger executor or any restructured boundary type. Isolation from executor errors is a structural property of the contract, not of the executor's specific capacity.

## What the engine demonstrates

The engine is the stress test. Without a non-trivial workload, the pipeline
claim reduces to a statement about toy problems. The engine carries three
properties that make the workload non-trivial:

- A multithreaded ECS with declarative system access (`[SystemAccess]`).
  `DependencyGraph` builds a Kahn-sorted phase order from the declarations and
  rejects write conflicts and cycles; the systems of one phase run in parallel.
  A system that touches a component it does not declare does not build in `src/`
  and `mods/` ([ANALYZER_RULES](/docs/architecture/ANALYZER_RULES.md)), and a
  system written against the SDK is refused the access when it runs, wherever
  its mod was built.
- Capability-based mod isolation: each mod loads into its own
  `AssemblyLoadContext` and is meant to compile against
  `DualFrontier.Contracts` only. The loader does not enforce that, and one mod
  departs from it ([ledger](/docs/LEDGER.md) F-100). Capabilities are declared
  in the mod manifest and checked at load and on publish and subscribe. The
  architecture is documented as an OS-style design in
  [docs/architecture/MOD_OS_ARCHITECTURE.md](/docs/architecture/MOD_OS_ARCHITECTURE.md).
- A native ECS storage backend (`NativeWorld`) — the sole production
  component-storage path after A'.5 K8.3+K8.4 (2026-05-14). The prior
  managed `World` is retired from production and survives only as a test
  fixture (`ManagedTestWorld`). An earlier exploration of a separate C++
  kernel as a replaceable boundary produced a measured negative result with
  criterion reformulation, recorded in
  [docs/reports/NATIVE_CORE_EXPERIMENT.md](/docs/reports/NATIVE_CORE_EXPERIMENT.md),
  a report that the kernel architecture has since replaced.

## What this is not

This repository is not a game release, a competitor to Bevy or Unity DOTS,
or a claim that LLM pipelines can replace software engineers. It is also not
a claim about generalizability beyond systems software with formal,
machine-checkable contracts. The boundaries of applicability are recorded
in [docs/methodology/METHODOLOGY.md §6](/docs/methodology/METHODOLOGY.md).

## Hardware requirements

Dual Frontier targets modern GPU hardware с Vulkan 1.3 + async compute queue
family support per the K-L19 architectural commitment
([docs/architecture/KERNEL_ARCHITECTURE.md](/docs/architecture/KERNEL_ARCHITECTURE.md)
Part 0, K-L19).

The startup check asks for the Vulkan 1.3 API and a queue family that can run
compute; a dedicated compute family is preferred. A host that lacks either
fails at startup with a diagnostic. This is
an intentional architectural choice supporting clean implementation per K-L14
("performance derives from architectural cleanliness").

The intended hardware tier is:

- **NVIDIA**: Turing or newer (GeForce GTX 16 and RTX 20 series and later)
- **AMD**: RDNA 1 or newer (Radeon RX 5500 and later)
- **Intel**: Arc Alchemist or newer (Arc A380 and later)

The check tests the two features, not the model name. Integrated GPUs are not a
tested tier. Run `vulkaninfo` (from the Vulkan tools) to see what the host
supports.

**OS support**: Linux, over X11 or XWayland; it is the development host. The
code keeps a Windows arm, which is neither exercised nor supported there
([DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md) section 3).
macOS is not addressed.

## Three primary documents

- [docs/methodology/METHODOLOGY.md](/docs/methodology/METHODOLOGY.md) — the methodology as designed:
  pipeline architecture, contracts as inter-agent IPC, verification cycle,
  threat model, boundaries of applicability.
- [docs/architecture/MOD_OS_ARCHITECTURE.md](/docs/architecture/MOD_OS_ARCHITECTURE.md) — the
  capability-based mod isolation as an OS-style architecture; LOCKED.
- [docs/architecture/KERNEL_ARCHITECTURE.md](/docs/architecture/KERNEL_ARCHITECTURE.md) — the
  invariants of the native kernel and its C ABI; LOCKED.

## Repository layout

The full documentation index is in [docs/README.md](./docs/README.md).
Source layout is described in [docs/architecture/ARCHITECTURE.md](/docs/architecture/ARCHITECTURE.md);
without it the assembly structure looks excessive.

## License

This project is distributed under the
[PolyForm Noncommercial 1.0.0](./LICENSE) license. Commercial use of the
engine code requires a separate agreement.

The fonts in `tools/font-atlas/fonts` are under the SIL Open Font License 1.1, with their texts beside
them.

### Architecture documents

- `docs/methodology/METHODOLOGY.md` — pipeline и methodology
- `docs/methodology/CODING_STANDARDS.md` — coding conventions
- `docs/architecture/MOD_OS_ARCHITECTURE.md` — modding architecture
- `docs/architecture/VULKAN_SUBSTRATE.md` — Vulkan substrate (V) — rendering + compute use cases unified per Q-G-1 LOCK
- `docs/architecture/KERNEL_ARCHITECTURE.md` — native ECS kernel: invariants and C ABI
- `docs/reports/CPP_KERNEL_BRANCH_REPORT.md` — Discovery report (experimental branch)

---
register_id: DOC-G-README
project: Dual Frontier
category: G
tier: 2
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-05-10
last_modified: 2026-12-23
content_language: en
next_review_due: 2027-Q3
title: Dual Frontier — root README
review_cadence: on-closure+quarterly
last_review_event: 'REV_6 (CORPUS_REVISION_1) 2026-12-22: reviewed against the tree; status and build sections added; isolation, hardware, OS and defect statements corrected.'
last_review_date: 2026-12-22
reviewer: Crystalka
---
