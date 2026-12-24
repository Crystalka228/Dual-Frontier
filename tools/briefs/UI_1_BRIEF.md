---
register_id: DOC-D-UI_1_BRIEF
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
title: 'UI_1, stage 1 -- the mod menu: the game draws text and panels, takes the keyboard and the mouse, and shows which mod broke and why'
authored_by: Claude Opus (architect session)
basis: 'operator, chat, 2026-12-23: rulings K-21 to K-26; recon recon/U1.md, prototype proto/REPORT.md, mockup mock/ and rulings U-1 to U-9 in /mnt/Work/Temporal/ui1-run/; facts measured at b81b6cc8'
---

# UI_1, stage 1 -- Execution Brief

The game has no screen: input is thrown away, and a broken mod is one line on standard error. Done = F10 opens the mod menu over the
running game, in Russian or English, with keyboard and mouse; it shows what each mod does, switches those that can be switched, says
what will change and why a change was refused, and shows the fault of a mod; and all of that is tested without a person.

**Tooling preamble.** Run home `/mnt/Work/Temporal/ui1-run/`. Worktree `/mnt/Work/_wt/df-ui-1`, branch `claude/ui-1`, from main
`b81b6cc8`. The main menu, the asset baker and the live background are stage 2, a brief of its own.

## 1. Mission [CORE]

| D | Artifact | Owner |
| - | -------- | ----- |
| D1 | drawing for screens in Runtime: atlas, list, pipeline, text layout; shaders built on Linux | U-DRAW |
| D2 | input that a screen can use, and the bridge that can press and click | U-INPUT |
| D3 | what the menu asks of the engine: one log, faults, warnings, a commit that does not freeze the window; Weather in the game | U-MODS |
| D4 | the screen: layout, two languages, transitions, the picture in the gate | U-SCREEN |
| D5 | law, ledger, the closing landing | architect |

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit.

1. The prototype draws the whole screen in one draw call; kept, it costs 4 us of the processor and 53 us of the card a frame and allocates
   nothing; closed, the first picture is the same byte for byte. [proto/REPORT.md 1]
2. (RV) The allocator maps one block for all host-visible buffers, and Vulkan maps a block once at a time; the sprites map it each frame.
   [REPORT 4]
3. (RV) `CompileShaders` runs on Windows only; built on Linux, the six shaders are the files of the repository byte for byte. [U1 16; U-3]
4. (RV) The Launcher drains the input queue and drops it; a click has no position, there is no repeat flag and no modifier state, and under a
   Russian layout the letters are lost. [U1 20 to 23]
5. (RV) `BeginEditing` does not wait for the running tick. `Commit` runs on the main thread and may wait ten seconds for each mod that does not
   unload. [U1 27, 28]
6. (RV) Every active mod of the shipped game has `hotReload` false. The shared `vanilla.core` looks switchable and is not. [U1 34, 35]
7. (RV) `Apply` unloads every mod at fault, and `Commit` calls it only when something was added. [U1 30]
8. The fault of a mod is one English line with a count; `HealthChanged` fires on the simulation thread. [U1 31, 32]

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts, by the unit that relies on each.
2. **Baseline.** The gates of the merge of GRAPH_B; `validate --armed` exit 0.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** recon/U1.md, proto/REPORT.md, RULINGS.md.
6. **Anchor grep.** None at launch.
7. **A native build of its own** in each worktree; heavy commands under a memory ceiling; no copy of the tree in `/tmp`.

## 4. Topology [CORE]

Wave 1, side by side: U-DRAW, U-INPUT, U-MODS. Wave 2: U-SCREEN on all three. Then two lenses, the repairs, a lens over them, the whole
chain once, the closing landing.

## 5. Wave R -- survey agents [KIND: phase-execution]

Done on 2026-12-23: U1; and the prototype.

## 6. Checkpoints [CORE]

- After the prototype: GO (ruling U-7).
- After wave 1: the closed game draws and allocates what it did, and its first picture is the same.
- After wave 2: the operator sees pictures of the real menu before the pull request.

## 7. Execution / writer specifications [CORE]

### 7.1 Drawing (D1)
The prototype made fit to stay. A screen draws through a narrow contract: rectangle, border, cut corners, line, text, clip; the side of the
card stands behind it, and the tests have an implementation that records. Text: measure, one line, wrapped lines, an end with an
ellipsis. A list is laid out on a change and kept otherwise. The buffer of the instances is mapped once. The card's side is made once, on the
first use, and kept; the atlas is read while loading. Positions are given for 1280 by 720 and scaled to the window by one factor. The six
weights of the mockup are in the atlas. The script that bakes it stands in `tools/` with the versions it ran with, the fonts and their
licences beside it; the licences go into the published game.

### 7.2 Input (D2)
A click and a wheel step carry their position; a key carries whether it repeats and which modifiers are held; the key is named by its place
on the keyboard and not by the layout. A screen that is open takes the events; otherwise they are dropped as today. The simulation pauses
when the window loses focus, by a holder of its own beside those of the menu and the bridge. The bridge gets a key and a mouse
operation (contract MINOR) with the command line and the server.

### 7.3 The engine side (D3)
One engine log in Core with the safety of `ModFaultHandler`: a thread of its own, one line, a limit; all seven writers of F-110 go through it,
Runtime by a writer it is given, and it keeps the last lines for a reader. A fault is data: mod, system, what it was doing, kind of the
exception, text, tick, count. The warnings and the unreadable manifests of the start can be read later. Editing waits for the running
tick without stopping the window. A commit reports where it is, and the window goes on drawing. A commit that unloads a mod at fault says so.
The shared base mod and the root mods cannot be switched, and the reason is data. Weather and its contracts are shipped, found, and not
started (K-26).

### 7.4 The screen (D4)
As the mockup, with real data. F10 opens and closes, Esc closes; arrows, Enter, Space, Tab and the mouse do the same things. All text of the
engine that a player reads comes from a table with two languages; the text of an exception stays as it is and stands apart. A
transition lasts at most 150 ms and never delays an input. A fault while the menu is closed shows a mark on the screen that names F10.

## 8. Kind-specific: phase execution [KIND: phase-execution]

Implementation order as section 4. No mechanics. The Launcher knows no mod by name.

## 9. S-LOCK invariants [CORE]

- A closed screen costs no draw call and no allocation; an open one that does not change allocates nothing.
- What a screen shows is read from the engine; a value that is not there is not made up.
- The main thread never waits for the simulation without drawing.
- Runtime knows nothing of mods, and the screen nothing of Vulkan.

## 10. Census discipline [CORE]

Comments of touched files are brought to CODING_STANDARDS 6.2; the pins move in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief; one commit for each of D1 to D4, D3 by theme where a theme stands alone; the repairs; the closing landing
`governance(closure): UI_1 EVT -- the mod menu`.

## 12. REGISTER cascade [CORE]

New: DOC-D-UI_1_BRIEF. Amended: VULKAN_SUBSTRATE (1.4, OQ-V11), IDENTITY_AND_ABI_CONTRACT (3.7), MOD_OS_ARCHITECTURE (9.2, 9.6), TIME_AND_CONSISTENCY_MODEL
(input), GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY (the engine's own screens), CONCURRENCY_AND_MEMORY_MODEL (the log), module documents, ROADMAP. Ledger: F-97 and
F-110 close.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface.
- **H2** a gate regresses, a test is lost, or the picture of the closed game changes.
- **H3** `validate --armed` is nonzero, or the validation layer speaks.
- **H4** the public surface of Contracts has to change in a way a mod can see.
- **H5** a budget of section 9 cannot be held.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- Standing rails: CODING_STANDARDS 8.3 and 8.4; derived registers by `sync` only; `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5. The merge follows the ruling in force on its day (K-24).

## 15. Out of scope [CORE]

The main menu, the asset baker, the live background, settings, a choice of mods that lasts over a restart, sound, saves, effects of the world.

---

**End of UI_1_BRIEF.md v1.0**
