---
register_id: DOC-F-TOOLS-GOVERNANCE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: '2.5'
first_authored: 2026-05-12
last_modified: 2026-12-23
content_language: en
next_review_due: null
title: Tools governance module (register tooling)
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-23
last_review_event: 'MINOR 2.4 -> 2.5 2026-12-23 (GRAPH_A): the module map, the command `map` and the gate G-LINK.'
reviewer: Crystalka
---

# tools/governance -- governance tool configuration module

*Module-local index for `tools/governance/`. Tier 4 Category F.*

---

## Purpose

`tools/governance/` holds the configuration the governance tool reads, plus this index. The tool
itself is the .NET project `tools/DualFrontier.Governance` (its tests are
`tests/DualFrontier.Governance.Tests`). The law the tool mirrors is
[`docs/governance/FRAMEWORK.md`](../../docs/governance/FRAMEWORK.md) section 14: the YAML frontmatter
of each document is the source of truth; `docs/governance/REGISTER.yaml`,
`docs/governance/CURRENT_AUTHORITY_SURFACE.yaml` and `docs/governance/MODULE_MAP.yaml` are DERIVED by the tool and never hand-edited. This
module restates neither the gate catalog nor the schema -- section 14 owns them.

## Artifacts

### `SCOPE_EXCLUSIONS.yaml`

The exclusion list and the extension allow-list, read by the tool's `ExclusionConfig` at
`tools/governance/SCOPE_EXCLUSIONS.yaml`. A Markdown file matching an `excluded_paths` pattern is out of
the governed scope (build outputs, tool state, scratch notes); every other `.md`
under the repository root must carry frontmatter, or the walk reports a G-PATH error (FRAMEWORK section
14.2). The file is configuration, not a register entry: only `.md` documents are enrolled.

### `LEDGER_FORM.yaml`

The configuration of the G-ROWFORM gate, read by the tool's `LedgerFormConfig` at
`tools/governance/LEDGER_FORM.yaml`. The F-series findings ledger is two files, and the config lists both
under `ledgers`, each entry a `path` and a `vocabulary`: the live file (`docs/LEDGER.md`, `report`) and the
closed-rows archive (`docs/LEDGER_ARCHIVE.md`, `monitor`). `vocabulary` is the severity a legend violation
carries in that file -- `report` holds the file to the legend and reddens `validate --armed`, `monitor`
only prints it; the structural checks are armed in every listed file, ids are unique across the files and
ascending within each. The rest of the file is shared by both: the `id_header` that opens each table, the
`severity_header` and `state_header` column names, and the `severity_set` and `state_set` restating the
legend, which is declared once in the live file. A move or a split of the ledger is an edit of the
`ledgers` list. The gate is inert when this file is absent; a listed file that is absent from the root is a
Report naming its path; a config that cannot be read (no `ledgers`, an entry without a `path`, an unknown `vocabulary`, a path listed twice)
is a Report. The rules are FRAMEWORK section 14.5. The file is configuration, not a register entry.

## Running the tool

```bash
dotnet run --project tools/DualFrontier.Governance -- validate --armed   # read-only; exit 0 is the gate
dotnet run --project tools/DualFrontier.Governance -- sync               # validate, then regenerate the derived files
dotnet run --project tools/DualFrontier.Governance -- migrate --target <scratch copy>   # migration dry run
dotnet run --project tools/DualFrontier.Governance -- map who-does <word>...            # who can do a thing, and where it is written again
dotnet run --project tools/DualFrontier.Governance -- map who-uses <contract or module>  # also a C entry point: df_batch_flush
dotnet run --project tools/DualFrontier.Governance -- map if-changed <path>...          # what a change can touch, and which tests look at it
dotnet run --project tools/DualFrontier.Governance -- map references [module]           # the reference table
dotnet run --project tools/DualFrontier.Governance -- help               # usage; also -h, --help, or no command
```

| Option | Effect |
|---|---|
| `--armed` | on `validate` and `sync`, semantic gate findings that carry `Report` severity become exit-affecting; without it they are report-only (FRAMEWORK section 14.8). `migrate` always runs its sync unarmed |
| `--repo <path>` | operate on an explicit root instead of the repository that holds `DualFrontier.sln` |
| `--json` | `map` only: the same answer as JSON |
| `--register-version <ver>` | `register_version` stamped into the derived archive (`sync`); default `2.0` |
| `--target <path>` | `migrate` only, required: the root to migrate, which must already hold `docs/governance/REGISTER.yaml` |
| `--i-understand-this-mutates-the-corpus` | `migrate` only: allows the live repository root as the target, which is refused without it. The `help` text does not list this option |

Exit codes: `0` green, `1` a blocking finding, `2` tooling failure or unknown command. `validate` writes
nothing; `sync` writes a derived file only when its content changed, and a blocking finding stops it
before any write. `migrate` writes into its target; it exits `1` when its sync fails, when a second sync
does not reproduce the first byte for byte, or when the reconciliation finds deltas, and `2` when
`--target` or the register under it is missing or the live root is refused.

`map` answers from the tree as it stands, not from the written map, and changes nothing. Its exit codes: `0` answered, `1` nothing found, `2` wrong use, a name that fits several modules or files included. An answer says under `searched` what it looked at and under `not_known` what it could not know. `who-does`
takes words in any order; each has to begin a word of a name, of another name or of a sentence. It calls a module the owner
only when the verb was met; otherwise it says what is known to be done with the thing. It always lists the source files whose
names hold the words, because most modules have no block yet. `if-changed` tells the test projects that name the module from
those that reach it through other projects and from those a text search finds. Exit `1` means that nobody says it, not that nobody does it. Names can be short: `Core.Interop`, `ManifestParser.cs`.

The words of the module blocks and the modules that have no block yet stand in `docs/governance/CAPABILITIES.yaml` (FRAMEWORK section 14.3). To give a module its block: write it into the frontmatter of its document, take the module off `without_block`, take over what it repeats, run `sync`. A new project outside `tests/` needs a block, or a `covers` of another module, in the same landing: `without_block` takes no new entry.

`validate` does not compare the derived register with its sources. It does compare the module map (G-MODULE). CI
(`.github/workflows/governance.yml`) therefore runs `sync` after it and fails on any difference
(`git diff --exit-code`).

The environment (the user-local SDK, `DOTNET_ROOT`) and the per-commit duty by tier are
in [`DEVELOPMENT_HYGIENE.md`](../../docs/methodology/DEVELOPMENT_HYGIENE.md) sections 3 and 4.

The walk is the filesystem, not the git index, so a `.md` file anywhere under the root is in scope
unless excluded: run artifacts, patches and reports that are `.md` files live outside the tree.

The G-LINK gate (FRAMEWORK section 14.5) reads the same filesystem: a file not yet committed satisfies a link here and
is missing on the hosted run. Build outputs, the directories `.gitignore` names and the subtrees
`SCOPE_EXCLUSIONS.yaml` excludes are not part of its tree, so a link into one of them is dead.

## See also

- [docs/governance/FRAMEWORK.md](../../docs/governance/FRAMEWORK.md) -- governance framework (section 14: the inverted register)
- [docs/governance/REGISTER.yaml](../../docs/governance/REGISTER.yaml) -- derived archive register
- [docs/governance/SYNTHESIS_RATIONALE.md](../../docs/governance/SYNTHESIS_RATIONALE.md) -- source-standards provenance
- [docs/methodology/DEVELOPMENT_HYGIENE.md](../../docs/methodology/DEVELOPMENT_HYGIENE.md) -- tooling reality and the gates of each commit tier
