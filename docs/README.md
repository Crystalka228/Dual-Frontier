# Dual Frontier documentation

Dual Frontier is a falsifiable test of LLM-augmented systems engineering at one-person scale.
What is built to test it is a moddable simulation engine with declared invariants: a native C++
kernel under a managed C# shell, a multithreaded ECS and capability-based mod isolation.
A colony simulation sits on top as a realistic load. The claim and its falsifiability conditions
are in the [root README](../README.md).

## Reading order

1. [ARCHITECTURE](/docs/architecture/ARCHITECTURE.md), then
   [CONTRACTS](/docs/architecture/CONTRACTS.md): without them the assembly layout looks excessive.
2. [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](/docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md):
   what is engine and what is game.
3. [KERNEL_ARCHITECTURE](/docs/architecture/KERNEL_ARCHITECTURE.md): the invariants.
4. [METHODOLOGY](/docs/methodology/METHODOLOGY.md) and
   [DEVELOPMENT_SYSTEM](/docs/methodology/DEVELOPMENT_SYSTEM.md): how the work is done.

The module documents (`README.md`, `MODULE.md`) sit beside the code they describe.

## Architecture law

- [ARCHITECTURE](/docs/architecture/ARCHITECTURE.md): which layers and assemblies exist, and who may depend on whom?
- [CONTRACTS](/docs/architecture/CONTRACTS.md): what is the surface every layer can see, and how does it evolve?
- [GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY](/docs/architecture/GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY.md): what belongs to the engine and what to the game?
- [KERNEL_ARCHITECTURE](/docs/architecture/KERNEL_ARCHITECTURE.md): what are the K-L invariants and the C ABI of the native kernel?
- [ECS](/docs/architecture/ECS.md): how are entities and components stored and accessed?
- [EVENT_BUS](/docs/architecture/EVENT_BUS.md): how do systems talk, on which bus?
- [FIELDS](/docs/architecture/FIELDS.md): how are spatial fields stored and addressed?
- [THREADING](/docs/architecture/THREADING.md): how are systems scheduled and dispatched?
- [SCHEDULER_ARCHITECTURE](/docs/architecture/SCHEDULER_ARCHITECTURE.md): who plans and who dispatches a tick in the native scheduler?
- [CONCURRENCY_AND_MEMORY_MODEL](/docs/architecture/CONCURRENCY_AND_MEMORY_MODEL.md): which thread owns what, and what happens before what?
- [TIME_AND_CONSISTENCY_MODEL](/docs/architecture/TIME_AND_CONSISTENCY_MODEL.md): when does a write become visible, and to whom?
- [RESOURCE_OWNERSHIP_AND_LIFETIME](/docs/architecture/RESOURCE_OWNERSHIP_AND_LIFETIME.md): who releases each long-lived resource, and when?
- [ENGINE_LIFECYCLE_AND_TRANSACTIONS](/docs/architecture/ENGINE_LIFECYCLE_AND_TRANSACTIONS.md): how does the engine change state, and who recovers from a fault?
- [IDENTITY_AND_ABI_CONTRACT](/docs/architecture/IDENTITY_AND_ABI_CONTRACT.md): what identifies a thing, and what does the ABI promise?
- [EXECUTION_AUTHORITY_MATRIX](/docs/architecture/EXECUTION_AUTHORITY_MATRIX.md): which implementation is the authority in each domain?
- [MOD_OS_ARCHITECTURE](/docs/architecture/MOD_OS_ARCHITECTURE.md): how is a mod loaded, limited, faulted and unloaded?
- [MODDING](/docs/architecture/MODDING.md): how do I write a mod?
- [VULKAN_SUBSTRATE](/docs/architecture/VULKAN_SUBSTRATE.md): how are rendering and compute built on one Vulkan device?
- [PERFORMANCE](/docs/architecture/PERFORMANCE.md): what are the frame and tick budgets, and what enforces them?
- [ANALYZER_RULES](/docs/architecture/ANALYZER_RULES.md): which analyzer rules ship, and at what severity?
- [FHE_INTEGRATION_CONTRACT](/docs/architecture/FHE_INTEGRATION_CONTRACT.md): on what terms could homomorphic encryption be added (dormant)?

## Methodology law

- [METHODOLOGY](/docs/methodology/METHODOLOGY.md): what is the method, what was claimed and what was measured?
- [DEVELOPMENT_SYSTEM](/docs/methodology/DEVELOPMENT_SYSTEM.md): how is a change made, reviewed and closed?
- [CODING_STANDARDS](/docs/methodology/CODING_STANDARDS.md): how must code, comments and commits look?
- [TESTING_STRATEGY](/docs/methodology/TESTING_STRATEGY.md): which tests exist, and what must a change pin?
- [DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md): which commands build and check the repository?
- [RESERVED_SURFACE_MUTABILITY](/docs/methodology/RESERVED_SURFACE_MUTABILITY.md): which names and counts in a brief may differ from the tree?
- [PIPELINE_METRICS](/docs/methodology/PIPELINE_METRICS.md): what did the pipeline measure, per era?
- [MAXIMUM_ENGINEERING_REFACTOR](/docs/methodology/MAXIMUM_ENGINEERING_REFACTOR.md): which further discipline tracks are on the backlog?
- [BRIEF_TEMPLATE](/docs/methodology/BRIEF_TEMPLATE.md) and
  [RECON_KICKOFF_TEMPLATE](/docs/methodology/RECON_KICKOFF_TEMPLATE.md): what form do a brief and a recon dispatch take?
- [SECRET_SCANNING](/docs/SECRET_SCANNING.md): how is the history scanned for secrets?

## Governance law

- [FRAMEWORK](/docs/governance/FRAMEWORK.md): how is a document registered, versioned and checked?
- [PROJECT_AXIOMS](/docs/governance/PROJECT_AXIOMS.md): which axioms decide scope and trade-offs?
- [SYNTHESIS_RATIONALE](/docs/governance/SYNTHESIS_RATIONALE.md): where do the register's rules come from?
- [BYPASS_LOG](/docs/governance/BYPASS_LOG.md): when was the governance gate skipped?

## Drafts and design

- [PERSISTENCE_SNAPSHOT_CONTRACT](/docs/architecture/PERSISTENCE_SNAPSHOT_CONTRACT.md): what must a save hold (a draft, not law)?
- [mechanics](/docs/mechanics/README.md): how are the game mechanics meant to work?

## Live trackers

- [ROADMAP](/docs/ROADMAP.md): what comes next, and in which order.
- [LEDGER](/docs/LEDGER.md): open findings; closed ones are in [LEDGER_ARCHIVE](/docs/LEDGER_ARCHIVE.md).
- [VANILLA_SEPARATION_MIGRATION_PLAN](/docs/architecture/VANILLA_SEPARATION_MIGRATION_PLAN.md): the waves that move the game out of the engine.
- [K_EXTENSIONS_LEDGER](/docs/architecture/K_EXTENSIONS_LEDGER.md) and
  [K_L14_EVIDENCE_DASHBOARD](/docs/architecture/K_L14_EVIDENCE_DASHBOARD.md): kernel extensions and the evidence for K-L14.
- [IDEAS_RESERVOIR](/docs/IDEAS_RESERVOIR.md): ideas recorded and not committed to.

## History

- [ROADMAP_HISTORY_REPORT](/docs/reports/ROADMAP_HISTORY_REPORT.md): the finished phases, as ROADMAP told them.
- [MIGRATION_PROGRESS](/docs/MIGRATION_PROGRESS.md): the kernel and runtime migration tracker, deprecated.

## The full index

[REGISTER.yaml](/docs/governance/REGISTER.yaml) lists every governed document.
[CURRENT_AUTHORITY_SURFACE.yaml](/docs/governance/CURRENT_AUTHORITY_SURFACE.yaml) lists the documents
in force. Both are derived from the documents' frontmatter; neither is edited by hand.

---
register_id: DOC-G-DOCS_README
project: Dual Frontier
category: G
tier: 2
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-07-15
last_modified: 2026-12-22
content_language: en
next_review_due: 2027-Q3
title: Dual Frontier documentation guide
review_cadence: on-closure+quarterly
last_review_date: 2026-12-22
last_review_event: 'REV_6 (CORPUS_REVISION_1) 2026-12-22: ROADMAP is described as the plan it now is; finished work has its own group.'
reviewer: Crystalka
---
