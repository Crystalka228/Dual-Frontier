---
register_id: DOC-D-DIST_1_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.2'
first_authored: '2026-09-01'
last_modified: '2026-12-23'
content_language: en
next_review_due: null
title: 'DIST_1 -- the game is assembled on purpose: one command makes a folder that runs outside the repository, a start that fails says why in one sentence, and a gate starts what was assembled and looks at its picture'
authored_by: Claude Opus (architect session)
basis: 'operator, chat, 2026-12-23: DIST_1 begins, its merge delegated as for LEDGER_1 (rulings K-1 to K-6, /mnt/Work/Temporal/dist1-run/RULINGS_v12.md); recon D1 and D2 of 2026-12-23 at 27e27f37 (/mnt/Work/Temporal/dist1-run/recon12/); versions 1.0 and 1.1 of 2026-09-01 and 2026-11-21, which this version replaces whole'
---

# DIST_1 -- Execution Brief

The game runs only where it was built, and only after the whole solution was built. A copy of its folder dies with a
page of system text. Done = `dotnet publish distribution -c Release` on a clean checkout, after the native library,
makes `dist/`; that folder, copied anywhere, starts the game; when something is missing the game says what and what to
do, in one sentence and with an exit code that is no crash; and a gate proves all of it, on the hosted runner too.

Worktree `/mnt/Work/_wt/df-dist-1`, branch `claude/dist-1`, new from main. A conflict with a standing document this cascade
does not amend is a halt; with the tree, the tree wins and the difference is recorded.

## 1. Mission [CORE]

| D | Artifact | Owner |
| - | -------- | ----- |
| D1 | one copy rule for every mod that is loaded at run time, the Weather pair included, and a build of any one project on a clean checkout | U-BUILD |
| D2 | `distribution/DualFrontier.Distribution.csproj`: `dist/` by publish | U-DIST |
| D3 | a start that fails says what is missing: one exception, one line, exit code 1 | U-START |
| D4 | assets and manifest found by one rule, from the program and not from the working directory | U-START |
| D5 | the bridge tools name the missing thing in their first line | U-START |
| D6 | the gate: contents, a start from a foreign directory, a picture; on the hosted runner with the software driver (F-106) | U-GATE |
| D7 | documents, F-81 and F-106 closed, the packaging row, the closing landing | architect |

Paid since v1.1 and gone from here: the W4 residue, the quick rows, SECRET_SCANNING, F-92.

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit. Numbers in brackets are facts of D1 and D2.

1. (RV) A runnable folder is 31 files plus the assets; a publish of the Launcher lacks the four game assemblies, the 14 files
   of the seven root mods and the assets [D1 12].
2. (RV) Nothing but the solution file builds the manifest tool before a vanilla mod, so one mod or `Modding.Tests` alone fails
   in Release on a clean checkout [D1 7, 10].
3. (RV) `ExampleModReferenceRatchetTests` reads every `ProjectReference` whatever its attributes, and wants none in
   `mods/Directory.Build.targets` [D1 9].
4. (RV) The Weather pair copies itself by hand, from the source manifest and without the Release rewrite [D1 5].
5. (RV) `bin/` of the Launcher can hold a bridge build and files of old builds, so it is no source for a distribution [D1 21].
6. (RV) Thirty ways a start fails; in 28 the user sees an uncaught exception and exit code 134, before the simulation
   thread exists [D2 table 2].
7. (RV) Assets are looked for in the working directory first and then upwards from the program; the manifest only
   upwards from the program. The sentence of v1.1 that assets work only from the repository root was wrong [D2 5].
8. (RV) The keeper of the bridge tools records the exit code, and a reason reaches `why` only behind a marker such as
   `[FATAL]`; the first line is fixed [D2 4].
9. The grant Core -> Systems is in use since the seeded draws (`MovementSystem` reads `Services.Random`) [D1 26]. It goes
   with the SDK member of F-42 in W5 and not here.
10. No packaging row in EXECUTION_AUTHORITY_MATRIX [D1 30].

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts, by the unit that relies on each.
2. **Baseline.** The gates of the last merge on main; `validate --armed` exit 0.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** D1 or D2 whole; GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY; for U-START also
   ENGINE_LIFECYCLE_AND_TRANSACTIONS 2.1 and 2.6 and CONCURRENCY_AND_MEMORY_MODEL 7.
6. **Anchor grep.** None at launch; anchors are recorded in recon.

## 4. Topology [CORE]

Wave 1, side by side: U-BUILD (D1) and U-START (D3, D4, D5). Wave 2: U-DIST (D2). Wave 3: U-GATE (D6). Then two lenses, the
repairs, a lens over them, the whole chain once, the closing landing. Tests before the end: only what a unit touches and
its neighbours on a contract (DEVELOPMENT_HYGIENE section 3).

## 5. Wave R -- survey agents [KIND: phase-execution]

Done on 2026-12-23: D1 (assembling) and D2 (starting and dying), read-only, without a build.

## 6. Checkpoints [CORE]

- After wave 1: a fresh worktree with only the native library builds `mods/DualFrontier.Mod.Vanilla.World` alone.
- After wave 2: `dist/` copied to a directory outside the repository starts the game, by the architect, with the bridge.
- After wave 3: the pull request's own run of the new steps is read by eye once.

## 7. Execution / writer specifications [CORE]

### 7.1 The mods (D1)
A mod that is loaded at run time says so with one property, and `mods/Directory.Build.targets` alone copies it. The Release
rewrite of `hotReload` stays a property of the vanilla mods; the Weather pair does not get it. The manifest tool is
referenced for build order from the targets file, in the form the tree uses (`ReferenceOutputAssembly=false`,
`Private=false`), and the mod reference ratchet learns that such a reference brings no assembly. A mod test
project names the mods it needs, so that it can be built alone.

### 7.2 The distribution (D2)
A plain `Microsoft.NET.Sdk` project: no new package and no SDK pin. It refers to the Launcher and to each root mod for order
only (law B-5: the Launcher never learns of a mod). Its publish gathers files from the outputs those projects report, never by a
glob over `bin/`, into `dist/` of the repository, which is emptied first and is not tracked. The root mods are those of
`game.manifest.json`; a test compares the two lists. Of the assets it takes the shaders; UI_1 adds what it loads.
- No native library: an error with the two commands that build it. The project never runs CMake.
- `DevBridge=true` assembles into `dist-devbridge/`, so that the gate can look at the game; `dist/` can never hold the bridge.
- It takes the Runtime of .NET 10 from the machine by default; with a runtime identifier it brings its own, for a
  player who has none.

### 7.3 The readable start (D3, D5)
One exception type of the engine, for "this machine or this folder cannot run the game", thrown where the cause is known. It
carries what is missing and what to do. `Main` catches that type and nothing else before the main loop, releases what
exists in the ruled order, writes one line behind a fixed marker to standard error and returns 1. Every other
exception is a bug and ends the process as today: a throw of a root mod's own code is never "cannot start". The
sentences speak to a player ("the game is incomplete: ... is missing; unpack it again"); a developer's hint stands on a
second line and only in a tree that has the solution. The bridge tools put the line into the first line of their verdict.
Rows of D2's table 2 that change: 2 to 16, 19 to 26. Row 13's dead check of the device version is repaired.

### 7.4 One rule for finding things (D4)
From the directory of the program upwards to the first that holds the marker: the manifest, or `shaders/` in the asset
root. The working directory plays no part. A failure names every place that was looked at.

### 7.5 The gate (D6)
A test project over a published `dist/`: the exact list of files; the lists of mods equal; no file and no string of the
bridge. A start of a copy outside the repository through the bridge tools: 60 ticks, a picture that equals the
reference, a clean stop. Five broken copies (no native library, one mod missing, no assets, a broken manifest, no
display), each with its sentence and exit code 1. `suite.yml` gets the software Vulkan driver and Xvfb, runs the gate and
no longer skips the graphics tests that this driver can run; those it cannot are named with the reason.

## 8. Kind-specific: phase execution [KIND: phase-execution]

Every behaviour of 7.1 to 7.5 has a test that was red before it, or the unit says why none can be.

## 9. S-LOCK invariants [CORE]

None is added. B-1, B-5, K-L9 and K-L20 hold as they are.

## 10. Census discipline [CORE]

Units report the pins they move; the integrator sets them, with a census delta in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief and the two recon reports of September; then one commit for each of D1 to D6 in wave order, each with
the documents it changes; the repairs by theme; `governance(closure): DIST_1 EVT -- the game is assembled on purpose`.

## 12. REGISTER cascade [CORE]

New ids: DOC-D-DIST_1_BRIEF, the two reports, a module document for `distribution/`. The reports rename
`special_case_rationale` to `provenance_note`. Amended: GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY, EXECUTION_AUTHORITY_MATRIX (the
packaging row), DEVELOPMENT_HYGIENE, TESTING_STRATEGY, ENGINE_LIFECYCLE_AND_TRANSACTIONS, ARCHITECTURE, ROADMAP. Ledger: F-81
and F-106 close; F-98 keeps the shutdown's exit code.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface.
- **H2** a gate regresses, or the picture of the game changes.
- **H3** `validate --armed` is nonzero.
- **H4** the distribution seems to need a reference from the Launcher to a mod.
- **H5** a register value outside the closed vocabularies is needed.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- **H7** a change under `native/`.
- Standing rails: CODING_STANDARDS 8.3 and 8.4; derived registers by `sync` only; `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5, with the whole chain once before the push. The merge is delegated (K-1).

## 15. Out of scope [CORE]

Fonts, text and the mod menu (UI_1); installers, archives and signing; Windows; the grant Core -> Systems (W5); the profiles
of a blank and a foreign distribution (W8); any change under `native/`.

---

**End of DIST_1_BRIEF.md v1.2**
