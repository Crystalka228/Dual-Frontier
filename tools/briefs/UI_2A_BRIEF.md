---
register_id: DOC-D-UI_2A_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '2026-12-24'
last_modified: '2026-12-24'
content_language: en
next_review_due: null
title: 'UI_1, stage 2, part A -- a change of the mods is one transaction: the old version runs until the new one is proven'
authored_by: Claude Opus (architect session)
basis: 'operator, chat, 2026-12-24: rulings K-38 to K-42, K-47, K-48; design DESIGN.md with the reviews reports/D1.md and reports/D2.md and rulings V-12 to V-20 in /mnt/Work/Temporal/ui2-run/; facts read at 65b94a97'
---

# UI_1, stage 2, part A -- Execution Brief

Today a reload unloads the old version of a mod first; when the new one is refused, the mod is out. Done = whatever refuses the new
version, the old one goes on running with its state; the same holds for every commit that brings a mod in; a key and a button restart a
mod from the disk, a mark says that a newer version lies there, and each mod says in two languages what it does.

**Tooling preamble.** Run home `/mnt/Work/Temporal/ui2-run/`. Worktree `/mnt/Work/_wt/df-ui-2a`, branch `claude/ui-2a`, from main
`65b94a97`. Stage 2 has four parts, each a cascade with a brief of its own: A this one, B1 scenes in a row, B2 the screens, C the baker.

## 1. Mission [CORE]

| D | Artifact | Owner |
| - | -------- | ----- |
| D1 | the description of a mod in its manifest, two languages, ten manifests | U-A-DESC |
| D2 | a load number in Core: contexts, faults, bus, capability ledger; a failed start names its mod | U-A-CORE |
| D3 | the tools of the bridge can start a Debug build | U-A-BUILD |
| D4 | one unit for each load of a mod: registry, contract store, loader | U-A-UNIT |
| D5 | the transaction in the pipeline and in the commit of the menu | U-A-PIPE |
| D6 | the look at the disk, and who is restarted along | U-A-MARK |
| D7 | key R, the button, the mark and the description on the screen | U-A-SCREEN |
| D8 | law, ledger, pictures, the live try, the closing landing | integrator, architect |

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit. Every other claim of DESIGN.md carries its place in the tree.

1. (RV) `Apply` prepares a batch beside the running mods, installs a graph that can be put back, and commits by one list change;
   `CommitRun.Steps` unloads what leaves before it. [DESIGN 1.2]
2. (RV) `ParallelSystemScheduler.Prepare` starts only the systems that are new to it; `Restore` cannot fail. [DESIGN 1.2; D1]
3. (RV) The loader, the registry, the contract store, the capability ledger and the bus know a mod by its id and refuse or mix two versions;
   component identity (owner and name) holds two. [DESIGN 1.4]
4. (RV) A fault is recorded by id, the first report wins; an ended fault leaves a record that the menu shows. [DESIGN 1.6]
5. (RV) Ten of the eleven systems of the scenario mod live in assemblies of the default context (F-100): both versions register the same
   type, and a restart of that mod renews the instances and not their code. [DESIGN 1.3, 1.6]
6. A Release build writes `hotReload: false` into the manifests of the scene's mods (D-7); the bridge tools take the Release build first.

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts, by the unit that relies on each.
2. **Baseline.** The gates of the merge of UI_1 stage 1 (pull request 74); `validate --armed` exit 0 at the base.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** DESIGN.md 0, 1, 9.2 and 9.7; reports/D1.md; RULINGS.md from K-38 on; for the texts DESIGN.md 8 and TEXTS.md.
6. **Anchor grep.** None at launch.
7. **A native build of its own** in each worktree; heavy commands under a memory ceiling; no copy of the tree in `/tmp`.

## 4. Topology [CORE]

Wave 1, side by side: U-A-DESC, U-A-CORE, U-A-BUILD. Wave 2: U-A-UNIT. Seam S-A1. Wave 3, side by side: U-A-PIPE, U-A-MARK. Wave 4: U-A-SCREEN.
Then two lenses, the repairs, a lens over them, the whole chain once, the closing landing. The architect reads the critical loci
after each wave and before the next one.

## 5. Wave R -- survey agents [KIND: phase-execution]

Done on 2026-12-23 and 2026-12-24: recon R1 to R3, the prototypes P1 and P2, the design and its two reviews.

## 6. Checkpoints [CORE]

- After wave 1: every caller of today compiles; a tick allocates nothing new.
- After wave 2: the pipeline is unchanged and green over the new registry.
- After wave 3: the thirty tests of DESIGN 9.2; `Apply` with nothing leaving behaves as before.
- After wave 4: the architect looks at pictures of the menu; the operator sees them before the merge.

## 7. Execution / writer specifications [CORE]

The specification of each unit -- files, steps, signatures, tests by name, what must stay -- is DESIGN.md 9.2 under the name of the unit;
the order of the steps and their meaning is DESIGN.md 1.5 and 1.6. The core of it:

- **One transaction.** What comes is loaded, checked, initialized and scheduled beside what runs. The commit is one assignment. Only then
  what left is released, a dependent before what it depends on, and its memory is waited for. A refusal puts the old graph back and discards
  the candidates.
- **A load number.** Contexts, handlers, queued events, contracts, ledger rows and faults say which load of a mod they belong to.
- **Hiding.** Before the candidates are loaded, the loads that leave are hidden in the contract store, the claims and the ledger: they
  neither answer nor block. A refusal shows them again.
- **The unit.** `ModSubScheduler` holds what one load registered. The native side is not told of an exchange: the mod as a unit stays.
- **A mod at fault** leaves with the next commit whatever that brings, as the law says.

## 8. Kind-specific: phase execution [KIND: phase-execution]

Implementation order as section 4. No scheduler inside a mod and no native cutover; nothing may stand in their way (K-41).

## 9. S-LOCK invariants [CORE]

- A commit that brings something in and is refused leaves the mods as they were, but those at fault. What else it may leave is listed in
  DESIGN 1.5 and nothing more: world data and new component rows once systems have started, shared mods that were loaded, events already
  published synchronously.
- No step releases anything of a version that runs before the commit.
- The closed menu costs no draw call and no allocation, an open one that does not change allocates nothing, a tick allocates nothing new.
- The public surface of Contracts changes by one optional member of `ModManifest` and one new type.
- No manifest that loads today becomes unreadable.

## 10. Census discipline [CORE]

Comments of touched files are brought to CODING_STANDARDS 6.2; the pins move in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief; one commit for each unit in the order of section 4, each with the documents of its landing (DESIGN 9.6); the seam;
the repairs; the closing landing `governance(closure): UI_2A EVT -- a change of the mods is one transaction`.

## 12. REGISTER cascade [CORE]

New: DOC-D-UI_2A_BRIEF. Amended: MOD_OS_ARCHITECTURE (1.5, 2.2, 3.4, 5.6, 7, 8.2, 8.3, 9.2, 9.4, 9.5), ENGINE_LIFECYCLE_AND_TRANSACTIONS (2, 5, 6),
SCHEDULER_ARCHITECTURE (4.1), EVENT_BUS, RESOURCE_OWNERSHIP_AND_LIFETIME (2, 4.2), MODDING, CONTRACTS, module documents. Ledger: F-115 closes; F-58
and F-100 get a dated line; two new latent rows (the open door of synchronous events; handlers of a core bridge after a refusal).

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface.
- **H2** a gate regresses, a test is lost, or the picture of the running scene changes.
- **H3** `validate --armed` is nonzero, or the validation layer speaks.
- **H4** the public surface of Contracts has to change beyond section 9.
- **H5** a test named under "Must stay" turns red, or a unit needs a file outside its set.
- **H6** a decision is needed that neither the tree, the standing law, the design nor this brief holds.
- Standing rails: CODING_STANDARDS 8.3 and 8.4; derived registers by `sync` only; `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5, and the live try of key R on the scenario mod in a Debug build, over the bridge. The merge follows the
ruling in force on its day (K-24, K-47).

## 15. Out of scope [CORE]

The main menu, settings, a choice that lasts over a restart, the planet, the baker (parts B1, B2, C); a swap without the menu; taking back
what a refused version wrote into the world (F-58); a scheduler inside a mod.

---

**End of UI_2A_BRIEF.md v1.0**
