---
register_id: DOC-D-UI_2B1_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '2026-12-24'
last_modified: '2026-12-25'
content_language: en
next_review_due: null
title: 'UI_1, stage 2, part B1 -- what the engine gives to a main menu: scenes in a row, a start with chosen mods, settings, the planet, a bridge without a scene'
authored_by: Claude Opus (architect session)
basis: 'operator, chat, 2026-12-23 and 2026-12-24: rulings K-22 to K-24, K-31, K-38, K-42; design DESIGN.md with the reviews reports/D1.md and reports/D2.md and rulings V-12 to V-20 in /mnt/Work/Temporal/ui2-run/; facts read at 65b94a97'
---

# UI_1, stage 2, part B1 -- Execution Brief

Today the program is one scene: it starts with the window and ends with it. Done = one process runs scene after scene and leaves nothing of
the one before; a scene starts with the mods that the player chose, and names those it left out; the choice can be made without a scene;
settings are kept in a file; the planet is drawn; the bridge serves a program that has no scene. The Launcher still starts as today.

**Tooling preamble.** Run home `/mnt/Work/Temporal/ui2-run/`. Worktree `/mnt/Work/_wt/df-ui-2b1`, branch `claude/ui-2b1`, from the main that
holds part A.

## 1. Mission [CORE]

| D | Artifact | Owner |
| - | -------- | ----- |
| D1 | the shared types of the wave: `ILoadedMods`, `ModOffRecord` | seam S-B1 |
| D2 | the settings of the player: the place, the store, what survives a broken or a newer file | U-B-SETTINGS |
| D3 | the choice of mods without a session, and which mods a scene starts with | U-B-CHOICE |
| D4 | the planet as a live shader in a pass of its own | U-B-PLANET |
| D5 | the bridge without a scene, scene after scene over one connection, contract MINOR 2 | U-B-BRIDGE |
| D6 | twenty scenes in a row in one process; a start with chosen mods; `Close` reports | U-B-SESSION |
| D7 | the published file list, law, ledger, the closing landing | seam S-B2, integrator, architect |

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit. Every other claim of DESIGN.md carries its place in the tree;
places in files that part A changed have moved, and the name of the member counts, not the line.

1. (RV) Each scene leaves its shared load context, because it is not collectible: 23 KB, 55 KB with Weather. [DESIGN 2.9; P1]
2. (RV) `EngineComposer.CreateSession` takes no choice of mods; a required dependency that is not named is an error of the start. [DESIGN 9.3]
3. (RV) `WorkWaiting` is the bit 8 of the pause owners. [DESIGN 9.3]
4. (RV) The bridge host holds one session from its start to its end. [DESIGN 9.3]
5. (RV) Since part A `ModChoice` reads the disk again while it lives (`Refresh`, `Discovery`), takes the holders of a loaded mod along,
   and judges the whole choice; a choice without a session must keep all of that. The rules are in one class and stay there.
6. A picture of the planet costs what P2 measured, with a pass of its own at half size. [P2]

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts, by the unit that relies on each.
2. **Baseline.** The gates of the merge of part A; `validate --armed` exit 0 at the base.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** DESIGN.md 0, 2 to 6 and 9.3; reports/D2.md; RULINGS.md from K-21 on.
6. **Anchor grep.** None at launch.
7. **A native build of its own** in each worktree; heavy commands under a memory ceiling; no copy of the tree in `/tmp`.

## 4. Topology [CORE]

Seam S-B1. Wave 1, side by side: U-B-SETTINGS, U-B-CHOICE, U-B-PLANET, U-B-BRIDGE. Wave 2: U-B-SESSION. Seam S-B2. Then two lenses, the
repairs, a lens over them, the whole chain once, the closing landing. The architect reads the critical loci (DESIGN 9.3) after each wave.

## 5. Wave R -- survey agents [KIND: phase-execution]

Done on 2026-12-23 and 2026-12-24: recon R1 to R3, the prototypes P1 and P2, the design and its two reviews.

## 6. Checkpoints [CORE]

- After the seam: every caller of today compiles.
- After wave 1: a scene without a backdrop is byte for byte the one from before; the validation layer is silent on both drivers; no test
  has touched the home of the user.
- After wave 2: twenty scenes in a row, equal after 200 ticks, no load context left.

## 7. Execution / writer specifications [CORE]

The specification of each unit -- files, interfaces, tests by name -- is DESIGN.md 9.3 under the name of the unit; the meaning is DESIGN.md 2
(scenes), 3 (the choice), 4 (the settings), 5 (the planet), 6 (the bridge).

## 8. Kind-specific: phase execution [KIND: phase-execution]

Implementation order as section 4.

## 9. S-LOCK invariants [CORE]

- A scene with no screen over it costs what it costs today, and its first picture is the same bytes.
- The transaction of part A holds: a commit that is refused leaves the mods as they were, but those at fault.
- A root mod that fails is fatal for the start; any other mod that fails is named and left out, and the scene starts.
- Runtime knows nothing of mods or sessions; Application knows nothing of Runtime.
- No test and no tool run reads or writes the home of a user.
- The public surface of Contracts does not change.

## 10. Census discipline [CORE]

Comments of touched files are brought to CODING_STANDARDS 6.2; the pins move in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief; the seam; one commit for each unit in the order of section 4, each with the documents of its landing (DESIGN 9.6);
seam S-B2; the repairs; the closing landing `governance(closure): UI_2B1 EVT -- scenes in a row`.

## 12. REGISTER cascade [CORE]

New: DOC-D-UI_2B1_BRIEF. Amended: MOD_OS_ARCHITECTURE (1.2, 5.2, 9.7), ENGINE_LIFECYCLE_AND_TRANSACTIONS (2.6), RESOURCE_OWNERSHIP_AND_LIFETIME
(2.1 to 2.4), VULKAN_SUBSTRATE (1.2 to 1.4), IDENTITY_AND_ABI_CONTRACT (the bridge contract), TESTING_STRATEGY (2.1), module documents.
Ledger: F-98 and F-43 get a dated line.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface.
- **H2** a gate regresses, a test is lost, or the picture of the running scene changes.
- **H3** `validate --armed` is nonzero, or the validation layer speaks.
- **H4** the public surface of Contracts has to change.
- **H5** a unit needs a file outside its set.
- **H6** a decision is needed that neither the tree, the standing law, the design nor this brief holds.
- Standing rails: CODING_STANDARDS 8.3 and 8.4; derived registers by `sync` only; `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5. The merge follows the ruling in force on its day (K-24, K-47).

## 15. Out of scope [CORE]

The main menu, the pause menu and the settings screen (part B2); the baker (part C); saves and a size of the map.

---

**End of UI_2B1_BRIEF.md v1.0**
