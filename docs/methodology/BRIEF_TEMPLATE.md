---
register_id: DOC-B-BRIEF_TEMPLATE
project: Dual Frontier
category: B
tier: 2
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-08-22
last_modified: 2026-12-22
content_language: en
next_review_due: 2027-Q1
title: Brief template -- the execution-brief scaffold
review_cadence: on-closure+quarterly
reviewer: Crystalka
provenance_note: 'Category B at tier 2 Live: an authoring form, revised in place as cascades use it. The rules a brief obeys live in the LOCKED documents it points at.'
---

# Brief template -- the execution-brief scaffold

The form of a Dual Frontier execution brief (`DOC-D-<CASCADE_NAME>_BRIEF`). A brief is
the specification of ONE cascade: its facts, its deliverables, its writer
specifications, its halts. How a cascade runs is `DEVELOPMENT_SYSTEM.md` section 3 (the
stages); what a brief carries and what it only cites is section 3.3 there (brief and
ratification). A change small enough for the small act (section 4 there) needs no brief.

## The CORE / KIND convention

Every section is tagged `[CORE]` or `[KIND: ...]`.

- `[CORE]` sections appear in EVERY brief. If one is empty for a cascade, keep the
  header and write "none" with a one-line reason -- the explicit "none" is the proof
  the question was asked.
- `[KIND: ...]` sections appear only for the named kinds: **phase-execution**,
  **doc-cascade**, **audit/recon**, **eradication/hygiene**, **governance**.

Section numbers are stable: a deleted KIND section leaves its number unused.

## How to instantiate

1. Ground the brief first: a recon report (`RECON_KICKOFF_TEMPLATE.md`), or the
   architect's own reading of the tree when the cascade is small.
2. Copy the lines between the two scaffold markers into `<CASCADE_NAME>_BRIEF.md` in
   the run home. The integrator places it at `tools/briefs/` and enrolls it at C1.
3. Turn the leading fenced `yaml` block into frontmatter: the opening fence and the
   closing fence each become a line `---`, the first of them is line 1 of the file, and
   the comment line inside the block is deleted.
4. Replace every `<...>` placeholder; delete every `> Guidance:` block once its
   section is written.
5. Delete the `[KIND]` sections that do not apply; keep every `[CORE]` section.
6. Validate before the operator sees it: place the brief at `tools/briefs/` in a
   scratch worktree, run `validate --armed` (`CODING_STANDARDS.md` section 9,
   verification gates), and check exit 0 AND a parsed count one higher than without it.
7. Review before ratification. A brief that carries a new locked design is read by one
   read-only lens, against the tree and the standing law. Any other brief gets the
   architect's own re-check of its section 2 facts against the tree.
8. Ratification: `DEVELOPMENT_SYSTEM.md` section 3.3.

## Hygiene that applies to every brief

- English, ASCII in new prose; the bi-script invariant ids keep the script the tree
  uses, and a census that targets them matches both scripts.
- Cite by document, section and topic (`CODING_STANDARDS.md` section 6.1, citation
  form). A rule with a home is cited, never restated.
- A figure, a "none" and an "only" are written as `DEVELOPMENT_SYSTEM.md` sections 3.2
  (recon) and 5.2 (writing the record) ask.
- Text the brief dictates for a tracker or a ledger row follows
  `DEVELOPMENT_SYSTEM.md` section 5.2 (writing the record).

---

## === BRIEF SCAFFOLD: copy from here ===

```yaml
# Quoting traps: a value holding a colon-space is quoted; an apostrophe inside single quotes is doubled.
register_id: DOC-D-<CASCADE_NAME>_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: Draft
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '<YYYY-MM-DD>'
last_modified: '<YYYY-MM-DD>'
content_language: en
next_review_due: null
title: '<CASCADE_NAME> -- <what the cascade does, in one sentence>'
authored_by: '<model> (architect session, <CASCADE_NAME>)'
basis: '<the recon report and the operator rulings the brief rests on, with dates>'
```

# <CASCADE_NAME> -- Execution Brief

> Guidance: one or two paragraphs. What is wrong or missing now, what this cascade
> does, and the single sentence that says "done". Then the cascade worktree and branch,
> and the conflict rule: a conflict with a standing document this cascade does not amend
> is a halt; with the tree, the tree wins and the difference is recorded.

## 1. Mission [CORE]

> Guidance: the milestone, and why this cascade precedes what it unblocks, if anything.
> One row per deliverable; the owner is a unit and the landing that carries it.

| D | Artifact | Version or action | Owner |
| - | -------- | ----------------- | ----- |
| D1 | this brief | enroll | integrator C1 |
| D2 | <artifact> | <version before and after> | <unit and landing> |

## 2. Established facts [CORE]

> Guidance: the measured facts the brief rests on, numbered, each traceable to the recon
> report or to a command. Mark (RV) every fact Phase 0 re-verifies: the base commit, the
> gate baseline, the counts, the anchors a writer will edit. A count carries its
> expression verbatim and what the expression cannot see. Name the leans the operator
> is asked to ratify.

(RV) = re-verified at Phase 0.

1. (RV) <fact, with its commit and instrument>

## 3. Phase 0 -- preconditions and checkpoint [CORE]

> Guidance: the architect runs it in the cascade worktree before a writer is dispatched. Keep the steps;
> fill in the expected values and the reads.

1. **Facts.** Every (RV) fact of section 2 re-verified. A difference on mutable
   surface, a moved figure included, is recorded (`DEVELOPMENT_SYSTEM.md` section 6, adapt
   and document); any other mismatch is H1.
2. **Baseline.** The stage gate of `DEVELOPMENT_HYGIENE.md` section 3 (local acceptance
   chain), with the native library present in the worktree (same section). When the base
   differs from a measured commit by documents only, that measurement is cited with its
   commit. Expected: <build, suite total/failed/skipped, selftest, smoke>; the known
   skips are those of `TESTING_STRATEGY.md` section 2.6 (honesty register).
3. **Validation.** `validate --armed` exit 0; otherwise H3.
4. **Shape read.** `FRAMEWORK.md` sections 14.3 and 14.4 (frontmatter fields, sentinel
   law), the live frontmatter of one document of the kind being edited, and the last
   entry of `AUDIT_TRAIL.yaml`.
5. **Mandatory reads.** <the recon report, the target files, the law sections cited here>

## 4. Topology [CORE]

> Guidance: the roles, stages and review rounds are `DEVELOPMENT_SYSTEM.md` sections 2
> and 3 -- do not describe them. Fill in: the units, each with its model, effort and
> exclusive file set (disjoint within a wave); the waves, by dependency; the seams the
> integrator writes itself; the axis of each review lens. One unit, or none, is a
> topology too: say so and why.

| Unit | Model / effort | File set | Wave |
| ---- | -------------- | -------- | ---- |
| <U-NAME> | <model / effort> | <paths> | <1> |

Seams (integrator): <files>.

## 5. Wave R -- survey agents [KIND: phase-execution | doc-cascade with code survey]

> Guidance: only for a survey the recon did not cover and the writers need. One
> read-only agent per front, each returning an inventory on a fixed schema; a writer
> states no claim about the code that its inventory lacks.

## 6. Checkpoints [CORE]

> Guidance: what is checked, after which landing, by which command, with the expected
> value. After a Wave R: its inventories reconciled against section 2 (H4 on a material
> contradiction). After the writers: every enforcement claim has an enforcer on disk,
> every citation opens at the section it names, no rule stands in two documents. The
> stage gate is `DEVELOPMENT_SYSTEM.md` section 3.7 (gates).

## 7. Execution / writer specifications [CORE]

> Guidance: one sub-section per unit, precise enough to write from: paths, anchors,
> names, exact text where the words matter, the proof that each new check can fail. A
> claim of enforcement names its enforcer; future capability is a pointer to
> `ROADMAP.md`. A landing that adds or changes tests carries the test plan of
> `TESTING_STRATEGY.md` section 6.1 (what a brief carries). Intended forms are mutable
> per `RESERVED_SURFACE_MUTABILITY.md` section 2 (the principle).

### 7.1 <U-NAME> -- <deliverable>

<specification>

## 8. <Kind-specific machinery> [KIND: governance | audit/recon | eradication/hygiene]

> Guidance: rename the section for its kind.
> - governance: the exact replacement text of a LOCKED document, or the plan its writer
>   follows and who line-reads it; a wholly new document may stand in Appendix A. Read
>   the target's live version before naming a bump.
> - audit/recon: the read-only design, the report schema, the held-out oracle.
> - eradication/hygiene: name the KEEP set. Classify a hit by the LIFECYCLE of its
>   document, never by its directory. Altering a historical record is the inverse error
>   and a halt. The green build after a removal is the proof of inertness; a regression
>   means the artifact was live -- halt, do not force.

## 9. S-LOCK invariants [CORE]

> Guidance: the structural locks this cascade adds or preserves, each with its verifying
> artifact (`TESTING_STRATEGY.md` section 4.4, S-LOCK verification). If none, write
> "none" and why.

## 10. Census discipline [CORE -- when reserved surface or markers are touched]

> Guidance: the pins and their expressions are `TESTING_STRATEGY.md` section 4 (census
> patterns). Every pin, hard (a syntax anchor) or soft (a vocabulary count), is asserted
> EXACTLY by `CensusMetaTests`: a commit that moves one updates it and records the delta.
> State which landings move which pin, from what to what; new `src/` prose can move a
> vocabulary pin. If no `src/` file is touched, write "none".

## 11. Commit plan [CORE]

> Guidance: one row per atomic commit, in dependency order. Subjects per
> `CODING_STANDARDS.md` section 8.1 (subject line). The tier decides the gates
> (`DEVELOPMENT_HYGIENE.md` section 3, per-commit duty by tier). The count of commits is
> an intended form.

| # | Subject | Content | Tier |
| - | ------- | ------- | ---- |
| C1 | `governance(<scope>): enroll the <CASCADE_NAME> brief` | brief, and the recon report when it is enrolled, + sync | document |
| C2 | `<type>(<scope>): <subject>` | <deliverable> | <document or code> |
| Cn | `governance(closure): <CASCADE_NAME> EVT -- <outcome>` | AUDIT_TRAIL entry, tracker write-back, brief to EXECUTED + sync | document |

## 12. REGISTER cascade [CORE]

> Guidance: the register protocol is `FRAMEWORK.md` section 14.1 (the inversion) and
> 14.6 (globals). Fill in: the ids enrolled, the version bump of each document with the
> rule that sets its class, the lifecycle flips, the ledger rows opened or closed, and
> the closure event.

## 13. Halt conditions (H-series) [CORE]

> Guidance: what a halt is and who rules on it is `DEVELOPMENT_SYSTEM.md` section 6
> (recover, adapt, halt). Keep H1-H6; add the halts this cascade alone needs.

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface
  (`RESERVED_SURFACE_MUTABILITY.md` section 3).
- **H2** a gate regresses against the Phase 0 baseline.
- **H3** `validate --armed` is nonzero.
- **H4** the recon or a survey contradicts the brief on a point a writer needs.
- **H5** a register value outside the closed vocabularies of `FRAMEWORK.md` section 14
  is needed.
- **H6** a decision is needed that neither the tree, the standing law nor this brief
  holds.
- **H7** <cascade-specific>
- Standing rails: `CODING_STANDARDS.md` sections 8.3 and 8.4 (hard prohibitions; pull
  request and merge); derived registers by `sync` only; `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

> Guidance: the protocol and the contents of the report are `DEVELOPMENT_SYSTEM.md`
> section 5 (closure). Fill in only what this cascade adds: the proofs the report must
> show, the standing documents whose prose this change makes false, and what is owed to
> the operator because no agent can verify it.

## 15. Out of scope [CORE]

> Guidance: the adjacent work a writer could wander into, each named with its owner: the
> next cascade, a ledger row, the operator.

## Appendix A -- <embedded document> [KIND: governance with a new/amended doc]

> Guidance: the exact final content of a new or wholly replaced standing document,
> between BEGIN and END markers, so that the words that land are the words ratified.

---

**End of <CASCADE_NAME>_BRIEF.md v1.0**

## === BRIEF SCAFFOLD: copy to here ===

---

**End of BRIEF_TEMPLATE.md**
