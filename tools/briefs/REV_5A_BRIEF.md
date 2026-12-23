---
register_id: DOC-D-REV_5A_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '2026-12-22'
last_modified: '2026-12-22'
content_language: en
next_review_due: null
title: 'REV_5A -- the architecture documents describe the engine that exists: the deleted composition root leaves them, RESOURCE_OWNERSHIP_AND_LIFETIME is rewritten from measurement, requirements name evidence that is there -- the sixth cascade of CORPUS_REVISION_1'
authored_by: Claude Opus (architect session, CORPUS_REVISION_1)
last_review_event: 'REV_5A EXECUTED 2026-12-22 (EVT-2026-12-22-REV_5A) on claude/rev-5a. Operator rulings E-1, E-3 and E-4 ratified in chat on 2026-12-22. Lifecycle Draft -> EXECUTED.'
basis: 'recon R1, R2, R3 of 2026-12-22 (/mnt/Work/Temporal/rev5-run/recon/), operator rulings E-1 to E-4 and architect rulings E-5 to E-17 (/mnt/Work/Temporal/rev5-run/RULINGS.md), ledger rows F-72, F-84, F-88, F-93'
---

# REV_5A -- Execution Brief

The LOCKED architecture documents still describe a composition root that was deleted in August
and a shutdown that was unbuilt in July. Recon measured 183 stale places. Done = every live
document in `docs/architecture/` and the governance files of section 1 says what the code does at
the base, `validate --armed` is green, and F-72, F-88 and F-93 are closed.

Worktree `/mnt/Work/_wt/df-rev-5a`, branch `claude/rev-5a`. A conflict with a standing document
this cascade does not amend is a halt; with the tree, the tree wins and the difference is recorded.

## 1. Mission [CORE]

| D | Artifact | Version or action | Owner |
| - | -------- | ----------------- | ----- |
| D1 | this brief | enroll | C1 |
| D2 | RESOURCE_OWNERSHIP_AND_LIFETIME | rewrite, MAJOR | U-ROL, C2 |
| D3 | KERNEL_ARCHITECTURE, SCHEDULER_ARCHITECTURE, THREADING, CONCURRENCY_AND_MEMORY_MODEL, ENGINE_LIFECYCLE_AND_TRANSACTIONS | re-anchor | U-KER, C3 |
| D4 | MOD_OS_ARCHITECTURE, MODDING, CONTRACTS | re-anchor | U-MOD, C4 |
| D5 | ARCHITECTURE, ECS, EXECUTION_AUTHORITY_MATRIX, IDENTITY_AND_ABI_CONTRACT, TIME_AND_CONSISTENCY_MODEL, PERFORMANCE, PERSISTENCE_SNAPSHOT_CONTRACT, VULKAN_SUBSTRATE, VANILLA_SEPARATION_MIGRATION_PLAN | re-anchor | U-GEN, C5 |
| D6 | REQUIREMENTS.yaml, ANALYZER_RULES, PROJECT_AXIOMS, FRAMEWORK, SYNTHESIS_RATIONALE, ROADMAP, MIGRATION_PROGRESS, PHASE_A_PRIME_SEQUENCING, K_EXTENSIONS_LEDGER, K_L14_EVIDENCE_DASHBOARD, K_CLOSURE_REPORT | the K-L canon and the evidence | U-CAN, C6 |
| D7 | LEDGER, LEDGER_ARCHIVE, AUDIT_TRAIL, this brief | closing landing | C7 |

## 2. Established facts [CORE]

(RV) = re-verified at Phase 0.

1. (RV) The base is `main` after REV_4; no file under `src/`, `mods/`, `native/` or `tests/`
   differs from `7c0dc93`, where the recon measured.
2. (RV) The stale places are the numbered rows of R1 (63), R2 sections B and C (68) and R3 (52).
   They overlap where two reports name one line. Each row is a claim: the unit opens the code
   before it writes.
3. (RV) `GameBootstrap.cs` and `GameContext.cs` do not exist. Their successors are
   `EngineComposer.CreateSession` and `EngineSession` (`src/DualFrontier.Application/Loop/`).
4. (RV) Section numbers of RESOURCE_OWNERSHIP_AND_LIFETIME are cited from code and documents (R2
   section G): 2, 4, 4.1, 4.4, 6.2 and the step labels S1 to S8 keep their numbers.

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts of section 2, by `git diff --stat 7c0dc93 -- src mods native tests`.
2. **Baseline.** A document-only cascade: `validate --armed` exit 0 and Governance.Tests 140 of
   140 at the base (`DEVELOPMENT_HYGIENE.md` section 3).
3. **Validation.** As above; otherwise H3.
4. **Shape read.** Done by the architect at REV_4 on the same day.
5. **Mandatory reads.** Per unit, its recon report and RULINGS.md.

## 4. Topology [CORE]

| Unit | Model / effort | File set | Wave |
| ---- | -------------- | -------- | ---- |
| U-ROL | sonnet / high | D2 | 1 |
| U-KER | sonnet / high | D3 | 1 |
| U-MOD | sonnet / medium | D4 | 1 |
| U-GEN | sonnet / medium | D5 | 1 |
| U-CAN | sonnet / medium | D6 | 1 |

Seams: the ledger, the audit trail, the derived registers. Lens A: the documents against the code
(it opens the code for what the units wrote). Lens B: the record, the canon and the form.

## 5. Wave R

None: R1 to R3 are the survey.

## 6. Checkpoints [CORE]

- After C6: no live document in `docs/architecture/` names a file under `src/` that does not
  exist, records and dated notes excepted; `GameBootstrap` stands only in records, history rows
  and sentences that say it was deleted.
- Every `verified_by` file of REQUIREMENTS.yaml exists, and every identifier in a `test_method`
  is found in its file.

## 7. Execution / writer specifications [CORE]

Common to all units:
- The recon row says where and what; the code decides. A row that turns out wrong is reported.
- Cite code by file and member, never by line number (`CODING_STANDARDS.md` section 6.1). A line
  anchor in a sentence the unit edits is replaced; one elsewhere is left.
- State what is, in the present tense. A past state leaves the text. A target not built is called
  a target and points at its ledger row or at ROADMAP.
- History rows, dated notes and records keep their bytes. Law text changes only where a row or a
  ruling says so. Banners that a repair makes false are removed.
- Each LOCKED document: version bump by its own protocol (PATCH for re-anchoring, MINOR where a
  target became present truth), dates, `last_review_event` in one sentence, one history row.

### 7.1 U-ROL
Rewrite the document from R2: sections A to H are the measurement. Keep the section numbers of
2.4, the definitions and the four laws. The section 2 table states for each resource: owner,
creation, who may touch it, release step, what a failed construction and a second Dispose do, the
pinning test. Add the resources R2 section F lists as missing. Section 4.1 is the law of the
shutdown transaction as К-L20 runs it, S7 before S6 (E-3), with the reason. Section 4.4 stops
being a sketch and points at 4.1. Rulings E-3 and E-16. One short section "Not built" holds the
unbuilt targets of R2 section E with F-98. Shorter than today.

### 7.2 U-KER
R1 rows 8 to 33, R2 rows 61, 63 to 67, R3 rows 18 and 41. Rulings E-4, E-5. KERNEL_ARCHITECTURE
Part 0 is the canon: its table and invariant texts are not edited.

### 7.3 U-MOD
R1 rows 50 to 55, R3 rows 1 to 15 and 43, R1 "seen outside the front". Ruling E-12, E-4. The note
of 10.3 that corrected the old text is folded into it.

### 7.4 U-GEN
R1 rows 1 to 7, 34 to 49, 56 to 58, 63, 64; R2 rows 62 and 68; R3 row 42. Rulings E-4, E-6 to E-9, E-11.

### 7.5 U-CAN
R3 rows 16, 17, 19 to 33, 40, 44 to 52; R1 rows 59 to 62. Rulings E-4, E-10, E-13 to E-15. In
PROJECT_AXIOMS only the number changes.

## 8. Kind-specific: governance [KIND: governance]

The architect line-reads D2 whole and the diffs of D3 to D6.

## 9. S-LOCK invariants [CORE]

None: no structural invariant is added.

## 10. Census discipline [CORE]

None: no `src/` file is touched.

## 11. Commit plan [CORE]

| # | Subject | Content | Tier |
| - | ------- | ------- | ---- |
| C1 | `governance(rev-5a): enroll the REV_5A brief` | D1 + sync | document |
| C2 | `docs(resource-ownership)!: the document is rewritten from the engine that ships` | D2 + sync | document |
| C3 | `docs(kernel): the kernel and concurrency documents name the session that exists` | D3 + sync | document |
| C4 | `docs(mod-os): a mod fault is described as the scheduler routes it` | D4 + sync | document |
| C5 | `docs(architecture): the deleted composition root leaves the architecture documents` | D5 + sync | document |
| C6 | `docs(canon): the invariant numbers and the requirement evidence match the tree` | D6 + sync | document |
| C7 | `governance(closure): REV_5A EVT -- the architecture documents describe the engine that exists` | D7 + sync | document |

## 12. REGISTER cascade [CORE]

New id: DOC-D-REV_5A_BRIEF. Ledger: F-72, F-88, F-93 close; F-23 and F-24 close (their documents
are SUPERSEDED); F-84 narrows to the module documents (REV_5B); F-28 and F-41 narrow to what
holds; F-97 and F-98 are minted; F-83 gets a dated append. One EVT.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface
  (`RESERVED_SURFACE_MUTABILITY.md` section 3).
- **H2** a gate regresses against the Phase 0 baseline.
- **H3** `validate --armed` is nonzero.
- **H4** the code contradicts a ruling of this cascade.
- **H5** a register value outside the closed vocabularies of `FRAMEWORK.md` section 14 is needed.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- **H7** an invariant text of KERNEL_ARCHITECTURE Part 0 or an axiom would have to change beyond E-4.
- Standing rails: `CODING_STANDARDS.md` sections 8.3 and 8.4; derived registers by `sync` only;
  `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5. The report shows the two checkpoints of section 6 with their
expressions.

## 15. Out of scope [CORE]

Module documents, indexes, broken links (REV_5B). Structure, lifecycle flips, review dates
(REV_6). Any code: F-97 and F-98 are recorded, not repaired. `historical/` and `docs/reports/`.

---

**End of REV_5A_BRIEF.md v1.0**
