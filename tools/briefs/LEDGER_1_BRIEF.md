---
register_id: DOC-D-LEDGER_1_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '2026-12-22'
last_modified: '2026-12-23'
content_language: en
next_review_due: null
title: 'LEDGER_1 -- the piled-up findings are paid: every live ledger row that can honestly be closed is closed, by a change with a test, by proof that the code already did it, or as an accepted fact'
authored_by: Claude Opus (architect session)
basis: 'operator instruction of 2026-12-22 to take on the ledger and close what has piled up; triage reports L1 to L4 of 2026-12-22 (/mnt/Work/Temporal/ledger1-run/recon/); architect rulings (/mnt/Work/Temporal/ledger1-run/RULINGS.md)'
---

# LEDGER_1 -- Execution Brief

Fifty-seven rows are live. A triage of each against the code found three already done, seven that ask
for no work, about thirty that a bounded change closes, and the rest tied to a named step. Done =
every row of the first three groups is CLOSED with its commit, every row that stays says exactly what is
left and why, and nothing the code did before is lost.

Worktree `/mnt/Work/_wt/df-ledger-1`, branch `claude/ledger-1`. A conflict with a standing document
this cascade does not amend is a halt; with the tree, the tree wins and the difference is recorded.

## 1. Mission [CORE]

| D | Rows | Change | Owner |
| - | ---- | ------ | ----- |
| D1 | F-82 F-83 F-87, F-35, F-20, F-73, F-74 | the apply boundary is one transaction; the version rule has one home | U-APPLY |
| D2 | F-97 F-98 (their parts without a UI) | a contained fault is visible, ends with its mod, and the shutdown says what it did | U-FAULT |
| D3 | F-32 F-69, F-52, F-53, F-68 | the sprite path holds more than one batch and one atlas; the swapchain change is whole | U-RENDER |
| D4 | F-37, F-43 (version), F-57 (collision) | the native side says its version and refuses a silent merge; a dead mode goes | U-NATIVE |
| D5 | F-22 F-76, F-63, F-64, F-62, F-86, F-91 (dead half), F-38 | dead code goes, caches let types go, comments give the right rate | U-DEAD |
| D6 | F-42 | a seeded random service, engine side | U-RNG |
| D7 | F-30 F-31, F-48, F-80, F-100 | probes by choice, bounded child builds, two tests | U-TEST |
| D8 | F-41, F-95, F-99, F-92 | two gates, true requirements, a build-and-suite job | U-GOV |
| D9 | F-28 | analyzer comments | U-ANA |
| D10 | F-94, F-65 | two ratchets: provenance in comments, containers keyed by Type | U-LAW |
| D11 | the ledger, the archive, the audit trail, seams | closing landing | architect |

Closed without a change of code: F-47, F-73, F-79 (done), F-4, F-44, F-45, F-66, F-67, F-75, F-78, F-71
(accepted, texts in L1 to L4).

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit.

1. (RV) The triage reports L1 to L4 give file, line, change, test and pins for each row. Code is that of
   `72a0b89`; REV_6 changed documents only.
2. (RV) A failed `Apply` calls `ModRegistry.ResetModSystems`, which clears the systems of every active mod
   and not of the batch alone (new, found by L1).
3. (RV) `SpriteRenderer` applies the vertex offset of the second atlas twice (new, found by L2).
4. The baseline: build 0W/0E; suite 1521 = 1516 passed, 0 failed, 5 skipped, 13 TRX; selftest passed;
   Launcher smoke exit 124 (measured at `1a3085b`, the last code commit).

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts of section 2, by each unit for its rows.
2. **Baseline.** As fact 4; `validate --armed` exit 0.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** The unit's rows in `docs/LEDGER.md` and in its triage report; CODING_STANDARDS 2, 5, 6
   and 7; TESTING_STRATEGY 3 and 8; the architecture document its rows cite.

## 4. Topology [CORE]

| Unit | Model / effort | Wave | Sets do not intersect inside a wave |
| ---- | -------------- | ---- | ----------------------------------- |
| U-APPLY | opus / high | 1 | the critical locus: load, unload, rollback |
| U-RENDER | opus / high | 1 | Runtime and the Launcher renderer |
| U-NATIVE | sonnet / high | 1 | native kernel, Interop bootstrap |
| U-DEAD | sonnet / high | 1 | Core registry and buses, dead events and commands, rate comments |
| U-TEST | sonnet / medium | 1 | tests and the assembly probe |
| U-GOV | sonnet / medium | 1 | governance tool, REQUIREMENTS, workflow |
| U-ANA | sonnet / medium | 1 | analyzer rule comments |
| U-FAULT | opus / high | 2 | after U-APPLY: faults and shutdown |
| U-RNG | sonnet / high | 2 | after U-DEAD: the random service |
| U-LAW | sonnet / high | 3 | after all code: the two ratchets |

Seams (architect): census pins, `docs/`, the ledger, the derived registers. Lenses, opus / high: A, the
managed code of D1, D2, D5 and D6 with its tests by mutation; B, the runtime, the native side, tools and
tests, D3, D4, D7 to D10; C, the record: each closed row against the tree. Then a lens over the repairs.

## 5. Wave R

Done: L1 to L4.

## 6. Checkpoints [CORE]

- After each wave: solution build 0W/0E and the whole suite; after wave 1 also selftest and smoke.
- Each behaviour change has a test seen red on the old code. The report quotes the red line.
- At the end: the live ledger holds only rows that name their step or their question.

## 7. Execution / writer specifications [CORE]

The triage block of each row is its specification: L1 for D1 and D2, L2 for D3 and D4, L3 for D5 and D6, L4
for D7 to D10. In addition:

- **U-APPLY.** The ten-step design of L1 item 8. Both new defects it names are part of it: a failed second
  `Apply` leaves the systems of active mods registered, and a mod may depend on an active mod. The third,
  `replaces` ignored by the unload rebuild, is repaired if it is a few lines, else reported. `Commit` stays
  result-based. F-74: a shared mod without exports is valid; pin it.
- **U-FAULT.** L1 items 11 and 12. A fault goes to `Console.Error` once for each mod. No UI, no new public
  SDK member. The order of shutdown stays that of RESOURCE_OWNERSHIP_AND_LIFETIME.
- **U-RENDER.** L2 items 1, 5, 6, 12, 13, with 17 to 19. The live proof: SmokeTest and the Launcher on
  this machine, logs quoted.
- **U-NATIVE.** L2 items 2, 3, 7. ABI version starts at 1.0. Its own native build and selftest.
- **U-DEAD.** L3 items 2, 3, 6, 7, 9, 12, 13 and L2 item 9. `PawnStateCommand` and `PawnMovedEvent` go too,
  `ICombatBus` too (its test sites move to `Pawns`), and `ComponentRegistry`. The word "frames" for ticks is
  corrected only in files this unit edits for another reason.
- **U-RNG.** L3 item 4, option (a): engine side and `MovementSystem`. No SDK member, no change of the
  scenario's seeded colony.
- **U-TEST.** L4 items 4, 5, 8; L2 item 15; L1 item 13.
- **U-GOV.** L4 items 6, 9, 11, 12. The workflow is not required for a merge.
- **U-ANA.** L4 item 3.
- **U-LAW.** L4 item 10 with pins measured on the final tree; L3 item 8, option (a).

## 8. Kind-specific: phase execution [KIND: phase-execution]

A deletion is proven by a clean build and a search. A public member of `DualFrontier.Contracts` is not
removed or changed without the version rule of CONTRACTS; if one must be, that is a halt.

## 9. S-LOCK invariants [CORE]

None is added. The rules of K-L4, K-L7, K-L11, K-L18 and K-L20 hold through D1 to D4.

## 10. Census discipline [CORE]

Units report the pins they move; the integrator sets them, with a census delta in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief. Then one commit for each owner of section 1, in wave order, code tier except U-GOV's
document part; then the repairs by theme; the closing landing
`governance(closure): LEDGER_1 EVT -- the findings ledger is paid down`.

## 12. REGISTER cascade [CORE]

New id: DOC-D-LEDGER_1_BRIEF. LOCKED documents that describe changed behaviour take their version step in the
commit that changes it. Closed rows move to the archive with the hash of the change.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface
  (`RESERVED_SURFACE_MUTABILITY.md` section 3).
- **H2** a gate regresses against the baseline.
- **H3** `validate --armed` is nonzero.
- **H4** a row cannot be closed as specified without a new architecture or a change of a public contract.
- **H5** a register value outside the closed vocabularies of `FRAMEWORK.md` section 14 is needed.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- Standing rails: `CODING_STANDARDS.md` sections 8.3 and 8.4; derived registers by `sync` only;
  `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5, with the whole chain once before the push. The pull request waits for the
operator: the merge delegation of 2026-12-22 names the REV series only.

## 15. Out of scope [CORE]

F-58 (W7); F-61, F-70 (their co-design); F-81 (DIST_1); F-77, F-102, F-103 and the live half of F-91 (W5);
F-101 and the visible half of F-97 (UI_1). F-11, the deletion of merged branches, is asked of the operator.

---

**End of LEDGER_1_BRIEF.md v1.0**
