---
register_id: DOC-D-GRAPH_A_BRIEF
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
title: 'GRAPH_A -- the structural layer of the project graph: a module says what it can do, a program derives who depends on whom, and rules that were written twice get one home'
authored_by: Claude Opus (architect session)
basis: 'operator, chat, 2026-12-23: rulings K-7 to K-11, K-16, K-17 (/mnt/Work/Temporal/modmap1-run/RULINGS_SOURCE.md); designs DESIGN.md and DESIGN_GRAPH.md and recon E1 to E4 in the same place; facts re-measured on 2026-12-23 at 88545251'
---

# GRAPH_A -- Execution Brief

Nobody can ask the project who already does a thing, who uses a contract, or what a change breaks: an agent reads
fifty files to find out, and rules get written twice and drift apart. Done = four modules say what they can do in a block that
the governance tool reads; the tool derives the rest into one map and answers questions about it; a second owner of a
capability, a dead link and a line anchor into nothing fail `validate --armed`; the copied rules that already
differ have one home; and a measurement says whether the map makes recon cheaper.

Worktree `/mnt/Work/_wt/df-graph-a`, branch `claude/graph-a`, new from main after DIST_1. A conflict with a standing document this
cascade does not amend is a halt; with the tree, the tree wins and the difference is recorded.

## 1. Mission [CORE]

| D | Artifact | Owner |
| - | -------- | ----- |
| D0 | twelve questions, fixed before the map exists, with how an answer is judged | architect |
| D1 | gate G-LINK: links and line anchors of the living documents | U-LINK |
| D2 | the block `module:`, the vocabulary, gate G-MODULE, `MODULE_MAP.yaml`, the queries | U-MAP |
| D3 | the blocks of the pilot; the copied tables become pointers | U-PILOT |
| D4 | rules of the engine with one home | U-ENGINE |
| D5 | rules of the tests and tools with one home | U-TESTS |
| D6 | the questions put to agents with the map and without it, over one tree; go on or stop | architect, one agent for each run |
| D7 | documents, ledger, the closing landing | architect |

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit. E1 to E4 are the recon reports.

1. (RV) The living documents hold 932 relative links, none dead; 12 section targets, none dead; 344 line anchors, of which 8 point
   past the end of the file and 9 name no file. Of these 17, eight stand in LEDGER_ARCHIVE. [own count, 88545251]
2. (RV) `validate --armed` takes about one second. [three runs]
3. (RV) `CorpusWalker` reads `*.md` only; frontmatter with nested keys is accepted; an unknown key passes in silence; `RenderArchive`
   copies every key into REGISTER.yaml. [E4 3]
4. (RV) A new gate needs its row in FRAMEWORK 14.5, its id in `GateCatalog`, a red and a green fixture. [E4 7]
5. The reference table stands in KERNEL_ARCHITECTURE section 4 and again in ARCHITECTURE section 2; the list of the `src/` projects in
   CODING_STANDARDS 4.1; "all 12" in three documents is wrong. [E3 4, 22; E4 1]
6. Declared names alone find none of four known duplicates; a pattern typical of the code finds three. [E4 4]
7. (RV) The places of D4 and D5 as E1 and E2 name them; DIST_1 has moved some, and E1-18, E1-30, E2-3 are done.
8. The median recon agent of this project: 55 tool calls, 249 thousand tokens of new input, 90 files. [E4 8]

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts, by the unit that relies on each.
2. **Baseline.** The gates of the merge of DIST_1; `validate --armed` exit 0.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** The recon report of the unit's front; DESIGN.md sections 1 to 4; FRAMEWORK 3.2.4 and 14.
6. **Anchor grep.** None at launch.
7. **D0 comes first.** The questions are fixed before a line of the map exists, and are not changed afterwards.

## 4. Topology [CORE]

Wave 0: D0. Wave 1, side by side: U-LINK, U-ENGINE, U-TESTS. Wave 2: U-MAP on the resolver of U-LINK. Wave 3: U-PILOT. Then two lenses, the
repairs, a lens over them, D6, the whole chain once, the closing landing. The review comes before the chain. Tests before the
end: only what a unit touches and its neighbours on a contract.

## 5. Wave R -- survey agents [KIND: phase-execution]

Done on 2026-12-23: E1 (engine), E2 (tools and tests), E3 (documents), E4 (the form of a manifest).

## 6. Checkpoints [CORE]

- After D0: twelve questions, their answers checked in the code by the architect.
- After wave 2: `map` answers over a fixture before a real module has a block.
- After D6: the rule of K-11 decides. A stop keeps D1, D4 and D5 and takes D2 and D3 back.

## 7. Execution / writer specifications [CORE]

### 7.1 The questions (D0, D6)
Three of each kind: who does X; who uses contract Y; what breaks if Z changes; may A and B exist side by side. At least two have the
answer "nobody" or "two places". Both sides run over the finished tree, because D4 changes some of the answers: a comparison of
before and after would measure the repairs and not the map. Three fresh agents for each side, the same model and effort, the same
prompt; one side has a copy of the tree without the map, its blocks and its tool, the other one sentence more. The answers are
written down for the finished tree before the first run and judged by facts, not by impression. Counted: tool calls, tokens, files
opened, wrong and missing facts.

### 7.2 G-LINK (D1)
Documents that are not EXECUTED, SUPERSEDED or DEPRECATED. A relative link leads to a file or directory of the tree; a section target
to a heading; a line anchor to a line that exists in a file that exists. A name that fits several files is reported, not failed.
LEDGER_ARCHIVE is `monitor`, as in G-ROWFORM. Code blocks and history tables are not read. The bad anchors become names of members. The
resolver of paths is a class of its own, because D2 needs it.

### 7.3 The block and the map (D2)
As DESIGN.md section 1, with these edges:
- Keys: `can`, `provides`, `mirrors`, `repeats`, `covers`, `holds`, `uses`. An unknown key is an error, a mistyped `module` too.
- `can`: a name `object.verb` and one line. Both words stand in `docs/governance/CAPABILITIES.yaml`, each object with one line of meaning, its other
  names and, where one exists, a `trace`: a regular expression typical of the code.
- `provides`: a contract, the place of its version constant, or `none`. The tool reads the constant and compares header and mirror.
- `holds`: state that exists once in a process, with one of four rules: `serial`, `one-caller`, `main-thread`, `between-ticks`. Stage A only
  records and checks the form; stage B acts on it.
- G-MODULE: one owner for a capability; a trace outside the owner and `repeats`; `covers`, `provides` and `uses` that point at nothing; versions
  that differ; a project without a block, from a list that may only shrink.
- `docs/governance/MODULE_MAP.yaml` is written by `sync`: sorted, without counts and dates. The register leaves the block out.
- `map who-does`, `who-uses`, `if-changed`, `references` print text for a person and `--json` for an agent. No answer is an answer: it says
  what was searched.
- `validate` may become slower by half a second at most, measured before and after.

### 7.4 The pilot (D3)
Core.Interop, Application/Modding, DevBridge.Client, the native kernel. The blocks of E4 question 3 are a draft, not the text. In the same
landing: the two reference tables, the project list, the sentences "references X only" of the four modules and the false "all 12" go or
point to the map. FRAMEWORK 3.2.4 and 14.3 take the block (schema 2.2).

### 7.5 One home in the engine (D4)
E1-1 (the owner of a field), E1-2 (a strict mod id: small letters, digits, dots, at least one dot; the two fixtures follow), E1-4 (version
grammar), E1-5 (an exception to a message: type, text and the inner cause), E1-7 (two mods with one id: the discoverer says it, start and
menu agree), E1-8 (types that cannot load), E1-9 is done, E1-11 with E2-2 (one reader of manifests), E1-17 (the camera takes the map from
the manifest), E1-19 (tick rates), E1-22 (frame clock), E1-27 (packing of ids), and of E1-28 only what no mod can see. For each: which of
the copies was right, and a test that was red on the wrong one.
Not here: E1-3, E1-10, E1-12 (F-57), E1-6 (with F-97 in UI_1), E1-13 to E1-16, E1-20 (F-43, EQ-c), E1-23 to E1-26 (W5, W7).

### 7.6 One home in the tests and tools (D5)
E2-1 (one harness for the mod pipeline; the world outlives the scheduler), E2-6 (the list of fixtures from the project file), E2-8, E2-9, E2-10
(repository root, child process, temporary folder: linked sources of the tests), E2-12 (limits and texts of the bridge tools), the stand-in
engine of the two bridge test projects: twice one of them had a rule right (how the exit file is written; an engine that dies at
once opens no bridge) and the other wrong, and both gave a red hosted run of pull request 71. No test is lost: the
list of test names before and after is part of the report.

## 8. Kind-specific: phase execution [KIND: phase-execution]

Implementation order as section 4. No mechanics, no Mod API: a mod that is valid today stays valid, except for a mod id that nobody could
depend on.

## 9. S-LOCK invariants [CORE]

- What the code can say is not written by hand.
- One capability has one owner; a repetition is named with its reason or removed.
- No copy leaves without a statement which of them was right.
- `validate` never needs a build of the game.

## 10. Census discipline [CORE]

Comments of touched files are brought to CODING_STANDARDS 6.2; the pins move in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief; one commit for each of D1 to D5, D4 and D5 by theme where a theme stands alone; the repairs; the closing landing
`governance(closure): GRAPH_A EVT -- the project can be asked`.

## 12. REGISTER cascade [CORE]

New: DOC-D-GRAPH_A_BRIEF, `CAPABILITIES.yaml`, `MODULE_MAP.yaml` (derived). Amended: FRAMEWORK (3.2.4, 14.3, 14.5; MINOR), KERNEL_ARCHITECTURE,
ARCHITECTURE, CODING_STANDARDS, ANALYZER_RULES, CONTRACTS, THREADING, DEVELOPMENT_HYGIENE, MOD_OS_ARCHITECTURE (the mod id), ROADMAP. Ledger: a row
for E1-6, and the rows F-43, F-57 and F-97 take what is left to them.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface.
- **H2** a gate regresses, a test is lost, or the picture of the game changes.
- **H3** `validate --armed` is nonzero.
- **H4** two copies differ and neither the law nor a test says which is right.
- **H5** a repair needs the public surface of Contracts to change in a way a mod can see, other than the mod id.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- **H7** a change under `native/` other than comments.
- Standing rails: CODING_STANDARDS 8.3 and 8.4; derived registers by `sync` only; `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5. The closing event gives the two sides of the measurement and the decision of K-11.

## 15. Out of scope [CORE]

The analyzer and the execution and resource layers (stage B), the test layer (stage C), blocks for Systems, Components, Events and AI, the
clone ratchet (after the repairs, with stage B), a store or a server for the graph.
