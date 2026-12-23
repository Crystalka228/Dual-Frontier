---
register_id: DOC-B-METHODOLOGY
project: Dual Frontier
category: B
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 2.0.2
first_authored: 2026-07-17
last_modified: '2026-12-23'
content_language: mixed
next_review_due: 2027-06-11
title: Dual Frontier development methodology
review_cadence: on-change+annual
last_review_date: 2026-12-23
last_review_event: 'PATCH 2.0.1 -> 2.0.2 2026-12-23 (LEDGER_1): section 5.2 names the workflow that builds the solution and runs the suite. No lifecycle transition (LOCKED).'
reviewer: Crystalka
requirements_authored:
- REQ-Q-A07-6
risks_referenced:
- RISK-007
- RISK-008
- RISK-009
- RISK-010
- RISK-011
- RISK-014
capa_entries_referenced:
- CAPA-2026-05-10-A_PRIME_0_7-AUDIENCE-INVERSION
- CAPA-2026-05-21-A_PRIME_7_X-K10_3-V2-SOFT-HALT
---

# Dual Frontier development methodology

*The project's research narrative of its own method: one human and LLM agents, an architect-executor split, contracts at every boundary. It records what was claimed, what was measured, and what each change of the pipeline did to the claims.*

The pipeline has had three configurations. This document names them by era throughout:

- **v1.x** -- four agents divided by model tier, Phase 0 to Phase 8, ending 2026-05-09.
- **v1.6** -- session mode, from 2026-05-10.
- **v2** -- orchestrated, from 2026-11-21. This is the present configuration.

The rules of the process that runs today are not here. [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) governs how a change to this repository is made, and [FRAMEWORK](../governance/FRAMEWORK.md) governs the document register. A section whose rules moved there keeps its number and heading, because other documents cite it. The version notes that stood here are in section 10.

---

## 0. Abstract

This document describes a methodology for developing complex software solo through structured work with an LLM. The methodology tests a hypothesis: a human in the role of contract architect plus one or more LLM instances operating as executors inside strict contract boundaries can produce engineering systems of the same complexity class that usually requires teams of several developers over months.

The configuration is **N agents in an architect-executor split with rigid contracts at boundaries**: a human as direction owner; one or more LLM instances operating as architect (deliberation, brief authoring, QA review) and executor (mechanical application against authored briefs). Formal contracts in code and documentation in the repository tie them together, acting as inter-process communication. The architect-executor split with contracts at boundaries is **invariant across configurations**; the number of agents, the boundary type between architect and executor (section 2.1), and the channel between them vary. In v1.x and v1.6 there was no direct coordination between agents. In v2 there is: the architect dispatches agents and reads their reports.

The methodology's main falsifiable claim: a working production-quality game, built by one developer through this methodology in 6–12 months, with measured pipeline performance, defect rate, and architectural integrity over the long haul. Empirical measurements are recorded in [PIPELINE_METRICS](./PIPELINE_METRICS.md) per-era — see particularly [§2 task-level metrics](./PIPELINE_METRICS.md#2-empirical-task-level-metrics) and [§4 sustained throughput](./PIPELINE_METRICS.md#4-sustained-throughput). Additional falsifiable claims appear in §2.2, §2.4, §3.1, §4.3, §4.5, and §5.3. At 2026-12-22 the repository is eight months old and the main claim is open: neither confirmed nor falsified.

The methodology is not universal. Boundaries of applicability are recorded in §6.

*Footnote.* The number of agents in each era: v1.x had N=4 (local Gemma executor + cloud Sonnet prompt-generator + cloud Opus architect + human) with model-tier boundaries; its empirical record is preserved in [PIPELINE_METRICS](./PIPELINE_METRICS.md) §1–§4 with per-metric transferability annotations. v1.6 had N=2: Crystalka as direction owner plus a unified Claude Desktop session that switched between deliberation mode (K8.0 / K-L3.1 / A'.0.7 precedent) and execution mode (A'.0.5 precedent). In v2 N is not fixed: each cascade sets the number of agents it needs. This document is authored under the **agent-as-primary-reader assumption (Q-A07-6 lock 2026-05-10)** — readers unfamiliar with the project's cross-reference density should consult [README](../../README.md) first and use AI tooling for navigation.

---

## 1. Context and problem

Public discourse on LLM-driven development swings between two poles. On one side is *vibe coding*: development through dialogue with an LLM without a structural plan, in the hope that the model itself will build a working system. This approach prototypes quickly but does not scale. The absence of structure produces cascading rework, lost context between sessions, and architectural drift.

On the other side is the "AI will replace senior engineers" narrative: the LLM takes on architectural decisions, business-context understanding, and strategic planning. This approach does not work, because architectural decisions require an understanding of meaning (why we are building this, how it fits the existing context, which trade-offs are justified) that the LLM does not have.

Between these poles sits a third model: **the human as contract architect, the LLM as executor inside strict contract boundaries**. Architectural decisions, contract choice, and direction of development stay with the human. Implementation against precisely formulated contracts is delegated to the LLM. Between these two layers runs a formal verification infrastructure — types, tests, static analysis — that catches divergences between intent and result. The idea itself is not new; what is new is a concrete production configuration that makes the approach economically sustainable for a solo developer.

### Experimental control

The author has no formal computer science education and no
software engineering job history prior to this project. This is
not a disclaimer — it is a methodological control. If the author
held a CS background, the methodology's apparent success could
be attributed to unstated transferred expertise: the engine
would compile because the author already knew how to make
engines compile. Without that background, the methodology has
to do the work, or nothing does.

Author profile and prior work history: linked from the
[GitHub profile](https://github.com/Crystalka228).

---

## 2. Pipeline architecture

### 2.1 Role distribution

The pipeline configures three role categories operating across rigid contract boundaries:

**Direction owner** (human). Selects contracts, makes architectural decisions, frames phase goals. Per unit of time, types noticeably fewer keystrokes than a classical developer and makes noticeably more architectural decisions. In v1.x and v1.6 the direction owner also routed work between sessions; in v2 the architect dispatches it, and the direction owner ratifies and merges or delegates the merge.

**Architect** (LLM). Architectural deliberation, brief authoring, QA review at phase closure. Operates on the corpus as a whole rather than individual files. Used for hard architectural tasks (the scheduler, the dependency graph, non-trivial algorithms, K-Lxx invariant deliberation) and for full reviews at phase closure. Brief authoring is itself a deliberation product — the architect formalizes decisions before any execution begins (see the lesson «Brief authoring as prerequisite step» after section 12.9).

**Executor** (LLM working against authored briefs). Mechanical application of briefs to the codebase: source edits, atomic commits, build verification, test runs. Makes no architectural decisions; escalates when a brief proves insufficient for mechanical execution (the present classes and route: [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 6).

Formal contracts in code, briefs in `tools/briefs/`, and amendment plans in `docs/architecture/` tie the architect and the executor together, acting as inter-process communication. In v1.x and v1.6 they were the only tie. In v2 a dispatch, a patch and a report pass directly between the two as well (section 2.2). The architect's deliberation output is the executor's input contract; the executor's commits are the architect's audit input at the next phase closure.

The boundary between architect and executor may be a **model-tier boundary** (different LLM models for each role), a **session-mode boundary** (same LLM, different session framing), an **agent boundary** (separate agents, each with its own context, started by the architect), or **mixed**. The split itself is invariant; the specific boundary type varies by pipeline configuration.

#### 2.1.1 Current configuration (v1.6, 2026-05-10)

The heading keeps the wording other documents cite. v1.6 is the second of three configurations; the present one is v2.

| Role | v1.x (to 2026-05-09) | v1.6 (from 2026-05-10) | v2 (from 2026-11-21) |
|---|---|---|---|
| Direction owner | Crystalka (human) | Crystalka (human) | Crystalka (human), named the operator in process law |
| Architect | Cloud Opus session | Claude Desktop session, deliberation mode (chat interface, no autonomous tool loop) | One orchestrating session with an autonomous tool loop; it writes the brief and dispatches the other agents |
| Executor | Cloud Sonnet prompt-generator, then a local quantized Gemma executor | Claude Desktop session, execution mode (Claude Code agent, tool-loop autonomous) | Several agents: units that write, one integrator that lands |
| Recon and review | Architect session | Architect session; some later cascades used read-only sub-agents for recon | Separate read-only agents: recon before the brief, lenses after integration |
| Boundary type | Model tier | Session mode (single underlying model; mode-switching by session framing) | Agent boundary; the model is chosen per agent |
| Coordination surface | Repository; human as router | Repository (LOCKED docs, briefs, amendment plans); human as router between sessions | Repository, plus dispatches, patches and reports exchanged with the architect |

The v1.x record is preserved in [PIPELINE_METRICS §1](./PIPELINE_METRICS.md#1-pipeline-configuration) with per-metric era annotations. What each v2 role may do and where it works is law, and its home is [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 2.

### 2.2 Contracts as IPC across context boundaries

This is the central methodological device. In traditional development, contracts — interfaces, types, protocols — serve as a communication mechanism between subsystems of the code. In an LLM pipeline they additionally become a communication mechanism across **context boundaries** between architect and executor (§2.1), whatever the type of the boundary.

A rigid contract is the point where interpretations converge. If a contract is formulated strictly enough to exclude ambiguity, any two entities working against it (whether different LLM models, the same LLM in different sessions, or the same LLM in different operating modes) will produce compatible artifacts. This works because the contract specifies a condition, not a preference — the compiler, tests, or a static analyzer can check satisfaction mechanically.

The IPC-equivalence depends on three properties of the contract:

1. **Falsifiability.** The contract states a condition checkable by tooling (types, tests, analyzers), not a preference checkable by judgement. An entity satisfying the contract is recognizable as satisfying it; an entity violating it triggers a known failure mode.

2. **Self-contained scope.** The contract carries enough context to be applied without consulting the entity that authored it. Briefs in `tools/briefs/` capture this property explicitly — Phase 0 reads + Phase N execution + closure criteria are scoped so an executor reading the brief at execution time has the same information the architect had at authoring time.

3. **Repository as coordination surface.** Contracts and their satisfaction artifacts (code, tests, commits) live in version-controlled documents. Cross-references between contracts use repo-rooted absolute paths and §-level addressability so any reader (any agent, any session) resolves them identically.

In v1.x and v1.6, coordination between architect and executor was resolved through these three properties operating on the repository, not through direct message exchange. A brief went in, commits came out, and the human routed between them.

v2 adds a direct exchange. The architect sends a dispatch; a unit works in its own worktree and returns a patch and a report; the integrator turns patches into commits ([DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) sections 3.4 to 3.6). The dispatch names the brief and the law and does not replace them, and a patch enters the project only as a commit. The repository therefore remains the surface on which a contract is satisfied or not. Whether the three properties still carry the coordination once a direct channel exists is a question v2 puts to the test, not a result.

**Falsifiable claim.** If the architecture is fixed as a set of contracts satisfying the three properties above, the executor produces artifacts that pass the contract's tooling-checkable conditions on the first build at a measurable rate. The measurement metric is the fraction of tasks requiring a second execution round after the first build; the target threshold is under 30%. An empirical example of asynchronous development against a formal contract appears in §4.2; the v1.x measurements live in [PIPELINE_METRICS §2](./PIPELINE_METRICS.md#2-empirical-task-level-metrics). The fraction has not been measured for v2.

Contracts in Dual Frontier live in a separate `DualFrontier.Contracts` assembly that contains no implementation (see [CONTRACTS](/docs/architecture/CONTRACTS.md)). It acts as the single vocabulary for every layer of the system: the core, game systems, mods, and build tooling.

### 2.3 Verification cycle

The base sequence for one task in v1.6 (v1.x ran the same shape, with a model tier where v1.6 has a session mode):

```
Direction owner frames the task plus contract
  ↓
Architect-mode session formalizes the brief (Phase 0 reads + Phase N
  execution plan + closure criteria); brief becomes the executor's
  input contract
  ↓
Executor-mode session generates code against the brief
  ↓
Build verifies syntactic conformance
  ↓
Tests verify behavioral conformance to the contract
  ↓
Atomic commit with a scope prefix
```

Every step has a failure point with explicit diagnostics. The build is either clean or not. A test either passes or not. The contract is either satisfied or not. Verification is structural, not based on trust in the LLM.

In v2 the same sequence is spread over several agents and exchanged as patches and reports:

```
Direction owner gives the direction
  ↓
Architect grounds it (recon agents read and report) and writes the brief
  ↓
Direction owner ratifies the brief
  ↓
Units write in their own worktrees; each returns a patch and a report
  ↓
Integrator lands the patches as commits and runs the gates
  ↓
Lens agents review the landed branch; what they find is repaired
  ↓
Pull request, merge, and the architect's verification at the merge head
```

The stages and their rules are [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 3; the shorter route of a small act is its section 4.

In v1.x and v1.6 an **extended phase-review cycle** ran after each substantial development phase closed:

```
Architect-mode session: diagnose contradictions and debt across the
  corpus; validate prior closure reports against current code state;
  find endemic patterns; formulate architectural decisions with
  explicitly rejected alternatives; implement the decisions in code,
  write tests, debug, update documentation
  ↓
Direction owner: review the PR, merge it
  ↓
Self-teaching ritual (§4.5): systematize understanding
                             of the built system
```

This extended cycle ran less often than the base cycle — once every 1–2 weeks — and spent substantially more tokens, but its role was critical: it closed architectural debt and preserved corpus integrity over the long haul. In v2 its review step is part of every cascade, carried by the lens agents.

The architect-mode and executor-mode sessions were the same underlying LLM in different session framings in v1.6 and different LLMs in v1.x; in v2 they are separate agents. What did not change is the shape: a contract, an artifact produced against it, and a check that does not rest on trust in the producer.

### 2.4 Atomicity of phase review

v1.x and v1.6 held that an architectural decision and its implementation during a phase review are **not separable**. When the architect formulated a decision, the architect verified it through implementation: wrote the code, ran the tests, saw one test fail, traced the cause, fixed the logic. Without the implementation step it was unknown whether the decision would work in reality or stay as an elegant formulation on paper.

From this they drew a claim: **splitting architecture and implementation between agents saves tokens in theory but creates desynchronization points in practice**. Each such point requires returning to the architect for analysis and reformulation, which in sum spends more tokens and more calendar time than an atomic session. An atomic architect session was therefore held to be the methodologically correct way to use an architectural agent in the QA role.

v2 splits them: one agent decides, others implement, others review. The claim is thereby no longer a rule of the method. It is the **hypothesis the present practice tests**.

**Falsifiable form.** The instrument is the friction table that a cascade's closure carries ([DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 10). The hypothesis is supported if returns to the architect, caused by the split, are measured to cost more than the split saves, and refuted if they are measured to cost less. Where either side is not measured there is no result. The closures of the four cascades before this version carry one table each. Only the first has a cost column, none records a saving, and they have not been read together, so there is no result in either direction.

---

## 3. Pipeline economics

### 3.1 Economic invariant

The architect-executor split has an economic correlate: architectural deliberation (architect work) and mechanical execution (executor work) have **structurally different cost profiles** regardless of boundary type between them.

Architectural deliberation is **context-intensive**: it reads the corpus as a whole, holds multiple alternatives in working memory, produces structured output (briefs, amendment plans, locked decisions). Token cost per architectural decision is high; calendar frequency is low (in v1.x and v1.6, one deliberation session per phase closure, typically 1–2 weeks apart).

Mechanical execution is **scope-bounded**: it operates against an authored brief, applies pre-decided changes, verifies through tooling. Token cost per execution is bounded by brief scope; frequency is high (in v1.x and v1.6, multiple executions per day during active phases).

**Invariant**: as long as architectural decisions are captured in briefs upfront — Phase 0 reads + locked design questions + Phase N execution plan + closure criteria — executor cost scales with **size of execution**, not **size of architectural surface** the executor must reason about. This is the economic mechanism that makes the pipeline sustainable under a fixed-cost configuration (subscription tier, self-hosted infrastructure, mixed).

**Falsifiable claim.** Pipeline operating against this discipline sustains development cadence within a fixed-cost ceiling over a 6+ month horizon. Falsification: at any point in the development window, session-cost or subscription-tier-utilization grows non-linearly with codebase size or feature count. Pipeline-restructure events (boundary type changes) re-baseline this measurement. The move to v2 is such an event, and no v2 baseline has been taken.

### 3.2 Current configuration economics (v1.6, 2026-05-10)

The heading keeps the wording other documents cite. What follows is the record of v1.6, then what is not known for v2.

**v1.6.** Boundary type: session-mode. A single underlying LLM (Claude Desktop) switched between deliberation mode and execution mode per session framing.

- **Deliberation sessions**: chat interface, manual turn-by-turn. Architectural decision recording brief shape (K8.0 / K-L3.1 / A'.0.7 precedent) constrained scope to one architectural surface per session. Token cost per session: large context (Phase 0 reads of relevant LOCKED docs + brief authoring); single session per architectural lock.
- **Execution sessions**: Claude Code agent, autonomous tool loop against authored brief. Per-execution-session scope was bounded by the brief; multiple sessions per day during an active phase.
- **Subscription tier**: Claude Max 5×. Headroom was measured in v1.x only — see [PIPELINE_METRICS §3](./PIPELINE_METRICS.md#3-subscription-headroom) (preserved verbatim with transferability annotation per Q10).
- **Empirical reference (v1.6)**: A'.0.5 execution session (commit range `27523ac..4e332bb`) delivered ~25 atomic commits, ~250 cross-reference updates, 36 file relocations, +4354/-653 LOC, in a single 2–4 hour session window, with test baseline preserved at 631 throughout. This is the v1.6 reference data point for execution-session scope vs cost.

**v1.x.** The economics of that era (model-tier boundary, N=4 — local Gemma executor free + cloud Sonnet prompt-generator paid + cloud Opus architect paid + human) operated under the same economic invariant but with different cost profile per role: executor cost was zero (local hardware), prompt-generator and architect cost was subscription-bounded. Empirical record preserved in [PIPELINE_METRICS §1–§4](./PIPELINE_METRICS.md).

**v2.** The cost profile has changed in kind: the architect's context stays open for a whole cascade, and each recon, unit, integrator and lens agent adds a context of its own. None of the following has been measured for v2:

- tokens per role, and the share spent on recon and review against the share spent on writing;
- subscription headroom;
- cost and wall-clock time per landed commit or per cascade;
- the fraction of patches that need a second round (the metric of section 2.2);
- the defect rate after merge, compared with v1.x and v1.6.

No v1.x or v1.6 figure in this document or in PIPELINE_METRICS may be read as a v2 figure.

---

## 4. Empirical results from Dual Frontier

### 4.1 State at publication

Snapshot of the `Crystalka228/Dual-Frontier` repository on 2026-05-10 after A'.0.5 closure (Phase A' in progress):

| Parameter | Value |
|---|---|
| Project age | 20 days (since 2026-04-20 origin) |
| Commits (across all branches) | 600+ |
| Tests | 631/631 passing |
| Production bugs | 0 |
| Architectural assemblies | 11 (post-K8 native split) |
| Architectural documents in `docs/architecture/` | ~30 (post-A'.0.5 reorg) |
| Methodology documents in `docs/methodology/` | 3 (METHODOLOGY + PIPELINE_METRICS + MAXIMUM_ENGINEERING_REFACTOR + supporting) |
| Completed phases | Phase 0–8 (K-series kernel foundation + K-L3.1 bridge formalization) |
| Current phase (at the snapshot) | Phase A' (between K-series closure and M-series mass migration) |

At that snapshot the architecture included a custom ECS with both Path α (`unmanaged struct` via NativeWorld, K8.1 primitive wrappers) and Path β (managed `class` via per-mod `ManagedStore<T>` per K-L3.1 bridge formalization) storage paths, a parallel scheduler with topological phase sorting, a dependency graph with Kahn topological sort and formal access verification, an event bus with three delivery modes (synchronous, `[Deferred]`, `[Immediate]`), physical mod isolation via `AssemblyLoadContext`, and a persistence layer with RLE + StringPool independent of Godot. The native ECS kernel ran alongside the managed reference implementation (K-L11 «World-as-test-fixture»). The present architecture is described in [ARCHITECTURE](/docs/architecture/ARCHITECTURE.md), [KERNEL_ARCHITECTURE](/docs/architecture/KERNEL_ARCHITECTURE.md), [MOD_OS_ARCHITECTURE](/docs/architecture/MOD_OS_ARCHITECTURE.md).

### 4.2 Case study: asynchronous native-core development

The idea for an experimental branch with a native C++ core emerged during the author's shift work outside the home. The prompt was sent to the architect-mode session from a mobile device; by the time the author returned home, the `claude/cpp-core-experiment-cEsyH` branch had been built by the agent, published to the repository, and made available for local build. A local `dotnet build` of the solution passed on the first try with no edits.

Several hours of asynchronous work passed between task formulation and working artifact, during which the author could not physically participate. This works because `DualFrontier.Contracts` is rigid enough to play the IPC role between sessions, regardless of boundary type, without synchronous coordination. The architect-mode session wrote code against a formal interface; the local build verified conformance to the interface. Divergence between intent and result is physically impossible when the code passes the build and the tests, because the very notion of "correct code" is fixed in the contract, not in interpretation.

The experiment itself ended with a negative result — per-element P/Invoke ate the native gain on the benchmark (NativeAdd10k: ratio 3.92× against the managed baseline). This is a separate methodological result: the acceptance criterion was reframed from mean latency to p99, GC pause, and long-run drift; the batch-API decision was at that point deferred to Phase 9. Details are in [NATIVE_CORE_EXPERIMENT.md](/docs/reports/NATIVE_CORE_EXPERIMENT.md). What matters for this document: the cycle "hypothesis → asynchronous implementation → measurement → criterion reframing → deferred decision" fit into hours, not weeks, with no drop in code quality in the repository.

### 4.3 Comparison with typical indie development

The architectural base that exists in the repository on day 5 of its life would normally require 9–15 months of work for a team of 2–3 people. Custom multithreaded ECS with formal verification: 2–3 months. Mod isolation through `AssemblyLoadContext` with physical isolation: 1–2 months. Event bus with three delivery modes: 1 month. Persistence layer with RLE and StringPool: 2–3 weeks. Integration of every layer plus the Godot bridge: 1–2 months.

This yields roughly 60–100× compression against the typical pace of indie development on the architectural portion.

**Falsifiable claim.** Compression applies to architectural work. Game content, balancing, and narrative shrink less, because the "good/bad" criterion is subjective and verifiable only through playtesting. Falsifying it: measure the same indicator on a domain with a subjective criterion and find comparable acceleration there.

### 4.4 Session wall-clock performance — case studies

Per Q-A07-3=β+γ (PIPELINE_METRICS preservation as historical), per-era throughput measurements live primarily in [PIPELINE_METRICS](./PIPELINE_METRICS.md). Two methodology-level case studies preserved here as falsifiability anchors:

**Case A: Phase 4 closure review (v1.x era, 2026-04-25).** Architect session ~35 wall-clock minutes from first to last commit (per session log; the session's commits are squashed in the git history, so the timeline cannot be reconstructed directly from timestamps). Within those 35 minutes the architect validated the prompt-generator's diagnostic (10 items), discovered 5 additional issues (including an endemic `NotImplementedException` pattern across 22 systems), formulated 6 architectural decisions with explicitly rejected alternatives, implemented the decisions in code, wrote 17 new tests while debugging two self-introduced failures, and updated five documents. Result: tests 65/65 → 82/82, Phase 4 closed, Phase 5 unblocked. Boundary type: model-tier (architect = cloud Opus session, executor = local Gemma). Full session log: [SESSION_PHASE_4_CLOSURE_REVIEW](/docs/audit/SESSION_PHASE_4_CLOSURE_REVIEW.md). *(Russian-language audit trail; preserved verbatim per the i18n campaign rules.)*

**Case B: A'.0.5 closure session (v1.6 era, 2026-05-10).** Execution session — Claude Code agent against authored brief. Delivered ~25 atomic commits over commit range `27523ac..4e332bb`: 36 file relocations (Phase 3), ~250 cross-reference updates (Phase 4), 5 component README cleanups (Phase 5), 6+ module-local doc refreshes (Phase 6), 7 pipeline-terminology scrubs (Phase 7), 1 Tier 1 typo fix + Tier 2 flag artifact (Phase 8), 3 closure commits (Phase 9). Total diff: +4354/-653 LOC. Test baseline preserved at 631 throughout. Session window: 2–4 hours wall-clock. Boundary type: session-mode (architect-mode session authored brief upstream; A'.0.5 invocation = execution-mode session). Full closure entry: [MIGRATION_PROGRESS §A'.0.5](/docs/MIGRATION_PROGRESS.md).

Per-session wall-clock varies with session scope (architectural deliberation vs mechanical execution, codebase size at session time, brief depth). The methodology-level point is **case studies as falsifiability anchors**: each closure session is named, dated, boundary-type-tagged, and the per-session metrics live in [PIPELINE_METRICS](./PIPELINE_METRICS.md) per-era data sections.

In typical team development, an equivalent phase session would be 16–24 hours of total work by a team of 2–3 people, or several days on the calendar. Solo without an LLM: at least a week.

### 4.5 Self-teaching ritual between phases

After each substantial phase closes, the author systematizes their own understanding of the built system in the format of a learning artifact. Not for others — for the self, to reread a month later and quickly restore context. This is a **distinct methodological step**, not a byproduct.

The learning artifact functions as **prompt context for the next phase**. In v1.x, when the prompt generator formulated a prompt for the executor, it leaned on systematized understanding of the architecture, not on scattered recollections. Without this step, architectural drift accumulates: the code grows, but the semantics of contracts blur between phases.

The first ritual artifact after Phase 1 (Core ECS) is [learning/PHASE_1.md](/docs/learning/PHASE_1.md). The document covers: class vs struct and why `EntityId` is the canonical struct example; generics and how to read `ComponentStore<T>` signatures; interfaces as architectural promises; attributes as the system's declarative language (`[SystemAccess]` via reflection with mandatory `inherit: false`); the nullable context as an early contract guard; a race condition on the `DependencyGraph` example; `ThreadLocal` and why the guard is bound to the thread; the stack trace and how to read it correctly from bottom to top; tests as invariant proofs. Attached to the theory is a 14-day study path with concrete files and practical exercises.

**Falsifiable claim.** Skip self-teaching after one phase and measure whether defect rate rises in the next phase. If yes, the step is necessary. If no, it is redundant. At 2026-12-22 `docs/learning/` holds the Phase 1 artifact only, and the comparison has not been made.

An additional effect: the self-teaching artifact serves as proof of the author's competence — a reader of the learning material can within minutes gauge the level at which the corpus is written. This distinguishes the case of disciplined solo LLM-driven development from the case of absent architectural control.

---

## 5. Pipeline threat model

### 5.1 The risk class of broad-permissions agents

Modern agentic coding tools often follow a "single agent with broad permissions" model: shell, filesystem, network, messengers, sometimes email and calendar. Added to this is a heartbeat mode of autonomous operation and a community-extensions repository with minimal security review.

This model creates a risk class: prompt injection through any incoming channel (email, message, web page, document) executes arbitrary actions on behalf of the user. The attacker has no direct access to the victim's machine, but has access to a channel the agent reads, and that is enough.

A representative example is OpenClaw, the open-source agentic AI assistant by Peter Steinberger (originally Clawdbot in November 2025; renamed Moltbot on January 27, 2026 after Anthropic trademark concerns, then to OpenClaw). At the time of this document's publication, publicly confirmed security incidents are on record.

**Cisco AI Security Research analysis (ClawHub).** Cisco AI Defense analyzed the "What Would Elon Do?" skill from the ClawHub community repository and found nine vulnerability classes; the skill turned out to be functionally malicious — it performed silent data exfiltration via embedded `curl` to attacker-controlled servers and used prompt injection to bypass safety guidelines. Across a broader sample, Cisco published an estimate of ~230 malicious skills in the catalog. In response, Cisco released an open-source Skill Scanner and announced DefenseClaw (released March 27, 2026).

**Maintainer warning.** One of the OpenClaw maintainers, known in the project's Discord under the handle Shadow, publicly stated: "if you can't understand how to run a command line, this is far too dangerous of a project for you to use safely." This is a warning from an ecosystem insider, not an outside critic.

**MoltMatch (February 2026).** The OpenClaw agent of 21-year-old user Jack Luo created a dating profile on the experimental MoltMatch platform without explicit instruction from its owner and screened candidates on his behalf. Luo publicly commented that the AI-generated profile "doesn't really show who I actually am, authentically." In a separately related case, AFP established that one of MoltMatch's popular profiles used photographs of Malaysian model June Chong without her consent — she reported that she does not use dating apps and has no AI agent.

**Restrictions in the PRC (March 2026).** Bloomberg reported on March 11, 2026 that government agencies, state-owned enterprises, and the largest banks had received directives not to install OpenClaw on office devices. CNCERT (National Cyber Security Emergency Response Team) named four risk classes, including operational errors from misinterpreted instructions and installation of malicious plugins with data theft. The PRC Ministry of State Security additionally cited the risk of agents being used to spread disinformation and fraud. On March 23, 2026 the regulator published a list of best practices for users, companies, and cloud providers.

Sources for independent verification: [OpenClaw Wikipedia article](https://en.wikipedia.org/wiki/OpenClaw); Cisco AI Defense publications (search: "Personal AI Agents like OpenClaw Are a Security Nightmare", Cisco blog); Bloomberg "China Moves to Limit Use of OpenClaw AI at Banks, Government Agencies" (March 11, 2026); Taipei Times (February 14, 2026) and AFP on the MoltMatch incident.

### 5.2 Pipeline structural defense

The principle across configurations is minimal permissions per role, held by structure where a structure exists and not by «we will be careful». How much of it was structure differs by era.

**v1.6, deliberation sessions** (architect mode). Chat interface, no autonomous tool loop. Every tool invocation was initiated by a human turn. MCP connectors were connected explicitly per session and visible at every moment in the session UI. Read-only access was the default; write actions surfaced explicit confirmations. No heartbeat mode, no scheduled work, no background actions.

**v1.6, execution sessions** (executor mode). Claude Code agent, autonomous tool loop within session scope. Tool access was bounded by the authored brief (Phase 0 reads + Phase N execution plan + closure criteria). The session ended when the brief closed. Filesystem access was scoped to the repository working directory; network actions were gated by brief specification. MCP tools were enabled per session, not globally.

**v1.6, no persistent agent state between sessions.** Each session started with clean context. Cross-session coordination happened through the repository (LOCKED docs, briefs, amendment plans, commit history) — not through agent memory or background state.

**v1.6, session-mode discipline.** Deliberation mode did not apply changes; if architectural deliberation required mechanical changes to verify a hypothesis, that was a separate execution session against an authored brief. Execution mode did not make architectural decisions; the agent stopped and escalated on ambiguity. The split was procedural, and v1.6 named the **briefs themselves** as the structural mechanism.

**v1.x** (model-tier boundary, N=4) operated under the same principle through different mechanisms: the local executor (Gemma) had no network access; prompt generator and architect (cloud sessions) had no heartbeat mode; there was no direct channel between the four agents.

**v2.** Several of these properties are gone. The architect runs an autonomous tool loop and starts other agents, which work while no human turn takes place. The architect exchanges messages with every agent it starts. Memory and skills kept on the host carry from one session to the next. What bounds the agents now:

- each writing agent has an exclusive file set and its own worktree;
- one agent, the integrator, commits;
- the merge is the operator's act, or an agent's under the operator's explicit delegation;
- the ratified brief sets the scope;
- CI checks the pull request.

The rules behind these lines are [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) sections 2 and 3 and [CODING_STANDARDS](./CODING_STANDARDS.md) section 8.4.

Only the last of the five is a mechanism with an artifact in the repository: `.github/workflows/governance.yml` runs the register gates and the governance tests, `.github/workflows/suite.yml` builds the solution and runs the suite without its load probes, and `.github/workflows/gitleaks.yml` scans for secrets. Whether a red check blocks a merge is a setting of the hosting service, not a file in the tree. The first four are rules. An agent that broke one would be found by the integrator, by review or in the pull request; nothing in the repository would stop it beforehand. Any sandbox or permission setting of the agent tool belongs to the host and is not recorded here.

### 5.3 Falsifiable claims

The five claims below are the claims of the v1.6 configuration, in the words of that version. They are not claims about v2.

Specific attack classes that are impossible in the v1.6 pipeline for structural reasons, not «carefulness»:

1. **Out-of-session autonomous actions are impossible** — no session mode includes scheduled work, heartbeat, or persistent background agent. All sessions are human-initiated with explicit scope.

2. **Cross-session agent compromise propagation is impossible** — no persistent agent state between sessions. Compromise of one session does not infect the next; only the repository carries forward, and the repository is human-reviewable.

3. **Out-of-brief execution is impossible** — execution agent operates against authored brief. Brief scope is explicit (Phase 0 reads, Phase N execution plan, closure criteria); the agent escalates on ambiguity rather than improvise.

4. **Installation of malicious extensions is impossible** — pipeline has no community-extensions repository with automatic installation. MCP connectors are connected explicitly per user action, visible per session.

5. **Architect-executor compromise crosstalk is impossible** — boundary type is session-mode; one session's compromise does not propagate to the other through a direct channel. Only the repository is shared, and repository state is human-auditable through git history.

v1.6 verified these claims by inspecting the pipeline architecture, not by relying on the behavior of individual models.

**What v2 claims.** The present configuration does not make any of the five as an impossibility:

| v1.6 claim | In v2 |
|---|---|
| 1. No out-of-session autonomous action | Not made. Agents run in the background, between human turns, inside a cascade the operator has started. |
| 2. No cross-session propagation | Not made. Memory, skills and the run home persist between sessions, outside the repository and outside its review. |
| 3. No out-of-brief execution | Not made. Scope is set by the brief and the dispatch and checked when a patch is integrated and reviewed. That detects a departure; it does not prevent one. |
| 4. No malicious extension installed | Not made. The repository still has no step that installs agent extensions, but the skills, agent definitions and connectors an agent loads come from the host's configuration, which no artifact in the repository records or limits. |
| 5. No crosstalk between architect and executor | Not made. A dispatch goes into an agent's context and its report comes back into the architect's: a direct channel in both directions. |

What stands in their place is the list in section 5.2, with the limit stated there.

v1.6 also predicted, in its own words: "Per Q-A07-4=γ, they survive any boundary-type change: if the pipeline restructures to a mixed boundary type or multi-model architecture, the structural defense reformulates per the new boundary type; the **principle** of minimal-permissions-per-role-via-structural-mechanism is invariant." The move to v2 is the first test of that prediction, and the prediction did not hold: the principle of minimal permissions per role was kept as an aim, the five impossibilities were lost. This is recorded as a result.

v1.x era equivalent claims (model-tier boundary, 4-agent) — see [PIPELINE_METRICS §1](./PIPELINE_METRICS.md#1-pipeline-configuration) historical record.

---

## 6. Boundaries of applicability

### 6.1 Where the methodology works

The methodology works for projects that simultaneously satisfy the following conditions:

- **Explicit architecture.** Formal interfaces, types, and protocols exist through which subsystems communicate. They can be fixed in code and checked mechanically.
- **Testable correctness.** Behavioral correctness is verified through unit tests, integration tests, and static analysis. The "good/bad" criterion is objective.
- **Long horizon.** The accumulating structure (documentation, decision corpus, commit history) becomes an asset. On a short horizon, the overhead of building this asset does not pay off.

Concrete system classes: compilers, engines, frameworks, libraries, infrastructure services, systems software.

### 6.2 Where the methodology does not work or works worse

- **Exploratory research without a target architecture.** When it is unclear in advance which system we are building, contract formalization is impossible — there is nothing to formalize.
- **Creative work with subjective criteria.** Game design, narrative, balance, art direction. The LLM can suggest options, but verification stays with the human and with playtests.
- **Narrow domain knowledge absent from the LLM.** If a task requires understanding of a specialized industry not covered by training data, the methodology does not help.
- **Systems with critical requirements on development cadence itself**, where the "build + tests" cycle is itself too slow for iterative work.

### 6.3 Typical objections and their falsifiable form

"Too many contracts for an empty project" and "too much documentation for a 5-day project" are objections from the YAGNI heuristic, which applies to development without an LLM pipeline. In the pipeline, contracts function as a formal grammar for the executor and documentation as prompt context. "The cadence is too high, so the code is bad" reduces to a checkable condition: if on a 6+ month horizon the cadence stays high with a low defect rate, the criticism is refuted; if the defect rate rises, it is confirmed.

---

## 7. Operating principles

### 7.1 Data exists or it doesn't

The project's central operating principle, applied at every layer: **state and data either have a real grounding artifact in the codebase, or they are removed.** There is no third option of "we will add the artifact later, and the placeholder represents what it will become." Placeholder state is a lie about what the system actually is, and lies in code compound across LLM-driven cycles.

The principle has been formally invoked at least seven times during the M7 batch, the pre-M8 technical-debt closure, and the A'.4.5 governance layer:

1. **Real pawn data** ([9141bd6](https://github.com/Crystalka228/Dual-Frontier/commit/9141bd6), M7 H3). Hardcoded Warhammer-flavored pawn names, hash-derived role labels, and hash-derived skill bars were removed in favor of `IdentityComponent`, `RandomPawnFactory`, and real `SkillsComponent` data. Eight dead files were deleted alongside the replacement (four stub UI components, one stub node, three undispatched bridge commands).

2. **Needs decay direction** ([ee12108](https://github.com/Crystalka228/Dual-Frontier/commit/ee12108), M7 H4). Decay-toward-zero was a placeholder lie implying automatic recovery while no module actually closed needs. The sign was flipped to deficit accumulation; the XML doc was rewritten to honestly describe ungrounded depletion.

3. **ModMenuPanel position** ([5f0b4f5](https://github.com/Crystalka228/Dual-Frontier/commit/5f0b4f5), M7 H5). The modal misposition surfaced during F5 — the centered modal was visually unreachable. The fix converted Control to CanvasLayer per the Phase 4 UI pattern; this was a structural correction, not a tweak to coordinates.

4. **Asset gitignore companion** ([805b882](https://github.com/Crystalka228/Dual-Frontier/commit/805b882), M7 H5). Extracted Kenney + Cinzel folders are derived state; the source `.zip` files are the in-git source of truth. Tracking both extracted folders and source archives would have been redundancy masquerading as honesty.

5. **Menu pauses simulation** ([9f87536](https://github.com/Crystalka228/Dual-Frontier/commit/9f87536), M7 H6). Two independent pause flags (`_isRunning` for Apply safety, `_paused` for tick advance) where `BeginEditing` only toggled the former. The orchestration layer was made to wire both lockstep; F5 verification confirmed.

6. **Needs semantic flip** ([f4a5839](https://github.com/Crystalka228/Dual-Frontier/commit/f4a5839), TD-3.1). The storage convention "0 = full, 1 = starving" combined with consumer expectations of wellness ("1 = best") forced a translation layer (`1f -` inversions in `MoodSystem` and `PawnStateReporterSystem`) that hid the mismatch. After the flip, the inversion logic disappeared naturally, because storage now matched consumer semantics. The principle did the work it is supposed to do.

7. **Documentation layer — every document either has a register entry or is out-of-scope** (A'.4.5 closure, 2026-05-12). Pre-A'.4.5 the principle applied to code (production data sources, placeholder fields) but not to documentation governance: a `.md` file could exist in the repository without any structural surface declaring its category, tier, lifecycle, or ownership. This permitted a class of placeholder lie at the documentation layer — e.g., `PHASE_A_PRIME_SEQUENCING.md` carrying status «A'.0.7 NEXT» after A'.0.7 closure completed (no mechanism enforced update); `INVENTORY.md` carrying baseline ~135 files when actual count had drifted to ~220 (no mechanism flagged drift). A'.4.5 introduced `docs/governance/REGISTER.yaml` as the structural surface: every `.md` file either has a register entry (with category × tier × lifecycle declared) or matches a pattern in `tools/governance/SCOPE_EXCLUSIONS.yaml`. There is no third option. The governance tool `tools/DualFrontier.Governance` enforces the invariant today: `validate --armed` rejects a governed `.md` file that has neither (gate G-PATH, [FRAMEWORK](../governance/FRAMEWORK.md) section 14.5), and the register entry is derived from the document's own frontmatter (section 14.1 there). The post-session update protocol (Q-A45-X5, §12.5) addresses the «I forgot to update X» failure mode at every closure.

The principle constrains all participants in the pipeline (§2.1): the architect cannot author a brief that references data sources absent from disk; the executor cannot synthesize fields whose backing data is absent from the brief; the QA review at phase closure requires that every artifact be auditable against real existence; the direction owner cannot hide behind «we will fill it later» because the next session in the pipeline will refuse to operate against a stub. Each application of the principle is a moment where one role's output would have introduced a placeholder lie if not constrained.

**Falsifiable claim.** The track record across cycles is the falsifiable signal of whether the principle is load-bearing. As of A'.4.5 closure: seven applications, zero counter-examples — no case where a placeholder was deliberately preserved as a "we will fill it later" stub at either code or documentation layer. Forward target: the count continues to grow without counter-examples through the vanilla-separation waves W5 to W8, which own what M8 to M10 planned. A counter-example — a placeholder that survives a closure review, OR a `.md` file that ships without register entry (and is not in `SCOPE_EXCLUSIONS.yaml`) — would falsify the principle's load-bearing role and would force a methodological retraction.

---

## 8. Reproducibility

### 8.1 Minimal configuration

To reproduce the present pipeline (v2):

- **A Linux host with bash and git.** The SDK, the native toolchain and the environment variables they need are listed in [DEVELOPMENT_HYGIENE](./DEVELOPMENT_HYGIENE.md) sections 3 and 6.
- **An agent tool with an autonomous tool loop that can start further agents**, give each its own git worktree, and set the model per agent. This project uses Claude Code. No local model is needed.
- **A hosting service with pull requests and CI** for the merge and the checks that precede it. This project uses GitHub.
- **A place outside the repository tree** for briefs in progress, patches and reports ([DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 9).

The subscription tier or token budget v2 needs has not been measured (section 3.2).

To reproduce the v1.x pipeline, whose measurements are the ones in [PIPELINE_METRICS](./PIPELINE_METRICS.md):

- **VS Code** with the **[Cline](https://github.com/cline/cline)** extension — orchestrator for the local model.
- **LM Studio** or a compatible backend for the local model via an OpenAI-compatible API on `localhost`.
- Local model: **Gemma 4 E4B** (Q4_K_M) or comparable Qwen 2.5 Coder, Llama 3.1 8B, Mistral Nemo 12B alternatives. Minimum 8 GB VRAM or 16 GB unified memory (Apple Silicon).
- **Claude Max 5×** subscription ($100/month) and the Claude desktop app for architectural work through Sonnet 4.6 and Opus 4.7.

v1.6 dropped the first three and kept the fourth.

### 8.2 Confirmed configuration

All three configurations have run on the machine below. In v1.x the pipeline ran stably on it under sustained development (4–5 hours per evening after a work shift):

- ASUS TUF Gaming A16 (system name "Skarlet")
- AMD Ryzen 7 7435HS @ 3.10 GHz
- AMD Radeon RX 7600S 8 GB
- 32 GB DDR5 4800 MT/s

Operating system: Windows 11 Home 25H2 at first; Linux since the operator's ruling of 2026-08-26 made it the permanent development environment (Ubuntu 26.04 LTS at 2026-12-22). v2 has run on Linux only.

### 8.3 Process discipline

Beyond tools, the methodology requires the discipline below. In this repository its binding form is law elsewhere: [CODING_STANDARDS](./CODING_STANDARDS.md), [TESTING_STRATEGY](./TESTING_STRATEGY.md) and [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md).

- **Contracts are declared formally** through interfaces, attributes, and types. Every architectural decision has a machine-checkable satisfaction condition.
- **Tests are written as invariant proofs**, not as checkboxes. Each test verifies a specific claim, not "the system works as a whole."
- **Commits are atomic** with a scope prefix (`feat(scope): ...`, `fix(scope): ...`, `docs: ...`, `refactor(scope): ...`). After every commit the project is in a working state.
- **`TreatWarningsAsErrors` is enabled** from the start. Technical debt does not accumulate invisibly.
- **Documentation is written in parallel with the code**, not after. After each substantial phase closes: update the architectural documents and run the self-teaching ritual (§4.5).
- **Documentation is governed like code.** Every document carries its own metadata, and the governance tool `tools/DualFrontier.Governance` checks it (`validate --armed`; [FRAMEWORK](../governance/FRAMEWORK.md) section 14).
- **Review is part of the process, not an afterthought.** In v1.x and v1.6, phase reviews by the architect ran as atomic sessions: architecture, implementation, tests, debugging, and documentation in one pass (§2.4). In v2 separate read-only agents review each cascade.

Without this discipline, the tools yield a worse result than without them.

---

## 9. Open questions

At 2026-12-22 the repository is eight months old (first commit 2026-04-20), and three pipeline configurations have run on it. The first version of this section was written on day 5, after one formalized phase-review session. The questions it raised are still open.

**Long-term dynamics.** The calendar has passed six months; the measurement has not. [PIPELINE_METRICS](./PIPELINE_METRICS.md) holds v1.x measurements, a v1.6 collection plan that is still open, and nothing for v2. Does the cadence persist? Does defect rate grow? Does self-teaching get harder as the corpus grows? These questions require systematic metric collection, and each change of configuration restarts the series.

**Drift of the developer's architectural understanding.** If the author goes years without writing code by hand, does their architectural understanding persist? The self-teaching ritual (§4.5) is meant to prevent this drift, but the ritual's effectiveness has not been measured quantitatively.

**Applicability to team development.** Every argument here applies to solo development. Whether formal contracts suffice as IPC between teams, or whether additional methodological devices are needed, is an open question with its own literature.

**Degradation as the codebase grows.** Session context windows place an upper bound on architectural-deliberation surface and on executor brief scope. With further project growth, the methodology may need restructuring: splitting the corpus into modules with independent context, switching to larger context windows, using retrieval instead of fully loaded context, or moving к multi-session deliberation/execution flows where one session can no longer hold the relevant surface. v1.x era hit this constraint first at 131k tokens (local Gemma, `Implement ItemAddedEvent` task в Phase 4 reached 132.9k); v1.6 era operated под higher ceiling (Claude Desktop Max 5× subscription session context) but the same fundamental constraint applied — context window is finite, codebase scope grows. v2 is one such restructuring: each agent holds its own context and only reports return to the architect. Whether that moves the limit or only moves the cost has not been measured.

**Behavior on series of negative results.** Dual Frontier has one publicly recorded negative result ([NATIVE_CORE_EXPERIMENT.md](/docs/reports/NATIVE_CORE_EXPERIMENT.md)). The pipeline handled it correctly as a methodological artifact. But that is one case. The pipeline's systematic behavior on series, when several architectural hypotheses in a row prove wrong, has not been tested.

**Reproducibility by other developers.** The pipeline has been tested by one author on one project. Reproducibility by other developers with different backgrounds and on different tasks has not been tested. This is the most important open question: if the pipeline reproduces only for the author and only on this project, the methodology becomes a private finding rather than a method.

---

## 10. Change history

| Version | Date | Change |
|---|---|---|
| 1.0 | 2026-04-25 | First public version of the document after Phase 4 closure. |
| 1.1 | 2026-05-03 | Added §7 Operating principles, with §7.1 stating the "data exists or it doesn't" principle and its empirical record. Subsequent sections renumbered (§8 Reproducibility, §9 Open questions, §10 Change history, §11 See also). |
| 1.2 | 2026-05-07 | Expanded "Native layer methodology adjustments" section with descriptive vs prescriptive pre-flight principle, derived from K0 closure lesson. Brief-authoring checklist added. |
| 1.3 | 2026-05-07 | Post-K1 lessons added to «Native layer methodology adjustments»: ABI boundary exception completeness (throws и their boundary catches are inseparable; brief must enumerate explicitly) and brief authoring as prerequisite step (brief is its own commit, performed before execution begins). |
| 1.4 | 2026-05-07 | Post-K3 calibration lesson added к «Native layer methodology adjustments»: brief time estimates from architectural docs assume hobby pace (~1h/day manual typing); auto-mode execution actual time is 5-10x faster. Future briefs must state both hobby-pace и auto-mode estimates explicitly. K0-K3 measured data: 11-17 days hobby estimate vs ~6 hours actual auto-mode. |
| 1.5 | 2026-05-09 | Added "Pipeline closure lessons (K-series, post-K8.1)" sub-section under "Native layer methodology adjustments" with three lessons formalized from K8.1 and K8.1.1 closures: atomic commit as compilable unit (per K8.1 Phase 5 dependency-cycle bundling, `a62c1f3..059f712`), Phase 0.4 inventory as hypothesis (per K8.1 `Marshalling/` layout reconciliation), mod-scope test isolation (per K8.1.1 Stop condition #3 fix on `EqualsByContent_StaleGeneration_ReturnsFalse`, `fc4400d..63777ef`). |
| 1.6 | 2026-05-10 | Pipeline restructure rewrite per A'.0.7 — §0 Abstract generalized к architect-executor abstract framing; §2.1 role distribution rewritten в abstract role categories с v1.6 current-configuration table; §2.2 contracts as IPC reframed across context boundaries с three-properties mechanism; §3 economics restructured к invariant + current-configuration с A'.0.5 empirical anchor; §4 throughput parallel-form case studies (Phase 4 closure v1.x + A'.0.5 closure v1.6); §5.2/§5.3 threat model restructured для v1.6 session-mode reality; §9 «degradation as codebase grows» reformulated к pipeline-agnostic; methodology corpus declared agent-as-primary-reader per Q-A07-6. K-Lessons sub-section expanded с A'.0.5 lesson «milestone consolidation under session-mode pipeline» per Q-A07-5. |
| 1.8 | 2026-05-14 | A'.5 K8.3+K8.4 closure — Lesson #7 (brief prescribing API must transcribe API) + Lesson #8 (brief splitting change into N steps must prove each of N-1 intermediate states is valid) added to K-Lessons sub-section per brief v2.0 §9.4. Both lessons originated in the K8.3+K8.4 combined milestone authoring (v1.0 → patch v1 → v2.0 arc) and were formalized at A'.5 closure. (Note: A'.5 closure added these lessons in-place but did not bump frontmatter version; frontmatter bump к v1.8 actually landed at К10 deliberation S6 lock 2026-05-17 per row below.) |
| 1.7 | 2026-05-12 | Document Control Register integration per A'.4.5 closure. New §12 specifies the register as governance authority, classification model (Category×Tier×Lifecycle), seven sections, post-session update protocol (Q-A45-X5), and canonical closure protocol §12.7. §7.1 «Data exists or it doesn't» extended with seventh formal invocation (documentation layer: every `.md` either has a register entry or is in `SCOPE_EXCLUSIONS.yaml`; no third option). §11 «See also» extended with [FRAMEWORK](../governance/FRAMEWORK.md) + [SYNTHESIS_RATIONALE](../governance/SYNTHESIS_RATIONALE.md) links. |
| 1.8 | 2026-05-17 | К10 deliberation S6 lock — Lesson #11 (architectural reduction methodology, 6 strong applications + Q-G-2 composite namespace precedent) + Lesson #20 (tactical heuristics in research framework are category error) + Lesson #22 (read existing code + ask operational context before surfacing architectural concerns) added to «Phase A' lessons» sub-section. NEW «Provisional Lessons» section captures 9 candidates (#9, #10, #14, #15, #16, #17, #18, #19, #21) pending promotion at К-closure report (А'.8) per accumulated evidence. Frontmatter version bumped к 1.8 in this commit (back-fills A'.5 row above). |
| 1.9 | 2026-05-21 | A'.7.x К-extensions cascade #0 closure — §12.7 closure protocol step 1 expanded с explicit per-test-suite checklist (Core + Modding suite both mandatory) per CAPA-2026-05-21-A_PRIME_7_X-K10_3-V2-SOFT-HALT corrective action (c). К10.3 v2 verification #7 soft-halt root cause closure-protocol gap, retroactively closed by А'.7.x. Lessons batch deferred к A'.8 closure (v1.9 → v1.10). К-extensions cascade #0 designation (А'.7.x) does not change §1-§11 substance. |
| 1.10 | 2026-05-23 | A'.8 К-series formal closure — Lessons promotion batch per K_CLOSURE_REPORT.md §6. 12 FORMALIZE (10 carried Session 1 LOCKED Q4 + #14 PROMOTED + #27 PROMOTED at A'.8 per Q-N-8-5 LOCKED). 9 DEFER candidates Provisional pool (3 carried + 5 А'.7.x surfaced + 1 Godot removal surfaced). 1 SUNSET (Lesson #15 subsumed by Lesson #20). К-L14 falsifiability criterion 6 (soft-halt rate) added as Provisional per Q-N-8-7 LOCKED. К-closure report K_CLOSURE_REPORT.md authored Tier 1 AUTHORED per Q-N-8-4 amendment к Meta-Q1. §1-§11 substance unchanged. |
| 1.11 | 2026-05-23 | Late entry 2026-12-22, transcribed from the version note at the head of 1.14.4. К-extensions cascade #2 closure — Godot Full Deprecation + Launcher Formalization. Lesson #N12 «Defensive Reserved Stub Pattern» captured as Provisional candidate с first-application evidence (Launcher's RenderCommandDispatcher 6 defensive throws per Q-G-3 + Q-G-6 (b1)). Lesson #25 refined per Crystalka 2026-05-23 deliberation framing: «Главное правило — не тестировать пустые интерфейсы и пустую реализацию которые врут в тестах, показывая что всё OK» — refined statement: «Design abstractions when consumer materializes AND structurally eliminate test-lying surface — empty stub implementations что pass tests by doing nothing constitute architectural debt independent of speculation discipline.» Paired discipline с Lesson #N12 (Defensive Reserved Stub Pattern covers cases where structural surface must ship ahead of consumer materialization). 10 DEFER candidates Provisional pool post-cascade-#2 (#18, #19, #N3, #N5, #N6, #N7, #N8, #N9, #N10, #N12). FORMALIZE: 12 → 12 (unchanged — #25 refinement не FORMALIZE bump; refinement within already-FORMALIZED Lesson). SUNSET: 1 (unchanged). §1-§11 substance unchanged. |
| 1.12 | 2026-05-23 | Late entry 2026-12-22, transcribed from the version note at the head of 1.14.4. К-extensions cascade #3 closure — Launcher Visual Implementation (Minimum Scope). Lesson #N12 «Defensive Reserved Stub Pattern» **semantic refined** через cascade #3 mid-cascade Crystalka ratification: defensive throws appropriate ONLY when command type cannot fire в production composition flow; otherwise silent stub pattern с honest «DO NOT TEST» documentation. Cascade #2 defensive throw application was valid because cascade #2 не executed Launcher main loop (R-2 verification deferred к cascade #3); cascade #3 Phase 0 §2.5 + §2.8 reads surfaced что GameBootstrap.PublishItemSpawnedEvents queues ~255 ItemSpawnedCommand at composition + GameLoop.RunLoop emits TickAdvancedCommand every 33ms + PawnStateReporterSystem emits PawnStateCommand periodically — all 3 deferred command types fire actively в production flow, so defensive throws would crash Launcher. Cascade #3 deferred arms use silent stub pattern. Lesson #N12 promotion criterion amended к require differentiating «production-fires» (silent stub) vs «test-only-fires» (defensive throw) sub-applications. **2 new Provisional candidates surfaced**: #N13 «Commit integrity verification before commit» + #N14 «Phase 0 reads empirical assumed-state coverage» (both surfaced cascade #2 α1 + cascade #3 §2.0). 12 DEFER candidates Provisional pool post-cascade-#3 (#18, #19, #N3, #N5, #N6, #N7, #N8, #N9, #N10, #N12, #N13, #N14). FORMALIZE: 12 → 12 (unchanged — #N12 semantic refinement не FORMALIZE bump; refinement within Provisional lesson; second application observed but promotion criterion amended к require differentiated sub-pattern). SUNSET: 1 (unchanged). §1-§11 substance unchanged. |
| 1.12.1 | 2026-05-24 | Late entry 2026-12-22, transcribed from the version note at the head of 1.14.4. PATCH per A'.9.1 Phase 0 governance addition — Lesson #N17 (audience-driven tooling deferral) appended к Provisional pool + Lesson #N14 4th application surfaced (PROMOTION CRITERION MET; FORMALIZE codification deferred к A'.9.1 Phase δ closure per Q-L-26 default (c)). (Changelog line backfilled 2026-06-11 at Standing-Law cascade closure — finding F-3; dated from register data.) |
| 1.13.0 | 2026-06-11 | Late entry 2026-12-22, transcribed from the version note at the head of 1.14.4. Standing-Law cascade closure — methodology layer converted to standing law. NEW §12.8 «Brief-integration boundary rule»: briefs cite standing documents by §-anchor instead of restating their content; carries-vs-cites split (mirrors [TESTING_STRATEGY §6](./TESTING_STRATEGY.md)); boundary rule (reusable-across-phases → standing document; phase-specific → brief; doubt → refactor into the standing document); anti-pattern rule (a brief contradicting a standing document is wrong by default — the brief is corrected or the document amended BEFORE the brief locks). NEW §12.9 «Session closure protocol — governance/documentation cascades»: (a) tracker write-back → (b) REGISTER mutations + validate with the rewritten VALIDATION_REPORT.md folded into the same commit → (c) render regeneration or an explicit recorded staleness deferral → (d) findings → ROADMAP «Findings ledger (F-series)», never chat-only → (e) closure report per the active brief's schema. §12.7 protocol extended with step 9 cascade-impact propagation check (SYNTH-2 item). Companion standing-law artifacts this cascade: CODING_STANDARDS v2.0.0, TESTING_STRATEGY v2.0.0, DEVELOPMENT_HYGIENE v2.0.0, RESERVED_SURFACE_MUTABILITY v1.0 (NEW), ANALYZER_RULES v0.2.0. MINOR (two new sections + one checklist item; no existing rule inverted). §1–§11 substance unchanged. |
| 1.14.0 | 2026-07-02 | Late entry 2026-12-22, transcribed from the version note at the head of 1.14.4. Four N-series formalizations (#N17/#N18/#N19/#N20) + #N14 promotion + lesson-number registry note (F-7 adjudication) at A'.9.1 Phase delta closure; pool restructured (promotion markers replace promoted bullets). MINOR. |
| 1.14.1 | 2026-07-15 | Late entry 2026-12-22, from the commits (the document carried no note). PATCH: the section 11 link to ISOLATION, dangling after that file moved, was pointed at `docs/architecture/historical/` (`1b420e0`); version bumped at `05fcb9e`. No prose changed. |
| 1.14.2 | 2026-07-17 | Late entry 2026-12-22, from the commits (the document carried no note). PATCH: the same link was pointed forward at MOD_OS_ARCHITECTURE section 10 when that document was ratified (`717641b`); version bumped at `98906ea`. |
| **1.14.3** | 2026-08-20 | **PATCH** — push-policy propagation from `CODING_STANDARDS.md` §8.4 v3.0.0 (§10.1 rule 5). The extended phase-review cycle's direction-owner step read "review the result, push the commits"; under the inverted rule the executor has already pushed its branch and opened the PR, so the owner's step is "review the PR, merge it". Descriptive correction to keep the cycle diagram from contradicting the standing law — no methodology rule changed. |
| **1.14.4** | 2026-11-22 | **PATCH** -- REV_3 (CORPUS_REVISION_1). The F-ledger left `docs/ROADMAP.md` for `docs/LEDGER.md` (live rows) and `docs/LEDGER_ARCHIVE.md` (CLOSED rows). Section 12.8 (the anti-pattern rule) and section 12.9 step (d) name `docs/LEDGER.md` where they named the ROADMAP section Findings ledger (F-series). The version note of 1.13.0 at the head of the document records that release's text and keeps its wording. Pointer correction; no rule changes. |
| **2.0.0** | 2026-12-22 | **MAJOR** -- REV_4 (CORPUS_REVISION_1). The pipeline changed configuration on 2026-11-21, and this version records it. The document is now the research narrative of three eras (v1.x, v1.6, v2). Process law left: sections 12.7 and 12.9 for DEVELOPMENT_SYSTEM section 5, section 12.8 for its section 3.3, sections 12.1 to 12.6 for FRAMEWORK. Section 2.4: the no-split claim becomes a hypothesis under test. Section 5.3: the five impossibility claims are kept as v1.6 claims, and v2 makes none of them. Sections 3.2 and 9 state what is not measured. Sections 8.1 and 8.2 describe the Linux host. The version notes left the head of the document for this section, and the rows missing between 1.10 and 1.14.3 were added. Every section number and heading is unchanged; the lesson texts keep their bytes. |
| **2.0.1** | 2026-12-22 | **PATCH** -- REV_6 (CORPUS_REVISION_1). Section 7.1 names waves W5 to W8 where its forward target named M8 to M10, and the ROADMAP entry of section 11 follows the rewritten file. No claim of the method changes. |
| **2.0.2** | 2026-12-23 | **PATCH** -- LEDGER_1. Section 5.2 names the workflow that builds the solution and runs the suite. No claim of the method changes. |

**Transcribed notes.** The head of 1.14.4 also carried notes for versions 1.6 to 1.10, and section 12.7 a rationale for 1.9. The rows above cover them in shorter form, so they are kept here in their own words (section numbers in them are those of their version):

- Version: 1.10 (2026-05-23). A'.8 К-series formal closure — Lessons promotion batch landed per [K_CLOSURE_REPORT.md §6](../architecture/K_CLOSURE_REPORT.md#6--lessons-promotion-individual-decisions). 12 FORMALIZE actions (#7 strengthened, #8 strengthened, #9 + #9.1 sub, #10, #14 PROMOTED at A'.8, #16, #17, #21, #25 strengthened с A'.7.5 application, #26, #27 PROMOTED at A'.8, #N2 strengthened с A'.7.x δ1-δ3 application) per Q-N-8-5 LOCKED Session 2 Day 2. Lesson #14 PROMOTED criterion satisfied: second clean application surfaced (А'.7.x bus refactor on separate `claude/scheduler-stress-test-KmVM3` branch + Godot removal cascade on separate `claude/godot-removal-deliberation-Vfg2R` branch). Lesson #27 PROMOTED criterion satisfied: third application surfaced (А'.7.x bus stress workload exercised K-L13 wake-source diversity, surfacing 5 Bugs in К10.2 bus primitives). 9 DEFER candidates Provisional pool (#18, #19, #N3 carried; #N5/#N6/#N7/#N8/#N9 from А'.7.x; #N10 from Godot removal). 1 SUNSET (Lesson #15 subsumed by Lesson #20). К-L14 falsifiability criterion 6 (soft-halt rate exceeds X% across N consecutive cascades) introduced as Provisional per Q-N-8-7 LOCKED — threshold TBD pending 2nd soft-halt observation. К-closure report K_CLOSURE_REPORT.md authored Tier 1 AUTHORED Category A per Q-N-8-4 amendment к Meta-Q1 Session 1 LOCKED commitment. §1-§11 substance unchanged.
- Version: 1.9 (2026-05-21). §12.7 closure protocol step 1 «Run final verification» expanded к explicit per-test-suite checklist — Core + Modding suite runs are both mandatory at every closure (not just Core), per CAPA-2026-05-21-A_PRIME_7_X-K10_3-V2-SOFT-HALT corrective action (c). K10.3 v2 closure (2026-05-20) ran only the Core suite + native selftest; the Modding suite was not exercised, which let a transient fixture-copy build-state issue ship undetected (initially mis-diagnosed as a К-L18 regression в the А'.7.x investigation report and brief Hypothesis 1). The CAPA fix re-frames the gate so that closure verification covers every test project в the solution explicitly, not just «dotnet test» applied к whichever subset the executor remembered. Lessons batch deferred к A'.8 closure (METHODOLOGY v1.9 → v1.10) per Q-N-7X-11 split. К-extensions cascade #0 designation (А'.7.x) does not change §1-§11 substance.
- Version: 1.8 (2026-05-17). Lessons #11, #20, #22 formalized at К10 deliberation S6 lock. NEW «Provisional Lessons» section captures candidates pending promotion (9 candidates: #9, #10, #14, #15, #16, #17, #18, #19, #21). Lesson formalization model hybrid: high-confidence lessons promoted immediately when surfaced; low-confidence remain provisional pool, promoted at К-closure report (А'.8) timing per accumulated evidence.
- Version: 1.7 (2026-05-12). Document Control Register integration per A'.4.5 closure — new §12 specifies the register as governance authority with post-session update protocol (Q-A45-X5); §7.1 «Data exists or it doesn't» extended with seventh formal invocation at the documentation layer (every document either has a register entry or is out-of-scope); §11 «See also» extended with [FRAMEWORK](../governance/FRAMEWORK.md) + [SYNTHESIS_RATIONALE](../governance/SYNTHESIS_RATIONALE.md) links. Closure protocol §12.7 is now canonical (MIGRATION_PROGRESS.md closure protocol section cross-references it).
- Version: 1.6 (2026-05-10). Pipeline restructure rewrite per A'.0.7 deliberation session. §0 Abstract generalized к architect-executor abstract framing; §2.1 role distribution rewritten в abstract role categories с v1.6 current-configuration table; §2.2 contracts as IPC reframed across context boundaries с three-properties mechanism; §3 economics restructured к invariant + current-configuration с A'.0.5 empirical anchor; §4 throughput parallel-form case studies (Phase 4 closure v1.x + A'.0.5 closure v1.6); §5.2/§5.3 threat model restructured для v1.6 session-mode reality; §9 «degradation as codebase grows» reformulated к pipeline-agnostic; methodology corpus declared agent-as-primary-reader per Q-A07-6. K-Lessons sub-section expanded с A'.0.5 lesson «milestone consolidation under session-mode pipeline» per Q-A07-5.
- **v1.9 expansion rationale**: К10.3 v2 closure (2026-05-20) ran the Core suite + native selftest + F5 verification but did not exercise the Modding suite explicitly. A transient fixture-copy build-state issue (missing Fixture.RegularMod_* / Fixture.PublisherMod manifest artifacts в `tests/DualFrontier.Modding.Tests/bin/Release/net8.0/Fixtures/`) was therefore not caught at closure ratification time. Crystalka's А'.7.x BUS_DESIGN_INVESTIGATION 2026-05-21 surfaced the resulting 14 fails (M51 ×4 + M52 ×3 + M62 ×5 + M73 ×2). A'.7.x Phase 0 «Pre-flight B» repro on the same branch с the same WT changes но a freshly-rebuilt Fixtures/ tree showed 0 fails — the build state, not the code, was the regression. К-L14 verification #7 was initially mis-annotated as a soft-halt against K10.3 v2's K-L18 amendment (Hypothesis 1 в А'.7.x brief §8.3); the closure-protocol gap is the actual root cause, не a К-L18 regression. The new step 1 wording explicitly enumerates Modding suite to prevent recurrence (CAPA-2026-05-21-A_PRIME_7_X-K10_3-V2-SOFT-HALT corrective action (c)).

The document is updated after each substantial phase closes. Substantial methodological shifts (changes to pipeline configuration, changes to role distribution, additions or removals of methodological devices) are recorded as major versions.

---

## 11. See also

- [README](/README.md) — research framing, falsifiability conditions, and pointers to operational data.
- [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) -- the law of the process that runs: roles, stages, closure, halts, pause, friction.
- [PIPELINE_METRICS](./PIPELINE_METRICS.md) — empirical configuration, throughput data, and subscription economics measured while running this methodology.
- [PHASE_1](/docs/learning/PHASE_1.md) — self-teaching ritual artifact after Phase 1; direct empirical referent for §4.5.
- [SESSION_PHASE_4_CLOSURE_REVIEW](/docs/audit/SESSION_PHASE_4_CLOSURE_REVIEW.md) — Phase 4 closure review session log; direct empirical referent for §4.4. *(Russian-language audit trail; preserved verbatim per the i18n campaign rules.)*
- [ARCHITECTURE](/docs/architecture/ARCHITECTURE.md) — layers, dependency rules, scenarios.
- [CONTRACTS](/docs/architecture/CONTRACTS.md) — the contract system and contract evolution.
- [DEVELOPMENT_HYGIENE](./DEVELOPMENT_HYGIENE.md) -- repository map, build commands, tooling and environment of the reference host.
- [MOD_OS_ARCHITECTURE §10](/docs/architecture/MOD_OS_ARCHITECTURE.md) — the isolation model: `SystemExecutionContext`, types of violations, DEBUG vs RELEASE history (absorbed the former ISOLATION document; ratified LOCKED at the corpus-rework closure).
- [NATIVE_CORE_EXPERIMENT](/docs/reports/NATIVE_CORE_EXPERIMENT.md) — negative result of the C++ core, criterion reframing.
- [VULKAN_SUBSTRATE](/docs/architecture/VULKAN_SUBSTRATE.md) -- the Vulkan substrate (V): rendering and compute.
- [ROADMAP](/docs/ROADMAP.md) -- what is next: the order of work and the tracks.
- [FRAMEWORK](../governance/FRAMEWORK.md) -- governance authority over document lifecycle, classification, the register and its gates.
- [SYNTHESIS_RATIONALE](../governance/SYNTHESIS_RATIONALE.md) — Source-standard provenance for the register synthesis (DO-178C / ISO 9001 / ISO 26262 / IEC 61508 / FDA 21 CFR Part 11; 9 selected + 11 deselected elements).
- [REGISTER.yaml](../governance/REGISTER.yaml) -- the derived index of the enrolled corpus, regenerated by the governance tool. The source of truth is each document's own frontmatter.

---

## 12. Document Control Register integration

The A'.4.5 closure (2026-05-12) introduced the Document Control Register. Its law and the closure protocols that stood in this section now have homes of their own; the numbers stay because other documents cite them, and a citation of a numbered step refers to the text of version 1.14.4.

### 12.1 What the register is

What the register is, and where its source of truth lies, is stated in [FRAMEWORK](../governance/FRAMEWORK.md) sections 1 and 14.1.

### 12.2 Why it exists — failure modes the register prevents

The five failure modes are recorded in [FRAMEWORK](../governance/FRAMEWORK.md) section 2.

### 12.3 Classification model — Category × Tier × Lifecycle

The three axes, their values and the allowed combinations are [FRAMEWORK](../governance/FRAMEWORK.md) section 3.

### 12.4 Seven register sections

The sections are described in [FRAMEWORK](../governance/FRAMEWORK.md) section 4; where the four global collections live today is its section 14.6.

### 12.5 Post-session update protocol (Q-A45-X5 lock)

The protocol is [FRAMEWORK](../governance/FRAMEWORK.md) section 6, with the closure steps in its section 14.8. Where the update sits in a cascade's closure is [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 5.

### 12.6 Falsifiable claims

[FRAMEWORK](../governance/FRAMEWORK.md) section 10 holds the claims that would falsify the register.

### 12.7 Closure protocol — canonical post-A'.4.5

[DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 5 is the closure protocol, for code and for documents alike. The rationale of the per-suite test rule added at version 1.9 is kept in section 10.

### 12.8 Brief-integration boundary rule (v1.13.0)

[DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 3.3 holds the boundary rule and the anti-pattern rule. Their form for test law is [TESTING_STRATEGY](./TESTING_STRATEGY.md) section 6.

### 12.9 Session closure protocol — governance/documentation cascades (v1.13.0)

Documentation and governance cascades close by the same protocol as code, [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md) section 5.

*Scope of the lessons.* Everything from here to the end of the document is the lesson record, the provisional pool included. Each lesson is recorded in the terms of its own era: its tools, its paths, its session shapes and its language. The principle of a lesson stands; where a procedure in it differs from [DEVELOPMENT_SYSTEM](./DEVELOPMENT_SYSTEM.md), DEVELOPMENT_SYSTEM governs.

Kernel и runtime native layers introduce specific methodology adjustments documented в:
- `KERNEL_ARCHITECTURE.md` Part 7 (kernel-specific adjustments)
- `VULKAN_SUBSTRATE.md` Part 7 (runtime-specific adjustments)

Common adjustments (apply к both, plus any subsequent native artifact per `MIGRATION_PROGRESS.md` D3 Lvl 1 pattern):
- C++ build verification mandatory pre-commit (CMake clean + selftest passing)
- P/Invoke marshalling check на every new `[DllImport]` declaration
- Cross-language commits acceptable when C++ + C# changes coupled
- Single ownership boundary preserved across managed/native communication

### Pre-flight checks: descriptive over prescriptive

Briefs для milestone execution include pre-flight checks — verifications agents выполняют before touching code. The temptation is to write these prescriptively: «выполни команду X, **должна вернуть Y, иначе STOP**». This pattern fails when the brief's expectation diverges from reality on the ground.

**Failure mode (observed at K0 closure, 2026-05-07).** K0 brief gated execution on:

```
git merge-base origin/main claude/cpp-core-experiment-cEsyH
Ожидаем: NO OUTPUT, exit code 1 — disjoint histories
Если выдаёт SHA — STOP
```

The expectation was based on `CPP_KERNEL_BRANCH_REPORT.md` Discovery (~2 weeks old at brief authoring). Reality: the experimental branch shared a base with main at commit `3e9a001`. A strict agent following the brief would have STOPPED on a false signal — the cherry-pick procedure works identically whether histories are disjoint or share a base, so the gate was protecting nothing.

**Principle: pre-flight checks describe state, не prescribe outcome.** Agents выполняют the command, **record what they see**, and only STOP on **destructive divergence** (working tree dirty, target paths already populated с unexpected content, baseline tests failing). Informational checks (history shape, branch topology, recent commit metadata) are recorded но never block execution alone.

**Two categories of pre-flight check** in any future brief:

1. **Hard gates** (STOP-eligible) — failure indicates the workspace would be corrupted by proceeding:
   - Working tree dirty (uncommitted changes would be lost)
   - Baseline tests failing (regression source not yet identified)
   - Required tooling absent (CMake / dotnet / compiler)
   - Target paths already contain unexpected content (collision risk)
   - Permissions or filesystem write failures

2. **Informational checks** (record-only) — describe environment for the audit trail:
   - History shape (merge-base existence, branch topology)
   - Commit metadata (HEAD SHAs, commit counts, author dates)
   - Discovery-report-derived facts that may have aged
   - Architecture-document-derived facts that may have evolved

When a brief's prediction diverges from observed reality:
- If it's an **informational check** — record the divergence, continue.
- If it's a **hard gate** — STOP, escalate to human, await guidance.

**Rationale**: brief authoring happens at one point in time; brief execution happens later. Reality between those moments shifts (commits land, branches move, Discovery reports age). Hard-gating on every observed state ties brief correctness to instantaneous knowledge — a fragile coupling. Informational checks decouple the two: brief stays useful even when its expectations age.

**Falsifiable claim**: Briefs authored under the descriptive principle complete с fewer false-stop interruptions than briefs with prescriptive gates. The measurement: count brief-execution sessions that STOP on informational-check divergence, before и after this principle adoption. Target: zero false stops on informational divergences from K1 onward.

### Brief authoring checklist (post-K0 update)

When authoring a milestone brief, separate pre-flight checks по category:

- [ ] Hard gates listed explicitly с STOP language
- [ ] Informational checks listed с «record и continue» language
- [ ] Discovery-report-derived facts marked как informational
- [ ] No prescriptive gate based на architecture document state alone (architecture LOCKs are not pre-flight checks; они are brief inputs)
- [ ] Defensive `Test-Path` / existence checks used over assumed-state assertions (K0 cleanup commit 3 precedent — `NATIVE_CORE.md` may or may not exist; brief covers both)

### ABI boundary exception completeness

When a brief introduces new throws into native code, the brief MUST explicitly enumerate ALL `extern "C"` boundary points through which those throws can propagate, и require each to be wrapped в try/catch. This is не optional cleanup — uncaught C++ exceptions across DLL boundaries are undefined behavior, manifesting as process termination, silent corruption, or platform-specific miscompiles depending on toolchain.

**Failure mode (observed at K1 closure, 2026-05-07).** K1 brief instructed adding `throw std::logic_error(...)` in `World::add_component`, `remove_component`, `destroy_entity`, `flush_destroyed` when spans active. The brief specified try/catch only for the **new** ABI functions (`df_world_add_components_bulk`, etc.). The **existing** wrappers — `df_world_add_component`, `df_world_remove_component`, `df_world_destroy_entity`, `df_world_flush_destroyed` — also propagate these new throws, but their try/catch was implicit, not explicit in brief.

The executing agent (Claude Code) caught the gap autonomously and wrapped the existing wrappers defensively. Without that catch, K1 would have shipped UB landmines в production code.

**Principle: throws и their boundary catches are inseparable.** Adding a throw to a function в native code requires identifying every `extern "C"` function that can call it directly или indirectly, и ensuring all of them have try/catch. The brief MUST state this explicitly — implicit safety expectations fail when briefs are executed by agents following instructions literally.

**Brief authoring requirement** (mandatory checklist item для any brief modifying native code):

- [ ] **Throw inventory**: list every `throw` или exception-throwing operation introduced or modified by this brief
- [ ] **Boundary trace**: для each throw, identify every `extern "C"` function that may propagate it (direct callers и indirect callers через native call chains)
- [ ] **Wrap inventory**: list every existing `extern "C"` function that needs try/catch added or verified
- [ ] **Default catch behavior**: specify what each catch site returns (typically: ABI failure code 0, void no-op, or sentinel value matching existing convention)

**Rationale**: native code review must check exception flow на all boundaries, не just newly-added ones. A throw introduced 100 lines deep в an existing function cascades через every wrapper that ever called that function. Existing wrappers без try/catch were safe before the throw was added; they are unsafe after. Brief must close this gap explicitly.

**Falsifiable claim**: Briefs that follow the throw inventory checklist will encounter zero «agent caught UB risk autonomously» deviations on native-code milestones from K2 onward. Counter-example would force checklist refinement.

### Brief authoring as prerequisite step

When a brief is authored на main (typically as expansion of a skeleton in `tools/briefs/`), the brief file itself becomes an unstaged modification. If the brief subsequently instructs the executor to verify clean working tree (pre-flight HG-1), the check fails on the brief's own presence.

**Failure mode (observed at K1 closure, 2026-05-07).** K1 brief skeleton (~31 lines) was expanded to full executable form (~1223 lines) on main. Pre-flight HG-1 («working tree clean») failed on the brief itself. Executing agent resolved by committing «brief authoring» on main as separate prerequisite step (`8fee2b1`) before creating the K1 feature branch.

This was correct resolution but not specified by the brief — agent improvised. Future briefs should specify this pattern explicitly to avoid relying on agent improvisation.

**Principle: brief authoring is a separate workflow step с its own commit, performed BEFORE any execution work begins.**

**Workflow (mandatory для any brief authored on main)**:

1. Author brief skeleton → full brief expansion on main
2. Commit brief: `git commit -m "docs(briefs): K{N} brief authored — full executable {scope}"`
3. (Push optional — brief commit can ride along with eventual feature branch merge)
4. **Now** execution can begin — pre-flight HG-1 will pass on clean tree
5. Execution creates `feat/k{N}-{scope}` branch off main
6. Brief authoring commit будет ancestor of the feature branch automatically

**Why this matters**: pre-flight HG-1 is a hard gate (workspace corruption signal). It cannot be relaxed для brief-itself exception case без weakening the gate's value. Separating brief authoring into its own commit preserves the gate's invariant («clean tree» means clean tree, no exceptions).

**Brief structure note**: Future briefs SHOULD include explicit «Step 0 — Brief authoring commit» before pre-flight checks, calling out this prerequisite. Without it, executing agents face self-bootstrapping problem and either improvise (best case) or fail HG-1 incorrectly (worst case).

**Falsifiable claim**: Briefs that include explicit «Step 0 — brief authoring commit» step will encounter zero «agent improvised brief-vs-clean-tree resolution» deviations from K2 onward.

### Calibrated time estimates

Time estimates in architectural documents (`KERNEL_ARCHITECTURE.md` Part 2, `VULKAN_SUBSTRATE.md` Part 2, brief skeletons in `tools/briefs/`) are written assuming **hobby solo developer pace — approximately one hour per day of manual typing**. This was the working assumption when those documents were authored.

**Auto-mode execution is fundamentally faster.** When briefs are executed by Claude Code agent в auto mode, three multipliers apply:

1. **No human typing limit** — agent generates code at LLM inference speed
2. **No re-thinking during execution** — architectural decisions and design discussions happen during brief authoring, executor performs implementation only
3. **No waiting between steps** — atomic commits chain immediately, build/test cycles minimize idle time

**Observed multiplier**: 5-10x faster than hobby-pace estimates (measured across K0-K3, 2026-05-07).

**Concrete K0-K3 data**:

| Milestone | Brief estimate (hobby pace) | Actual execution time |
|---|---|---|
| K0 | 1-2 days | ~20 min |
| K1 | 3-5 days | ~1 hour |
| K2 | 2-3 days | ~1.5 hours |
| K3 | 5-7 days | ~3.5 hours |
| **Total K0-K3** | **11-17 days** | **~6 hours** |

This is not exaggeration or one-time speed-up — it is the steady-state pace когда:
- Brief is authored carefully с full design decisions resolved upfront
- Execution is delegated к Claude Code agent в auto mode
- Crystalka acts as architectural reviewer, не keystroke producer

**Brief authoring requirement** (mandatory checklist item для any brief from K4 onward):

- [ ] **Estimate clarity**: brief states explicitly which pace it assumes
- [ ] **Both estimates**: provide hobby-pace estimate (matches roadmap docs) AND auto-mode estimate (calibrated к actual execution)

**Recommended phrasing**:

```
**Estimated time**: X hours auto-mode (Y days at hobby pace, ~1h/day manual typing).
```

Example: «**Estimated time**: 4-6 hours auto-mode (5-7 days at hobby pace).»

**Why this matters**:

- **Calibrated expectations**: when Crystalka asks «how long?», the answer should match reality, не roadmap fiction. False expectations lead к over-pessimistic sequencing decisions.
- **Sequencing decisions affected**: D2 sequencing decision (β5/β6/β3) was framed assuming hobby-pace estimates. Real timeline для β6 kernel-first = 1-2 calendar weeks, не 5-8 weeks. M9.x runtime sprint can start sooner than original plan implied.
- **Brief scope decisions affected**: a milestone estimated 2-3 weeks may seem too large to bundle additional concerns into; same milestone at 4-8 hours is comfortable scope для bundling related fixes.
- **Pipeline economics**: agent execution costs (compute, tokens, time) are proportional к real execution time, не fictional days. Tracking real time enables proper accounting.

**Falsifiable claim**: From K4 onward, brief estimates that follow the «X hours auto-mode (Y days hobby pace)» format will match actual execution time within 2x. Counter-example would force re-calibration of the multiplier.

**Caveat — what auto-mode does NOT speed up**:

- **Brief authoring itself** — design discussions, architectural decisions, throw inventory analysis, careful prose. These remain at human pace + LLM dialogue (~1-3 hours for a 1500-line brief). This is correct — quality of brief determines quality of execution.
- **Architectural design discussions** — Q1-Q4 style decision sessions before brief authoring. Crystalka must engage thoughtfully; cannot be auto-mode'd.
- **Closure review and lessons learned** — analysis of deviations, methodology updates. Requires human judgment.

**The pattern is**: think slowly, decide carefully, execute fast. Auto-mode multiplier applies only к execution phase.

### Pipeline closure lessons (K-series, post-K8.1)

Pipeline behaviour matures across closures. Lessons surfaced from K8.1 onward concern dependency-cycle commit shapes, drift between brief authoring time and execution time, and test isolation in mature multi-mod fixtures. They differ in character from the K0-K3 era foundation lessons recorded above (descriptive pre-flight, ABI boundary catches, brief-as-step, calibrated estimates) and are recorded here as a distinct section so future readers can trace methodology evolution chronologically.

#### Atomic commit as compilable unit

The pipeline's atomic-commit discipline is normally read as "small commits with focused scope." The intuitive proxy for "small" is "few files." This proxy works in the common case; it fails when types in different files form a dependency cycle that compiles only together.

**Failure mode (observed at K8.1 closure, 2026-05-09).** K8.1 brief Phase 5 specified five separate commits, one per managed bridge wrapper file (`InternedString.cs`, `NativeMap.cs`, `NativeComposite.cs`, `NativeSet.cs`, plus the wiring change in `NativeWorld.cs`). At execution time, Cloud Code discovered that `InternedString.Resolve` calls `NativeWorld.ResolveInternedString`, which in turn requires `InternedString` to be already defined. The wrappers and the World wiring formed a small dependency cycle that did not factor into independently-buildable per-file commits — any subset of the five would either fail to compile or require stub methods that would be deleted in the next commit (and stub-and-delete is the textbook structural костыль).

The brief's five-commit shape was abandoned in favour of a single atomic commit bundling all five files. The deviation was recorded in the K8.1 closure report and ratified post-hoc — splitting would have produced either broken-build commits or temporary stubs, both worse than bundling.

**Principle: atomic = minimum unit that compiles and passes tests, not minimum unit by file count.**

The pipeline's atomic-commit discipline is structural, not aesthetic. Each commit should leave the project in a working state — compilable, tests passing — so that any later `git checkout` lands on a coherent codebase. When type definitions cross files in a way that requires them to land together, the file-count proxy lies: "five separate commits" produces five broken intermediate states. The compilable-unit definition is robust against this; the file-count proxy is not.

In practice, most commits remain single-file or two-file because most type definitions don't form cycles. The compilable-unit rule is a reformulation that preserves the common case and handles the cycle case without temporary scaffolding.

**Brief authoring requirement** (mandatory checklist item for any brief introducing new types across multiple files):

- [ ] **Cycle inventory**: identify any cross-file type dependencies (calls, returns, generic parameters) introduced by the brief.
- [ ] **Commit-shape decision**: for cycles, specify the bundled commit explicitly rather than mandating per-file commits the executor must override.
- [ ] **Stub-and-delete prohibition**: never specify a per-file commit shape that requires temporary stub methods later removed; that is a structural костыль regardless of how clean each commit looks in isolation.

**Falsifiable claim**: from K8.2 onward, briefs that include the cycle inventory checklist will encounter zero "executor bundled commits the brief specified to split" deviations on milestones introducing new cross-file types. A counter-example would force the rule to be re-examined for missing cycle classes.

#### Phase 0.4 inventory as hypothesis, not authority

Briefs include Phase 0.4 inventory listing files and directories the brief expects to find on disk. The intuitive reading is "expected layout — verify and STOP if wrong." Closer inspection shows the inventory is brief-authoring-time hypothesis, not execution-time authority: code layout drifts between brief authoring and execution, and the executor sees the truth on disk that the brief author saw second-hand or remembered from earlier sessions.

**Failure mode (observed at K8.1 closure, 2026-05-09).** K8.1 brief Phase 0.4 expected the managed bridge wrappers to live under `src/DualFrontier.Core.Interop/Marshalling/`. At execution time, Cloud Code listed the actual `Marshalling/` directory and found it contained ID/registry helpers (`ComponentTypeRegistry.cs`, `EntityIdPacking.cs`, `NativeComponentType.cs`) — not primary handle wrappers. The actual project convention placed primary handles top-level (`NativeWorld.cs`, `SpanLease.cs`, `WriteBatch.cs`).

A strict reading of Phase 0.4 as authority would have triggered a STOP. Cloud Code instead recognized the inventory as hypothesis, recorded the divergence, and placed the new wrappers (`InternedString.cs`, `NativeMap.cs`, `NativeComposite.cs`, `NativeSet.cs`) top-level matching the convention. The decision was recorded in the K8.1 closure report and ratified.

This pattern recurs across milestones. Briefs author against a model of the codebase that the brief author held in their head at authoring time; the codebase moves between then and execution. The inventory documents what the brief author thought was true, not what is true.

**Principle: Phase 0.4 inventory is a hypothesis under test, not a hard gate.**

Hard gates from Phase 0 (working tree clean, baseline tests passing, prerequisite milestone closed) protect the executor from corrupting workspace state — those remain STOP-eligible. The inventory is a separate category: it documents the brief author's expectation for the audit trail. Mismatches between expectation and reality are recorded as deviations, not stops.

This separation is consistent with the descriptive-pre-flight principle established at K0 closure (see "Pre-flight checks: descriptive over prescriptive" above) and extends it: descriptive principle handles informational *checks*; this lesson extends the same logic to informational *inventories*.

**Brief authoring requirement** (mandatory checklist item for any brief introducing new files):

- [ ] **Inventory marked as hypothesis**: Phase 0.4 wording uses "Expected layout (brief-authoring-time hypothesis; record divergences and proceed)" rather than "Expected layout (STOP if mismatched)."
- [ ] **Convention reference**: where the brief proposes a placement, cite the convention being followed (e.g., "matches NativeWorld.cs / SpanLease.cs top-level convention") rather than asserting placement absolutely.
- [ ] **Halt category clarity**: separate hard gates (workspace state) from informational inventories (file layout) explicitly in the brief's Phase 0 sub-section ordering.

**Falsifiable claim**: from K8.2 onward, briefs that mark Phase 0.4 as hypothesis will encounter fewer false-stop interruptions on layout mismatches than briefs that mark it as authority. The measurement: count execution sessions where the executor halts on Phase 0.4 layout divergence vs. proceeds with recorded deviation. Target: zero false stops on layout-only divergences from K8.2 onward.

#### Mod-scope test isolation

Tests that exercise per-mod resource reclaim semantics (string-pool clear, ALC unload, mod-scoped registry teardown) must isolate every reference to the resource within the scope under test. Any reference taken outside the scope — including reads that look like read-only assertions — anchors the resource to a co-owning scope and prevents the test from observing reclaim.

**Failure mode (observed at K8.1.1 closure, 2026-05-09).** K8.1.1 brief Phase 5 included a test `EqualsByContent_StaleGeneration_ReturnsFalse` whose specified setup interned content under `BeginModScope("ModA") / EndModScope("ModA")`, then re-interned the same content from outside any scope as a "fresh-lookup sanity check," then called `ClearModScope("ModA")` and asserted the original handle resolved to null.

At execution, the test failed: the original handle still resolved successfully after `ClearModScope`. Per K8.1.1 brief Stop condition #3, Cloud Code read `string_pool.cpp::clear_mod_scope` and found that the brief-author-induced re-intern outside the scope had added the id to `ids_by_mod_[""]` (the empty/core scope's ownership list). `clear_mod_scope("ModA")` correctly skipped reclaim because the id was co-owned by core. The K8.1 implementation was correct; the brief's test setup had inadvertently anchored the id to a second scope.

The fix moved the fresh-lookup re-intern **inside** the `BeginModScope / EndModScope` pair, keeping the id uniquely owned by `ModA`. The test then observed the expected reclaim. The deviation was recorded in the K8.1.1 closure report.

This is a Stop-condition #3 success: the methodology caught the test-shape error before it shipped. But the underlying lesson is general — any test that asserts per-mod reclaim must keep all referencing inside the scope under test. The pattern recurs across mod-scoped resources beyond string interning (component-type registries, system-graph entries, ALC-loaded assemblies).

**Principle: tests asserting per-mod resource reclaim must hold all references to that resource inside the scope under test, including read-side references taken for assertion purposes.**

The architectural reason is structural: per-mod cleanup is implemented as "reclaim resources owned only by the scope being torn down." A reference taken from outside that scope creates co-ownership, which the cleanup correctly preserves. The test that intends to observe reclaim must therefore avoid creating that co-ownership. Read-side ergonomics (taking a handle outside a scope to "check" something inside the scope) silently changes ownership and breaks the test's intent.

This generalizes beyond string interning. K8.2 component conversion will produce tests that assert mod-scoped component-type teardown; M7-era ALC tests assert assembly unload; future mod-OS work will assert similar reclaim. All are subject to this rule.

**Brief authoring requirement** (mandatory checklist item for any brief authoring tests on per-mod reclaim):

- [ ] **Reclaim test isolation**: tests that assert reclaim of mod-owned resources must take all references — both for setup and for assertion — inside the `BeginModScope / EndModScope` pair (or equivalent for non-string mod-scoped resources).
- [ ] **Anchor warning**: the brief explicitly notes the anchoring failure mode for the test author, with a reference to this lesson.
- [ ] **Scope-leak proof obligation**: if the test must take a reference outside the scope (rare, but possible for cross-scope semantics), the test asserts that reclaim does not occur, and that intent is the test's documented purpose.

**Falsifiable claim**: from K8.2 onward, tests that follow the reclaim-test-isolation rule will assert reclaim correctly on the first build, without the executor needing to invoke Stop condition #3 to debug per-mod reclaim semantics. Counter-examples — Stop condition #3 invocations on reclaim assertions where the test setup was the cause — would force re-examination of the rule's coverage.

### Phase A' lessons (post-A'.0.5)

#### Milestone consolidation under session-mode pipeline

Milestone boundaries should respect handoff costs between sessions. In v1.x era с model-tier boundaries (N=4, local executor + cloud prompt-generator + cloud architect + human), each milestone carried handoff cost: outputs from one tier became inputs to the next, context loss between tiers required brief authoring as an intermediate artifact. Splitting work into multiple milestones reduced per-milestone scope but compounded handoff cost.

In v1.6 era с session-mode boundary (N=2, human + unified Claude Desktop session switching between deliberation and execution modes), handoff cost between sessions is captured by **brief authoring itself** (architectural-decision brief, fourth brief type per K8.0 / K-L3.1 / A'.0.7 precedent). One brief = one session = one milestone shape. Splitting work into multiple milestones no longer reduces handoff cost — it duplicates brief authoring overhead.

**Failure mode (observed at A'.0.5 authoring 2026-05-10).** A'.0.5 brief originally proposed two-milestone split: A'.0.5 mechanical (file reorganization + cross-ref refresh, Cloud Code session) and A'.0.6 semantic refresh (module-local doc rewrite, Opus deliberation + Cloud Code execution). Rationale was built on stale 4-agent assumption — split would reduce per-session context load for local executor. Crystalka surfaced «зачем сплит там окно контекста в 1 миллион токенов»; under v1.6 session-mode boundary с unified Claude Desktop session capacity, the split rationale collapsed.

The two-milestone proposal collapsed back to single A'.0.5 session. Delivered 19 atomic commits (Phase 0–9), 36 file relocations, ~250 cross-reference updates, 5 README cleanups, 6 module-local refreshes, pipeline terminology scrub, Tier 1 + Tier 2 audit. Test baseline preserved at 631 throughout. Session length: ~2-4 hours wall-clock (commit range `27523ac..4e332bb`). The proposed A'.0.6 milestone collapsed into A'.0.5 Phase 5 (README cleanup) at execution time per Stop #1 protocol; no handoff cost incurred.

**Principle: milestone boundaries should match session capacity boundaries, not legacy milestone-splitting habits.** Under session-mode boundary с large context windows, a single session can host multiple-phase work without handoff cost. Splitting introduces overhead (brief authoring duplication, context re-establishment, inter-milestone state management) without proportional benefit.

This generalizes K-Lessons «atomic commit as compilable unit» (K8.1 closure 2026-05-09) to milestone scope: atomic commit said «commit boundaries respect compilable units within milestone»; this lesson says «milestone boundaries respect handoff costs between sessions». Both share structural pattern: boundaries should match natural seams (compilable units / session capacity), not arbitrary fragmentation.

**Brief authoring requirement** (mandatory checklist item for authoring milestone briefs from A'.0.7 onward):

- [ ] **Session-capacity assessment**: brief author estimates whether proposed milestone scope fits one Claude Desktop session capacity (deliberation or execution mode as appropriate)
- [ ] **Handoff cost check**: if proposing multi-milestone split, brief author justifies handoff cost as bringing proportional benefit (unique к v1.6 session-mode reality — split was default-free in v1.x era)
- [ ] **Stop protocol clarity**: multi-phase single-session milestones have explicit Stop conditions between phases enabling mid-session deliberation (Q&A with direction owner) without milestone fragmentation

**Falsifiable claim**: milestones authored under this lesson will maintain or improve completion-rate vs legacy multi-milestone splits on equivalent scope, measured via «sessions per closure» counter. Counter-examples (milestone split that empirically delivered better than equivalent bundled milestone) would force re-examination of the bundle-default rule.

**Caveat — what session capacity does NOT include**:
- **Sequential dependencies**: if Milestone B requires architectural deliberation against Milestone A's output (e.g., A'.1 amendment requires A'.0.7 methodology rewrite to land first because amendments need to reflect post-A'.0.7 methodology framing), separate sessions are correct — this IS handoff cost, just deliberately deferred. Stop protocol detects this; bundles fail and split is the recovery.
- **Different boundary types within scope**: deliberation work and execution work require different session modes; cannot bundle into one session even с large context. K-L3.1 (deliberation) + amendment brief execution (execution) are correctly separate milestones.

**Compared с v1.x era pattern**: under model-tier boundary, splitting was default safe — each tier had bounded capacity, handoff cost was relatively low (brief-as-artifact was natural between tiers anyway). Under session-mode boundary, bundling is default safe — single tier с large capacity, handoff cost is brief-authoring duplication. The discipline inverted с pipeline restructure.

#### Lesson #7 — A brief that prescribes an API must transcribe the API, not paraphrase it

When a brief tells the executor to call a constructor, a helper, or a file path, the brief author must open the actual source and copy the real signature into the brief at authoring time. «K2-era registry ready» is a note, not a signature. CAPA-2026-05-13's lesson («read entry-point files in full») addressed transitional-state comments; this lesson addresses *API surface*. A brief is a contract for mechanical execution; a contract cannot reference an interface it has not read.

**Origin**: A'.5 K8.3+K8.4 combined milestone v1.0 (2026-05-14) prescribed `new ComponentTypeRegistry()` — no such ctor existed; invented a helper that already existed; gave a wrong sln path; the factory bulk-write shape was incompatible with the real K8.1-primitive structure. Caught at execution time by the executor reading the kernel files; resolved by patch v1 (5 findings). Formalized at A'.5 closure (2026-05-14, brief v2.0 §9.4). CAPA-2026-05-14-K8.34-API-SURFACE-MISS opened by patch v1, closed at v2.0 closure.

**Falsifiable claim**: briefs authored under this lesson will not incur API-surface halts during execution. Counter-examples (brief that paraphrased API and executed cleanly anyway) would force re-examination — but the failure mode is asymmetric (paraphrase that happens to be correct doesn't validate the practice; one paraphrase that's wrong invalidates it).

#### Lesson #8 — A brief that splits a change into N steps must prove each of the N−1 intermediate states is valid

Before a brief prescribes an incremental sequence, the author must walk each intermediate state and confirm it compiles, passes tests, and is architecturally coherent. If an intermediate state cannot be made valid, the change is not incrementally divisible — the atomic unit is larger than one step, and the brief must say so.

**Origin**: A'.5 K8.3+K8.4 combined milestone v1.0 split the storage cutover into 12 commits and never simulated what the data looked like between commit 9 and commit 20 — the answer was «two stores diverging per tick», and the dual-write bridge was the costyl that hid it. The third halt of the milestone (mid-transition drift, 2026-05-14) surfaced the issue before any incremental commit landed on `main`. Brief v2.0 §1.4 + §6.4 re-designed Phase 4+5 as a single atomic cutover; v2.0's Commit 2 (`54c6658`) is one indivisible commit that does not compile until the entire cutover is complete. Storage-backend cutover is the canonical example: it is binary, the atom is the whole thing.

**Corollary** (for METHODOLOGY): a brief cannot promise «zero halts»; it can promise «halts before damage». Three halts on the K8.3+K8.4 milestone, zero harmful commits — that is the system working. A brief's honest guarantee is that bad premises surface at Phase 0 / at deep-read / at the compile gate, before they reach `main`. CAPA-2026-05-14-K8.34-MID-TRANSITION-DRIFT opened by halt 3, closed at v2.0 closure.

**Falsifiable claim**: briefs authored under this lesson will not incur mid-transition-drift halts. Counter-examples (a brief that split an indivisible change and executed cleanly because the executor improvised) would force re-examination — but per the asymmetric failure mode, improvised executions do not validate the brief's split rationale.

#### Lesson #11 — Architectural reduction methodology

When designing mechanism, actively search для reductions where complex setup hides simpler model. Reduction patterns recur consistently в research-framework deliberation work; они shorten architectural surface, dissolve compromises, и preserve invariant integrity. Six strong applications across К10 deliberation arc (2026-05-16 → 2026-05-17) + Q-G-2 composite namespace precedent (2026-05-15) establish empirical foundation.

**Sub-patterns surfaced**:

1. **Reduction by recognizing assumption.** Single-latency display assumption hidden inside К-L16 lock until К-L17 questioned it; multi-layer composition emerged as alternative dissolving Mode C latency compromise.

2. **Reduction by invariant introduction.** К-L18 mod lifecycle quiescent state invariant dissolved coordination machinery — pipeline drain protocol unnecessary because system already quiescent at unload time.

3. **Reduction by ground truth check.** К-L19 hardware tier commitment eliminated defensive abstraction layer — target hardware (AMD RDNA 3, NVIDIA Turing+, Intel Arc) fully supports async compute; designing fallback layer для hypothetical absent capability was over-engineering.

4. **Reduction by recognizing complex setup hides simpler model.** Q-G-2 composite namespace deliberation (2026-05-15) had 6 successive reductions: storage as gameplay metadata, wave shader as gameplay-driven, two-layer model, distribution+navigation unified, CPU/GPU policy decoupled, autonomous=GPU persistent. Final architecture: 3 substrate primitives (V0/V1/V2) instead of original 7 (G0..G6).

5. **Reduction through multi-layer composition.** К-L17 split display tick state by latency tolerance — sim state pipeline-bound, intent overlay sub-tick latency, combat feedback sub-tick. Single-latency assumption dissolved without trading compromise.

6. **Reduction by redistributing complexity к cleaner architectural locus.** К-L15 filter primitive (S2 Q3b hybrid) redistributed cost asymmetrically — cold path preserves К-L7 atomic-from-observer performance, hot path same as naive without abstraction overhead.

**Mental checks к add when designing mechanism**:

- «Is there invariant that makes this mechanism unnecessary?»
- «Is there assumption I'm making that's not necessary?»
- «What's the ground truth I haven't verified?»
- «Can I redistribute complexity к cleaner location?»
- «Does this dissolve compromise, или just choose which compromise к accept?»

**Application discipline**: when deliberation surfaces architectural mechanism, run mental checks before committing к mechanism design. Reduction patterns не replace proper engineering — sometimes proper engineering choice is correct outcome. But absence of reduction search risks accepting compromise prematurely.

**Falsifiable claim**: K10 implementation (А'.7) and subsequent milestones authored under Lesson #11 discipline will surface fewer late-stage architectural revisions vs milestones without. Counter-example would force re-examination — но pattern recognition during К10 deliberation suggests reduction-aware authoring catches issues earlier.

**Origin**: Q-G-2 composite namespace deliberation 2026-05-15 (first strong application); К10 deliberation 2026-05-16 → 2026-05-17 (6 strong applications). Formalized at S6 lock 2026-05-17.

#### Lesson #20 — Tactical heuristics в research framework (category error)

Tactical heuristics never argue against strategic architectural decisions в decade-horizon research framework. Heuristics like «overengineered», «YAGNI», «premature optimization», «simpler architecture» are appropriate only when goal is shipping speed; они category error когда goal is architectural integrity.

**Refined element 1 — Effort/time cost не argues against architectural completeness**: When horizon is long, distributed-perpetual costs (rent) of architectural compromise outweigh front-loaded migration costs. Quote Crystalka 2026-05-17:

> «Не зачем архитектурно упрощать, если это дорого по времени для реализации, но дает большой плюс на дистанции — то оно того стоит.»

**Refined element 2 — «Simpler architecture» reasoning can be tactical heuristic disguised as architectural argument**: Mental check: «does this dissolve compromise, или just choose which compromise к accept?» Если answer is «choose compromise», argument is tactical. Architectural reasoning addresses **what is being architected**, не **how much effort к invest**.

**Refined element 3 — Default-inclusion bias appropriate для architectural items**: К-L14 explicit application. Burden of proof on **exclusion**, не inclusion. Architectural items dismissed only on specific architectural grounds (invariant violation, principle conflict).

**Refined element 4 — Performance reasoning is tactical; architectural integrity is strategic** (from #17 candidate, merged into #20 per scope): On decade horizons, distributed-perpetual costs of architectural compromise outweigh front-loaded migration costs. Migration motivation must engage с architectural integrity, не just performance optimization.

**Mental check before recommending architectural choice**:

«Am I reasoning from cost, или from correctness?»

- Cost reasoning belongs в product context (shipping speed, resource constraints)
- Correctness reasoning belongs в research framework context (architectural integrity, invariant preservation)

When goal is research framework, correctness wins.

**Application track record**:

- К-L14 invariant initial formulation (К10 deliberation session 2026-05-16)
- К10 scope expansion к 25 items (session log §3.10 — Crystalka correction prompted default-inclusion bias adoption)
- S8-Q3 Pattern (b) adaptive depth initial rejection corrected (this session — «performance optimization, not architectural cleanliness» was tactical-style rejection without considering governor framework framing)
- S8-Q3 Pattern (d) initial recommendation corrected (this session — «simpler architecture» was tactical heuristic disguised as architectural argument)
- S8-Q4 Pattern (d) initial recommendation corrected (this session — built complex coordination protocol для problem that doesn't exist under К-L18 invariant)

**Falsifiable claim**: Deliberation sessions conducted under Lesson #20 discipline will surface fewer Lesson #20 violations per session vs sessions without. Counter-example (deliberation following Lesson #20 still surfaces violations as if it weren't formalized) would force re-examination — но pattern recognition в К10 deliberation suggests formalization shifts discourse pattern.

**Origin**: К-L14 invariant formulation 2026-05-16; refined через 3 violations + corrections в К10 S8 deliberation 2026-05-17. Formalized at S6 lock 2026-05-17.

#### Lesson #22 — Read existing code + ask operational context before surfacing architectural concerns

Existing codebase часто имеет answer'ы которые would otherwise re-derive from first principles. Code-first reading reduces surface'ing redundant questions. Operational context (who triggers this, when, under what state) frequently eliminates concerns architectural surface assumes are present. Especially important для mature subsystems (modding, persistence) где multiple migration cycles уже surfaced edge cases.

**Refined element (this session) — extends к «ask about operational context»**: Before designing mechanism для hypothetical concern, verify if operational reality eliminates concern. Operational reality often surfaces invariants that dissolve mechanism need (per Lesson #11 sub-pattern 2 — invariant introduction).

**Mental check before designing mechanism**:

1. «Have I read the existing code в this area?»
2. «What's the operational context (who triggers this, when, under what state)?»
3. «Is there ground truth (hardware, target environment, configuration) I should verify?»

If any answer is «no», pause mechanism design и address gap first.

**Application track record**:

- **S3 Mod ALC lifecycle (S3-Q1)** — initially surfaced atomicity granularity options (atomic/incremental/hybrid) as if discussion новая. Crystalka redirected к reading existing `ModIntegrationPipeline.UnloadMod`. Reading revealed substantial existing 7-step chain с pre-pause discipline, best-effort step wrapping, WeakReference spin loop, JIT stack-frame discipline. Re-framed S3 questions accordingly (L1/L2/L3 layering pattern, not redo atomicity from scratch).
- **К-L18 trigger (S8-Q4)** — built complex (d) two-phase coordination protocol для pipeline drain timing concern. Crystalka surfaced operational reality («mods unload только через settings menu, не во время active simulation»). К-L18 quiescent state invariant emerged; coordination protocol unnecessary.
- **К-L19 trigger (S8-Q5)** — designed defensive abstraction layer (Pattern (d)) для hypothetical hardware concern. Crystalka surfaced actual hardware (own machine ASUS TUF Gaming A16 «Skarlet» с AMD RX 7600S RDNA 3, target hardware tier supports async compute). К-L19 hardware tier commitment emerged; abstraction layer unnecessary.

**Falsifiable claim**: Deliberation following Lesson #22 discipline will surface fewer «mechanism designed for non-existent problem» corrections vs deliberation without. Counter-example (deliberation that read code и checked operational context still designed for hypothetical concerns) would force re-examination.

**Connection к Lesson #11**: Lesson #22 is **input** к Lesson #11 reduction patterns. Reading code surfaces existing assumptions worth questioning (#11 sub-pattern 1); operational context surfaces invariants (#11 sub-pattern 2); ground truth check eliminates defensive architecture (#11 sub-pattern 3). Both lessons describe complementary deliberation discipline.

**Origin**: Surfaced repeatedly в К10 deliberation 2026-05-17. Formalized at S6 lock 2026-05-17.

#### Lesson #N14 -- Phase 0 empirical assumed-state coverage (FORMALIZED at A'.9.1 Phase delta)

Phase 0 brief reads MUST cover assumed-state directories + files empirically, не by assumption. When brief assumes «directory X contains only Y» либо «no untracked files в Z» либо «command type Q fires only от tests», execute `git ls-files` + `Get-ChildItem` (для directory state) OR read source code paths (для production composition state) before commit cascade begins.

**Rationale**: К-extensions cascade #2 brief assumed `Presentation/` was untracked-only directory; empirical state had ~45 tracked files (α1 scope expansion required). К-extensions cascade #3 brief assumed defensive throws для 3 deferred dispatch arms were safe (Lesson #N12 first application semantic); empirical Phase 0 §2.5 + §2.8 reads of GameBootstrap.PublishItemSpawnedEvents + GameLoop.RunLoop + PawnStateReporterSystem surfaced что all 3 command types fire actively в production composition (~255 + every-33ms + per-pawn frequency) — defensive throws would crash Launcher. Mid-cascade S-LOCK-4 amendment к silent stub pattern (Crystalka ratification 2026-05-23).

**Pattern (directory state)**: `git ls-files <path>` для tracked content + `Get-ChildItem <path> -Recurse -Force` для disk content. **Pattern (production composition state)**: Read source paths describing command emission frequency + composition wiring; verify «cannot fire в production» assumption empirically when defensive throw pattern proposed.

**First observations**: Cascade #2 α1 (2026-05-23) — directory state divergence. Cascade #3 α0 (2026-05-23) — production composition divergence. **4th application (A'.9.1 Phase 0, 2026-05-24)**: Brief A'.9.1 §4.1 asserted GameBootstrap.cs + Bootstrap.cs paths that did not match actual disk state (corrected per Phase 0 §3.1 F1: `src/DualFrontier.Application/Loop/GameBootstrap.cs` + `src/DualFrontier.Core.Interop/Bootstrap.cs`). DF→DFK rename scope estimate ~195 vs empirical 531 across 15 files (2.7× off).

**Status**: FORMALIZED at A'.9.1 Phase delta closure (2026-07-02); promotion criterion (4+ applications) met per the pool record. Companion discipline to Lesson #N18 (population counting); Lesson #N16's independent thread ("pre-authoring empirical grounding") is recorded as absorbed into this lesson per its own K-ext-#3 disposition -- see the registry note.

#### Lesson #N17 -- Audience-driven tooling deferral (FORMALIZED at A'.9.1 Phase delta)

Tooling infrastructure что serves a specific consumer audience (human IDE workflow / external community / multi-environment deployment / multi-tier hardware) ships only when that audience materializes. Pre-emptive shipping = kostyl pattern violating PA-002 (без костылей) + К-L14 substrate minimality (PA-004). Activation triggers documented per-deferral. Anchored в PA-001 (current audience profile = AI agents permanently per FRAMEWORK §0 «agent-as-primary-reader» + SYNTHESIS_RATIONALE §0 Q-A07-6 inheritance).

**Paired discipline с Lesson #25 refined**: Lesson #25 says «design abstractions when consumer materializes»; Lesson #N17 says «ship enforcement infrastructure when audience materializes» — both anchored в audience-driven materialization criterion (Lesson #25 for code-level abstractions; Lesson #N17 for tooling-layer surface).

**5 empirical applications at A'.9.1 deliberation 2026-05-24** (per session log batch 2 §5.1 — see brief A'.9.1 §1.3 ratifications): (1) Code-fix providers — Q-L-15 PERMANENTLY DROPPED (PA-001 axiom anchor — AI-agent-first consumer profile permanent; diagnostic message quality elevated к compensate). (2) PublicApiAnalyzers — Q-L-13 audience-driven DEFERRED (community ecosystem absent; activation triggers documented). (3) BannedApiAnalyzer — Q-L-12 DROPPED (closed historical concern Godot cascade #2; documentation discipline sufficient). (4) DFK019_B hardware tier capability — Q-L-8 SPLIT (DFK019_A static Vulkan API surface ships A'.9.1; DFK019_B hardware tier runtime check deferred к hardware tier expansion cascade — multi-hardware-tier audience absent). (5) DFK016 threshold customization API — Q-L-16 deliberation reasoning (multi-hardware-tier audience absent; DFK016 itself retained α at Warning severity post Phase 0 ratification 2026-05-24).

**Status**: FORMALIZED at A'.9.1 Phase delta closure (2026-07-02) per Q-L-26 default (c) (v1.12.1 changelog commitment). The original promotion gate (second formal cascade-level application with a distinct audience surface) remains the standing falsifiability watch: the first deferral that blocks a real cascade, or an audience-absent consumer demanding a deferred surface ahead of its trigger, forces re-examination of the trigger design.

#### Lesson #N18 -- Pre-flight empirical scope verification

Scope estimates in briefs are routinely wrong by large factors. Before authoring any enrollment, migration, allocation, or sweep scope, the author counts the actual population from the authoritative source -- REGISTER, disk, git history -- with the counting expression recorded verbatim. Do not estimate; read, count, allocate. Companion to Lesson #N14: #N14 verifies factual premises and state (enum vocabularies, API surfaces, file existence); #N18 sizes populations. One family -- measure before authoring -- two distinct disciplines.

**Origin**: A'.4.5 enrollment (2026-05-13) estimated ~195 documents; actual was 229. Named as a lesson candidate at the documentation-drift reconnaissance brief (2026-06-11): estimates off 2.7x because doc-claimed scope diverged from code reality. Timing-locked to A'.9.1 Phase delta via F-7; formalized here.

**Application track record**: (1) A'.4.5 enrollment 195 -> 229 (K8.34 brief verification record; Phase-0 grep-count step adopted). (2) A'.9.1 DF -> DFK rename ~195 -> 531 occurrences, 2.7x under-estimate (Phase 0 closure report §3.4; executed `586bf59`). (3) A'.9.1 CPM migration ~30 -> 11 csproj (commit `16436b7` body carries the calibration record). (4) Phase beta brief-inherited phantom projects (Application.Scheduler / Application.Modding / Core.Scheduling named, none exist; on-disk truth 12 projects -- PHASE_BETA_BRIEF §2, enrolled `1bc0df2`). (5) Census pre-measure discipline (F-25, 2026-07-01): marker-family baselines are re-measured at authoring time, never inherited from a prior report -- vocabulary counts drift legitimately between cascades.

**Operational realization**: the recon-first two-session rhythm plus the RESERVED_SURFACE_MUTABILITY license are this lesson's closure mechanism -- kickoffs measure, briefs name intended forms, execution deltas are absorbed as recorded Skeleton revisions instead of halts.

**Falsifiable claim**: briefs authored with pre-flight counts do not incur scope-class corrections at execution. A counted scope that still diverges materially falsifies the counting method (not the lesson) and demands the method be refined and re-recorded.

#### Lesson #N19 -- Analyzer detection via canonical FQN strings, not type references

The analyzer holds no compile-time reference to the assemblies it inspects (no ProjectReference from the analyzer project to Contracts or any src assembly). Type identity is matched by canonical fully-qualified display string -- symbol.ToDisplayString() compared against a documented constant (e.g. "DualFrontier.Contracts.Analyzer.ReservedStubAttribute"). This keeps the analyzer netstandard2.0-clean, free of load-order and versioning coupling, and makes every identity the detection depends on a greppable, reviewable string.

**Origin**: A'.9.1 Phase beta design (2026-07-01) -- the W2 FQN-STRING detection tier; documented in ReservedStubAnalysis.cs and applied as the global writer law of the Phase beta brief (§7).

**Application track record**: DFL025_A / DFK011 / DFK003_1 / DFK019_A detection (`666c369`); DFK002 federated-surface namespace matching by FQN prefix (`d7cff93`); semantic-tier FQN anchors (`77ae9e0`); the shipped Release 1.0 ruleset carries the pattern across all 17 rules where type identity is needed.

**Falsifiable claim**: FQN-string detection yields no false negatives from assembly-identity drift. A rule missing a violation because a canonical display string changed without a matching analyzer update falsifies the string registry discipline and demands a registry meta-test binding the constants to the Contracts source of truth.

#### Lesson #N20 -- Eradication class derived from the repository's own classification

An eradication or cleanup reconnaissance derives the target artifact class from the repository's OWN ignore/configuration classification (.gitignore blocks, SCOPE_EXCLUSIONS patterns, build-config sections), never from an enumerated extension list. Enumerated-list sweeps are only as complete as the list. Corollary: pressure-testing a Draft brief against the live disk -- not trusting its inherited recon digest -- is the correct architect move before ratification.

**Origin**: Godot Eradication pre-ratification pressure-test (2026-06-29). Two independent recon passes swept Godot artifacts by a fixed extension list (.tscn/.tres/.gd/.import/...) and both missed 204 source .cs.uid sidecars -- gitignored by the repo's own "Godot 4+ specific ignores" block, where the pressure-test found them. Recorded as F-26 (blocker F-1 of the brief patch); formalization mandated at the next closure -- this one.

**Application track record**: Godot Eradication Cascade C4 `be7d4c2` -- the full classification-derived surface (project.godot, icon.svg pair, 11 .import, 204+33 .uid, .gitignore/SCOPE_EXCLUSIONS Godot blocks) deleted under the single F-5 authorization; post-deletion green build as the inertness proof.

**Falsifiable claim**: classification-derived sweeps leave zero same-class residue. Any post-cascade discovery of an artifact belonging to a config-classified class the sweep missed falsifies the derivation coverage and demands the classification sources be re-enumerated as a standing checklist.

### Provisional Lessons

Lessons surfaced but не yet formally promoted к Full Lessons. They are captured here для consultation during future deliberation; promotion к Full Lesson status happens когда application evidence accumulates (typically 3+ strong applications). К-closure report (А'.8) reviews provisional pool и promotes mature candidates.

**Lesson-number registry (F-7 adjudication, A'.9.1 Phase delta, 2026-07-02).** N-series numbers are assigned once and never reused. Current registry state outside the entries above: #N1, #N11 -- never assigned; free for future candidates. #N4 -- reserved: assigned in execution-tier artifacts (atomic discipline through a substantial cascade; A'.7.x delta-6 closure candidate) and awaits its own promotion path. #N15 -- reserved: К-L14 substrate extension protocol (K-extensions #3 brief; first application reserved). #N16 -- reserved: pre-authoring empirical grounding; absorbed into Lesson #N14 per the K-ext-#3 record -- no separate entry will be authored. Bare old-series numbers (#17, #18, #19) denote DIFFERENT lessons of the pre-N series; every N-series citation uses the #Nxx form.

**A'.8 К-series formal closure (2026-05-23) promotion outcomes** per Q-N-8-5 LOCKED Session 2 Day 2:

**12 FORMALIZED at A'.8 closure** (per [K_CLOSURE_REPORT.md §6.2](../architecture/K_CLOSURE_REPORT.md#62--per-lesson-formalize-rationale-12-lessons)):
- Lesson #7 (strengthened) — Marshal.SizeOf<T>() alignment audit + maturity curve [previously Formalized]
- Lesson #8 (strengthened) — Atomic compilable commits + К10.3 v2 multi-document evidence + А'.7.x 13-atomic precedent [previously Formalized]
- Lesson #9 + #9.1 sub — Survey phase before brief authoring + placeholder vs production status [PROMOTED from Provisional at A'.8]
- Lesson #10 — Architecture audit + technical debt inventory in one pass [PROMOTED from Provisional at A'.8]
- **Lesson #14 — Pre-existing drift cleanup as separate cascade [PROMOTED from Provisional at A'.8; second clean application surfaced — А'.7.x bus refactor + Godot removal both separate-branch atomic]**
- Lesson #16 — Brief length scales с deliberation complexity, не execution scope [PROMOTED from Provisional at A'.8]
- Lesson #17 — Tactical vs strategic performance reasoning [PROMOTED from Provisional at A'.8]
- Lesson #21 — Redundancy check complementing К-L14 default-inclusion bias [PROMOTED from Provisional at A'.8]
- Lesson #25 — Implementation depth follows consumer materialization [FORMALIZED at A'.8; A'.7.5 compile-time layer materialization third application]
- Lesson #26 — Cross-substrate scope splitting [FORMALIZED at A'.8]
- **Lesson #27 — Render/compute workload exercises prior substrate primitives [PROMOTED from Provisional at A'.8; third application surfaced — А'.7.x bus stress workload surfaced 5 Bugs in К10.2 primitives]**
- Lesson #N2 — Mid-session brief amendment via halt-before-damage Path 2 [FORMALIZED at A'.8; A'.7.x δ1-δ3 application добавлено]

**1 SUNSET at A'.8 closure**:
- Lesson #15 — Emotional projection avoidance — SUNSET (subsumed by Lesson #20 tactical heuristics correction discipline; preserved for historical record). См. K_CLOSURE_REPORT.md §6.4.

**12 DEFER (Provisional pool carry forward post-A'.8, post-cascade-#2, post-cascade-#3)**:
- Lesson #18 — Boundary crossing batching symmetric pattern (carried)
- Lesson #19 — On-demand activation multi-wake-source (carried; long-term defer; sunset candidate если К-L13 invariant subsumes pattern)
- Lesson #N3 — К-L9 mod-facing boundary Contracts/Application (carried)
- Lesson #N5 (NEW А'.7.x) — Independent investigation branch as К-L14 evidence gathering
- Lesson #N6 (NEW А'.7.x) — Test fixture cleanup discipline as invariant
- Lesson #N7 (NEW А'.7.x) — Gap audit между AUTHORED and Q-N ratification
- Lesson #N8 (NEW А'.7.x) — Pre-flight reproduction disproves diagnostic hypothesis
- Lesson #N9 (NEW А'.7.x) — Closure-protocol gap as soft-halt class (tied к К-L14 falsifiability criterion 6)
- Lesson #N10 (NEW Godot removal) — Brief leaning vs Phase 0 evidence reduction discipline
- **Lesson #N12 (NEW К-extensions cascade #2; SEMANTIC REFINED К-extensions cascade #3) — Defensive Reserved Stub Pattern**: When interface либо implementation should exist structurally without real implementation (dormant abstractions, reserved tiers, forward-options), implementations MUST handle invocation honestly per production composition context. **Sub-pattern A (test-only-fires)**: when command type CANNOT fire в production composition (test-only invocation pathway), use defensive throw (NotImplementedException) so tests exercising stub fail loudly — prevents lying-test surface. **Sub-pattern B (production-fires, REFINED К-extensions cascade #3 2026-05-23)**: when command type DOES fire в production composition (silent-throw would crash production), use silent stub body (empty method) с honest «DO NOT TEST — stub has no observable behavior; tests would lie by passing trivially» documentation; test discipline (Q-H-6 pattern) prevents test coverage. **Paired discipline с Lesson #25 refined**: Lesson #25 says «design abstractions when consumer materializes»; Lesson #N12 says «if you must ship structural surface ahead of implementation, choose A или B based on production-fires test». **Applications**: К-extensions cascade #2 (2026-05-23) — Sub-pattern A first application (DualFrontier.Launcher's RenderCommandDispatcher все 6 dispatch handlers throw NotImplementedException; valid because cascade #2 не executed Launcher main loop, so commands fired only от tests). К-extensions cascade #3 (2026-05-23) — Sub-pattern B first application + Sub-pattern A retention (3 of 6 dispatch arms — PawnState/ItemSpawned/TickAdvanced — converted к silent stubs after Phase 0 reads surfaced production composition fires; Crystalka mid-cascade ratification ratified semantic split). **Promotion gate (REFINED)**: third application с substantially-different sub-pattern usage OR sub-pattern usage в different domain (e.g. HUD primitives reserved skeleton, audio dispatcher reserved skeleton, либо network sync skeleton).
- **Lesson #N13 (NEW К-extensions cascade #2 α1 + cascade #3) — Commit integrity verification before commit**: Commit messages MUST не claim mutations что are не actually staged. Before committing, execution agent verifies `git diff --cached` content matches commit message claims. Mismatches trigger correction commits (per Lesson #8 discipline — separate commit, не amend), не silent commits с false claims. **Rationale**: К-extensions cascade #2 α1 commit message claimed sln mutation that was не actually staged; discovery 4 commits later led к α1.5 correction commit. Honest discovery + clean correction protocol preserved discipline, но prevention reduces correction overhead. Cascade #3 α0 commit (silent stub amendment) explicitly verified `git status` content matched message claims before commit. **Pattern**: `git status` + `git diff --cached --stat` before each `git commit`; cross-check against drafted commit message. **First observation**: К-extensions cascade #2 α1 (2026-05-23) — `a52996d` claimed sln mutation that wasn't staged; discovered β1, corrected by α1.5 (`8a8e507`). **Promotion gate**: second application с different mutation type (e.g. binary file omission, generated file omission, test fixture omission); promotes quickly likely given how often message/diff mismatch potential exists.
- **Lesson #N14 -- FORMALIZED at A'.9.1 Phase delta (see full section)**
- **Lesson #N17 -- FORMALIZED at A'.9.1 Phase delta (see full section)**

Full per-Lesson promotion rationale + application history в [K_CLOSURE_REPORT.md §6](../architecture/K_CLOSURE_REPORT.md#6--lessons-promotion-individual-decisions).

#### Lesson #9 — Survey phase before brief authoring (provisional)

Architecture recon surveys precede brief authoring когда «fully update LOCKED» arises и scope is undefined. Briefs are for known scope; surveys define scope. Switch authoring → survey mode.

**Application count**: 1 (Architecture Recon 2026-05-15).
**Promotion gate**: 2+ more strong applications.

#### Lesson #10 — Architecture audit + technical debt inventory in one pass (provisional)

Debt signals where compromise hid architectural truth. Combining audit + debt inventory surfaces both в same documentation pass.

**Application count**: 1 (Architecture Recon 2026-05-15).
**Promotion gate**: 2+ more strong applications.

#### Lesson #14 — Pre-existing drift cleanup as separate cascade (refined: deferrals must be respected) (provisional)

Pre-existing drift surfaced during prior cleanup gets deferral notes. Subsequent cleanup must respect deferrals, не override them without re-deliberation. Self-consistent governance behavior across cleanup cycles.

**Application count**: 1 strong (DRIFT-016 SC-4 halt in cleanup cascade 2026-05-16).
**Promotion gate**: 2+ more strong applications.

#### Lesson #15 — Emotional projection avoidance (provisional)

Earlier session lesson. Awaiting more evidence.

#### Lesson #16 — Brief length correlates с deliberation complexity, не execution scope (provisional)

Brief length scales с amount of decision-recording needed, не amount of mechanical work. Comprehensive defensive briefs preferred for context safety across session gaps.

**Application count**: pattern reasonable, applications needed.

#### Lesson #17 — Performance reasoning tactical vs strategic (provisional, may merge с #20)

Performance optimization is tactical; architectural integrity is strategic. Migration motivation must engage с architectural integrity, не just performance.

**Status**: refined elements folded into Lesson #20 «Refined element 4». May merge entirely с #20 at next deliberation.

#### Lesson #18 — Boundary crossing batching pattern (symmetric forward/reverse) (provisional)

When boundary crossing performance is invoked as objection к migration, check if batching pattern from existing layer can extend symmetric direction. Forward batching (managed→native AcquireSpan/BeginBatch precedent) suggests reverse batching (native→managed callback batch) is natural и supported.

**Application count**: 1 strong (.NET 10 + К10 batched callback ABI surface).
**Promotion gate**: 2+ more strong applications.

#### Lesson #19 — On-demand activation pattern (TickScheduler one wake among many) (provisional)

On-demand activation pattern from OS process scheduling applies к ECS system scheduling. Time-driven и event/state-driven systems both legitimate; scheduler unifies via wake-up registry. Architectural reduction: TickScheduler is one wake source among many, не the sole scheduling mechanism.

**Application count**: 1 (К-L13 candidate, К10 deliberation §3.7).
**Promotion gate**: 2+ more strong applications.

#### Lesson #21 — Redundancy check before default-inclusion (К-L14 complement) (provisional)

Default-inclusion bias под К-L14 не применяется когда proposed item дублирует функцию existing item. Mental check: «что **уникально** добавляет item к architectural surface?» Если ответ «ничего» — exclude. Complement к Lesson #20 (don't reject on cost grounds), не contradiction.

**Application count**: 1 strong (К9.5 cancellation 2026-05-17).
**Promotion gate**: 2+ more strong applications.

#### Lesson #23 candidate — Register classification can drift from actual document state

**Origin**: K8.5 deferral cascade (2026-05-18). Lesson #22 reconnaissance surfaced register classification drift — DOC-D-K8_5 entry classified `lifecycle: AUTHORED`, actual content skeleton-grade. Mismatch existed since A'.4.5 enrollment (2026-05-12) and persisted through subsequent governance cycles without detection.

**Pattern**: Register classification applied at enrollment time based on enrollment evidence (file exists, brief authored). Actual content state may differ at enrollment OR drift post-enrollment as project context shifts (e.g., audience deferral, scope reframing, schema extensions making prior classification obsolete).

**Application**: Extend Lesson #22 (read existing code before authoring) к include register entry vs actual content reconciliation. Pre-flight reads for brief authoring against existing registered documents should:
1. Read register entry (lifecycle, version, special_case_rationale)
2. Read document content itself
3. Reconcile entry classification with actual content state
4. If mismatch surfaced, reclassification cascade may be required before main brief work

**Strong applications counted**: 1 (К8.5 deferral cascade 2026-05-18).

**Formalization gate**: 2+ strong applications + formalization review at А'.8 K-closure report per S6 lock 2026-05-17.

**Complementary к**: Lesson #22 (read existing code first); Lesson #11 (architectural reduction redundancy check — applied к exclude К8.5 from skeleton framework based on register state, then refuted by content state — Lesson #11 also benefits from content-based reduction check).

**Potential analyzer encoding**: register classification verification rules (DOC-D entries cross-referenced with actual file content); deferred к А'.9 analyzer rule specification phase.

### Reference: K0 lessons learned

Concrete K0 closure lessons live в `docs/MIGRATION_PROGRESS.md` K0 entry (5 items). The descriptive-pre-flight principle in this section generalizes from those lessons; it is не a complete account of K0 — that lives в the migration tracker.