---
register_id: DOC-B-DEVELOPMENT_SYSTEM
project: Dual Frontier
category: B
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: '1.1.0'
first_authored: 2026-12-22
last_modified: 2026-12-23
content_language: en
next_review_due: 2027-Q2
title: Development system
review_cadence: on-change+annual
last_review_date: 2026-12-23
last_review_event: 'IMPROVEMENT_1 2026-12-23 -- MINOR 1.0.1 -> 1.1.0. The rules the operator accepted from the first improvement reading.'
reviewer: Crystalka
---

# Development system

How a change to this repository is made: who does what, in which order, what each step owes, and when the
work stops.

## 1. Authority and the pointer law

This document is Category B, Tier 1, LOCKED. It governs the process of a change, from the first question to
the check after the merge. It does not govern the content of the change.

- **The pointer law.** A rule that has a home in another document is named here by a pointer: the document
  and the section. The home holds the rule. A rule with no other home is written here, once.
- The words beside a pointer name its topic. They are not the rule.
- Where this document and a pointed home disagree, the home wins and this document is corrected.
- **The kit is named, never cited.** Skills, agent definitions, the workflow driver and agent memory are
  instruments. They live outside the tree. None of them is law, and no document takes its authority from
  one. Where the kit and this document differ, the kit is corrected.

A change runs in one of two forms: a **cascade** (section 3), which has a brief, or a **small act** (section
4), which has none.

A **landing** is one commit of a cascade's commit plan. A **wave** is a set of landings whose writers work
in parallel. A **stage** is a wave with its landings, or the
work from the end of the last wave to the push.

## 2. Roles and places

### 2.1 Roles

- **Operator.** The human. Gives direction and answers the questions that change scope or law.
- **Architect.** Grounds the work in the tree, puts leans to the operator, writes the brief, dispatches the
  agents, rules on halts. Reads the landed files line by line before publication. An agent's report does not
  replace that reading.
- **Recon.** Read-only. Measures what the brief will rest on and returns a report.
- **Unit.** Writes one landing in its own worktree, inside an exclusive file set. Returns a patch and a
  report.
- **Integrator.** Lands the patches one at a time and writes the seams (section 3.6).
- **Lens.** A read-only reviewer with one axis.

Who commits, who pushes and who merges: [CODING_STANDARDS](./CODING_STANDARDS.md) section 8.4.

Every agent is dispatched with an explicit model and an explicit effort. This document names no model.

### 2.2 Places

- **The operator's checkout** is read-only to every agent.
- **The cascade worktree** holds the work branch. The integrator works there.
- **A unit's worktree** is its own and is detached at the base commit its dispatch names. A lens that
  mutates code does so in a worktree of its own.
- **The run home** is outside the tree (section 9).

A unit or a lens removes its worktree after its patch and report are written, unless the tool that made the
worktree keeps it. The architect then removes it after the landing.

Where the tool lets no agent work in the cascade worktree, the architect does the integrator's part, and the
event says so.

## 3. The stages

### 3.1 Grounding and leans

- The architect reads the tree at a named commit before proposing anything. A handoff, a memory or an
  earlier report says where to look. It is not evidence.
- A question that changes scope or law goes to the operator as a **lean**: the recommended answer, the
  alternatives and the reason. A lean is not a decision until the operator answers.
- A question that belongs to one cascade is asked just before that cascade.

### 3.2 Recon

- Form: [RECON_KICKOFF_TEMPLATE](./RECON_KICKOFF_TEMPLATE.md).
- A brief rests on measured facts. A fact nobody has measured on the current tree is sent to recon first. A
  brief that needs no recon says so and names the source of its facts.
- The recon agent returns its report. The architect files it in the run home.
- A finding carries its place, the command that found it, the count, and what that command cannot see.
- A sweep of the corpus sorts documents by their lifecycle, never by their directory. A living instruction
  can stand in a folder of records.
- The architect opens the rows the brief will rest on before writing the brief.

### 3.3 Brief and ratification

Form: [BRIEF_TEMPLATE](./BRIEF_TEMPLATE.md). The four rules below bind a brief and a dispatch alike.

**Citation.** A brief cites a standing document by section. It does not restate it. Standing documents are
the authority a brief builds on, not material it copies.

**What a brief carries and what it cites.**
- It carries what belongs to this change alone: the named deliverables, the test lists, the file grants, the
  commit plan, the coverage anchors, the count deltas, one or two representative bodies, the halt
  conditions, and the intended forms ([RESERVED_SURFACE_MUTABILITY](./RESERVED_SURFACE_MUTABILITY.md)
  section 2).
- It cites conventions, harness and isolation patterns, census contracts and their expressions, waiver
  discipline, commit law and closure duties.
- For tests, [TESTING_STRATEGY](./TESTING_STRATEGY.md) sections 6.1 and 6.2 hold the split.

**The boundary rule.** Reusable across changes: a standing document. Specific to this change: the brief. In
doubt: put it in the standing document, then cite it.

**The anti-pattern rule.**
- A brief that contradicts a standing document is wrong by default.
- Either the brief is corrected, or the standing document is amended through its own protocol. This happens
  before the brief is ratified.
- Executing a ratified brief across a known contradiction is a halt, not a precedent.
- A contradiction found after the brief is EXECUTED leaves the brief as it is. The standing document wins,
  and the discrepancy becomes a row of the findings ledger ([LEDGER](/docs/LEDGER.md)).

**Ratification.**
- The operator ratifies a brief in chat. The closure event records that act.
- The brief is enrolled as Draft by the first landing and becomes EXECUTED in the closing landing.
  Ratification does not change its lifecycle field: FRAMEWORK section 3.4.1
  ([FRAMEWORK](/docs/governance/FRAMEWORK.md), forbidden combinations).

### 3.4 Dispatch

The architect runs Phase 0 of the brief before the first dispatch of a writer. A recon dispatch is the
filled RECON_KICKOFF_TEMPLATE. Any other dispatch carries:
- the path of the brief, the numbers of the sections that are the agent's work, and the paths of the kickoff
  and the rulings (sections 9 and 6);
- the base commit, and the exclusive file set or, for a lens, the axis;
- the red proofs it must show (section 3.5);
- the exact path of the patch and of the report;
- the gates its landing owes by tier (section 3.7).

A dispatch names law by document and section and never paraphrases it. The agent opens the section. Where a
dispatch and the brief differ, the brief wins and the agent reports the difference. Units that run in parallel
have disjoint file sets.

### 3.5 Writers

- A unit checks its base commit before the first edit.
- It edits its file set and nothing else. A needed edit outside the set is a halt.
- **Red proof.** A new guard, gate or regression test is seen failing once, for the reason it exists, before
  it is seen passing. The report holds both readings.
- **The source, not the text before.** A statement that is rewritten, in a document or in a comment, is checked
  against the code or the law it speaks about. The sentence it replaces is no evidence. The same holds for a
  repair text a lens proposes and for a ruling of the architect.
- A unit works out its own gates from the per-commit duty (section 3.7) and reports the set it ran. If the
  dispatch names a different set, the unit reports that.
- A measurement in a fresh worktree waits for the native library:
  [DEVELOPMENT_HYGIENE](./DEVELOPMENT_HYGIENE.md) section 3.
- The patch is `git diff --cached --binary` over exactly the file set. It holds no derived register file;
  the integrator regenerates those.
- The report holds the gate readings, the red proofs, the census deltas, the surface revisions and every
  halt, for the integrator to carry into the commit body.

Every agent ends its report with `RETURNED: <n>`, the number of items it returned: files in a patch,
findings of a lens. The architect counts what arrived against it.

### 3.6 Integration and the standing cures

- One patch is one commit, in the order of the commit plan. Commit form: CODING_STANDARDS sections 8.1 and
  8.2.
- Before applying a patch, the integrator checks that it touches only its unit's file set.
- A **seam** is a place that two units would both have to write. The brief or a ruling declares it, no unit
  touches it, and the integrator writes it.

Four conflicts have a standing cure and are not halts:

1. **A conflict in a derived register file.** Regenerate the file with `sync` (DEVELOPMENT_HYGIENE section
   4).
2. **A conflict inside a declared seam.** The integrator writes the seam.
3. **A figure in the brief that the tree has moved.** The tree's figure is used and recorded as a surface
   revision (RESERVED_SURFACE_MUTABILITY section 5).
4. **A comment in a patch that breaks the comment law** (CODING_STANDARDS sections 6.2 and 6.3). The
   integrator corrects the comment and notes it in the commit body.

Any other conflict is a halt.

### 3.7 Gates and the shared-tree check

- Which gates a commit owes, and when the whole local chain runs: DEVELOPMENT_HYGIENE section 3 (per-commit
  duty by tier; local acceptance chain).
- How tests are run and when a run is complete: TESTING_STRATEGY section 8.
- What each gate is: CODING_STANDARDS section 9.

A unit's green result does not stand for the landing. The integrator runs the landing's gates on the cascade
branch, before the commit.

The **stage gate** is the one gate run that ends a stage. What it holds, the whole local chain or the
document-tier gates alone, is DEVELOPMENT_HYGIENE section 3.

**The shared-tree check.** An edit made by mistake in the operator's checkout is invisible to every gate. So
the output of `git status --porcelain` in the checkout is recorded at dispatch, and the command is run again
before the patches are landed. The two outputs must be equal; the recorded one need not be empty. A
difference is a halt.

### 3.8 Review and the stopping rule

**The round.** After the last wave, two lenses read the tip of the branch on disjoint axes:
- one takes the code and its tests, by mutation: it breaks each new guard and names the test that goes red.
  In a cascade that changes no code it takes the law itself: every pointer opened, contradictions between
  documents, and whether an agent could follow the text;
- the other takes the record and the form: ledger rows, frontmatter, figures, dates, bytes that should not
  have moved, commit subjects and bodies. In a cascade that changes code it also takes the law: every
  citation the cascade wrote or moved, and contradictions between documents.

**What the old one held.** When a document is split, replaced or retired, one of the two lenses reads the old text
section by section against what replaces it and asks of each: what did it hold that nothing holds now?

**A finding** carries an id, a priority, its place, the evidence and a proposed repair. A lens marks what it
reproduced and what it did not. The priorities:
- **P1**: the change does the wrong thing, or a law or record states something false that a reader will act
  on.
- **P2**: a defect that is wrong to merge but reaches less far.
- **P3**: anything that may be merged as it is.

**The repair round.**
- The integrator reproduces each finding first, then marks it CONFIRMED or REFUSED with the measurement.
- Each confirmed finding is repaired in a commit whose body names it, under the gates of its tier. Findings
  of one theme may share a commit.
- The proposed repair is a second claim. It is checked separately from the finding.
- A repair that needs a decision the brief does not make is a halt.
- The stage gate runs once after the last repair.

**The stopping rule.**
- There is one repair round. Then one lens reads the repairs, and only the repairs.
- A further round runs only if that lens finds a P1 or a P2.
- A P3 it finds is repaired in a commit of its own before the closing landing, or carried by name in the
  closure report.
- A defect that a repair moved to another place is a halt. It is not another round.

**Automated review.** Findings of an automated review on the pull request are triaged the same way:
reproduce, mark, repair, one lens over the repairs. A pull request gets at most two such reviews.

**A repair after the closing landing** is a further commit under the gates of its tier. The event is not
edited: the reading at the merge head records the commit, and the next event names it.

### 3.9 Publication, merge and verification

- If `main` moved past the base, `main` is merged into the work branch before the closing landing, and the
  stage gate runs again. Conflicts follow section 3.6.
- The architect finishes the line-by-line reading before the branch is pushed. That reading covers the
  closing landing, which no lens has seen.
- Push, pull request and merge: CODING_STANDARDS sections 8.3 and 8.4. A merge by anyone but the operator:
  section 8.4 alone decides.

After the merge, the architect checks at the merge head that the merge has the form CODING_STANDARDS section
8.3 requires and that its second parent is the tip the architect read, and runs the gates the change owes
(section 3.7) again there. The verdict and the readings go to the run home; those of a small act, which has
none, go to the pull request. The cascade worktree is then
removed.

## 4. The small act

A small act is a change whose whole specification fits one ledger row or one ruling of the operator in chat.
It has no brief. The architect writes it directly, on a branch and in a worktree of its own, which stands for
the cascade worktree in sections 2.2 and 3.9.

A small act may not:
- add or invert a rule the operator's ruling does not state;
- change a public contract;
- touch native code.

A change that meets one of these limits, at the start or on the way, stops and becomes a cascade.

A small act still owes:
- the gates of its tier (section 3.7) and, when any commit of it is code tier, one run of the whole local
  chain before the push;
- steps 2, 3, 4 and 7 of section 5.1, and section 5.2;
- an event in the audit trail that names the row or quotes the ruling (section 5.3);
- a pull request, to which section 3.9 applies. The architect does the integrator's part.

It owes no lens and no closure report. Its event carries the gate readings and any friction.

If it amends a LOCKED document, that document's own amendment protocol applies.

## 5. Closure

One protocol closes every cascade, whether it changed code, documents or both.

### 5.1 The steps

1. **Gates.** The stage gate (section 3.7) is green on the tree being closed.
2. **Trackers.** Each tracker that names the work is brought to what landed.
3. **Ledger.** Findings are written to the ledger, and closed rows are closed, by the rules in the header of
   [LEDGER](/docs/LEDGER.md).
4. **Propagation.** A standing document whose prose the change made false is repaired in the same cascade.
   It is not left for a later audit.
5. **The brief** becomes EXECUTED.
6. **The event** (section 5.3).
7. **Frontmatter and the derived register.** Every document touched, the brief included, in the order of
   FRAMEWORK section 14.8 (closure steps). `sync` and `validate --armed` run last.
8. **The closure report** (section 5.4).

Steps 2 to 7 that are still open after the last wave ride one closing landing.

### 5.2 Writing the record

- A tracker line says what landed. It does not say what is pending, next or awaiting a merge: such a line is
  false as soon as the merge lands.
- A branch does not state the number of its own commits.
- A measured figure names the commit it was measured at.
- A count over a table names how it was read: which rows, which cell, which rule.

### 5.3 The event

- One cascade or one small act appends one event. Its file and its immutability: FRAMEWORK section 14.6.
- The event names the commits it covers by their real hashes. The commit that carries the event cannot know
  its own hash, and the event says so in words. No placeholder is written.
- It records the ratification and every ruling that changed the brief.
- It carries the rows of the friction table in short form, because the run home is not part of the record.

### 5.4 The closure report

The integrator writes it to the run home. It holds:
- the commits (hash, subject), the documents (version before and after) and the gates (baseline, closure);
- the audit TESTING_STRATEGY section 7 requires;
- the final state of every ledger row the cascade touched, and the rulings;
- the consolidated list of surface revisions (RESERVED_SURFACE_MUTABILITY section 5);
- what the cascade leaves owed, and which of its rules no machine checks;
- the friction table (section 10);
- a statement of what the integrator did and did not do under CODING_STANDARDS sections 8.3 and 8.4.

## 6. Recover, adapt, halt

An agent that meets the unexpected puts it in one of three classes. The class decides the action, not the
symptom.

- **Recover.** The cause is known, and the cure changes neither the result nor any recorded form. Apply it,
  continue, and note it in the report.
- **Adapt and document.** The tree differs from the brief on mutable surface. What counts as surface, and
  how the revision is recorded: RESERVED_SURFACE_MUTABILITY sections 2 to 5.
- **Halt and report.** Everything else: a question the brief does not answer, a contradiction with a
  standing document, or a condition on the brief's halt list. The agent stops, leaves the state as it is,
  and reports the question word for word. It does not improvise.

A halt goes to the architect.

- The architect rules in `RULINGS.md` in the run home. A ruling has an id, a date, its author, the
  measurement behind it and the decision.
- Where a ruling and the brief differ, the ruling governs.
- A ruling cannot amend a standing document. An answer that changes scope or law goes to the operator.

## 7. Verdicts

A check has one of four verdicts:
- **PASS**: it ran to its end and the condition holds.
- **FAIL**: it ran to its end and the condition does not hold.
- **INCONCLUSIVE**: it did not run to its end, or nothing shows that it examined its subject.
- **NOT APPLICABLE**: the subject does not exist here. The reason is given.

The absence of an observation is never a PASS. A timeout, a missing result file, a skipped test or a silent
instrument is reported as what it is.

When two instruments disagree, or an instrument disagrees with the tree, the disagreement is classified
before anything is repaired. It is a defect of the instrument (it measures wrongly), of the policy (the rule
it applies is wrong or unclear) or of the subject (the thing measured is wrong).

## 8. Pause and resume

A cascade resumes from the branch, the derived register and the run home, never from memory.

To pause, the architect writes a pause note in the run home. The note holds:
- the reason and who decided;
- the branch, its tip, whether it is pushed, the landings on it and the last stage finished;
- the worktrees that are kept and the untracked files in them;
- the measured facts the brief does not yet hold;
- what must change in the brief before work goes on.

To resume:
- run Phase 0 of the brief again, whole;
- if `main` moved, anchor the brief again on the new base before any dispatch;
- continue after the last landing that is on the branch.

## 9. The run home

Each cascade has one directory outside the repository tree: `/mnt/Work/Temporal/<tag>-run/` on the reference
host.

It holds the kickoff (the rails common to the dispatches of the run's writers and lenses), `RULINGS.md`, the recon reports, the patches, the unit reports, the logs, the lens
reports and the record of their findings, the closure report, the verification at the merge head and any
pause note.

It is outside the tree because the governance tool reads every Markdown file inside it: FRAMEWORK section
14.5 (G-PATH), DEVELOPMENT_HYGIENE section 4.

Nothing in the run home is law. A fact that must outlive the run is written to a commit body, the ledger,
the event or a standing document.

## 10. Friction and the improvement loop

**The friction table.** Every closure report carries one; a closure with no friction says so. Each row
holds:
- what was lost: a rerun, a false halt, a wrong figure, a repair the brief caused;
- the cost, as measured. A cost nobody measured is written as not measured;
- the disposition: repaired, ruled, accepted, or carried and where.

**The loop.** At the end of each series of cascades the architect reads its friction tables together and
puts at most seven proposals to the operator, each with its measured reason. A proposal the operator
ratifies lands as a small act or a cascade. The others change nothing.

**The ledger is measured, not read.** At the same time every live ledger row is checked against the code: is the
defect still there, and is the premise true? A closing text is checked the same way, by a lens that did not write
it, for every name, date and limit in it.

## 11. What no instrument holds

- No gate, test or CI job checks a rule this document owns. Every one of them is held by the agents that
  follow it, by the lenses, by the architect's reading and by the operator.
- The kit may stop a run on some of these conditions. The kit is outside the tree and is not enforcement.
- What the gates of section 3.7 check, and what CI runs, is stated in their homes: CODING_STANDARDS section
  9 and FRAMEWORK section 14.5. What the governance tool does not check: FRAMEWORK section 14.10.

A rule of this document that gains a check names that check here in the same landing.

## 12. Amendment and change history

An amendment follows the protocol of CODING_STANDARDS section 10.1, applied to this document. Its citers are
re-checked in the same change: METHODOLOGY, CODING_STANDARDS, TESTING_STRATEGY, DEVELOPMENT_HYGIENE,
RESERVED_SURFACE_MUTABILITY, FRAMEWORK, the two templates, the ledger header,
REQUIREMENTS.yaml and the two README files.

A rule that finds a better home moves there whole, and a pointer replaces it here.

| Version | Date | Change |
|---|---|---|
| 1.1.0 | 2026-12-23 | **MINOR.** Four proposals of the first improvement reading, accepted by the operator on 2026-12-23: section 3.5, a rewritten statement is checked at its source; section 3.8, what the old document held; section 10, the live ledger rows are measured against the code. (The fourth is CODING_STANDARDS 8.2.) |
| 1.0.1 | 2026-12-22 | **PATCH -- REV_6 (CORPUS_REVISION_1).** Section 12 drops MIGRATION_PROGRESS from the citers that an amendment re-checks: the file is DEPRECATED. No rule changes. |
| 1.0.0 | 2026-12-22 | REV_4 (CORPUS_REVISION_1). First version. The closure protocols and the brief-integration rules come from METHODOLOGY sections 12.7, 12.8 and 12.9; the dispatch, the review rounds, the stopping rule, the small act, the verdicts, the pause and the friction loop are written for the first time. |
