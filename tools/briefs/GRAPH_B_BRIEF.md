---
register_id: DOC-D-GRAPH_B_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '2026-12-23'
last_modified: '2026-12-23'
content_language: en
next_review_due: null
title: 'GRAPH_B -- a system touches what it declares: the border of the mods refuses the rest, the build sees it earlier, and what no declaration can name gets a lock'
authored_by: Claude Opus (architect session)
basis: 'operator, chat, 2026-12-23: rulings K-17 and K-18; design DESIGN.md, recon recon/B1.md and measurement PROTOTYPE.md in /mnt/Work/Temporal/graph-b-run/; facts measured at d16e459b'
---

# GRAPH_B -- Execution Brief

The scheduler runs two systems side by side because of what they declare, and nothing checks the declarations. Done = a mod
system that touches an undeclared component is a contained fault that names the system and the component; the same mistake does not
build in `src/` and `mods/`; and two systems that write strings or make composites at the same time no longer race.

**Tooling preamble.** Run home `/mnt/Work/Temporal/graph-b-run/`. Worktree `/mnt/Work/_wt/df-graph-b`, branch `claude/graph-b`, from
main `d16e459b`. A conflict with a standing document this cascade does not amend is a halt.

## 1. Mission [CORE]

| D | Artifact | Owner |
| - | -------- | ----- |
| D1 | the border check in `SystemContextView` | architect |
| D2 | a lock around the string pool and the tables of maps, sets and composites | U-KERNEL |
| D3 | the analyzer rule, over `src/` and `mods/` | U-RULE |
| D4 | law, ledger, the closing landing | architect |

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit.

1. (RV) 31 classes in `src/` and `mods/` carry `[SystemAccess]`; none touches a component it does not declare. [B1, 1 and 6]
2. (RV) Three declarations of working systems are never used: JobSystem Skills and Position, HaulSystem Position. 32 more stand in 17
   systems whose body is empty; nine entries of all name events. [B1, 7 to 9]
3. The analyzer is referenced by `src/Directory.Build.props` only. [B1, 15]
4. `ISystemContext` offers a system `InternString`, `CreateComposite`, `CompositeAdd` and `CompositeClearFor`; the tables behind them have
   no lock, and CONCURRENCY_AND_MEMORY_MODEL section 3.1 calls a concurrent structural change of them a data race. [read]
5. `StringPool::resolve` gives a pointer into a vector that `intern` can move. [read]
6. The border check costs at most 3.3 ns a read and 0.6 percent of a tick, if every read of the game went through it. [PROTOTYPE.md]

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts, by the unit that relies on each.
2. **Baseline.** The gates of the merge of GRAPH_A; `validate --armed` exit 0.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** DESIGN.md, B1.md; for D2 CONCURRENCY_AND_MEMORY_MODEL section 3; for D3 ANALYZER_RULES.
6. **Anchor grep.** None at launch.
7. **A native build of its own.** A build directory copied from another checkout compiles the sources of that checkout, or is stale.

## 4. Topology [CORE]

D1, D2 and D3 side by side: their files do not meet. Then two lenses, the repairs, a lens over them, the whole chain once, the closing
landing.

## 5. Wave R -- survey agents [KIND: phase-execution]

Done on 2026-12-23: B1.

## 6. Checkpoints [CORE]

- After the prototype: the stop of K-18, more than 2 percent of a tick. Passed.
- D2: the test shows the race on the old kernel before the lock exists.

## 7. Execution / writer specifications [CORE]

### 7.1 The border (D1)
A read needs the component in `reads` or `writes`, a batch needs it in `writes`. The view of a seeder, which runs alone before the first
tick, is free. A violation is a `CapabilityViolationException`; its text names the system, the mod, the component and the list to add it
to. Systems derived from `SystemBase` keep their direct way to the world until W5 and are seen by D3.

### 7.2 The kernel (D2)
All operations of `StringPool` under one mutex; the content is copied out under it, and no pointer into the pool leaves. The find-or-create
of the tables of keyed maps, sets and composites under one mutex; the objects do not move, so their address stays valid. The elements of
one object stay under the rule for its component (ruling B-3). No change of the C ABI. No lock is taken while another one is held.

### 7.3 The rule (D3)
For a class with `[SystemAccess]`: the component types it names in calls of the known API of `NativeWorld` and `ISystemContext`, in all its own
members, inferred type arguments included, against what it declares. Undeclared: Error. Declared and never named: Warning; not for a
reserved stub, and an entry that is an event is named as such. A type parameter is skipped. It follows no other class.

## 8. Kind-specific: phase execution [KIND: phase-execution]

Implementation order as section 4. No mechanics. The phases of the shipped game stay the same.

## 9. S-LOCK invariants [CORE]

- What the build cannot see, the border refuses; what the border has not run, the build sees.
- The check costs no allocation.
- No kernel lock is held while managed code runs.

## 10. Census discipline [CORE]

Comments of touched files are brought to CODING_STANDARDS 6.2; the pins move in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief; one commit for each of D1 to D3; the repairs; the closing landing `governance(closure): GRAPH_B EVT -- a system
touches what it declares`.

## 12. REGISTER cascade [CORE]

New: DOC-D-GRAPH_B_BRIEF. Amended: MOD_OS_ARCHITECTURE (10.1, 10.4), CONCURRENCY_AND_MEMORY_MODEL (3.1), ANALYZER_RULES, THREADING, MODDING, ROADMAP.
Ledger: F-43 takes the stale native library that nobody notices.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface.
- **H2** a gate regresses, a test is lost, the picture of the game or its phases change.
- **H3** `validate --armed` is nonzero.
- **H4** the C ABI has to change.
- **H5** a rule in force fires in `mods/` on code that is right.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- Standing rails: CODING_STANDARDS 8.3 and 8.4; derived registers by `sync` only; `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5. The merge follows the ruling in force on its day (K-15, K-18).

## 15. Out of scope [CORE]

The elements of a map, set or composite reached through a handle; the entity table (F-61); systems of W5; the empty native scheduler graph (F-70); a
base class for the rules (ruling B-2).

---

**End of GRAPH_B_BRIEF.md v1.0**
