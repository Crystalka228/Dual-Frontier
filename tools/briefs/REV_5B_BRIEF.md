---
register_id: DOC-D-REV_5B_BRIEF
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
title: 'REV_5B -- module documents take a short form that does not age: one per project, purpose, prohibitions, hidden behaviour, tests; the documentation guide and the live links are repaired -- the seventh cascade of CORPUS_REVISION_1'
authored_by: Claude Opus (architect session, CORPUS_REVISION_1)
last_review_event: 'REV_5B EXECUTED 2026-12-22 (EVT-2026-12-22-REV_5B) on claude/rev-5b. Operator ruling E-2 ratified in chat on 2026-12-22. Lifecycle Draft -> EXECUTED.'
basis: 'recon R4 of 2026-12-22 (/mnt/Work/Temporal/rev5-run/recon/R4.md), operator ruling E-2 (the short form), architect rulings E-24 to E-28 (/mnt/Work/Temporal/rev5-run/RULINGS.md), ledger rows F-21 and F-84'
---

# REV_5B -- Execution Brief

Eighty module documents hold about 4500 lines, and recon found 216 stale places in them: lists of files
that are gone, examples of an API that never shipped, tasks finished long ago. They age because
they repeat the code. Done = each project has one short document that says what the code cannot,
the rest are gone, `docs/README.md` guides, live links resolve, and F-21 and F-84 are closed.

Worktree `/mnt/Work/_wt/df-rev-5b`, branch `claude/rev-5b`. A conflict with a standing document
this cascade does not amend is a halt; with the tree, the tree wins and the difference is recorded.

## 1. Mission [CORE]

| D | Artifact | Version or action | Owner |
| - | -------- | ----------------- | ----- |
| D1 | this brief | enroll | C1 |
| D2 | FRAMEWORK 3.2.4: the form of a module document | MINOR | architect, C2 |
| D3 | `src/` Contracts, Core, Core.Interop, Application, Application/Loop, Application/Modding | rewrite; their other subfolder documents removed | U-ENG, C3 |
| D4 | `src/` AI, Components, Events, Systems, Persistence, Launcher, Runtime, Runtime/Compute, Runtime/Native, Crypto.Future | rewrite or new; their other subfolder documents removed | U-GAME, C4 |
| D5 | `mods/`, `native/`, `tests/`, `tools/briefs/` | rewrite, new and removed per E-24, E-25 | U-MNT, C5 |
| D6 | `docs/README.md`, `tools/governance/MODULE.md`, links in live documents | guide; additions; repairs | U-DOC, C6 |
| D7 | LEDGER, LEDGER_ARCHIVE, AUDIT_TRAIL, this brief | closing landing | C7 |

## 2. Established facts [CORE]

(RV) = re-verified at Phase 0.

1. (RV) The base is `main` after REV_5A; no file under `src/`, `mods/`, `native/` or `tests/`
   other than Markdown differs from `7c0dc93`, where R4 measured.
2. (RV) R4 front A: the writer facts for each project (purpose, dependencies, public types,
   tests), and 216 numbered loci. The loci say what was wrong; the new documents do not repair
   them one by one.
3. (RV) A README carries its frontmatter at the END of the file, any other document at the top.
4. (RV) Some module documents are cited by living documents and by code comments. Every citation
   of a removed document is found by `git grep` and re-pointed or dropped by the unit that
   removes it, if the citing file is in its set, and reported to the integrator otherwise.

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts of section 2.
2. **Baseline.** Document-only: `validate --armed` exit 0, Governance.Tests 140 of 140.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** FRAMEWORK 14.3; the live frontmatter of one README and one MODULE document.
5. **Mandatory reads.** R4 front A for the unit's set; rulings E-2 and E-24 to E-28.

## 4. Topology [CORE]

| Unit | Model / effort | File set | Wave |
| ---- | -------------- | -------- | ---- |
| U-ENG | sonnet / medium | D3 | 1 |
| U-GAME | sonnet / medium | D4 | 1 |
| U-MNT | sonnet / medium | D5 | 1 |
| U-DOC | sonnet / medium | D6 | 1 |

Seams (integrator): citations of removed documents outside the units' sets; the ledger; the
audit trail; the derived registers. One lens after the wave, on both axes: the text is short and
its claims are few. The lens over the repairs follows as always.

## 5. Wave R

None: R4 is the survey.

## 6. Checkpoints [CORE]

- The module documents that remain are exactly those of E-24; none exceeds 60 lines without its
  frontmatter.
- `links.py` of R4 reports no broken link in a Live or LOCKED document.
- No living document or code comment names a removed module document.

## 7. Execution / writer specifications [CORE]

### 7.1 The form (D2 is its law)

A module document holds, in this order and only where there is something to say:
1. **Purpose.** Two or three sentences: what the project is for and who uses it.
2. **Boundaries.** What it may not do or reference, and why; the law it lives under, by document
   and section.
3. **What the code does not show.** Ownership, threads, order, a stub that looks finished, a
   type nobody calls, a trap. Each a fact somebody would otherwise learn the hard way.
4. **Tests.** Where its behaviour is pinned.

It never holds: a list of files or types, a code example, a task list, a phase or milestone,
history, a count. A type is named only when a sentence is about it. A rule with a home elsewhere
is a pointer.

### 7.2 Common to the units
- Read the code of the project, not only R4. A claim that cannot be checked in the code is not
  written.
- Before removing a document, move up each sentence of it that is true, is not visible in the
  code and has no other home. Most have none; say in the report what was kept.
- Keep the `register_id` of a document that stays. New ids: DOC-F-MODS-VANILLA-SCENARIO,
  DOC-F-MODS-WEATHER, DOC-F-MODS-WEATHER-CONTRACTS, DOC-F-SRC-CRYPTO-FUTURE.
- Frontmatter: `last_modified` and `last_review_date` 2026-12-22; `last_review_event` in one
  sentence; drop `last_modified_commit`.

### 7.3 U-DOC
`docs/README.md` becomes a guide of one page: what the project is, a reading order, the law
documents grouped with one line each, the trackers, and where the full index is. The dead and
superseded links of R4 front C go. `tools/governance/MODULE.md` gets the six facts of R4 front D.
The broken links of R4 front B, rows 217 to 233, are repaired where they stand (E-28).

## 8. Kind-specific: doc cleanup [KIND: eradication/hygiene]

KEEP set: every module document E-24 names; every document that is not a module document. A
removal is right when the project's document says everything true that the removed one said and
the code does not. Records that name a removed file keep their bytes.

## 9. S-LOCK invariants [CORE]

None: no structural invariant is added.

## 10. Census discipline [CORE]

None: no `.cs` file under `src/` is touched, unless a comment names a removed document; then the
comment law and the pins apply to that commit.

## 11. Commit plan [CORE]

| # | Subject | Content | Tier |
| - | ------- | ------- | ---- |
| C1 | `governance(rev-5b): enroll the REV_5B brief` | D1 + sync | document |
| C2 | `docs(framework): a module document says what the code cannot` | D2 + sync | document |
| C3 | `docs(src): the engine projects get one short document each` | D3 + sync | document |
| C4 | `docs(src): the game, host and runtime projects get one short document each` | D4 + sync | document |
| C5 | `docs(modules): mods, native, tests and briefs get one short document each` | D5 + sync | document |
| C6 | `docs(guide): docs/README guides, and live links resolve` | D6 + sync | document |
| C7 | `governance(closure): REV_5B EVT -- module documents that do not age` | D7 + sync | document |

## 12. REGISTER cascade [CORE]

New ids: the four of 7.2 and DOC-D-REV_5B_BRIEF. The ids of removed documents retire with their
files; the event lists them. Ledger: F-21 and F-84 close. One EVT.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface
  (`RESERVED_SURFACE_MUTABILITY.md` section 3).
- **H2** a gate regresses against the Phase 0 baseline.
- **H3** `validate --armed` is nonzero.
- **H4** a removed document holds a rule that has no other home and does not fit the form.
- **H5** a register value outside the closed vocabularies of `FRAMEWORK.md` section 14 is needed.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- Standing rails: `CODING_STANDARDS.md` sections 8.3 and 8.4; derived registers by `sync` only;
  `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5. The report shows the three checkpoints of section 6, the lines
before and after, and the list of retired ids.

## 15. Out of scope [CORE]

Any code change beyond a comment that names a removed document. Lifecycle flips, review dates and
history moves (REV_6). The architecture documents (REV_5A).

---

**End of REV_5B_BRIEF.md v1.0**
