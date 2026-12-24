---
register_id: DOC-B-DEVELOPMENT_HYGIENE
project: Dual Frontier
category: B
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 3.3.4
first_authored: 2026-06-29
last_modified: 2026-12-23
content_language: en
next_review_due: 2027-06-11
title: Development hygiene
review_cadence: on-change+annual
last_review_date: 2026-12-23
last_review_event: 'PATCH 3.3.3 -> 3.3.4 2026-12-23 (UI_1). The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
risks_referenced:
- RISK-011
- RISK-012
---

# Development hygiene

Operational truth for working in this repository: what is on disk, which commands actually build it, which tools have which side effects, and which policies bind the agents that work in it.
Every claim below names its on-disk artifact or its verified invocation.
Architecture lives in `docs/architecture/`; code law lives in `CODING_STANDARDS.md` (what a code comment may say is its section 6.2, which this document does not restate); test law lives in `TESTING_STRATEGY.md`; this document is the layer between them and the keyboard.

## §1 — Repository map

Top two levels, one phrase each (verified 2026-11-21 at `54a9577`; project counts live in section 2, not here):

```
.claude/ .vscode/             tracked session hook and editor settings (.vs/ is git-ignored IDE state)
.github/workflows/            governance.yml (validate --armed and the governance tests), suite.yml (native
                              kernel, build, tests on the software driver, the development
                              bridge, the published game) and gitleaks.yml
                              (secret scan)
assets/                       shaders/ (committed SPIR-V and the hashes of its sources), fonts/ (the committed glyph
                              atlas), sprites/, kenney/ (committed UI sprites and a
                              terrain sheet); the extracted Kenney packs and the Cinzel font are git-ignored
                              local state
BenchmarkDotNet.Artifacts/    git-ignored benchmark outputs (absent until a benchmark runs)
dist/ dist-devbridge/         git-ignored: the assembled game, without and with the development bridge
                              (absent until a publish)
distribution/                 the project that assembles the game into dist/ (section 3); MODULE.md
docs/
  architecture/               substrate specs (KERNEL, MOD_OS, VULKAN, ...) + historical/ quarantine
  audit/                      closure reviews
  benchmarks/                 performance measurement records
  governance/                 FRAMEWORK + PROJECT_AXIOMS + SYNTHESIS_RATIONALE; REGISTER.yaml and
                              CURRENT_AUTHORITY_SURFACE.yaml are DERIVED (never hand-edited, section 4);
                              AUDIT_TRAIL / CAPA / RISKS / REQUIREMENTS yaml are hand-edited sources, and
                              so is REGISTER_SUPPLEMENT.yaml (the non-.md enrolled artifacts; sync reads it)
  ideas/ learning/ mechanics/ design + study material
  methodology/                the standing-law corpus (this document, CODING_STANDARDS, TESTING_STRATEGY,
                              METHODOLOGY, DEVELOPMENT_SYSTEM, PIPELINE_METRICS,
                              RESERVED_SURFACE_MUTABILITY, MAXIMUM_ENGINEERING_REFACTOR) + BRIEF_TEMPLATE and RECON_KICKOFF_TEMPLATE
  prompts/                    execution prompts (e.g. PHASE_BETA_PREP_EXECUTION_PROMPT.md)
  reports/                    reconnaissance + drift reports
  research/ scratch/          study material; working notes
  ROADMAP.md                  the single roadmap target for all future-work content
  LEDGER.md                   the findings ledger: the live (not CLOSED) F-rows and the legend
  LEDGER_ARCHIVE.md           the findings ledger: the CLOSED F-rows
  README IDEAS_RESERVOIR MIGRATION_PROGRESS SECRET_SCANNING TRANSLATION_GLOSSARY TRANSLATION_PLAN (.md)
                              the other docs-root documents
mods/                         the mod projects (Example, Vanilla.*, Weather, Weather.Contracts), all solution
                              members + Directory.Build.targets, Directory.Build.props (analyzer wiring)
native/
  DualFrontier.Core.Native/   C++ kernel: CMakeLists.txt, src/, include/, test/;
                              build/ (canonical Ninja tree, git-ignored); build-devbridge/ (the same with
                              the development bridge, section 3); out/ (git-ignored residue, not a build tree)
scripts/                      setup-linux-sandbox.sh (provisions a fresh Ubuntu host)
src/                          managed projects + src/Directory.Build.props (analyzer wiring)
tests/                        test projects, executables and fixture projects (section 2)
tools/
  DualFrontier.Governance/    the governance tool (validate, sync, migrate; section 4)
  governance/                 SCOPE_EXCLUSIONS.yaml (the tool's exclusion list), LEDGER_FORM.yaml (the
                              G-ROWFORM configuration), MODULE.md
  DualFrontier.Analyzers/     Roslyn analyzer project (rules under Rules/)
  DualFrontier.Mod.ManifestRewriter/   mod-manifest tooling
  DualFrontier.DevBridge.Client/       starts and judges a run of the engine through the development bridge
                                       (MODULE.md covers the three)
  DualFrontier.DevBridge.Cli/          the same from a shell
  DualFrontier.DevBridge.Mcp/          the same for an agent, over the Model Context Protocol
  briefs/                     Category D cascade briefs + closure reports
  shaders/                    shader sources for the CompileShaders target
  font-atlas/                 bakes assets/fonts/ui.dfatlas; the fonts and their licences (MODULE.md)
  glslangValidator.exe        committed Windows shader-compiler binary (section 4)
  scaffold-runtime.ps1        idempotent runtime-directory materializer (PowerShell)
  scratch/                    working notes
DualFrontier.sln              the managed solution (section 2)
global.json                   SDK pin (section 6)
Directory.Build.props         root MSBuild props (TreatWarningsAsErrors=true; CompileShaders target)
Directory.Build.targets       the native library beside the output of a project that carries it (section 3)
Directory.Packages.props      Central Package Management (single version source)
game.manifest.json            the product manifest (root mods); the Launcher csproj copies it to its output
README.md LICENSE .editorconfig .gitattributes .gitignore .gitleaksignore CppProperties.json
                              the remaining root files (.editorconfig restates the analyzer severities)
```

## §2 — Project set truth (sln vs disk)

`DualFrontier.sln` contains **67 projects** plus 4 solution folders (`src`, `tests`, `tools`, `mods`), and every tracked `.csproj` is a member. Measured on 2026-12-23, at UI_1:

```
grep '^Project(' DualFrontier.sln | grep -vc '{2150E333-8FDC-42A3-9474-1A3956D46DE8}'   # 67 projects
grep '^Project(' DualFrontier.sln | grep -c '{2150E333-8FDC-42A3-9474-1A3956D46DE8}'    # 4 solution folders
git ls-files '*.csproj' | wc -l                                                         # 67 tracked projects
for p in $(git ls-files '*.csproj'); do grep -q "\"$(basename "$p" .csproj)\"" DualFrontier.sln || echo "missing $p"; done   # prints nothing
```

Composition by directory (`git ls-files '<dir>/*.csproj' | wc -l`: src 13, tests 37, tools 6, mods 10, distribution 1):

**13 src projects** (all wired to the analyzer via `src/Directory.Build.props`):

- `DualFrontier.AI`
- `DualFrontier.Application`
- `DualFrontier.Components`
- `DualFrontier.Contracts`
- `DualFrontier.Core`
- `DualFrontier.Core.Interop`
- `DualFrontier.Crypto.Future`
- `DualFrontier.DevBridge`
- `DualFrontier.Events`
- `DualFrontier.Launcher`
- `DualFrontier.Persistence`
- `DualFrontier.Runtime`
- `DualFrontier.Systems`

**37 projects under `tests/`**:

- 14 test projects (`grep -l Microsoft.NET.Test.Sdk tests/*/*.csproj`): `DualFrontier.Analyzers.Tests`, `DualFrontier.Application.Tests`, `DualFrontier.Core.Interop.Tests`, `DualFrontier.Core.Tests`, `DualFrontier.DevBridge.Client.Tests`, `DualFrontier.DevBridge.Mcp.Tests`, `DualFrontier.DevBridge.Tests`, `DualFrontier.Distribution.Tests`, `DualFrontier.Governance.Tests`, `DualFrontier.Mod.ManifestRewriter.Tests`, `DualFrontier.Modding.Tests`, `DualFrontier.Persistence.Tests`, `DualFrontier.Runtime.Tests`, `DualFrontier.Systems.Tests`;
- 2 executables (`grep -l '<OutputType>Exe' tests/*/*.csproj`): `DualFrontier.Core.Benchmarks` (BenchmarkDotNet) and `DualFrontier.Runtime.SmokeTest`;
- 21 fixture projects (`ls -d tests/Fixture.*`): `Fixture.BadRegularMod`, `Fixture.BadSharedMod_WithIMod`, `Fixture.FaultyMod`, `Fixture.PublisherMod`, `Fixture.SharedEvents`, `Fixture.SubscriberMod`, `Fixture.VanillaMod_HotReloadOverride`, `Fixture.WeatherGateNegative` and the 13 `Fixture.RegularMod_*` projects.

**6 tools projects**: `DualFrontier.Analyzers`, `DualFrontier.DevBridge.Cli`, `DualFrontier.DevBridge.Client`, `DualFrontier.DevBridge.Mcp`, `DualFrontier.Governance`, `DualFrontier.Mod.ManifestRewriter`.

**10 mods projects**: `DualFrontier.Mod.Example`, the seven `DualFrontier.Mod.Vanilla.*` mods (`Combat`, `Core`, `Inventory`, `Magic`, `Pawn`, `Scenario`, `World`), `DualFrontier.Mod.Weather` and `DualFrontier.Mod.Weather.Contracts`.

**1 distribution project**: `DualFrontier.Distribution`, at the root of the solution and in no solution folder. A build of the solution compiles it to an empty assembly and assembles nothing.

**Solution membership is complete.** Every project above is a solution member; the six original vanilla mods joined at `4aa1fa0` and the 13 `Fixture.RegularMod_*` projects at `ff51dca`. The vanilla mods stay runtime-loaded through the mod pipeline like any third-party mod (К-L9, "Vanilla = mods"); solution membership makes them build participants and creates no engine-to-game reference (the boundary ratchet in `tests/DualFrontier.Governance.Tests/BoundaryRatchetTests.cs` pins that). The mods, the fixtures except `Fixture.VanillaMod_HotReloadOverride` and the manifest tool are additionally referenced by `tests/DualFrontier.Modding.Tests/DualFrontier.Modding.Tests.csproj` with `ReferenceOutputAssembly=false` (the cross-ALC projection pattern, `TESTING_STRATEGY.md` section 2.3), so that project can be built alone. **`native/DualFrontier.Core.Native`** is the one build target outside the sln -- a C++ CMake project built per section 3. `DualFrontier.DevBridge` is a member without a build entry: it compiles only with `-p:DevBridge=true`, and then as a reference of the Launcher and of its tests.

## §3 — Build commands (verified invocations only)

Every command below assumes the shell setup of section 6 (`DOTNET_ROOT` and `PATH` pointing at `~/.dotnet`, `MSBUILDDISABLENODEREUSE=1`) and runs from the repository root.

**Managed solution:**

```
dotnet build DualFrontier.sln -c Release
```

- Compile-clean: 0 warnings, 0 errors (`TreatWarningsAsErrors=true` in root `Directory.Build.props` -- any warning is a build break).
- The environmental hazards are MSBuild node reuse (a persistent node inherits redirected pipes and hangs a run that spawns child builds) and a testhost lingering in shutdown (RISK-011, section 6). Neither is a code defect; both are handled by section 6 and `TESTING_STRATEGY.md` section 8.

**Native kernel (Linux, the permanent development environment, operator ruling 2026-08-26):**

```
cmake -S native/DualFrontier.Core.Native -B native/DualFrontier.Core.Native/build -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build native/DualFrontier.Core.Native/build
```

- cmake, ninja and gcc/g++ are on `PATH`. The MSVC `/std:c++23preview` pin (К-L1) lives under `if(MSVC)` in `CMakeLists.txt` and is not exercised here.
- **Ninja is single-config: outputs land at the build ROOT `native/DualFrontier.Core.Native/build/`, with NO `Release/` subdirectory** -- `DualFrontier.Core.Native.so` plus `df_native_selftest`. This is the path the `.so` copy items below point at.
- The build tree is **generator-specific and not portable**: a `build/` directory configured by one generator refuses reconfiguration by another (`CMakeCache.txt directory ... is different`). A tree from another generator must be deleted, not reconfigured: `rm -rf native/DualFrontier.Core.Native/build`. The directory is git-ignored, so deleting it touches no tracked file. `native/DualFrontier.Core.Native/out/` is git-ignored residue of a Windows-era IDE preset and is not a build tree.
- Selftest: `./native/DualFrontier.Core.Native/build/df_native_selftest` prints `ALL PASSED` as its last line and exits 0.
- The Windows arm (the MSVC branch of `CMakeLists.txt`, the `.dll` lines of `Directory.Build.targets`) stays in those files; it is neither exercised nor supported on the reference host, and no Windows invocation is law here.

**Native kernel with the development bridge** (IDENTITY_AND_ABI_CONTRACT section 3.7), in a tree of its own so that the
normal one stays as it is:

```
cmake -S native/DualFrontier.Core.Native -B native/DualFrontier.Core.Native/build-devbridge -G Ninja -DCMAKE_BUILD_TYPE=Release -DDF_DEVBRIDGE=ON
cmake --build native/DualFrontier.Core.Native/build-devbridge
dotnet build DualFrontier.sln -c Release -p:DevBridge=true
dotnet test tests/DualFrontier.DevBridge.Tests -c Release -p:DevBridge=true
dotnet test tests/DualFrontier.Core.Interop.Tests -c Release -p:DevBridge=true
native/DualFrontier.Core.Native/build-devbridge/df_native_selftest
```

- **A normal build does not compile the bridge.** A change to `GameLoop`, `EngineProbe`, `EngineSession`, the frame capture
  or the Launcher owes the test runs above. In a normal build `DualFrontier.DevBridge.Tests` proves that the outputs hold neither
  the host nor the native export.
- How to start the game with it, look at it and step it, from a shell or as an agent:
  `tools/DualFrontier.DevBridge.Client/MODULE.md`.
- The second selftest has the bridge scenarios as well.
- `DevBridge=true` makes the Launcher and the test projects take this library. Without the tree the build stops with
  an error that names it.
- Both builds write to the same `bin/`. The next build without the property puts the normal library back; until
  then `--no-build` runs use the one with the bridge.
- Never configure `build/` with `DF_DEVBRIDGE`: CMake remembers the option for the tree.

**How the native library reaches managed output (Launcher and tests):**

- A project that needs the library beside its output says so with `<CarriesNativeLibrary>true</CarriesNativeLibrary>`; the
  root `Directory.Build.targets` does the rest, for Linux and for the Windows arm, in a normal build and in one with the bridge. The
  carriers: `git grep -l CarriesNativeLibrary -- '*.csproj'`.
- `DllImport` uses the bare name `"DualFrontier.Core.Native"` (`NativeMethods.cs`), which default .NET probing resolves to `<name>.so` on Linux -- no managed rename is needed.
- Build the native tree BEFORE the managed solution: without the library a normal build copies none and says nothing, and the failure surfaces as `DllNotFoundException` at test time, not as a build error.
- A git worktree carries none of the git-ignored build outputs. When the worktree's native inputs are identical to the donor checkout's (`git diff --quiet <donor-commit> <worktree-commit> -- native/` exits 0), copy the donor's built `DualFrontier.Core.Native.so` (and `df_native_selftest` where the selftest is to run) into the same relative path of the worktree instead of rebuilding. When they differ -- the work under review changes `native/` -- build the worktree's own native tree with the canonical commands above: a copied library would exercise the donor's code, not the change, and the suite and selftest would pass without testing it. A count taken in a worktree without the library is not a measurement.

**Single project:**

```
dotnet build src/DualFrontier.Launcher/DualFrontier.Launcher.csproj -c Release
```

A mod, or the mod tests, builds alone on a clean checkout too. A mod says with `RuntimeMod` that it is loaded at run
time, and `mods/Directory.Build.targets` copies it to the test fixtures and to the Launcher output after its own
build, so the Launcher built alone has no mods and says so when it is started.

**The game as a folder:** `dotnet publish distribution -c Release` makes `dist/`, which starts wherever it is copied;
`-r linux-x64 --self-contained` puts a .NET runtime into it; `-p:DevBridge=true` makes `dist-devbridge/`. Forms,
refusals and limits: `distribution/MODULE.md`. After both publishes, one after the other,
`dotnet test tests/DualFrontier.Distribution.Tests -c Release` proves the folders.

**Launcher dev smoke** (needs a reachable X display, section 6):

```
DISPLAY=:0 timeout --signal=TERM 15 dotnet run --project src/DualFrontier.Launcher -c Release > <log outside the tree> 2>&1
```

PASS = exit code 124 (the timeout killed a live process) AND the log holds no unhandled exception AND a window was observed (the operator confirms the visual; the agent states what the log shows). An exception, or an exit before the timeout, is a failure.

**Tests:** invocation law lives in `TESTING_STRATEGY.md` section 8 -- cited, not restated here.

**Local acceptance chain.** CI truth: three workflows exist, stated in `CODING_STANDARDS.md` section 9. The suite workflow builds the solution, runs the fast sweep on the software driver and tests the published game on a pull request; it is a required check for `main` and does not replace this chain. Acceptance is the local chain. In order, over the tree being accepted:

1. native selftest `ALL PASSED` (the built or copied library, above);
2. `dotnet publish distribution -c Release -p:DevBridge=true`, then `dotnet publish distribution -c Release`: without the
   folders their tests skip in the suite. Before the solution build, which puts the normal kind back into `bin/`;
3. `dotnet build DualFrontier.sln -c Release` -- 0 warnings, 0 errors;
4. the full suite per `TESTING_STRATEGY.md` section 8, its verdict read from the TRX files;
5. the Launcher dev smoke above -- exit 124 and a clean log;
6. `dotnet run --project tools/DualFrontier.Governance -- validate --armed` -- exit 0 (section 4).

The gates and their pass criteria are `CODING_STANDARDS.md` section 9; this list is their invocation order on the reference host.

**Per-commit duty by tier.** The chain above is the duty of a CASCADE, not of a commit, a unit or a wave.
A DOCUMENT-tier commit -- its file set (`git diff --name-only <base>`) is only
Markdown documents, governance YAML under `docs/governance/`, the governance tool's
configuration YAML under `tools/governance/` and the derived registers --
runs `validate --armed` (exit 0; `sync` first when a frontmatter block changed) and the
governance test project (`tests/DualFrontier.Governance.Tests`), nothing more. A
CODE-tier commit -- any other file -- runs the build (0W/0E), `validate --armed` and two kinds of test projects:

- those of the modules it touches;
- those of the modules next to them on a contract: whoever implements, calls or mirrors an interface, a C ABI
  entry, an event or a file format that the commit changes. A change behind an unchanged contract has no such
  neighbour.

A commit that touches `src/` or `tests/` also runs `tests/DualFrontier.Analyzers.Tests`, which counts comments and
containers over both. A commit under `native/` runs the native selftest and the interop tests. Build wiring (`*.csproj`,
`*.props`, `*.targets`, `CMakeLists.txt`, `global.json`, `Directory.Packages.props`) owes the build of the solution and the tests of
the projects it wires.

**The whole chain runs once, at the very end:** on the final tree of the cascade, after the last repair and before
the push. A red gate there is bisected over the commits of the cascade. A repair after the push owes what a commit
owes; the suite workflow covers the rest on the pull request. A cascade whose commits are all document tier owes
the document-tier gates and not the chain.

## §4 — Tooling reality

**Shell substrate:**

- The reference host is Linux with bash. .NET tooling runs from the user-local SDK (section 6). `pwsh` 7 exists but the `powershell-yaml` module is not installed, so no PowerShell governance script is a working command here, and no gate needs one.

**Governance tool** (`tools/DualFrontier.Governance`; `tools/governance/SCOPE_EXCLUSIONS.yaml` is its exclusion list):

- `dotnet run --project tools/DualFrontier.Governance -- validate --armed` -- reads the corpus and **writes nothing**. Armed, the semantic gates of `FRAMEWORK.md` section 14.5 are exit-affecting; exit 0 is the closure gate. Without `--armed` the semantic gates are report-only (`FRAMEWORK.md` section 14.8).
- `dotnet run --project tools/DualFrontier.Governance -- sync` -- validates, then regenerates the two DERIVED files `docs/governance/REGISTER.yaml` and `docs/governance/CURRENT_AUTHORITY_SURFACE.yaml`, writing only when content changed; a blocking finding stops it before any write. Run it after any frontmatter change and stage the regenerated files in the same commit; never hand-edit them.
- `-- migrate --target <scratch copy>` is the corpus-migration dry run; it is not part of routine work.
- No validate run leaves a tracked change behind, so there is no commit-folding obligation.
- The walk is the FILESYSTEM, not the git index: every `*.md` under the repository root outside `.git`, `bin`, `obj`, `node_modules`, `.vs`, `.pnpm-store` and the exclusion list is in scope, and an in-scope `.md` with no frontmatter is a G-PATH error. Run artifacts, patches and reports that are `.md` files therefore live OUTSIDE the tree, or carry frontmatter if they are tracked.

**Other tools:**

- `tools/scaffold-runtime.ps1` -- idempotent runtime-directory materializer (PowerShell).
- `tools/glslangValidator.exe` + `tools/shaders/` -- shader compilation through the `CompileShaders` target in root `Directory.Build.props`, with that program on Windows and with `glslangValidator` from the PATH elsewhere. Without a compiler the committed `assets/shaders/*.spv` are used as they are. After an edit of a shader commit the `.spv` and `assets/shaders/sources.sha256` with it; `ShaderSourceTests` finds a source that nobody compiled.
- `tools/font-atlas/bake_atlas.py` -- bakes the glyph atlas (Python with NumPy and Pillow); by hand, when the fonts or the characters change.
- `tools/briefs/` -- Category D cascade briefs and closure reports (governance artifacts, not scripts).

## §5 — Branch and push policy

- **Roles:** who commits, pushes, opens the pull request and merges is `CODING_STANDARDS.md` section 8.4.
- **Push** (`CODING_STANDARDS.md` section 8.4): at closure the integrator runs `git push -u origin <branch>`, then `gh pr create --base main`. It never pushes to `main` and never merges the PR -- who merges is `CODING_STANDARDS.md` section 8.4. Expect an auto-mode re-confirmation on the push.
- **Merge** (`CODING_STANDARDS.md` section 8.3): A pull request lands on `main` as a two-parent merge commit (who makes it: `CODING_STANDARDS.md` section 8.4). Squash-merge and rebase-merge are forbidden: each replaces the authored sequence with commits nobody authored. Fast-forward-only is not required. Recorded exceptions, not precedent: PRs #55 and #56 reached `main` squash-merged (`17b3719`, `3000285`); history is not rewritten to repair them.
  The measure is `git log --first-parent main --format='%h %p %s'`: a landed PR shows two parent hashes.
- **Atomic commits** per `CODING_STANDARDS.md` section 8 -- one conceptual change per commit, structured body, no squash, no history rewrite. Surface revisions ride inside commits as `Skeleton revisions:` records per `RESERVED_SURFACE_MUTABILITY.md` section 5.
- **Branches kept unmerged:** `claude/cpp-core-experiment-cEsyH` (the original C++ kernel experiment; К-L source-of-truth reference, cited by KERNEL_ARCHITECTURE.md), `claude/godot-removal-deliberation-Vfg2R` (deliberation record) and `feat/m0-m3-mod-os-migration` (historical migration). Every other local branch is merged into `main` and is a pruning candidate tracked in the findings ledger (`docs/LEDGER.md`, F-11); `git branch --no-merged main` is the measure.

## §6 — Environment notes

- **OS:** Linux with bash -- the permanent development environment (operator ruling 2026-08-26).
- **.NET:** the SDK is user-local at `~/.dotnet` (10.0.405 on the reference host). The repo-root `global.json` pins `10.0.405` with `"rollForward": "latestFeature"`: an SDK below it is refused. Before any `dotnet` command: `export DOTNET_ROOT="$HOME/.dotnet"; export PATH="$HOME/.dotnet:$PATH"`. Do not rely on a system or snap `dotnet` (on the reference host `/snap/bin/dotnet` is an installer stub). Projects target `net10.0` (LangVersion 14.0, root `Directory.Build.props`). The form of the pin (a floor that rolls forward) is the Q1-beta ruling recorded in `EVT-2026-07-17-STACK_UPDATE` (AUDIT_TRAIL.yaml).
- **NuGet audit:** a published advisory of high severity on a pinned package fails every restore that is not served from cached assets (NU1903, an error under `TreatWarningsAsErrors`). A checkout with a warm `obj/` does not see it; a new worktree, a clone and the CI runner do. The remedy is the patched version, not a suppression.
- **Native toolchain:** cmake, ninja and gcc/g++ on `PATH` (section 3).
- **MSBuild node reuse:** `export MSBUILDDISABLENODEREUSE=1` in every shell that runs `dotnet build` or `dotnet test`. Persistent node-reuse MSBuild nodes inherit redirected pipes and can hang a run that reads them; `M74BuildPipelineTests` turns node reuse off for its own child builds and bounds its wait. The default shell does not set it; `scripts/setup-linux-sandbox.sh` sets it only on a provisioned sandbox. `dotnet build-server shutdown` releases the servers after a run.
- **Display:** the Launcher smoke and the display-gated tests need a reachable X display (the reference host runs XWayland, `DISPLAY=:0`). Without one the gated tests skip at discovery (`tests/DualFrontier.Runtime.Tests/TestInfrastructure/PlatformFacts.cs`), so the suite totals change; see `TESTING_STRATEGY.md` sections 2.6 and 8.
- **Known failure pattern (RISK-011):** a testhost lingering in shutdown holds an inherited stdout pipe, so a piped `dotnet test` blocks forever -- never pipe it (`TESTING_STRATEGY.md` section 8). Treat environmental noise as noise only if it does not reproduce with a clean process table.

## §7 — Godot status

Godot is **fully eradicated** — deprecated and physically purged at К-extensions cascade #2 (2026-05-23), with the residual inert file surface deleted at the Godot Eradication Cascade (2026-06-29; F-5 authorized + closed). Current state, verified against disk:

- **Zero Godot package or SDK references** in any `.csproj` or `Directory.Build.props` (repo-wide grep clean).
- Remaining `Godot` mentions in `src/**/*.cs` are retirement-notice / historical-context comments only on the reserved seams (e.g., the deprecation note in `src/DualFrontier.Application/Bridge/PresentationBridge.cs`) -- no code references (`rg --count-matches -i godot src --type cs`: 7 matches in 6 files at `54a9577`). They predate the comment law of `CODING_STANDARDS.md` section 6.2 and are brought to it when a landing edits their file (section 6.3 there).
- Historical Godot documentation is quarantined under `docs/architecture/historical/`.
- **The Godot file surface is gone.** `project.godot`, `icon.svg` / `icon.svg.import`, the 11 `assets/**/*.import` image sidecars, and the 204 `.cs.uid` resource-UID sidecars were deleted (the build stayed green, proving inertness); the Godot-specific `.gitignore` block and the `.godot/**` / `.gdignore` SCOPE_EXCLUSIONS entries were removed with them.

Rendering today is the in-house Vulkan substrate (`VULKAN_SUBSTRATE.md`) consumed by `DualFrontier.Launcher`; there is no engine dependency.

## §8 — Amendment protocol

This document is Category B, **Tier 1, LOCKED**. It states operational truth, so it amends whenever the truth moves:

1. **Trigger** — a verified change in repository layout, project set, build invocation, tooling behavior, branch policy, or environment.
2. **Rationale** — the commit (or cascade) that changed the underlying reality is named in the change-history entry.
3. **Semver** — PATCH for corrections within a section (counts, paths); MINOR for new sections or new tooling; MAJOR for a rewrite or an operational-model change.
4. **Register update** -- bump `version`, `last_modified` and the review fields in this document's own frontmatter, which is the source of truth (`FRAMEWORK.md` section 14.1); regenerate the derived register with `dotnet run --project tools/DualFrontier.Governance -- sync` and run `-- validate --armed` (exit 0); the cascade's closure record carries the audit-trail event.
5. **Cross-document propagation** -- `CODING_STANDARDS.md` section 9 (verification gates) and `TESTING_STRATEGY.md` section 8 (invocations) are re-checked whenever section 3, 4 or 6 here change.

Tier 1 LOCKED amendment ratification follows FRAMEWORK §7.2 (via the `PROJECT_AXIOMS.md` §5 chain).

## Change history

- **v3.3.4 (2026-12-23)** -- UI_1. Sections 1 and 4: shaders are compiled where the compiler is found; the font atlas and its tool. Section 2 counts the fixture of a mod that breaks. **PATCH** per section 8 rule 3.
- **v3.3.3 (2026-12-23)** -- GRAPH_B. Section 1: `mods/` has a `Directory.Build.props` of its own. Section 3: the suite is a required check. **PATCH** per section 8 rule 3.
- **v3.3.2 (2026-12-23)** -- DIST_1. Sections 2 and 3: which projects the mod tests name, and what a build of one project gives. Sections 1 to 3 name the distribution project and the folder it makes. Section 3: the local chain publishes both folders first. **PATCH** per section 8 rule 3.
- **v3.3.1 (2026-12-23)** -- MOD_HANDLER_FAULT. Sections 1 and 3 follow the one file that carries the native library. **PATCH** per section 8 rule 3.
- **v3.3.0 (2026-12-23)** -- DEVBRIDGE_1. Section 3 says how to build the kernel and the solution with the development bridge. Section 2 counts and lists the projects of the bridge; section 3 says what a change to the loop owes it. The map of section 1 names the tools of the bridge. **MINOR** per section 8 rule 3: new tooling.
- **v3.2.2 (2026-12-22)** -- LEDGER_1. The repository map and section 3 name `.github/workflows/suite.yml`. Section 6: the child builds of a test turn node reuse off themselves. Operator ruling 2026-12-23: the whole chain runs once, at the end of a cascade; before that a commit tests what it touches and its neighbours on a contract. Section 3: one property and one file carry the native library. **PATCH** per section 8 rule 3.
- **v3.2.1 (2026-12-22)** -- REV_6 (CORPUS_REVISION_1). The root logs of a run in May and the two files of the retired
  PowerShell suite are removed, and the map and section 3 no longer name them. **PATCH** per section 8 rule 3.
- **v3.2.0 (2026-12-22)** -- REV_4 (CORPUS_REVISION_1). The repository map lists `DEVELOPMENT_SYSTEM.md`. Section 5
  points at `CODING_STANDARDS.md` section 8.4 for who merges, which now has a delegation form (section 10.1 rule 5 of
  that document). Section 3: a stage of document-tier commits owes the document-tier gates and not the whole chain,
  and the governance tool's configuration counts as document tier. **MINOR** per section 8 rule 3.
- **v3.1.0 (2026-12-22)** -- CI_GOVERNANCE. `.github/workflows/governance.yml` landed: the repository map and the CI
  truth of section 3 name it and what it runs; the build and the full suite stay in the local chain (F-92). Section 6
  carries the SDK floor 10.0.405 and states how a NuGet advisory reaches a clean restore and not a warm checkout.
  **MINOR** per section 8 rule 3 (new tooling). `CODING_STANDARDS.md` section 9 and `TESTING_STRATEGY.md` section 1.3
  were amended with it (rule 5).
- **v3.0.2 (2026-11-22)** -- REV_3 (CORPUS_REVISION_1). The F-ledger left `docs/ROADMAP.md` for `docs/LEDGER.md` (the live
  rows) and `docs/LEDGER_ARCHIVE.md` (the CLOSED rows). The repository map lists the two files and no longer says
  ROADMAP carries the Findings ledger; section 5 names `docs/LEDGER.md` as the file that holds F-11. **PATCH** per
  section 8 rule 3 (a path correction).
- **v3.0.1 (2026-11-22)** -- REV_2 (CORPUS_REVISION_1), the review repairs. `tools/governance/query_register.ps1` was
  retired in REV_2 (`git rm`; it needed the `powershell-yaml` module, absent on the reference host, and read a key
  the schema no longer carries). The repository map no longer lists it and names `LEDGER_FORM.yaml`, the
  G-ROWFORM configuration; the governance-tool list of section 4 drops its bullet. **PATCH** per section 8 rule 3
  (a path correction). `CODING_STANDARDS.md` section 9 and `TESTING_STRATEGY.md` section 8 were re-checked per
  section 8 rule 5 and name no retired script.
- **v3.0.0 (2026-11-21)** -- REV_1 (CORPUS_REVISION_1). Sections 1-2 are re-measured against the tree: a 57-project
  solution in which every project is a member (the six original vanilla mods and the 13 `Fixture.RegularMod_*`
  projects are no longer "disk-only"), with the counting commands stated. Section 3 is Linux-only and gains the
  Launcher dev smoke, the worktree rule for the native library and the local acceptance chain (no CI job runs the
  build, the suite or `validate --armed`; F-92). Section 4 describes `tools/DualFrontier.Governance` (validate reads
  only, sync regenerates the two derived files) and drops the retired PowerShell suite, the `VALIDATION_REPORT.md`
  rewrite and the commit-folding protocol. Section 5 states the roles and the merge law: a PR lands as a two-parent
  merge commit made by the operator, squash- and rebase-merge are forbidden, PRs #55 and #56 are the recorded squash
  exceptions, and the earlier fast-forward-only rule is inverted. Section 6 is the Linux environment; section 7
  recounts the Godot mentions and points at the comment law; section 8 rule 4 follows the schema-2.0 register
  protocol. **MAJOR** per section 8 rule 3 (operational-model change) and `CODING_STANDARDS.md` section 10.1 rule 3
  (an existing rule inverted). Section 3 also states the per-commit duty by tier: a document-tier commit runs
  `validate --armed` and the governance test project, a code-tier commit the build and the test projects it
  reaches, and the whole local chain runs once per stage.
- **v2.2.0 (2026-08-26)** — F60A_TICK_PATH cascade (brief §7.1, D3). §3 gains the canonical **Linux** native-kernel
  build commands beside the existing Windows invocation, and a new subsection records how the native library reaches
  managed **test** output on both hosts. The operator ruled Linux the PERMANENT development environment on 2026-08-26,
  and §3 documented only the VS-bundled MSVC path — the operative build law was unwritten for the environment
  development actually runs in. Three facts are pinned because each cost time to rediscover: Ninja is single-config so
  outputs land at the build ROOT with no `Release\` subdirectory; a Windows-era `build/` tree must be **deleted**, not
  reconfigured (CMake refuses a generator change in place); and the paired `Exists`-guarded `<None>` items let the bare
  `DllImport` name resolve on either host with no managed rename. **MINOR** per `CODING_STANDARDS.md` §10.1 rule 3
  (a new rule or family; nothing inverted).
- **v2.1.0 (2026-08-20)** — Push-policy inversion propagated from `CODING_STANDARDS.md` §8.4 v3.0.0 (§10.1 rule 5).
  §5's "the executor NEVER pushes" replaced with "the executor pushes its BRANCH and opens a PR; the architect merges."
  The executor still never pushes `main` and never merges its own PR — ratification moved from the push to the merge.
  Operator direction 2026-08-20: the old rule could not hold in a remote/cloud session, where an unpushed branch is
  lost work. **MINOR** (new rule content, not an inversion originating here). Backfill in the same commit: the
  **v2.0.2** row below, which landed in `last_review_event` at STACK_UPDATE Phase E but was never written into this list.
- **v2.0.2 (2026-07-17)** — STACK_UPDATE Phase E **PATCH** (backfilled 2026-08-20): §6 .NET bullet updated to the
  landed stack truth — projects target `net10.0`, repo-root `global.json` pins SDK `10.0.204` with
  `rollForward: latestFeature` per the Q1-beta operator ruling of 2026-07-17 — and the "do not add global" guidance
  adjusted accordingly. See this document's `last_review_event` for the full record.
- **v2.0.1 (2026-06-29)** — Godot Eradication Cascade (F-5 closed). §7 flipped from "tails remain, gated by F-5" to "fully eradicated": `project.godot`, `icon.svg` / `icon.svg.import`, the 11 `assets/**/*.import` + 204 `.cs.uid` sidecars deleted (build stayed green — inertness proven); the Godot-specific `.gitignore` block + `.godot/**` / `.gdignore` SCOPE_EXCLUSIONS exclusions removed. §1 repo-map `project.godot` line retired (the file is gone). PATCH per §8 (corrections within sections).
- **v2.0.0 (2026-06-11)** — Full rewrite to post-Godot operational truth per `tools/briefs/STANDING_LAW_CASCADE_BRIEF.md` §7-W3 (Standing-Law Cascade).
  v1.0's Godot-era engine/game project table, phantom `tools/build-all.sh|.ps1` wrappers, and `DualFrontier.Presentation` projects (none of which exist on disk) purged.
  Replaced with the verified sln/disk project census (§2), verified build invocations (§3), governance-script side-effect law (§4), branch/push policy with census (§5), environment notes (§6), and Godot end-state (§7).
  All enforcement claims name on-disk artifacts.
- **v1.0 (2026-05-12, historical)** — Initial engine/game-boundary PR checklist, authored in the Godot two-track era; superseded in full by v2.0.0.