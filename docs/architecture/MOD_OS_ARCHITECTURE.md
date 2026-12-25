---
register_id: DOC-A-MOD_OS_ARCHITECTURE
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.12.0
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-Q3
title: Mod OS Architecture (authored rework; merges MOD_PIPELINE + ISOLATION — one unload chain, one fault timing, one capability grammar)
supersedes:
- DOC-A-MOD_OS
- DOC-A-MOD_PIPELINE
- DOC-A-ISOLATION
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24 -- MINOR 1.11.0 -> 1.12.0. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: 'Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION (checklist item [1]). Merged successor of DOC-A-MOD_OS + DOC-A-MOD_PIPELINE + DOC-A-ISOLATION per EVT-2026-07-15-CORPUS_REWORK_R2_PLATFORM: one unload chain, one fault timing, one capability grammar, 15-member ValidationErrorKind; commit/reclaim split per the ENGINE_LIFECYCLE draft.'
---

# Mod OS Architecture

The mod platform of Dual Frontier — topology, manifest, capabilities, `IModApi`, contracts, versioning, the integration pipeline, the lifecycle (one apply transaction, one unload chain, one fault path), the isolation model, and the threat model, stated once and verified against code.

> **Ratified successor (LOCKED v1.0.0 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION, 2026-07-17).** Successor of `docs/architecture/historical/MOD_OS_ARCHITECTURE.md` (DOC-A-MOD_OS, now SUPERSEDED), `docs/architecture/historical/MOD_PIPELINE.md` (DOC-A-MOD_PIPELINE, now SUPERSEDED), and `docs/architecture/historical/ISOLATION.md` (DOC-A-ISOLATION, now SUPERSEDED) — the three documents are **merged** here because they described one subsystem in three voices and had drifted into mutual contradiction (unload step order, fault-unload timing, enum size, capability grammar; session report §3 C7/C8, §6.1 N-8/N-9/N-11). Produced by the corpus rework of 2026-07-15 (session report: [ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)); content verified against code at HEAD `35364c2`.

**Resolution law used throughout.** Where the three predecessors disagreed, the code is the truth. Every resolved conflict in this document names the winning behavior with a `file:line` anchor and retires the losing wording; the retirement is recorded in one line at the point of resolution, not in a chronicle.

| | |
|---|---|
| **Role** | normative (ratified successor) |
| **Successor of** | `docs/architecture/historical/MOD_OS_ARCHITECTURE.md` (DOC-A-MOD_OS) · `docs/architecture/historical/MOD_PIPELINE.md` (DOC-A-MOD_PIPELINE) · `docs/architecture/historical/ISOLATION.md` (DOC-A-ISOLATION) |
| **Scope** | Structural relationship kernel ↔ mod; manifest schema and parser behavior; capability declaration/grammar/enforcement; `IModApi` surface and semantics; type sharing across `AssemblyLoadContext` boundaries; inter-mod contracts; bridge replacement; three-axis versioning; the integration pipeline (`Apply`), the unload chain, the fault path; system isolation enforcement; the threat model; the `ValidationErrorKind` registry. |
| **Non-goals** | Gameplay content and balance (mod authors' domain); per-system performance budgets ([PERFORMANCE.md](./PERFORMANCE.md)); bus dispatch semantics ([EVENT_BUS.md](./EVENT_BUS.md)); author-facing tutorials and the Mod SDK reference-set statement ([MODDING.md](./MODDING.md)); migration/milestone state ([docs/ROADMAP.md](../ROADMAP.md)); persistence of mod data (PERSISTENCE_SNAPSHOT_CONTRACT.md, AUTHORED draft). |
| **Authority domains** | mod-lifecycle (load, apply, unload, fault, hot reload) · boundary/layering **for mods** (ALC model, compile surface, cast prevention) · error-handling **for mod faults** (fault path, `ValidationErrorKind`, warning discipline) |
| **Defers to** | [MODDING.md](./MODDING.md) → mod-author guidance and the SDK assembly set · [EVENT_BUS.md](./EVENT_BUS.md) → bus tiers, delivery and flush semantics · [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) Part 0 → К-L9 (vanilla = mods), К-L18 (quiescent state), К-L3/К-L3.1 (storage paths) · ENGINE_LIFECYCLE_AND_TRANSACTIONS.md → transition vocabulary (prepare/validate/quiesce/commit/reclaim/recover/resume) · [ANALYZER_RULES.md](./ANALYZER_RULES.md) → shipped analyzer surface · [docs/ROADMAP.md](../ROADMAP.md) → migration state, deferred milestones |

**Strategic locked decisions** (Phase 0, unchanged by this rework): (1) capability granularity is per-event-type and per-component-type; (2) bridge replacement is explicit via `replaces`; (3) hot reload only through the mod menu with the simulation paused; (4) vanilla ships as multiple mods; (5) three-tier SemVer versioning. The seven detail locks D-1…D-7 are preserved inline in the sections that own them (D-1/D-2 → §3, D-3 → §4, D-4/D-5 → §5, D-6/D-7 → §9); their Question/Options deliberation history is preserved in the historical predecessor only. The "stop, escalate, lock" rule stands: a design question this document does not answer is documented and escalated, never improvised in code.

---

## §0 Executive summary — the OS mapping

The design treats Dual Frontier as a small operating system and each mod as a process running on top of it. Every row names the engine counterpart and the on-disk artifact that realizes it; every row is shipped.

| OS concept | Dual Frontier counterpart | Realized by |
|---|---|---|
| Kernel | Native ECS core behind `DualFrontier.Core` + `DualFrontier.Contracts` | `NativeWorld` interop surface; [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) |
| Process | A mod loaded into its own `AssemblyLoadContext` | `ModLoadContext` (collectible per regular mod; `ModLoadContext.cs:29-33`) |
| Process isolation | Structural: Contracts-only compile surface, `internal sealed` implementation types, `[SystemAccess]`-driven scheduling | §1.4 boundary statement; `DependencyGraph`; `SystemExecutionContext` |
| Syscall | `IModApi` | `RestrictedModApi` (`RestrictedModApi.cs`); `Publish`/`Subscribe` capability-checked, then sent to the one `DomainEventBus` |
| IPC between processes | `IModContract` via `IModContractStore` | `ModContractStore`; three contract levels (§5.6) |
| Device driver | A mod-supplied system registered via `RegisterSystem` | `ModRegistry` + scheduler graph rebuild |
| Registering a new "syscall"/device | Mod adding new event/contract types | Shared mods + `capabilities.provided` resolution (`ContractValidator` Phase C) |
| Shared library | A library-only mod with shared types, no entry point | `SharedModLoadContext` (`SharedModLoadContext.cs:21`) |
| `dlopen` / hot reload | Pause-aware reload via the mod menu | `ModIntegrationPipeline.Pause()/Apply()/Resume()` + the §9.4 unload chain |
| Capability model | Manifest `capabilities` + load-time and runtime checks | `KernelCapabilityRegistry`, `[ModAccessible]`, `ContractValidator` Phases C+D, `CapabilityViolationException` |
| Package-manager dependency resolution | Manifest `dependencies` with SemVer constraints | `VersionConstraint`, `ContractValidator` Phases A+G, topological load order |

What is open or deferred is in [docs/ROADMAP.md](../ROADMAP.md); the closed milestones are in [ROADMAP_HISTORY_REPORT](../reports/ROADMAP_HISTORY_REPORT.md).

---

## §1 Mod topology and the ALC model

### §1.1 Three mod kinds

**Regular mod** — the default kind. Has an entry point (`IMod` implementation), runs `Initialize(api)` to register components, systems, and subscriptions, may publish and consume contracts. Lives in its own collectible `AssemblyLoadContext`. May depend on shared mods; may not depend on regular mods directly — only on contracts they publish. Manifest `kind: "regular"` (default when omitted; `ManifestParser.ReadKind`).

**Shared mod (library)** — defines types (`record`s, `interface`s, `enum`s) that other mods reference at compile time. Has **no `IMod` implementation** and registers no systems; it is a pure type vendor. The loader places its assembly in the single shared ALC so dependent mods see the same `Type` instances (§5). Manifest `kind: "shared"`, required. `ModLoader.LoadSharedMod` defensively rejects a non-shared manifest routed to it (`ModLoader.cs`); architectural compliance (no entry point, no `IMod`) is enforced by `ContractValidator` Phase F as `SharedModWithEntryPoint` (§12).

**Vanilla mod** — a regular mod authored by the engine team, shipped with the base game. Architecturally identical to a third-party regular mod: same manifest schema, same `IModApi`, same isolation rules, per К-L9 «vanilla = mods» (KERNEL_ARCHITECTURE.md Part 0). Conventions: id begins `dualfrontier.vanilla.`; shipped under `mods/DualFrontier.Mod.Vanilla.<Slice>/`. On-disk set, seven projects: `Vanilla.Combat`, `Vanilla.Core` (shared), `Vanilla.Inventory`, `Vanilla.Magic`, `Vanilla.Pawn`, `Vanilla.Scenario`, `Vanilla.World`. Beside them `mods/` holds `Mod.Example`, `Mod.Weather.Contracts` (shared) and `Mod.Weather`. What each references is §1.4.

### §1.2 Load graph invariants

- The shared ALC is created once per pipeline instance, so once for each session (name `"shared"`, `SharedModLoadContext`). Nothing leaves it while the session runs. It is collectible and goes with the session, behind the regular mods (§5.2).
- Each regular mod gets its own ALC with `IsCollectible = true` (`ModLoadContext.cs:29-33`), allowing unload.
- A regular mod's ALC may resolve types from the shared ALC, never from another regular ALC (§1.3).
- Cycles between regular mods are forbidden; cycles among shared mods are forbidden (D-5, §5.5). Both are rejected before any assembly load (`ModIntegrationPipeline.cs`).
- Shared mods load before any dependent regular mod: the pipeline runs two passes in topological order (`ModIntegrationPipeline.cs`).

### §1.3 What the mod ALC actually does — resolution semantics

Code truth (`ModLoadContext.Load`):

1. If the requested simple name is cached in the shared ALC, return that assembly — this preserves cross-mod type identity (§5).
2. Otherwise return `null`, which hands resolution to the runtime's default logic — in practice the **Default ALC**, where `DualFrontier.Contracts` (and the rest of the engine) is loaded.
3. The mod's own assembly stays inside the private context — isolated from other mods and collectible on unload. A mod has no private dependencies: an assembly that lies beside it is not looked for, and a mod that needs one is refused with its name.

**The runtime gets the bytes of a mod and never its path** (`ModAssemblyFile`), for regular and shared mods alike. The file is read once and closed; symbols of the same build that lie beside it as a `.pdb` are read with it, so that a stack trace has the lines. A file given by path would stay mapped while anything of the mod lives: a new version copied over it would end the process, and one that replaces it would not be seen. So the files of a mod may change at any time, and the version that lies there is the one that runs after the next switch or reload. A file that is not whole yet is refused. For a shared mod the next session is what brings a new version (§5.2). The price is that `Assembly.Location` of a mod is empty; the loader knows the place (`LoadedSharedMod.AssemblyPath`). `ChangedModFilesTests` plays the cases in a process of their own.

`SharedModLoadContext.Load` behaves the same way for shared mods: cached shared assemblies resolve locally; everything else — notably `DualFrontier.Contracts` — falls through to the Default ALC. A second assembly of a simple name is rejected at shared load time (`SharedModLoadContext.LoadSharedAssembly`), also when the first one belongs to a mod that was refused then: nothing leaves this context, so a shared mod that is mended after a refused load comes in with the next session.

### §1.4 The boundary statement (definitive; replaces the predecessor "refusal list")

The retired MODDING.md and ISOLATION.md texts described the mod ALC as **refusing** to resolve `DualFrontier.Core`, `DualFrontier.Systems`, `DualFrontier.Components`, `DualFrontier.Events`, and `DualFrontier.Application` ("the load attempt fails… `ModLoadContext` will not supply the assembly"). **That mechanism does not exist.** There is no name-based blocklist anywhere in `ModLoadContext` or `SharedModLoadContext`; a mod assembly that ships a reference to a kernel assembly will resolve it at runtime through the Default-ALC fall-through described in §1.3. The session report records this as the C8 incoherence; the resolution is to state the real boundary, which is layered and load-bearing without any refusal list:

1. **Compile surface (primary).** Mods compile against `DualFrontier.Contracts` and nothing else of the engine. One of the ten projects under `mods/` departs from this: `DualFrontier.Mod.Vanilla.Scenario` also references `DualFrontier.Components`, `DualFrontier.Systems` and `DualFrontier.AI`, the game code it composes (ledger F-100). A mod additionally references the shared mods it depends on. The test fixtures reference `Contracts` too, plus another fixture or `Mod.Weather.Contracts` for the shared-mod pattern, and the hot-reload fixture references the `ManifestRewriter` tool. The reference set — not the ALC — is what keeps `DualFrontier.Core`/`Application` types unnameable from the compilation unit of a mod that references `Contracts` alone. The authoritative author-facing statement of the SDK reference set lives in [MODDING.md](./MODDING.md).
2. **Implementation visibility (second layer).** The concrete API type is `internal sealed` with internal construction (`RestrictedModApi.cs`), so even a mod that somehow obtained `DualFrontier.Application.dll` cannot compile a cast against it (D-3, §4.5).
3. **Declaration-driven scheduling (third layer).** `[SystemAccess]` declarations feed `DependencyGraph` edge-building; component access flows through `NativeWorld` span/batch APIs or per-mod Path β stores (§10.1).
4. **Honesty (threat model).** A *determined* mod running in-process can still reach kernel types via reflection over loaded assemblies. That is accepted and documented in §11 — the boundary is structural, not security-grade.

The ALC's real contributions are exactly two: **collectibility** (a regular mod can be physically unloaded) and **type identity** (shared types resolve to one `Type` instance across mods). Isolation claims beyond those two properties in the predecessor documents are retired.

### §1.5 One mod per id

An id names one mod, whatever its kind. A dependency, a capability and the identity of a component name a mod by its id alone, so two mods under one id would be one to them. Two loads of ONE mod stand beside each other only while a change of the mods runs: the new version beside the one it replaces (§8.3). The number of the load tells them apart. `Apply` looks at the id before it loads an assembly and refuses the newcomer, and with it the batch (`ModIntegrationPipeline.ReadBatch`, `FindHolderOfId`; pinned by `OneModPerIdTests`):

| Who holds the id | A regular mod comes | A shared mod comes |
|---|---|---|
| Another mod of the same batch, of either kind; also the same mod named twice | refused | refused |
| A loaded regular mod | refused; the id is free after its unload, and for a mod that comes with the change in which it leaves | the same |
| A shared mod, active or left behind by a refused batch (§8.4) | refused until the session ends | from the same directory it is the same mod, and the loaded one is reused (§9.4); from another directory it is refused until the session ends |

A reused shared mod keeps the types and the manifest of its first load, so the validator judges that version (§7). A file that changed on disk counts in the next session. As built the Launcher runs one session, so the messages for the player speak of a restart of the game.

---

## §2 Manifest v3

The manifest schema is **strict v3**: every `mod.manifest.json` must declare `"manifestVersion": "3"`, and `ManifestParser.Parse` rejects a missing field or any other value at parse time. There is no backward-compatible extension path and no grace period — the К8.3+К8.4 cutover removed v1/v2 manifest acceptance together with the v2 `IModApi` (§4.4). The vanilla mod skeletons under `mods/DualFrontier.Mod.Vanilla.*/mod.manifest.json` are the on-disk reference instances.

### §2.1 Schema

```json
{
  "manifestVersion": "3",
  "id": "dualfrontier.vanilla.combat",
  "name": "Vanilla Combat",
  "version": "1.0.0",
  "author": "Dual Frontier Team",
  "description": { "en": "Weapons, armour and wounds.", "de": "Waffen, Panzer und Wunden." },
  "kind": "regular",
  "apiVersion": "^2.0.0",
  "entryAssembly": "DualFrontier.Mod.Vanilla.Combat.dll",
  "entryType": "DualFrontier.Mod.Vanilla.Combat.CombatMod",
  "hotReload": true,

  "dependencies": [
    { "id": "dualfrontier.vanilla.core", "version": "^0.1.0" },
    { "id": "dualfrontier.vanilla.inventory", "version": "^0.1.0", "optional": false }
  ],

  "replaces": [
    "DualFrontier.Systems.Combat.CombatSystem"
  ],

  "capabilities": {
    "required": [
      "kernel.publish:DualFrontier.Events.Combat.DamageEvent",
      "kernel.subscribe:DualFrontier.Events.Combat.ShootGranted",
      "kernel.read:DualFrontier.Components.Combat.WeaponComponent",
      "kernel.write:DualFrontier.Components.Shared.HealthComponent"
    ],
    "provided": [
      "mod.dualfrontier.vanilla.combat.publish:DualFrontier.Mod.Vanilla.Combat.WeaponDef"
    ]
  }
}
```

The block illustrates the fields; it is not a shipped manifest. The kernel provides no capability tokens (§3.4), so a `kernel.*` entry in `required` loads only if a listed dependency provides it (§3.5).

### §2.2 Field reference

Field names below are the parsed truth (`ModManifest`, `src/DualFrontier.Contracts/Modding/ModManifest.cs`; reader behavior per `ManifestParser.cs`). Property lookup is **case-insensitive**; JSON comments and trailing commas are tolerated; of a repeated field the first counts (`ManifestJson`, which the build tool `DualFrontier.Mod.ManifestRewriter` compiles too).

| Field | Type | Required | Default | Notes |
|---|---|---|---|---|
| `manifestVersion` | string | yes | — | Must be exactly `"3"`; anything else is rejected at parse time with the `ValidationErrorKind.IncompatibleContractsVersion` semantic in the message (`ManifestParser.Parse`). |
| `id` | string | yes | — | Reverse-domain, globally unique (§1.5): small letters, digits and dots, with at least one dot and no empty part. The parser refuses any other id, and the ids in `dependencies` go by the same rule (`ModIdRule`). |
| `name` | string | yes | — | Human-readable. |
| `version` | string (SemVer) | yes | — | Mod self-version, strict `MAJOR.MINOR.PATCH` (axis 2, §7.2). The parser refuses any other text. |
| `author` | string | no | `""` | Free-form. |
| `description` | string, or object with a string for each language | no | none | What the mod does, for a player; `ModManifest.Description` (`ModDescription`). One text is for every language. In an object each member is a language, two or three small letters and any number of parts such as `-BR` or `-Hans`, and its text; of a language written twice the first counts. An empty object, a blank text and `null` mean none; in an object a blank text is passed over, so the reader of that language gets another one. Any other kind of value, a member whose value is no string and a member whose name is no language make the manifest unreadable. `ModDescription.In` gives the text of a language, else the one text, else the English one, else that of the first language in ordinal order. The length is not limited. |
| `kind` | enum | no | `"regular"` | `regular` or `shared`; unknown values rejected (`ManifestParser.ReadKind`). |
| `apiVersion` | string (SemVer, optional `^`) | no | — | Compatibility constraint against `ContractsVersion.Current`. When absent, `ModManifest.EffectiveApiVersion` reads `requiresContractsVersion` as a caret constraint, and Phase A applies that. |
| `requiresContractsVersion` | string (SemVer) | no | `"2.0.0"` | v1-era field retained solely as the `apiVersion` fallback (`ManifestParser.Parse`): a version with or without a caret. The parser refuses any other text, also beside an `apiVersion`. New manifests should declare `apiVersion`. |
| `entryAssembly` | string | conditional | `"{id}.dll"` | Required for `kind=regular` (default derived from id at load — `ModLoader.cs`); **must be empty for `kind=shared`** — enforced by `ContractValidator` Phase F, not the parser. |
| `entryType` | string | conditional | scan-for-`IMod` | For `kind=regular`: when omitted the loader reflection-scans; multiple `IMod` implementations without an explicit `entryType` are rejected (`ModLoader.cs`). **Must be empty for `kind=shared`** (Phase F). |
| `hotReload` | bool | no | `false` | When `false`, the menu refuses to toggle a currently-active instance of the mod (§9.7; `EditableModInfo.CanToggle`). |
| `dependencies` | array | no | `[]` | Entries are **all strings** (id only) or **all objects** `{id, version, optional}` — mixing forms in one array is rejected (`ManifestParser.ReadDependencies`). `version` is a `VersionConstraint` (§7.4); `optional` (default `false`) downgrades a missing dependency from `MissingDependency` error to a non-blocking warning (`ModIntegrationPipeline.cs`). |
| `replaces` | array of string (FQN) | no | `[]` | Fully-qualified system type names this mod replaces (§6). Meaningful for `kind=regular` only; Phase F rejects shared mods that populate it. |
| `capabilities.required` / `.provided` | array of string | no | `[]` | Every token must match the §3.2 grammar; the offending token is named in the parse error (`ManifestParser.ReadCapabilities`, `ManifestCapabilities.cs:83-94,175-190`). |

### §2.3 Validation — parse time vs batch time

**Parse time** (`ManifestParser.Parse`; any failure throws `InvalidOperationException` naming the manifest path): the strict-v3 gate; `id`/`name`/`version` present and non-empty; `id` and every dependency id a legal mod id (§2.2); `version` parses as a version; `apiVersion`, `requiresContractsVersion` and object-form dependency `version`s parse as `VersionConstraint` (`^`-caret or exact; tilde rejected with a directive to use caret — `VersionConstraint.Parse`); `kind` is `regular` or `shared`; a `description` has one of its forms (§2.2); dependency array unmixed; every capability token matches the §3.2 grammar. Discovery turns every such failure into a problem with its reason (`ModDiscoveryProblem`), so the mod menu meets no manifest that cannot be read.

**Batch time** (`ContractValidator.Validate` — `ContractValidator.cs`; produces typed `ValidationError`s per §12): Phase A kernel API version compatibility, Phase B write-write conflicts, Phase E contract-type placement per D-4, Phase C capability resolution against kernel + listed dependencies, Phase D `[ModCapabilities]` cross-check, Phase G inter-mod dependency versions, Phase H `replaces` validation including the cross-batch conflict check, Phase F shared-mod compliance including the empty-entry-point rule. Additionally the pipeline itself performs shared- and regular-mod cycle detection and dependency-presence checks before any assembly loads (§8.2 steps [0.5]/[0.6]). Everything among this that manifests alone show (phases A, G, the conflict part of H, the manifest part of F, the certain part of C for regular mods, cycles, presence) is one set of rules, `ManifestRules`. The mod menu asks it before it offers a change, and the pipeline before it unloads or loads anything.

---

## §3 Capability model

Capabilities are **named, declared, statically checked permissions**. Every operation a mod performs against the kernel or another mod must be backed by an entry in `capabilities.required`; capabilities the mod adds to the system (new event types, contracts, fields) appear in `capabilities.provided`.

### §3.1 Granularity ✓ LOCKED (D-1 companion)

Granularity is **per-event-type and per-component-type**. A capability never applies to a category, namespace, or wildcard: `kernel.publish:DualFrontier.Events.Combat.DamageEvent` is permitted; `kernel.publish:DualFrontier.Events.Combat.*`, `kernel.publish:combat`, and `kernel.publish:*` are forbidden (and fail the §3.2 grammar). The cost is verbose manifests for content-rich mods; the benefit is that a `git diff` of a manifest reveals exactly which new kernel surface the mod began touching.

### §3.2 The grammar — one authority

There is exactly **one** capability grammar, and it is the compiled pattern in `ManifestCapabilities` (`src/DualFrontier.Contracts/Modding/ManifestCapabilities.cs:24-26`), applied to every token in both manifest lists at parse time:

```
^(kernel|mod\.[a-z0-9.]+)\.((?:fast|normal|background)\.(?:publish|subscribe)
  |publish|subscribe|read|write
  |field\.(read|write|acquire|conductivity|storage|dispatch)
  |pipeline\.register)
:[A-Za-z][A-Za-z0-9_.]+$
```

(line-wrapped here for readability; the source is a single-line regex). Decomposed:

- **provider** — `kernel` (provided by the kernel surface, §3.4) or `mod.<modId>` (provided by another loaded mod, typically a shared mod).
- **verb** — one of: `publish`, `subscribe` (Normal-tier aliases); tier-prefixed `fast.publish`, `fast.subscribe`, `normal.publish`, `normal.subscribe`, `background.publish`, `background.subscribe`; `read`, `write` (entity-keyed components); `field.read`, `field.write`, `field.acquire`, `field.conductivity`, `field.storage`, `field.dispatch` (spatial fields); `pipeline.register` (reserved for the compute surface, §4.3).
- **subject** — the C# FQN of the event or component type, or the namespaced field/pipeline id for `field.*`/`pipeline.*`.

**Resolved (was the §3.2-vs-§2.3 self-contradiction, session N-11):** `layer.intent` and `layer.combat_feedback` are **not capability verbs and cannot appear in a manifest** — the grammar above has no `layer` alternative, so `ManifestCapabilities.Parse` rejects any such token and the manifest fails to parse. What does exist: `KernelCapabilityRegistry` **emits** `<owner>.layer.intent:{FQN}` / `<owner>.layer.combat_feedback:{FQN}` tokens for `[Layer(LayerType.Intent|CombatFeedback)]`-annotated classes when an owner registers the annotating assembly (`KernelCapabilityRegistry.ScanAssembly`, per К-L17, KERNEL_ARCHITECTURE.md Part 0). The prefix is owner-namespaced post-BD-10 (§3.4) — `kernel.layer.*` only if the engine itself registers, which it does not this wave. Mods can observe the emitted strings through `GetKernelCapabilities()`. They are registry-emitted descriptors of the display-composition surface, not declarable permissions. The predecessor's listing of `layer.*` among manifest verbs is retired.

Tier semantics (declaration side only; dispatch semantics are owned by [EVENT_BUS.md](./EVENT_BUS.md)): `fast.*` marks Fast-tier (bounded-execution contract, `FastTierContractViolation` §12), `background.*` marks Background-tier (coalesce declaration required, `BackgroundCoalesceMissing` §12), and un-prefixed `publish`/`subscribe` remain valid Normal-tier aliases. A manifest tier not matching the event type's `[EventTier]` is `BusTierMismatch` (§12).

Field verb semantics (storage contract owned by [FIELDS.md](./FIELDS.md)): `field.read`/`field.write` — point access; `field.acquire` — dense span lease; `field.conductivity`/`field.storage` — per-cell diffusion/capacitance maps; `field.dispatch` — issue a compute dispatch through a registered pipeline (no separate `pipeline.dispatch` verb exists — the field-side verb covers it).

### §3.3 Reserved namespaces

`kernel.*` is reserved for the kernel's own provided set (§3.4); a mod cannot list `kernel.*` tokens in `capabilities.provided`. `mod.<modId>.*` is reserved for the mod with that exact id; mods cannot provide capabilities under another mod's namespace (Phase C resolves provider namespaces against actual mod ids).

### §3.4 The capability registration ledger (owner-namespaced; kernel set empty)

Capabilities are recorded in `KernelCapabilityRegistry`. Through W1 this was a kernel-assembly reflection scan — `BuildFromKernelAssemblies()` over `DualFrontier.Contracts`/`Components`/`Events`, republishing every gameplay type as `kernel.*`. **That scan was retired at W2/BD-10.** The registry is now an **owner-namespaced registration ledger** (relocated to `src/DualFrontier.Core/Modding/KernelCapabilityRegistry.cs`): `RegisterOwner(ownerNamespace, assembly)` scans one assembly and emits `<owner>.<verb>:{FQN}` tokens, where `<owner>` is `kernel` (engine) or `mod.<modId>`. It is instantiated **empty** at pipeline construction (`ModIntegrationPipeline.cs`, `new()` — no scan).

Emission rules, per registered assembly (`KernelCapabilityRegistry.ScanAssembly`) — unchanged from the predecessor except that the provider prefix is now the owner, not a hardcoded `kernel`:

- Public, concrete `IEvent` implementer → tier-prefixed `<owner>.<tier>.publish/subscribe:{FQN}` per its `[EventTier]` (Normal when unattributed), plus the legacy un-prefixed `<owner>.publish/subscribe:{FQN}` aliases for Normal-tier types.
- Public, concrete `IComponent` implementer annotated `[ModAccessible(Read/Write)]` → `<owner>.read:{FQN}` / `<owner>.write:{FQN}`.
- `[Layer]`-annotated class → the К-L17 layer tokens (observable, not declarable — §3.2).
- Generic and nested types (FQN containing `` ` `` or `+`) are silently skipped.

**The kernel-provided FQN set is empty this wave.** The genre taxonomy left the engine contract at W2/BD-3 (CONTRACTS.md §2), so the engine owns no gameplay types — nothing is registered under `kernel`. Gameplay types still living engine-side are **ownerless** and ride the empty-capability grace path (§3.6, sacrificial scaffolding) until a later wave moves them into the vanilla mods, where they become `mod.<id>`-owned. **Per-mod registration is LIVE as of W3.** `ModIntegrationPipeline.Apply` calls `RegisterOwner("mod." + <id>, …)` for every shared mod at pass [1] and for every regular mod's own assemblies at pass [2] (assemblies its ALC merely delegated to the shared ALC are skipped — they belong to the shared mod that vended them). The first real producer is the W3 Weather pair: `mod.dualfrontier.weather.contracts` owns `WeatherChangedEvent`, and the sibling regular mod declares cross-owner `publish`/`subscribe` against that owner.

**The ledger keeps loads apart.** It holds one row for each owner and load, so that two loads of one mod can stand in it side by side; a call without a load means load 0 where it registers and every load where it removes. `Hide(ownerNamespace, load)` takes a load that is about to leave out of every answer but its own: `Capabilities`, `Provides`, `OwnerOf` and `Owns(ownerNamespace, fqn)` pass over it, `Owns(ownerNamespace, load, fqn)` still finds its types, and `Show` takes the hiding back. `OwnerLedgerLoadsTests` pins this. The pipeline registers a regular mod under the number of its load, and a shared one as load 0, which nothing hides or removes. Before it loads what comes it hides the rows of every mod that leaves with the change, and a refusal shows them again (§8.3; `LeavingModsTests`).

**Removal is symmetric for REGULAR mods only.** `KernelCapabilityRegistry.RemoveOwner(ownerNamespace, load)` takes out exactly the row of that load of the owner — tracked per owner, never re-derived by prefix, because owner ids nest (`mod.a` is a string prefix of `mod.ab`, and `mod.df.weather.` is a prefix of a token owned by `df.weather.contracts`). It is unload step 2.5 (§9.4), which the discard of a refused batch also runs (§8.3). Shared registrations are NEVER removed: the shared ALC is non-collectible (§5.1), so a shared mod's types stay loaded and resolvable for the session, and revoking their ownership would make the ledger describe a world that does not exist. `OwnerLedgerLifecycleTests` and `WeatherWaveGateTests` pin both halves.

**Self-access (`Owns`).** `RegisterOwner` records each emitted FQN under its owner; `Owns(ownerNamespace, fqn)` answers whether that owner registered it. A registered owner is **auto-granted its own types** — the capability gate consults `Owns` before requiring a declared token (§3.6), so a mod never declares capabilities for the types it registered itself. Declared capabilities gate **cross-owner** access only.

No `field.*` token is kernel-emitted: field capabilities are mod-namespace tokens (`mod.<modId>.field.*:<id>`) enforced at the field API boundary (§4.3). The predecessor's v1.6 sketch of kernel-provided "infrastructure field verbs" (`kernel.field.acquire` etc.) never matched the implementation and is retired.

Mods read the resulting set through `IModApi.GetKernelCapabilities()` (`RestrictedModApi.cs`).

> **✓ LOCKED (D-1).** `read`/`write` capabilities apply only to a **curated, opt-in subset** of public components: a component is reachable from a mod only when annotated `[ModAccessible(Read = …, Write = …)]`. The component author actively decides what mods can touch; everything else is invisible to the capability resolver and produces `MissingCapability` if requested. Path orthogonality (K-L3.1): the attribute targets `Class | Struct` (`ModAccessibleAttribute.cs:15`) and applies uniformly across Path α (`unmanaged struct`, `NativeWorld` storage) and Path β (managed `class` via `[ManagedStorage]`); capability strings are path-blind — the provider prefix differs by ownership (kernel vs mod), never by storage path.

### §3.5 Static check at load time

For every `capabilities.required` token of a mod, an identical string must exist in the kernel-provided set **or** in the `capabilities.provided` set of a mod listed in this mod's `dependencies` (Phase C, `ContractValidator.cs`). A required capability cannot be satisfied by a mod *not* listed in `dependencies` — implicit dependency through shared capability is forbidden. Failure: `MissingCapability`, naming each unsatisfied token. The pipeline passes the kernel registry into validation explicitly (`ModIntegrationPipeline.cs`) — omitting it once silently skipped Phases C/D, which is why the parameter is now required on the production path. Since the kernel set is empty (§3.4), a `kernel.*` required token resolves only through a dependency's `provided` set; the on-disk vanilla skeletons declare no capabilities and reach the engine via the grace path (§3.6), not Phase C.

**Third arm — owner-namespaced tokens (W3).** A `mod.<owner>.{verb}:{FQN}` token is satisfied when BOTH hold: the token's owner, resolved FROM THE LEDGER (`OwnerOf(FQN)`, compared for EQUALITY against `"mod." + dependency id`), is a mod listed in this mod's `dependencies` AND present in the batch or already active — regular or SHARED; and `Provides(token)` confirms the ledger actually holds it. Ownership is never inferred by parsing the token string: owner ids contain dots, so no prefix test can separate `df.weather` from `df.weather.contracts`. This arm exists because a shared mod never appears in the regular-mod list Phase C's second arm searches, so before W3 a mod requiring an event vended by its OWN shared contracts mod was rejected outright. It deliberately does NOT ask the provider to re-declare in `capabilities.provided`: for owner-scanned types the assembly scan IS the truth, and a `provided` list would be a second, driftable copy. Declaring the DEPENDENCY stays mandatory — that is what §3.4's rejection of implicit satisfaction protects. `PhaseCSharedProviderTests` pins all four cases (satisfied, dependency undeclared, ledger-absent, nested owner id).

### §3.6 Hybrid enforcement — load-time plus runtime

**Load-time (primary gate, before the mod's systems reach the scheduler):** Phase C token satisfiability (§3.5); Phase D `[ModCapabilities]` attribute cross-check (§3.7); Phase B/E/F/G/H structural checks (§2.3).

**Runtime (second-layer defence inside `RestrictedModApi.EnforceCapability`, `RestrictedModApi.cs`):** `Publish<T>` and `Subscribe<T>` are gated at call/subscribe time. The gate first consults **self-access** — `Owns($"mod.{modId}", load, FQN)` with the load of the API (§3.4): a mod publishing or subscribing a type it registered itself is auto-granted and returns immediately, declaring nothing. Otherwise it checks the per-mod required set for the token `kernel.<verb>:<FQN>` — an O(1) hash-set lookup, negligible on the hot path — and throws `CapabilityViolationException` on a miss. (Self-access is the W2/BD-10 mechanism for mod-authored events; it is inert in production this wave, since no mod registers types yet — §3.4.)

The runtime layer covers what the load-time gate cannot reach: reflection-constructed event types, deliberately dishonest `[ModCapabilities]` attributes, and the **empty-capability leniency**: when a manifest declares no capabilities at all (`ManifestCapabilities.IsEmpty` — both lists empty or absent, `ManifestCapabilities.cs:55-57`), `EnforceCapability` short-circuits with a console warning instead of throwing (`RestrictedModApi.cs`). This keeps capability-less skeleton mods (the on-disk vanilla skeletons ship empty lists) loadable and publishing; a manifest that declares at least one capability is fully enforced on every call.

Runtime field-capability enforcement is separate and unconditional (§4.3).

### §3.7 `[SystemAccess]` and `[ModCapabilities]` cross-checks

A mod's `capabilities.required` must be a superset of every registered system's declared surface. Two mechanisms:

- `[SystemAccess]` declares component reads/writes per system; `ModRegistry.RegisterSystem` requires the attribute's presence (with `[TickRate]`) at registration time, and the declarations drive scheduler edge-building (§10.1).
- `[ModCapabilities("publish:DamageEvent", …)]` on each mod system carries the per-system bus tokens; Phase D verifies every attribute token appears in the manifest's `capabilities.required` (`ContractValidator.cs`). Drift between manifest and code is a load-time error, never silent.

> **✓ LOCKED (D-2).** Hybrid enforcement: the per-system `[ModCapabilities(…)]` attribute is cross-checked against the manifest at load time (cheap, no Roslyn dependency); a separate static-analysis pass verifying the attribute is honest against actual `Publish`/`Subscribe` call sites runs in CI before mod publication.
>
> **FENCED (target / planned — not current truth):** the CI-side Roslyn honesty scan (D-2 completion, historically "M3.4") does not exist on disk; no load-time static analysis of call sites exists either. Runtime `CapabilityViolationException` already catches dishonest attributes, so the scan is developer-experience tooling, not a safety boundary. Tracked in [docs/ROADMAP.md](../ROADMAP.md) §Analyzer track.

---

## §4 IModApi

`IModApi` is a single, strict surface — version 3. A manifest's `manifestVersion: "3"` declares compatibility with exactly this surface. The interface below is quoted from `src/DualFrontier.Contracts/Modding/IModApi.cs` (the source of truth); signatures verbatim, comments condensed.

```csharp
public interface IModApi
{
    // ── Component registration — Path α / Path β (K-L3 / K-L3.1) ──────────
    // Path α: NativeWorld-backed struct storage; unmanaged so the type
    // crosses the P/Invoke boundary without GCHandle pinning.
    void RegisterComponent<T>() where T : unmanaged, IComponent;
    // Path β: per-mod managed-class storage; T must carry [ManagedStorage],
    // absence raises the MissingManagedStorageAttribute semantic (§12).
    void RegisterManagedComponent<T>() where T : class, IComponent;

    // ── System registration ────────────────────────────────────────────────
    void RegisterSystem<T>() where T : class;

    // ── Bus operations (capability-gated; §4.2) ────────────────────────────
    void Publish<T>(T evt) where T : IEvent;
    void Subscribe<T>(Action<T> handler) where T : IEvent;

    // ── Inter-mod contracts (§5.6) ─────────────────────────────────────────
    void PublishContract<T>(T contract) where T : IModContract;
    bool TryGetContract<T>(out T? contract) where T : class, IModContract;

    // ── Introspection and logging ──────────────────────────────────────────
    IReadOnlySet<string> GetKernelCapabilities();
    ModManifest GetOwnManifest();
    void Log(ModLogLevel level, string message);

    // ── Sub-APIs (§4.3) — nullable; mods check for null and degrade ───────
    IModFieldApi? Fields { get; }
    IModComputePipelineApi? ComputePipelines { get; }
}
```

### §4.1 Registration semantics

**One load, one unit.** `ModRegistry` keeps what a mod registered in a `ModSubScheduler`, one for each load of the mod: its component claims, systems, queued world seeders and API. Two loads of one mod can have a unit side by side. A unit that is hidden (`ModRegistry.Hide`) is kept whole and passed over: it blocks no claim, gives `GetAllSystems` no system and is not found by its id. A unit that is closed (`ModRegistry.Close`) keeps only its systems, until `TearDown` disposes them. `ModRegistryUnitsTests` pins this. The pipeline opens a unit when it initializes the mod, hides that of a mod that leaves before it loads what comes, and builds the graph from the units of the mods that will be active (§8.3).

`RegisterComponent<T>` claims the type in the unit; a type that another mod claims is an `InvalidOperationException` naming both owners, and a type the mod claims already stays as it is. `RegisterManagedComponent<T>` first verifies `[ManagedStorage]` on `T` (violation throws with the `MissingManagedStorageAttribute` semantic), is idempotent per type, creates the `ManagedStore<T>` of this load, and claims the type (`RestrictedModApi.cs`). A system finds the stores of its own load, because its context carries the unit (`SystemMetadata.Stores`). Path β data is runtime-only (K-L3.1 lock) — not persisted; reclaimed with the mod (§9.4 step 3). `RegisterSystem<T>` requires `[SystemAccess]` and `[TickRate]` on the type; registration order is preserved, and `ModRegistry.SystemsOf` gives the graph the core systems first, then those of the units in the order of the active mods (`ModRegistry.cs`).

**W1 (SDK unlock).** `RegisterSystem<T>` now accepts an `ISimulationSystem` implementation alongside a `SystemBase` (the widened `ModRegistry.RegisterSystem`): a contract system is constructed parameterlessly and wrapped in the internal `SystemAdapter<T>`, which registers as a `SystemBase` so the scheduler is unchanged. Construction is unified through `ModRegistry.RegisterSystem<T>(Func<ISystemServices,T>)` (+ a parameterless convenience) — core and mod systems share ONE construction mechanism, retiring the hand-instantiation bifurcation (BD-2). A mod enters through `IModApi.RegisterSystem<T>()` or the factory overload `RegisterSystem<T>(Func<ISystemServices,T>)`, which the vanilla scenario mod uses for every system it registers. `SystemBase` authoring is a bridge that retires at W5.

**When a call is accepted.** The API goes through three stages (`RestrictedModApi`; pinned by `ModApiStageTests`):

| Stage | Component, system and world-seeder registrations | `Subscribe`, `Publish`, `PublishContract` |
|---|---|---|
| While `IMod.Initialize` runs | accepted | accepted |
| From its return, or its throw, until the mod is released | refused | accepted |
| After the release, the first act of an unload and of the discard of a refused batch (§9.4) | refused | refused |

A late registration would wait for the next `Apply`, which belongs to other mods and would be refused for its fault. After the release each kind of registration is taken out before the last code of the mod runs, so whatever `IMod.Unload` or `OnDispose` added through the API would stay. Only handlers and queued events, which can reach the bus past the API, are dropped once more behind it. The members that only read, and `Log`, work at every stage; `Fields` is not covered, and is null for a mod of the pipeline (§4.3).

A refused call throws `InvalidOperationException`, which names the mod and the member. What follows depends on the caller: in a system's `Update` or a contained event handler it is a fault of the mod (§9.5), in a system's `Initialize` or a world seeder it refuses the batch (§8.3), and in `IMod.Unload` or `OnDispose` the unload goes on and the throw becomes a warning (§9.4).

### §4.2 `Publish<T>` / `Subscribe<T>` semantics

- The event goes to the one managed `DomainEventBus`, keyed by the event type `T` (`RestrictedModApi.Publish`/`Subscribe`). There is no bus marker and no router, so a call that passes the gate always reaches the bus.
- Both calls run the §3.6 capability gate first. The token is OWNER-NAMESPACED — `{OwnerOf(FQN) ?? "kernel"}.{verb}:{FQN}` — so a cross-owner event is declared as `mod.<provider>.publish:<FQN>`, and only an unregistered type still falls back to `kernel.*`. A miss throws `CapabilityViolationException`, except under the empty-capability leniency. Since W3 the first on-disk mod to DECLARE capabilities (`mods/DualFrontier.Mod.Weather`) has therefore left that leniency and is strictly gated; `WeatherCapabilityGateTests` proves an undeclared cross-owner publish is rejected through the real pipeline.
- A handler belongs to the load of the mod whose API subscribed it, whatever ran at that moment. A system of that load gives it its own `SystemExecutionContext`; where none of its systems runs, as inside `IMod.Initialize` or while a system of another mod or of another load calls in, it gets the context the pipeline made for the mod (`ParallelSystemScheduler.ContextOfMod`). Around each invocation the wrapper puts that context in place of the publisher's and restores the publisher's afterwards (`RestrictedModApi.Subscribe`; pinned by `HandlerOwnerTests`).
- A `[Deferred]` event that is published where no context is current, as inside `IMod.Initialize`, is queued under the context the pipeline made for the mod, so that the bus knows whose it is. `OnDispose` and `IMod.Unload` run in a context of their load (§9.4), so what they queue has an owner too and leaves with it. Any other event is delivered as it is: its handlers run inside the call, and one that has no context of its own sees none (`RestrictedModApi.Publish`; pinned by `ModRegistryUnitsTests`).
- Subscriptions are tracked per API instance in `_subscriptions` so `UnsubscribeAll` can release every wrapper on unload (`RestrictedModApi.cs`). Multiple subscriptions to the same `T` from one mod are permitted; each handler runs.
- Delivery semantics (deferred vs immediate dispatch, tier behavior) are owned by [EVENT_BUS.md](./EVENT_BUS.md).

### §4.3 Sub-APIs: `Fields` and `ComputePipelines` — nullability truths

Sub-API contracts, quoted from `src/DualFrontier.Contracts/Modding/` (signatures verbatim):

```csharp
public interface IModFieldApi
{
    IFieldHandle RegisterField<T>(string id, int width, int height) where T : unmanaged;
    IFieldHandle GetField<T>(string id) where T : unmanaged;
    bool IsRegistered(string id);
}

public interface IModComputePipelineApi   // placeholder — no implementation exists
{
    string Name { get; }
}

public interface IFieldHandle
{
    string Id { get; }
    int Width { get; }
    int Height { get; }
    Type ElementType { get; }
}
```

(`IModFieldApi.cs:23-49`, `IModComputePipelineApi.cs`, `IFieldHandle.cs:20-26`.) Returns are the type-erased `IFieldHandle` because the concrete `FieldHandle<T>` lives in `DualFrontier.Core.Interop` (a reverse Contracts→Interop reference would invert the dependency direction); mods downcast at the call site. The concrete handle surface and field failure modes are owned by [FIELDS.md](./FIELDS.md); field operation failures raise `FieldOperationFailedException` (`DualFrontier.Core.Interop`).

**Capability gating at the field boundary** (runtime-only; no `[FieldAccess]`-style load-time attribute exists): `RegisterField` demands the id start with `<modId>.` and the manifest token `mod.<modId>.field.write:<id>`; `GetField` demands `mod.<owner>.field.read:<id>`, where the owner is the mod that registered the field (`FieldRegistry.TryGetOwner`) and is never read out of the id; violations raise `CapabilityViolationException` (`RestrictedFieldApi`). Per-cell traffic through an acquired handle is not re-checked — gating is at acquisition, mirroring how bus traffic is gated at publish/subscribe rather than per event.

**Nullability (code truth):**

- `Fields` is non-null only when a `FieldRegistry` is supplied to `RestrictedModApi` at construction (`RestrictedModApi.cs`). The production pipeline constructs the API **without one** (`ModIntegrationPipeline.InitializeMod`), so mods loaded through the pipeline observe `Fields == null` and must degrade gracefully. The field stack (`FieldRegistry` — `src/DualFrontier.Core.Interop/FieldRegistry.cs`, `RestrictedFieldApi`, `FieldHandle<T>`) is real and test-exercised.
- `ComputePipelines` is unconditionally `null` — hardwired (`RestrictedModApi.cs`); `IModComputePipelineApi` has no implementing type.

> **FENCED (target / planned — not current truth):** wiring a production `FieldRegistry` into the pipeline, and the mod-facing compute surface (SPIR-V registration/dispatch behind `pipeline.register` / `field.dispatch`), are Planned — see [docs/ROADMAP.md](../ROADMAP.md) §V substrate. Until then a correct mod checks both properties for null (the [MODDING.md](./MODDING.md) startup pattern).

### §4.4 Strict v3 — no backward compatibility

The v2 `IModApi` was deleted entirely at the К8.3+К8.4 cutover (2026-05-14); there is no grace period. Mods that registered class-shape components without `RegisterManagedComponent` fail to compile post-cutover — `RegisterComponent<T>` carries `where T : unmanaged, IComponent` — and `ManifestParser` rejects any `manifestVersion` other than `"3"` (§2). The nullable sub-APIs are forward-compatibility *within* v3, not backward-compatibility with prior versions.

### §4.5 Cast prevention ✓ LOCKED (D-3)

A mod is forbidden from casting `IModApi` to a concrete type. Enforcement is **structural only**: `RestrictedModApi` is `internal sealed` with internal construction (`RestrictedModApi.cs`), and its assembly (`DualFrontier.Application`) is outside the mod compile surface (§1.4) — the cast cannot compile against the kernel's actual type. No Roslyn analyzer and no runtime cast check exist for this rule; if a real bypass attempt is observed in the wild, a defensive analyzer is the sanctioned v1.x response. (The interface's own doc-comment claim that "the ModLoader detects the attempt and unloads the mod" — `IModApi.cs` — describes no shipped mechanism and is superseded by this statement.)

---

## §5 Type sharing and the three contract levels

### §5.1 The problem

Without a shared `AssemblyLoadContext`, two mods that both reference a third assembly load it twice and obtain two distinct `Type` instances: `typeof(FireballCastEvent)` in mod A and mod B are different runtime types, and a subscription registered in one cannot match an event published from the other. Every interesting cross-mod scenario breaks at this boundary.

### §5.2 The shared ALC

One `AssemblyLoadContext` named `"shared"` for each session, owned by the pipeline and reused across every `Apply` (`SharedModLoadContext`; `ModIntegrationPipeline.cs`). No shared mod leaves it while the session runs. It is collectible, because a process can run one session after another, and the runtime keeps a context that is not collectible for ever. `ModIntegrationPipeline.ReleaseShared` gives it back at the end of the session, once `UnloadAll` has taken out the regular mods, whose types are built on its own: the pipeline and the loader forget the shared mods, the table of assemblies is emptied, and the context is unloaded. A throw there is a warning. No mod can be loaded afterwards (`CrossAlcTypeIdentityTests.TheSharedContext_LivesAsLongAsTheSession_AndIsGoneAfterIt`, `ScenesInARowTests`). `LoadSharedAssembly` indexes each shared assembly by simple name and rejects duplicates; resolution consults the cache and otherwise defers to the runtime (§1.3).

### §5.3 Loader rules

**Shared mods** (`ModLoader.LoadSharedMod`, `ModLoader.cs`): manifest validated (§2.3) with `kind=shared` asserted; assembly loaded into the shared ALC; exported types enumerated (an unloadable exported type fails the load); the mod's `capabilities.provided` join the resolver's world at validation time. Architectural compliance — no `IMod` implementation, exported or not, empty `entryAssembly`/`entryType`/`replaces` — surfaces as Phase F `SharedModWithEntryPoint` errors.

**Regular mods that depend on shared mods** (`ModLoader.LoadRegularMod`, `ModLoader.cs`): listed shared dependencies are loaded first (topological pass 1, §8.2); a new collectible `ModLoadContext` is created wired to the shared ALC; the entry assembly loads; the `IMod` type resolves via `entryType` or reflection scan; types that do not load fail the load of the mod, and the error names them with the reason; only when an optional dependency of the mod is absent is the mod loaded without them, with a warning that names both, and then the loader, the validator and the ledger pass them over alike (`LoadableTypes`); `Initialize` is **not** called by the loader — the pipeline runs it after validation (§8.2 step [4]).

### §5.4 Restrictions on shared mods

- A shared mod exports only types (`record`/`class`/`interface`/`enum`/`struct`); public methods only as members of those types.
- A shared mod that exports no type is valid. It does nothing, and Phase F has no rule against it (`SharedModComplianceTests.SharedMod_WithoutExportedTypes_IsValid`).
- A shared mod references only `DualFrontier.Contracts` and other shared mods — same compile surface as regular mods (§1.4).
- No static constructors touching mutable state (initialization order across shared mods is not guaranteed); no environment/file/network access at type-load time. Detection is best-effort; violations belong to the threat model (§11).
- Naming convention `<base>.protocol` / `<base>.types` (e.g. `dualfrontier.vanilla.core`, `dualfrontier.magic.protocol`) — convention only; no loader check exists at HEAD.

### §5.5 Cycle rules ✓ LOCKED (D-5)

Cycles in the shared-mod dependency graph are forbidden; the loader rejects them with `CyclicDependency` **before any assembly load** (`ModIntegrationPipeline.TopoSortSharedMods`, `ModIntegrationPipeline.cs`). Cycles between regular mods are rejected the same way (`TopoSortRegularMods`). The active mods count too: an optional dependency that arrives after its dependent must not need it. Kahn's algorithm produces the load order; cycle members are excluded from the sorted set and surfaced one error per affected mod (`TopoSortByPredicate`).

### §5.6 Three contract levels

Mods communicate with the kernel and each other through three distinct levels. Mixing levels (e.g. using a data contract for service dispatch) is a design error caught at review.

| Level | Shape | Where the type lives | Where the implementation lives | Consumer reach |
|---|---|---|---|---|
| **1 — Data** | pure `record : IModContract`, no behavior | shared mod | publishing regular mod | `TryGetContract<T>` returns the instance |
| **2 — Service** | interface `: IModContract` + implementation class | interface in shared mod | implementation in regular mod | `TryGetContract<T>` returns the implementation |
| **3 — Protocol** | `IEvent` type with publish/subscribe | shared mod | publishers/subscribers in regular mods | bus dispatch via `Publish`/`Subscribe` |

Level 1 examples: weapon/recipe/biome definitions published at registration time. Level 2: pluggable single-provider behaviors (`ICookingService`) — consumers fetch with `TryGetContract` and degrade gracefully on `false`. Level 3: cross-mod gameplay protocols (a magic mod publishes spell events; defensive mods subscribe). The store surface is `IModContractStore`: `Publish<T>`, `TryGet<T>`, and `RevokeAll` for a mod or for one load of it — revocation runs in the unload chain (§9.4 step 2), after which `TryGetContract` returns `false` for the departed provider's contracts. An entry belongs to one load. `Hide(modId, load)` keeps the entries of a load, and they neither answer nor stand in the way of another publisher until `Show`; so at most one entry of a contract type answers a mod that is not hidden (`ContractStoreLoadsTests`). The pipeline hides the entries of a mod that leaves until the change is committed or refused (§8.3), so a new mod neither gets the object of one that is going nor is refused for it. `TryGetContract` knows which load asks. One that is hidden still runs, and may run on after a refusal: it gets what was there before the change, first of the hidden entries and else of a mod that stays, and nothing that a new mod has published. Its last code, which runs behind the step that revokes its contracts, is answered in the same way. `BeginHiding`, called once for each change before the first `Hide`, marks what was there; a contract that a mod publishes again in place of its own still counts as there before. A mod that stays and is not hidden does get the contract of a new one before the commit (F-118).

### §5.7 Contract types must live in shared mods ✓ LOCKED (D-4)

A type used at any contract level **must** live in a shared mod — a `WeaponDef` defined in a regular mod's assembly is unreachable from another regular mod (different ALC, different `Type`). The loader actively scans every regular-mod assembly for exported `IModContract`/`IEvent` implementers and rejects the mod with `ContractTypeInRegularMod`, naming the offending type (Phase E, `ContractValidator.cs`). The one reflection pass per load is negligible against the architectural signal: contracts in regular mods break interoperability *silently*, and silent breakage is what this architecture exists to prevent.

**The live reference (W3).** `mods/DualFrontier.Mod.Weather.Contracts` + `mods/DualFrontier.Mod.Weather` is the first pair to exercise this end to end, and it shows that the two-project shape is FORCED by this lock, not chosen for taste: the vendor is `kind: "shared"` with empty `entryAssembly`/`entryType`/`replaces` (Phase F) and holds `WeatherKind` + `WeatherChangedEvent`; the mechanic is `kind: "regular"`, lists the vendor in `dependencies`, and declares `mod.dualfrontier.weather.contracts.{publish,subscribe}:…WeatherChangedEvent` in `capabilities.required`. Two shape details bite authors: a shared mod's ASSEMBLY NAME must equal its mod id (Phase F forbids `entryAssembly`, so `ModLoader` falls back to `<id>.dll`), and the regular mod must reference the vendor with `<Private>false</Private>` + `CopyLocalLockFileAssemblies=false` so a private copy never produces a second `Type` identity — the very failure §5.1 describes.

---

## §6 Bridge replacement ✓ LOCKED

Kernel bridge systems exist as `[BridgeImplementation(Phase = N)]` stubs that keep the dependency graph valid for downstream phases referencing the system identity. When a mod ships the real implementation, the bridge steps aside — explicitly.

### §6.1 Mechanism: explicit `replaces`

A mod listing a fully-qualified type name in `replaces` declares that **its** registered system supersedes the named kernel system. At apply time (`ModIntegrationPipeline.cs`):

1. Every `replaces` entry of the batch and of the mods that stay active is collected into the `replacedFqns` set, for every graph the pipeline builds, on apply and on unload (`ModIntegrationPipeline.BuildGraph`; Phase H has already vetted each entry — see below).
2. During graph construction, every **core-origin** system whose FQN is in the set is **skipped**: the bridge stays compiled but is never registered. Phase B does not count its writes, so the replacement, or any other mod, may write what the bridge writes.
3. The mod's replacement system, registered through `RegisterSystem` during `Initialize`, enters the graph as a mod-origin system like any other.

### §6.2 Conflict resolution and protection

Phase H (`ContractValidator.cs`) rejects, per §12: two mods replacing the same FQN, both in the batch or one of them already active (`BridgeReplacementConflict` — the user must disable one; there is no automatic priority, because silent precedence is a debugging nightmare); a `replaces` entry naming a system not annotated `[BridgeImplementation(Replaceable = true)]` (`ProtectedSystemReplacement` — the kernel's escape hatch for systems that must remain authoritative); an FQN found in no assembly of the engine, of an active mod or of the batch (`UnknownSystemReplacement`).

### §6.3 Rationale and reversal

Implicit replacement was rejected in Phase 0: a user investigating "why is combat acting strangely" must be able to discover, from manifests alone, which mod is responsible; explicit `replaces` extends the write-write-conflict philosophy ("conflicts are surfaced, never resolved silently") to system identity. Unloading a replacing mod reverts the skip: the graph that is built without the mod registers the kernel bridge again (the skip-set is computed for each graph from the mods that will be active). A bridge that cannot come back, because it throws or because a mod that stays writes what it writes, does not hold up the unload: step 4 reports a warning, the systems of the unloaded mod leave the graph in force, and the bridge stays out until a later graph can be built with it (§9.4). Every later `Apply` builds the whole graph again, so a conflict that remains refuses it.

---

## §7 Versioning — three SemVer axes ✓ LOCKED

| Axis | Field | Question it answers | Constraint kinds |
|---|---|---|---|
| 1 — Kernel API | `apiVersion` (fallback `requiresContractsVersion`) | "does this mod fit this engine build?" | Exact or Caret |
| 2 — Mod self | `version` | identity, reload lineage, save records | Exact value (not a constraint) |
| 3 — Inter-mod | `dependencies[i].version` | "does my dependency fit?" | Exact or Caret |

**Axis 1.** The version of `DualFrontier.Contracts`, existing as `ContractsVersion.Current` — currently `2.3.0` (`ContractsVersion.cs`). Bumped manually: Major for breaking changes to `IModApi`/manifest schema/attribute set/public Contracts signatures; Minor for additive changes; Patch for fixes that do not touch the public surface. Phase A checks `ModManifest.EffectiveApiVersion` with `IsSatisfiedBy`: `ApiVersion` when it is present, else `requiresContractsVersion` read as a caret constraint. The error kind says which field was at fault (`IncompatibleVersion` or `IncompatibleContractsVersion`).

**Axis 2.** Used for hot-reload lineage (downgrade warns, equal re-applies, higher proceeds), user-visible identity in the menu, and save records `(modId, modVersion)` (§9.8).

**Axis 3.** Verified by Phase G for every dependency edge, whether the dependent or the provider is a regular or a shared mod (`ContractValidator.cs`); presence (as opposed to version fit) is checked earlier by the pipeline with optional-dependency downgrade to warning. The provider may be in the batch or already active, and the constraint of an active mod is checked against a provider that arrives with the batch.

**Constraint syntax — caret subset.** `"1.2.3"` exact; `"^1.2.3"` caret — `>= 1.2.3 < 2.0.0` (major pinned); `"~1.2.3"` tilde **rejected** with a `FormatException` directing the author to caret. A version is three numbers without a sign, a prefix or a blank inside, wherever a manifest writes one (`ContractsVersion.Parse`). Ranges and OR-syntax are not supported; a mod needing a non-caret constraint escalates per the stop rule. `VersionConstraint` carries `{Kind: Exact|Caret, floor}` with `IsSatisfiedBy` evaluating per kind.

**Resolution algorithm.** Build the dependency graph → topologically sort (cycle ⇒ `CyclicDependency`) → in topological order verify axis 1, then each axis-3 constraint; failures accumulate and the affected mods cascade-fail. There is no version-resolution backtracking: the loader takes manifests at face value — an unsatisfied constraint is a user-resolvable error, not a solver problem. In the shipped pipeline the whole batch fails together on any error (§8.3), so "cascade" is currently subsumed by batch atomicity.

---

## §8 The integration pipeline and the Apply transaction

### §8.1 Components

| Component | Role | Canonical source |
|---|---|---|
| `ModIntegrationPipeline` | Orchestrator: classify → load → validate → initialize → rebuild → commit → release what left; unload chains; fault-set drain | `src/DualFrontier.Application/Modding/ModIntegrationPipeline.cs` |
| `ModLoader` | Manifest read, ALC creation, `IMod` resolution, unload of instance + context. It numbers every load of a regular mod (`LoadedMod.Load`), notes the paths and hashes of the files it read (`ModFileStamp`), and holds a new version beside the loaded one until the commit (`besideTheLoaded`, `Promote`) | `ModLoader.cs` |
| `ContractValidator` | Phases A–H batch validation (§2.3) → `ValidationReport` | `ContractValidator.cs` |
| `ModRegistry`, `ModSubScheduler` | What the mods registered, one unit for each load (§4.1); core-first enumeration; closing and teardown of a unit incl. Path β store reclamation | `ModRegistry.cs`, `ModSubScheduler.cs` |
| `RestrictedModApi` | The `IModApi` v3 implementation handed to `IMod.Initialize` (§4) | `RestrictedModApi.cs` |
| `IModContractStore` / `ModContractStore` | Inter-mod contracts, revocable per mod and per load | `IModContractStore.cs`, `ModContractStore.cs` |
| `ModFaultHandler` | Thread-safe record of the faults, one for each load of a mod, drained by `Apply` (§9.5) | `ModFaultHandler.cs` |
| `ModMenuController` | Menu editing session: what is chosen, what stands against a switch, a commit in steps, and which mods have a newer version on the disk (§9.2) | `ModMenuController.cs`, `DiskVersions.cs` |
| `StartChoiceController`, `StartChoice` | The same menu where no scene runs, and the mods that a start brings in for those the player has switched on (§9.2) | `StartChoiceController.cs`, `StartChoice.cs`, `StartCalculation.cs`, `NothingLoaded.cs` |
| `KernelCapabilityRegistry` | Kernel-provided capability set (§3.4) | `KernelCapabilityRegistry.cs` |

Construction and ownership (K6.1): `EngineComposer` constructs the `ModFaultHandler` before the scheduler so the scheduler ctor takes it as an immutable `IModFaultSink`, and installs it into the loader (`EngineComposer.cs`); the pipeline receives all collaborators by injection (`ModIntegrationPipeline.cs`) and owns the shared ALC of the session.

### §8.2 `Apply` — the stages as coded

`public PipelineResult Apply(IReadOnlyList<string> modPaths)` (`ModIntegrationPipeline.Apply`). The composer calls it for the root mod set at boot. A commit of the mod menu runs the same stages a step at a time and also names the mods that leave (`BeginApply(modPaths, leaving)`, §9.2); in `Apply(modPaths)` nothing leaves but the mods at fault. The pipeline must be paused — a running pipeline throws `InvalidOperationException("Pause the scheduler before applying mods")` (§9.3).

| Stage | What happens | Anchor |
|---|---|---|
| [0] Classify | Pre-injected mods taken as regular; on-disk manifests parsed and split by `ModKind`; manifest-read failures become errors (recorded under `MissingDependency` — see note below), and so does an id that another mod holds which does not leave (§1.5) | `ReadBatch` |
| [0.5] Shared cycle check | D-5 topological sort of shared manifests; cycle members error out before any assembly load | `ReadBatch` |
| [0.6] Regular sort + presence | Regular-mod topological sort over the batch and the active mods that stay (`CyclicDependency` for cycles, against the mods of the batch); dependency-presence check against the same mods, regular and shared (required missing ⇒ `MissingDependency` error; optional missing ⇒ warning). A mod that is already active cannot be applied again: error. Any error so far refuses the batch: nothing was unloaded or loaded | `ReadBatch`, `CheckDependencyPresence` |
| [-1] Fault drain | Every active mod at fault goes through steps 1 to 6 of the §9.4 chain, dependents first, which also ends its fault; its memory is waited for at stage [12]. Faults of mods that are not active end; warnings fold into the result | `DrainModAtFault` |
| [-0.5] Hide | The graph in force is noted for a refusal. Every mod that leaves is hidden from what comes: in the contract store, in the claims of the registry and in the ledger (§8.3). It is kept whole | `HideThoseThatLeave` |
| [1] Pass 1 — shared | Shared mods load into the shared ALC in topological order | `LoadBatch` |
| [2] Pass 2 — regular | Regular mods load, each `ModLoadContext` wired to the shared ALC, another version of a mod beside the loaded one | `LoadBatch` |
| [3] Validate | `ContractValidator.Validate` over the batch, with the active mods that stay as providers and as possible conflicts; on any error (or any earlier load error) the batch is refused | `RunApplyStages` |
| [4] Initialize | Per mod: open the unit of the load, construct `RestrictedModApi` over it (no field registry, §4.3), call `IMod.Initialize(api)`, end the registration stage of the API (§4.1), allocate the component ids; any throw ⇒ the batch is refused | `InitializeMod` |
| [5-7] Local graph build | A **local** `DependencyGraph` receives the core systems and those of the units of the mods that will be active, skipping core systems that one of these mods replaces (§6.1); `Build()` proves the graph; a throw ⇒ the batch is refused | `BuildGraph` |
| [8] Rebuild | `ParallelSystemScheduler.Rebuild` builds the contexts, initializes the systems that are new, and only then installs phases, metadata and contexts, as one object; a throw ⇒ nothing is installed and the batch is refused | `ParallelSystemScheduler.Rebuild` |
| [9] Seed | The world seeders the batch queued run once, outside the graph, each in a context of its load; a throw ⇒ the graph from before is put back and the batch is refused | `RunWorldSeeder` |
| [10] Commit | `_activeMods` is replaced by one assignment: the mods that stay, then the batch. `_activeShared` is extended, and the loader takes each new version for the loaded one. Nothing after this can refuse the change | `Commit` |
| [11] Release | What the commit has replaced or taken out is released by load, a dependent first, by the steps of §9.4; a failure is a warning | `ReleaseNextThatLeft` |
| [12] Wait for memory | Step 7 of §9.4 for each released mod, then for each mod that stage [-1] unloaded. It runs behind a refusal as well. A mod that an active mod which did not come with this change still names among its dependencies, directly or through one that has left and is still held, is not waited for, whatever the outcome, because that one holds its objects by right (§9.4, step 7) | `RunReleaseStages` |

A fault of a mod never leaves `Apply` as an exception: it is a result with `Success = false`. Behind the commit a throw is a warning, and what still has to leave is released all the same. `Apply` throws only for a null argument, a running pipeline, or another change of the mods that has not ended.

Error-kind note (code truth): stage [0]/[1]/[2] load failures and throws at stages [4], [8] and [9] are reported under `ValidationErrorKind.MissingDependency` with a descriptive message — the enum has no dedicated "load failed"/"init threw" kinds; the message, not the kind, carries the diagnosis. A throw at stage [8] names the mod whose system threw.

### §8.3 Graph-rebuild atomicity — the commit guarantee

`DependencyGraph` construction and `Build()` run on a **local variable**, and the scheduler installs a graph only after
every system in it has initialized: phases, metadata and per-system contexts are one object, exchanged by one assignment. A
partially built graph never exists from the scheduler's point of view. This is the engine's model prepare/commit
transaction — the vocabulary mapping (prepare/validate/quiesce/commit) is per ENGINE_LIFECYCLE_AND_TRANSACTIONS.md, which
uses this exact flow as its conformant example.

**The guarantee.** After a refused `Apply`, whatever the stage, every mod that was active before still runs, in the same
graph, and nothing the batch registered is left. `Apply` keeps one record of what it has added, and one method takes it
out (`DiscardBatch`), in this order:

1. the graph from before is put back;
2. the component ids the batch created are withdrawn, unless stage [8] has begun. From the first `Initialize` of its systems
   on, the code of the batch has the world and can have written it, and without the ids no retry could find what it wrote.
   An id that an earlier load of the same mod left behind is kept in any case: it is how a reload finds its data (§9.4);
3. mod by mod, in reverse load order, its API closes (§4.1), then unload steps 1 to 3.6 and 6 (§9.4): subscriptions, contracts, capability owner,
   API entry, managed stores, systems, component ownership and queued seeders, native state, `OnDispose` of the systems,
   `IMod.Unload` and the load context. A step that fails is a warning of the result. Step 7 is not waited for. The faults of its load end, and the quarantine and the Degraded reason
   of the mod with them, unless another load of it is at fault too (§9.4);
4. every mod that was hidden is shown again: its contracts, claims and capability rows answer as before.

**Mods that leave with the change.** A change that brings a mod in and takes others out, or exchanges a mod for another
version, is one `Apply`. Both versions are alive between the load of the new one and the release of the old one. The old one keeps its instance, its state, its
systems and its handlers until the commit, and a refusal at any stage leaves it running with them. Until then it is only hidden, by the rule: before what
comes is loaded, every load that leaves neither answers a question nor stands in the way of a newcomer, and it is kept whole. So a new mod
may publish the contract or claim the managed component of one that goes, and gets no object of it. An unmanaged component is
no part of this: the world keeps its type under the mod that registered it first, also when that one has left, because its data
stays. So another mod that claims one, which can only be a type that both mods see, of a shared mod or of a game assembly, is refused (`ComponentRegistrationFailed`, §12). Everything a mod registered
belongs to its load, so the release of the old version takes nothing of the new one. The native side knows a mod by its id and is not told of
an exchange. A mod at fault is not kept: it leaves first, whatever comes of the change. `ReplaceTransactionTests`, `LeavingModsTests` and `FaultsOfALoadTests` hold this.

**What a refused batch does leave.** Its shared mods (§8.4). The world data its systems wrote in their `Initialize` and its seeders
wrote, with the component ids of that data: the world is not rolled back ([docs/LEDGER.md](../LEDGER.md) F-58), and `PipelineResult.WorldMayHaveChanged` says that it can have been written. Events it had already published synchronously; handlers of the version that runs on hear them (F-118). Events it had queued are dropped with it. A core system that came back in the refused graph keeps the handlers it subscribed (F-119). The unload of
faulted mods at stage [-1] is a transition of its own and stands; a batch that its manifests refuse does not get that far. `ApplyTransactionTests` holds the guarantee at each stage.

### §8.4 `PipelineResult` — partial-success semantics

```csharp
public sealed record PipelineResult(
    bool Success,                                // true only when every mod of the batch is active
    IReadOnlyList<ValidationError> Errors,       // empty on success
    IReadOnlyList<string> LoadedModIds,          // the regular mods this apply made active
    IReadOnlyList<string> FailedModIds)          // every mod of a refused batch, by id or path
{
    public IReadOnlyList<ValidationWarning> Warnings { get; init; }  // both paths
    public IReadOnlyList<string> UnloadedAtFault { get; init; }      // what stage [-1] unloaded; empty when the manifests refused the batch
    public IReadOnlyList<string> ReleasedModIds { get; init; }       // what left behind the commit, in that order; empty on a refusal
    public bool WorldMayHaveChanged { get; init; }                   // a refusal at stage [8] or later
    internal IReadOnlyDictionary<string, string> IdsByPath { get; init; }  // the id found in each folder of the batch that was read
}
```

(`PipelineResult`.) The nuances that matter:

- **The regular-mod batch is all-or-nothing.** Errors accumulate across stages; if any error fires, the entire batch is refused and `Success = false` — no mod is silently skipped. `FailedModIds` names every mod of the batch, at fault or not: by its id, also a shared mod that stays resident, or by its path when it could not be read or loaded. `Errors` says *which* mod caused it.
- **Shared mods are the partial-success exception.** Once loaded into the shared ALC they persist for the session even when the batch fails (nothing in the discard of a batch unloads them — only `_activeShared` bookkeeping is withheld until commit). A retry of the same batch therefore reuses the resident shared mod (`ModLoader.TryGetLoadedShared`) and does not load it again (§9.4). A shared mod that does not load is no exception: the result is a failure.
- **Warnings ride both outcomes** — optional-dependency advisories, fault-drain unload warnings, and validator warnings are merged and attached to success and failure results alike (every return).

### §8.5 `UnloadAll`

`public IReadOnlyList<ValidationWarning> UnloadAll()` (`ModIntegrationPipeline.UnloadAll`) delegates to `UnloadMod` per active mod, a dependent before what it depends on, otherwise the last loaded first (snapshot-by-id through a non-inlined helper for GC-cleanliness) and, when no mod was active, still rebuilds the kernel-only graph with fresh metadata. Shared mods stay until `ReleaseShared` gives their context back (§5.2). The production caller of both is the shutdown transaction: `EngineSession.Close` calls `Pause`, `UnloadAll` and `ReleaseShared` in this order after the fence passes, and then `NameThoseStillInMemory`, which says whose memory has not come back. The menu path does not use it: a commit that only takes out unloads mod by mod, and any other is one `Apply` (§9.2).

---

## §9 Lifecycle

### §9.1 The commit/reclaim split — one law instead of a contradiction

The predecessor stated both "transitions between states are atomic; failure mid-transition rolls back" (old §9) and "there is no atomic-unload guarantee; `Unload` is conceptually irreversible" (old §9.5.1) — the session's C7 finding. Both sentences were correct **about different stages**, and this document adopts the split explicitly, per ENGINE_LIFECYCLE_AND_TRANSACTIONS.md §1:

- **Atomic applies to the desired-state commit.** Apply commits when the batch joins the active set, after a proven graph is installed and its seeders have run; until then the graph from before can be put back (§8.3); a change that exchanges a mod or takes one out beside one that comes commits both at once; unload commits by removing the mod from the active set and swapping in the rebuilt graph. Before the commit point, failure takes the candidate out and the old state stands (§8.3). After it, the new desired state is published — never a mixture.
- **Best-effort applies to reclamation of the old state.** The unload chain's cleanup steps (unsubscribe, revoke, remove, native teardown, ALC unload, GC pump) are sequential, best-effort, and monotonic: a step's failure logs a warning and the chain continues; nothing un-commits (§9.4). Reclamation can end in "leaked — restart advised" while the desired state honestly reads "disabled".

**States as coded — say it plainly:** there is no mod-state enum. Current state is carried by booleans and set membership: the pipeline's `_activeMods`/`_activeShared` lists and `_isRunning` flag, the loader's `_loaded` map, the menu's per-row flags `IsCurrentlyActive`/`IsPendingActive`/`CanToggle` (`EditableModInfo`), the fault handler's queued set, and the scheduler's quarantine set (`ModQuarantine`). A quarantined mod also shows in the session's health: `EngineHealthKind.Degraded` with one `DegradedReason` per mod (`EngineHealth.cs`; §9.5). Separate desired-state and reclamation-state variables are the draft's proposal, not current truth.

> **FENCED (target / planned — not current truth):** ENGINE_LIFECYCLE_AND_TRANSACTIONS.md §3 proposes named state machines (`DesiredState` incl. `LogicallyDisabled(faulted)`; `ReclamationState` incl. `Reclaiming/Reclaimed/ReclaimFailed(leaked)`) and a recover stage with a bounded pump retry. The state machines and the retry do not exist in code; the contract is ratified law (EVT-2026-07-17-DRAFTS_RATIFICATION) — adopting the machines here is its deferred §9.1 amendment (ledger F-101), not this document's current truth.

### §9.2 Hot reload through the menu ✓ LOCKED

Hot reload is supported **only** via the mod menu with the simulation paused. The player reaches it with F10: `ModMenuScreen` in the Launcher turns keys and clicks into the calls below and shows their answers. Flow (`ModMenuController`, `ModMenuController.cs`):

1. `BeginEditing` takes the hold of the engine on the loop and returns. The session opens in the `Update` that finds the simulation standing still: the running tick has ended and none begins (`LoopHold`). Then the mods folder is read. If the disk cannot be read, the hold is released, no session opens, and `OpenFailure` says why. A mod id that more than one directory declares has no row, and neither has a manifest that cannot be read; `DiscoveryProblems` names them. The start refuses a folder with a repeated id.
2. `Toggle` puts a mod into the choice or takes it out; `EditableModInfo.Switch` holds the obstacles and the mods that have to change with it. It judges the whole choice as it would be, so a change that the manifests forbid is not offered. An optional dependency counts as needed when it is the one that gives a capability the mod requires. A mod that came in only because another one needs it leaves with it, unless the player switched it on or another chosen mod needs it. A mod that runs and stays asks for nothing, unless the player takes out a provider that is well. Whenever a mod is loaded, because it is put in, comes along or is reloaded, the running mods that name it among their dependencies, optional or not, directly or through others, are loaded anew with it, all or none: each can hold what a version before gave it. One that may not be reloaded is an obstacle that names it. So taking a mod out and putting it back is no change, unless one that it names comes in anew meanwhile. `Reload` marks a running mod for a reload, and with it the mods that have to be loaded anew too. Asked again it takes the mark away, together with the marks that came only with it: one that the player made stays, and so does one that another marked mod takes along.
3. `BeginCommit` starts the commit, and `Update` does one step of it in each frame, on the main thread; `Commit` does all at once. First the manifests on the disk are judged again; what they refuse is refused before anything leaves. A commit that brings a mod in is one transaction (§8.3): the mods at fault leave, what comes is started beside what runs, the commit exchanges them, and only then those taken out and the old versions of those marked for a reload are released, each before what it depends on. A commit that only takes out unloads them in the same order; nothing can refuse it, so a mod can leave also when a core system it replaced cannot come back. A commit that brings something in besides is refused whole in that case: its error names the core system and not the mod, and the mod has to be taken out by a commit of its own first (F-119). Nothing else can change the mod set meanwhile. A refusal leaves the session open, the simulation held and the mods as they were, but those at fault; `CommitResult.NewlyInactiveModIds` names these, and `CommitResult.WorldMayHaveChanged` says whether the new mods had already started. The mods folder is read again then, and the choice of the player stays: a mod that runs well loses at most its mark, when its new version cannot come in, and only a mod that does not run and cannot come in leaves the choice. A mod that was to be reloaded and has no folder any more refuses the commit; it is not taken out. A running mod that the player has taken out is not brought back by such a reading, also when a new version needs it. When only the version that runs needs it, the mark of that mod stays, and the commit refuses until the player decides; a mark that the menu has made so goes when that version has again what it needs. A mod that comes back to the disk is not loaded beside a running one that names it and may not be loaded anew. A mod that faults while others are released leaves with the next commit. A window that closes in the middle gives the commit up: before its commit point the new mods leave and the old ones stay, behind it the old ones are still released. The menu names the mods that are off by a refused commit, in its footer and once more over the game when the player leaves. A step runs whole: the code of a mod in it, such as its `Initialize`, holds the frame for as long as it takes.
4. The simulation continues from the current world state against the new graph.

Reloading a mod (same id, possibly another version) is asked for with the key R on the selected mod, or with the button below its details; both call `ModMenuController.Reload` and only mark the mod, and Apply does it. When others have to be loaded anew or turned on with it, the menu names both kinds, each with a sentence of its own, and asks first. The question ends when the disk changes what its answer would do. On a mod that may not be reloaded the key and the button say why. It is an exchange in one commit: the old version runs until the new one is proven, and goes on with its state when the new one is refused. Who is loaded anew with it says step 2. What it needs besides follows the rule of a switch, where an optional dependency counts only when it gives a capability. A switch that brings a mod in and restarts others does not ask first. A mod at fault is the exception: it leaves first, and is off when the new version is refused. After a refusal the menu stays open. The row of a mod that runs on says so, and the footer names those that run on in the version from before; when new code had already started, that of a new version, of a mod that was off or of both, it says that what this code wrote into the world stays. What is chosen lasts until the game is closed, and the menu says so. Version lineage warnings per §7 axis 2.

**A newer version on the disk.** While the player chooses, the menu looks at the files of the active regular and shared mods (`DiskVersions`): one mod in a frame, and each at most once a second. It compares the hashes of the assembly and the manifest with those of the bytes the mod was loaded from (`ModFileStamp`), and reads a file only when its length or time is new and has stood still from one look to the next. So a file that was only touched and one that is still being written give no mark. Another manifest is a newer version by itself, also when the assembly of before is gone, because it can name another one. An assembly that is gone beside the manifest of before gives no mark, and neither does a mod whose manifest is gone. `EditableModInfo.NewVersionOnDisk` holds the mark and a move of it raises `ModMenuController.Revision`; the row shows it as a tag, unless the commit will do something with the mod, and the details say how to take the new version. With the menu closed, and while a commit runs, nothing is looked at. When a mark comes or goes, or a marked mod has yet another version, the menu reads the mods folder again, and at no other time but the opening and a refusal: so the mods that a new version needs, and what stands in its way, show before the commit. What it needs joins the choice when the mod is marked already, but for a running mod that the player has taken out. When it cannot be had, the mark stays and the row says what stands in the way (`EditableModInfo.LoadObstacles`). That holds for every chosen mod that the commit would load. Apply stays possible; the commit refuses and says why. Nothing the player has chosen is lost. A chosen mod that is gone from the disk has no row; `ChosenButNotOnDisk` names it, and `Toggle` takes it out. The mark changes nothing by itself: a regular mod is reloaded when the player asks for it, and a shared one waits for the next start (§1.3). It speaks of the files of the mod alone, not of game assemblies whose code the mod runs (ledger F-100).

**The choice where no scene runs.** The screen asks one interface, `IModMenu`. Without a scene `StartChoiceController` answers it: nothing is loaded (`NothingLoaded`), the manifests on the disk are judged by the same rules, and a commit changes no mod but hands over what the player has switched on. A root mod is always in and cannot be switched off. A change is measured against the choice that is kept. What the switched-on mods need comes along and is found anew each time, so it is not kept. A switched-on mod that cannot start stays switched on and its row says why: it is off after an error (`EditableModInfo.OffAfterError`) until the player switches it on again, the manifests are against it, it needs a mod that does not start, or it is gone from the disk. A switched-on mod is left out only when it cannot start beside those that start. Which of the mods that do not go together goes is a first guess: one that cannot start in any case, then one that only came along; what the guess leaves out is tried once more beside those that start. Exempt are switched-on mods that replace the same system or close a circle among themselves, and each of which could start beside those that start: all of them stay out, because only the player can say which. Taking a mod out takes those along that need it, also one that waited and could start only now. `StartChoice.Resolve` gives a start the same answer from the same code, with the mods in groups, one for each switched-on mod with what it needs. `EngineComposer.CreateSession` asks it for the choice it is given (§9.7). As built, no host offers this menu or gives a start a choice.

**The rule for the author of a mod: what `OnDispose` and `IMod.Unload` take back must be what this instance gave.** `Initialize` of the new version runs BEFORE they run in the old one, and those of a refused version run while the old one goes on. A system that clears something of the engine without a look at whether it set it, such as the tint of the scene, clears that of the version that runs. `WeatherPresentationSystem` keeps the rule.

### §9.3 No live-tick reload ✓ LOCKED

Reloading during a tick is forbidden. `Apply`, `UnloadMod`, `UnloadAll` and their forms in steps all throw `InvalidOperationException("Pause the scheduler before …")` while the run flag is up, and `"Another change of the mods must end before …"` while a change in steps has not ended (`ModIntegrationPipeline.cs`). The flag lives on the pipeline rather than the scheduler — a recorded M7.1 interpretation; its default `false` ("paused") is load-bearing for every construct-then-Apply flow.

### §9.4 THE unload chain — single, code-verified

One chain exists, and a mod goes through it on each of its four ways out: the unload of an active mod (`ModIntegrationPipeline.UnloadMod(modId)`, also in a commit that only takes out), the drain of a mod at fault, the release behind a commit, and the discard of a refused batch. The steps work on one load of the mod. Two things are different while another version of the mod runs, that is in an exchange: the native part of step 3.5 and step 3.6 are left out, because they know the id alone, and the quarantine stays as long as that version has a fault of its own. Release and discard have no step 4: the graph of the commit, or the one from before, is in force already. `UnloadMod` is idempotent (unknown id returns an empty warning list) and rejects calls while running (§9.3). Steps, in the coded order and with the coded numbering:

| Step | Action | Anchor |
|---|---|---|
| — | `RestrictedModApi.Close()`: from here on the mod can add nothing through it (§4.1); what its last code leaves on the bus itself is dropped behind step 6 | `ModIntegrationPipeline.ReleaseRegistrations` |
| 1 | `RestrictedModApi.UnsubscribeAll()`, then `DomainEventBus.DropHandlersOf(modId, load)` — every handler that was subscribed in a context of this load is removed, also one subscribed past its API | `RestrictedModApi.cs`, `DomainEventBus.cs` |
| 2 | `IModContractStore.RevokeAll(modId, load)` — inter-mod contracts revoked | `ModIntegrationPipeline.cs` |
| 2.5 | `KernelCapabilityRegistry.RemoveOwner("mod." + modId, load)` — the owner row of this load and every capability token it emitted are dropped from the ledger (§3.4). Sits with steps 2 and 3 because it revokes the same class of thing: an authority the mod held while loaded. Idempotent, so running it after a rollback already removed the owner is a no-op. Shared mods are never unloaded, so this never runs for one | `ModIntegrationPipeline.cs` step 2.5; `KernelCapabilityRegistry.RemoveOwner` |
| 3 | `ModRegistry.Close(unit)` closes the unit of the load (§4.1): its component claims and queued seeders are dropped, its systems are given to no further graph, and its API is not found by the id any more; **includes Path β reclamation**: `ClearManagedStores()` empties and drops every `ManagedStore<T>` of the load. The unit keeps its systems for step 3.5 | `ModRegistry.cs`, `ModSubScheduler.Close` |
| 3.5 | Native scheduler-state teardown: `df_scheduler_unload_mod_native_state(hash)` removes the mod's native bus subscriptions, each tier under its own mutex, after draining the Normal batch (the capability, shared-memory, wake and access-declaration steps are stubs, SCHEDULER_ARCHITECTURE §4.3), returning `ModUnloadResult` with per-tier metrics; native failure messages surface as step-3.5 warnings; then the unit is torn down (`ModRegistry.TearDown`): `OnDispose` of each system runs, once and in a context of the load, and the unit is gone. A throw in it does not keep the other systems from it, and becomes a warning that names the mod, the system and the text | `ModIntegrationPipeline.ReleaseRegistrations`; `ModUnloadInterop.cs` |
| 3.6 | V (Vulkan) resource cleanup — `VResourceCleanup.UnloadModResources(modId)`, today a managed placeholder returning vacuous success (no pipeline-managed mod resources are registered); failures would surface as step-3.6 warnings | `ModIntegrationPipeline.ReleaseRegistrations`; `VResourceCleanup.cs` |
| 4 (fused 4+5) | Graph rebuild **and** scheduler swap, coupled in one step: a local `DependencyGraph` over the post-removal registry, without the core systems that a remaining mod replaces, fresh `SystemMetadata` snapshot, `_scheduler.Rebuild(...)` — coupled so the scheduler never briefly references systems whose types are being collected in step 6. When the build or the rebuild throws (§6.3), the graph in force is installed again without the systems of this mod, and the throw becomes the warning of the step | `ModIntegrationPipeline.cs` |
| 6 | `ModLoader.Unload(mod)`: `mod.Instance.Unload()` in a context of the load and inside a try/catch that goes on (**no timeout, no abort**) and makes a warning of the text, then removal from the loader map, then `ModLoadContext.Unload()` (asynchronous, collaborative). The context comes last because a handler of its `Unloading` event can throw, and the id must be free for a retry all the same. Then `DomainEventBus.DropDeferredOf(modId, load)`: the events the load has queued are dropped, those of `OnDispose` and `IMod.Unload` included. And `DropHandlersOf` once more, for what that last code has subscribed past its closed API | `ModLoader.cs`, `ModIntegrationPipeline.UnloadCode` |
| — | `WeakReference` to the mod's ALC captured in a non-inlined frame; the mod is removed from `_activeMods` — **this is the desired-state commit** of an unload: it happens regardless of any step's outcome. A release comes behind the commit of its change (§8.2) | `ModIntegrationPipeline.cs` |
| — | The fault of the mod ends: `ParallelSystemScheduler.ReleaseQuarantine`, `ModFaultHandler.ClearFault`, then `OnModReleased`, which the composer wires to `EngineSession.ClearDegradedForMod`. It comes after the steps that run code of the mod, and it runs for an id that is not active too: a host can have reported a fault of it. While another version runs, only the faults of this load end (`ModFaultHandler.EndFaultsOf`), and the rest when none is left | `ModIntegrationPipeline.ForgetFault`, `EndFaults` |
| 7 | Reclamation verification: poll `WeakReference.IsAlive`, each poll after one `GC.Collect()`. The finalizers run in the pause before the next poll, 5 ms before the second one and 100 ms before each further one, so no poll waits for a finalizer; what they let go of is taken by the next collection. 100 polls, about 10 s (`Step7TimeoutMs`). In a commit of the menu each poll is a step of its own, and frames are drawn between them. On timeout a `ModUnloadTimeout` warning is appended — "the mod has been removed from the active set; restart the game to fully reclaim memory" — i.e. **leaked ⇒ advise restart**. When the mod still runs, the warnings of the steps and this one speak of an earlier version of it. In a change the waits come behind all its releases: until then a mod that leaves later can still hold what an earlier one gave it. The step is left out while an active mod that did not come with the same change names this one among its dependencies, required or optional, directly or through one that has left and is still held: that mod holds by right what this one gave it, or gave to the one between them, and the memory comes back when it leaves too. Nobody asks for it then, so a leak of such a mod is not reported | `ModIntegrationPipeline.WaitForMemory`, `IsHeldByRight` |

**Reloading a mod that depends on a shared vendor (W3).** A shared mod never leaves the session (§5.2), so on any later `Apply` its entry is REUSED (`ModLoader.TryGetLoadedShared`) rather than reloaded. The vendor need not be named again: the dependency-presence check and the capability check count active shared mods (§8.2). Reuse is also what keeps SHARED type identity correct: every regular mod in the batch resolves the shared types to the same `Type` instances already-loaded mods hold.

**A reloaded mod DOES resume its own component state (F-60, CLOSED).** W3 measured the opposite and this paragraph said so: a regular mod's own component types live in its collectible ALC, so a reloaded mod defined a new `Type`, took a new id, read an empty span over its own component and re-seeded — and something kept the old ALC alive, so unload spent the full step-7 timeout and reported `ModUnloadTimeout`. The reload half was closed by ID-A (component identity re-keyed off the `Type` object); the leak half was closed by F60A, which bisected it to a lazy `Type`-keyed cache on the TICK path rather than the component registry the first diagnosis had blamed. Pinned now by `WeatherWaveGateTests.Reload_AdoptsTheSurvivingSingleton_ComponentIdentitySurvivesAlcReload` and the three `Unload_…_ReleasesTheModAlc…` facts, which assert reclamation rather than a leak.

**The last code of a mod has a context.** `OnDispose` of its systems and `IMod.Unload` run in a context of their load, on all four ways out (`ReplaceTransactionTests.TheLastCodeOfALoad_RunsInAContextOfItsLoad`). So the bus knows whose event they queue and whose handler they take off. `SystemBase.Services`, `SystemBase.NativeWorld` and the world members of an `ISystemContext` that a system has kept work there too. That is no way for a mod to take its world state back: neither method is given a context, and keeping one for the world is forbidden (MODDING §3.1; ledger F-58).

**Failure semantics (per-step best-effort).** Steps 1–3.6 (including 2.5) and 4 and 6 are each wrapped by `TryUnloadStep`: on exception the loader records a non-blocking `ValidationWarning` carrying `(modId, stepNumber)` and the message, and continues to the next step. A throw of the mod's own last code, in `OnDispose` of a system or in `IMod.Unload`, is caught closer: its warning is of the kind `UnloadIncomplete` and says which code threw what, in words alone, because the exception can be of a type of the mod and would keep it in memory. The chain is structured so each step is a no-op if its predecessor failed (removing systems from a mod that registered none is harmless). Step 7 is timeout-based, not exception-based, and runs even after a step-6 failure. A native step-3.5 rejection (e.g. the К-L18 precondition, §9.6) surfaces through the same warning pipeline and the chain **continues** — the shipped behavior matches the predecessor's §9.5.1 wording, and tightening it to abort-on-quiesce-failure is the lifecycle draft's proposal, fenced above. The release behind a commit and the discard of a refused batch run the same steps through the same methods (`ReleaseRegistrations`, `UnloadCode`). There is no atomic-unload guarantee: subscriptions removed in step 1 cannot be re-attached without re-running `Subscribe`.

Contract-adjacent GC engineering (it is what makes step 7 pass): steps 1–6, the WR capture, and the active-set removal all run in `NoInlining` helpers so no stack frame or lambda display class roots the `LoadedMod`/`ModLoadContext` during the polls, which know the id and the weak reference only (the same pattern in `UnloadAll`'s id snapshot).

**Resolved (was N-9 — the three-document step-order conflict):** the coded order above — *unsubscribe first*, then contracts, then registry removal — is the truth; the retired MOD_PIPELINE listing (RemoveSystems first, `IMod.Unload` as its own step 4, ClearManagedStores as its own step 5, a trailing `ModDisabledEvent` publish) does not match the code: `IMod.Unload` lives *inside* step 6 via `ModLoader.Unload`, Path β reclamation lives *inside* step 3 via `ModRegistry.Close`, spec-steps 4 and 5 are fused into one coded step, and **no `ModDisabledEvent` type exists in the codebase** (repo-wide grep at HEAD).

### §9.5 THE fault path — single, code-verified timing

What happens when a mod faults:

1. **Detection.** Two catch sites, both routed through `SystemExecutionContext.RouteFault`, which dispatches on the `SystemOrigin` of the context: `ParallelSystemScheduler.ExecutePhase`, around each system's `Update`, and `DomainEventBus` delivery, synchronous and deferred, around a subscriber that has a context; one that a mod subscribed through its API always has (§4.2). A core-origin fault is written to standard error with its stack, in every build and once for each context, and rethrown. A mod-origin fault is reported to the installed `IModFaultSink` and contained. `ModLoader.HandleModFault(modId, ModIsolationException)` is a second, public route to the same handler; nothing in `src/` calls it.
2. **Recording.** `ModFaultHandler.ReportFault(ModFaultReport)` keeps the first report of each load of a mod with its tick, the last tick and the count (`ModFault`). A question by id gets that of the newest load at fault. So in an exchange a fault of the old version does not stop the new one, and a refused version takes no fault of the one that runs with it. A report is text and numbers: the mod, the system, what it was doing, the event of a handler, the type of the exception and the text with that of its causes, each of bounded length. The fault of an unloaded mod stays readable until the mod is active again; `EngineSession.ReadFaults` gives both kinds. The first report is also written to standard error through the engine log, and the reporter waits for that at most 100 ms, so an output that nobody reads cannot hold a tick. A fault that comes after the unload is one of a mod that has left: written once, not counted, no mark, no quarantine, no Degraded reason; it is shown only when the mod had left without a fault. When another version of the mod runs, a late fault of the one that left is only written.
3. **Quarantine.** `ParallelSystemScheduler` is the `IModFaultSink` of every context it builds, so a fault from either catch site reaches it. It passes the report to `ModFaultHandler` and commits the mod to `ModQuarantine`: every system of that mod is skipped until the mod is unloaded. The other systems of the phase run and the deferred flush still happens. On the first commit the scheduler calls `OnModQuarantined`, which the composer wires to `EngineSession.ReportDegraded`. Quarantine does not stop the mod's subscriptions until the unload; their later faults are counted. `ModLoader.HandleModFault` reaches the handler and degrades the session; it does not quarantine.
4. **Deferred unload.** At the next `ModIntegrationPipeline.Apply`, stage [-1] drains the queued set: each mod goes through the §9.4 chain, with its wait for the memory at the end of the `Apply` (§8.2), which also ends its fault, its quarantine and its Degraded reason; a mod loaded again under the same id runs. The handler never calls back into the pipeline at fault time: a fault arrives mid-tick on a worker thread, and rebuilding the graph there would race with the other workers. A commit of the menu unloads the mods at fault, with or without a mod that comes in, and `CommitResult.UnloadedAtFault` and `PipelineResult.UnloadedAtFault` name them. The mods that need one of them stay, and the menu names them. A batch that its manifests refuse leaves the mods at fault in as well. Every commit that its manifests do not refuse also ends the faults of mods that are not active. After boot only a commit of the menu applies.

**What the user sees.** While the menu is closed, a small mark over the game names the mod that has stopped and the key F10; it goes when the menu has shown the list with the fault. The menu shows the tick, the system, what it was doing, the text of the exception and the count. Standard error has the first fault as one line. The menu reads `EngineSession.ReadFaults`; `HealthChanged` has no consumer in `src/`, and `Health` only the development probe (`EngineProbe`).

**Paths the containment does not cover.** An exception from `IMod.Initialize`, from a system's `Initialize` during the scheduler rebuild, or from a world seeder is caught by `Apply`, which refuses the batch (§8.3). A subscription made past the API of a mod where no system runs has no context, so its handler's exception is rethrown: in a synchronous delivery it surfaces in the publisher and is attributed to the publisher's origin; in a deferred delivery it leaves `FlushDeferred`. An exception that nothing contains on the simulation thread ends the process.

**Resolved (was N-8 — the three-way timing conflict):** the report is queued and the quarantine committed at fault time; the unload chain runs at the next `Apply`. There is no `IMod.Unload` timeout or abort (the call is a try/catch with no time bound that makes a warning of a throw, `ModLoader.Unload`), no `logs/mods/<mod-id>.log` writer, and no `ModDisabledEvent`.

> **FENCED (target / planned — not current truth):** a fault log of its own for each mod, and "disabled due to error" persistence across restarts (ENGINE_LIFECYCLE_AND_TRANSACTIONS.md §2.3).

### §9.6 К-L18 quiescence

Per К-L18 (KERNEL_ARCHITECTURE.md Part 0): mod load/unload operations require *simulation paused + pipeline slots quiescent* (all fences completed; no compute dispatches in flight). Where that stands in code:

- **Managed helper layer (helpers-only per S-LOCK-12):** `SimulationStateController` provides `PauseAsync()` → `WaitForQuiescenceAsync(timeout)` → operation → `ResumeAsync()`; quiescence timeout is typed as `PipelineQuiescenceTimeoutException` (`SimulationStateController.cs`). `EngineSession.Dispose` uses its `IsPipelineQuiescent` check in the shutdown fence; nothing in production calls `PauseAsync` or `WaitForQuiescenceAsync`, and the menu path does it in two steps: it waits until the tick in progress has ended (`LoopHold`, §9.2), and then clears the pipeline's `_isRunning` flag (§9.3). It does not ask about the pipeline slots.
- **Native precondition:** the step-3.5 primitive checks sim-paused + pipeline quiescence natively (К10.2 stub + К10.3 v2 Item 41, `df_pipeline_is_quiescent`) and returns failure with diagnostics instead of partial teardown; the managed wrapper converts that to step-3.5 warnings (`ModUnloadInterop.UnloadModNativeState`, `ModUnloadInterop.cs:112-116`; §9.4 failure semantics).
- **Vacuity note:** while the native bus carries no production subscribers (dispatch default managed — see [EVENT_BUS.md](./EVENT_BUS.md) current/target wiring), the native teardown is vacuously successful; it becomes load-bearing at the native-bus authority switch (per EXECUTION_AUTHORITY_MATRIX.md §3).

### §9.7 Hot-reload-disabled mods ✓ LOCKED (D-7)

A mod with `"hotReload": false` cannot be reloaded or disabled mid-session: `Toggle` refuses it, and `EditableModInfo.Switch`, from which `CanToggle` follows, says why (`ModMenuController.cs`); the user restarts instead. One that left at fault comes back only after a restart. The Launcher starts a scene with the root mods alone, so a mod of the player has to be switched on again then, and the menu says so. The menu never takes out a root mod, whatever its manifest says, nor a loaded shared mod. A mod at fault leaves with the next commit all the same (§9.5), a root mod too.

**What a start loads.** `EngineComposer.CreateSession` loads the root mods in one batch; one that is refused is fatal. Behind them, and before the first tick, it loads the mods that the player has switched on, if it is given any, with what they need, as `StartChoice.Resolve` says (§9.2):

- They come in one batch. A mod that an error names, by its id or its path, is refused, the choice is resolved anew without it, and the rest is applied again. A mod that lacks only a refused one is not refused itself; that holds for an optional dependency too: the mod is tried again without it. A conflict names two mods. One between mods of the batch counts only when no mod of the batch has a fault of another kind, because that one can keep the rival out; the next round finds it again. It never counts against a mod that the rival names among its dependencies, optional or not.
- An error that names no mod makes the switched-on mods come one by one, each with what it needs, and then costs one of them.
- A refusal at stage [8] or later (§8.2) has let code of a mod have the world, and one before that can have broken another mod by an event. In both cases the session is closed, what it had queued for the screen is dropped, and a new session is made without that mod. Nothing of a player is in the world yet.
- A mod that is at fault before the first tick would be unloaded in silence by the next batch (stage [-1]). So a chosen one is refused with its fault as the reason. When a root mod broke after a chosen one had come in, that one is refused; when it broke by itself, no chosen mod is loaded, and each is named.
- `StartReport.LeftOut` names each mod that was left out, with its kind (not on the disk, off after an error, refused, needs another one), the reason and the version. `StartReport.CameAlong` names what runs only because another mod needs it. `StartReport.Warnings` also holds what the tries that were given up may have left in the process. A chosen mod never keeps the scene from starting.
- The folder of the mods is read once for a start. When the folder of a chosen mod holds another mod by the time it is loaded (`PipelineResult.IdsByPath`), the chosen one is refused and the session is made anew. The other errors of that batch count against nobody.
- The root mods come first. So a root mod that names a chosen mod as an optional dependency starts without it, as if it were absent; no shipped root mod does (ledger F-120).

`EngineComposer.Probe` asks what can be asked without a session: the native library, the folder of the mods, the root mods and the assemblies they need. `StartWithChosenModsTests` and `ScenesInARowTests` hold this.

> **✓ LOCKED (D-7).** Hybrid by build flavor: vanilla mods declare `hotReload: true` in source; the shipping build pipeline rewrites this to `false` in release manifests — development gets free hot-reload testing of vanilla mechanics, shipped builds get session stability.

As built: `mods/Directory.Build.targets` runs `DualFrontier.Mod.ManifestRewriter` after a Release build of each project that sets `IsVanillaMod`, rewriting the output manifest to `hotReload: false` before it is deployed. Source manifests are not touched. The optional mods of the distribution, Weather and its contracts, do not set it: they are there to be switched while the game runs.

### §9.8 Save-game implications ✓ LOCKED (D-6)

A save records `(modId, modVersion)` for every active mod. On load: a missing recorded mod ⇒ warn and load without it; a higher-major recorded mod ⇒ warn (may misbehave); lower-or-equal ⇒ proceed.

> **✓ LOCKED (D-6).** Default policy for missing mods: **strip the missing mod's components, keep the entities**, with a clear warning naming each missing mod; a user-toggleable "strict mod compatibility" setting refuses the load instead. Workshop reality is that mods get abandoned; strict-by-default would block too many real loads.
> **FENCED (target / planned — not current truth):** no persistence implementation consumes this policy yet — the fine-grained handling belongs to PERSISTENCE_SNAPSHOT_CONTRACT.md (AUTHORED draft) and the save milestone; Path β components are runtime-only by K-L3.1 lock regardless (§4.1).

---

## §10 Enforcement and the isolation model

A silent isolation violation is worse than a crash: corrupted state surfaces an hour into play as an inexplicable bug. Dual Frontier declares system isolation at **compile time** and enforces it structurally.

### §10.1 The mechanisms

1. **Compile-time declarations.** Every `SystemBase` subclass carries `[SystemAccess(reads, writes)]` — the single source of truth for what the system reads and writes. Registration without it (or without `[TickRate]`) is rejected (`ModRegistry.RegisterSystem`; the scheduler independently refuses to build a context for an undeclared system — `ParallelSystemScheduler.cs`).
2. **DependencyGraph edge-building.** The scheduler consumes `[SystemAccess]` to compute writer-vs-reader edges and phase ordering: systems with no edge run on parallel scheduler threads; conflicting systems run sequentially. Detailed model in [THREADING.md](./THREADING.md).
3. **Roslyn analyzers.** The rules of [ANALYZER_RULES.md](./ANALYZER_RULES.md) §1.1 run over `src/` and `mods/`, and all but one break the build. `DFK012_A` refuses a call that touches a component the `[SystemAccess]` of the class does not declare, and `DFK012_B` names an entry the system never uses. The rule reads the class alone and follows no other one. A mod that is built elsewhere is not analyzed; there the border below holds for an `ISimulationSystem`, and nothing holds for a system derived from `SystemBase`.
4. **The border of the SDK.** Every component access of an `ISimulationSystem` goes through `SystemContextView`, which knows the component type and what the system declared. A read needs the component in `reads` or `writes`, `BeginBatch` needs it in `writes`; anything else throws `CapabilityViolationException`, which names the system, the component and the list, and is a contained fault of the mod (§10.3). It holds for a tick and for an event handler, in the code of a stranger as in ours. A world seeder runs alone before the first tick and is not held to a declaration; the context it is given reaches the world only while it runs.

What the border does not see. A system derived from `SystemBase` reaches component storage directly (only the analyzer looks there), through the `NativeWorld` span and batch APIs (Path α — see [ECS.md](./ECS.md)) or `SystemBase.ManagedStore<T>()` (Path β). And the elements of a map, a set or a composite are reached through a handle that a component holds: changing them is a write of that component, which the author has to declare. The analyzer does not see that either.

Two more limits come from threads and not from types. An event without `[Deferred]` is delivered inside `Publish`, on the thread of the publisher: its handler can write a component its own system declares while a system beside the publisher reads it. So a handler that touches a component belongs to a `[Deferred]` event, which is delivered at the phase boundary. And a context is checked against the system it was made for: one that a system hands to another, which `ISystemContext` forbids, is checked against the lender.

### §10.2 SystemExecutionContext

Still active per tick as the *context carrier* (not a guard). It holds: the system name (diagnostics), `SystemOrigin` (`Core`/`Mod`), `ModId` for mod-origin systems and the number of the load of that mod (`ModLoad`, 0 where nobody gave one), the `IModFaultSink`, the `NativeWorld` handle, the `IGameServices` aggregator, and the Path β `IManagedStorageResolver` (`src/DualFrontier.Core/ECS/SystemExecutionContext.cs`). The scheduler pushes it before each `Update` and pops in `finally` (`ParallelSystemScheduler.cs`); it lives in a `ThreadLocal` slot per scheduler thread (`SystemExecutionContext.cs`); systems reach it through `SystemBase.NativeWorld`/`Services`/`ManagedStore<T>()`. Out-of-context calls fail loudly with `InvalidOperationException`. `async`/`await` inside system code is forbidden per [THREADING.md](./THREADING.md) — suspension would resume on a thread whose slot is null. Origin/modId flow from the `SystemMetadata` snapshot built at every apply/unload commit (`SystemMetadataBuilder`; `ParallelSystemScheduler.cs`).

### §10.3 Two response modes: core crash vs mod soft-unload

The split, keyed on `SystemOrigin` stamped at registration (`ModRegistry.RegisterSystem`; enum in `src/DualFrontier.Core/ECS/SystemOrigin.cs`):

| Origin | Behavior | Reason |
|---|---|---|
| `Core` (engine systems) | Exception propagates → **process crashes** | A developer bug; must be fixed, not survived |
| `Mod` (loaded via ModLoader) | Fault reported → **mod skipped until it is unloaded, at the next `Apply`**, game continues | User content must not take the session down |

The `Mod` row holds for a fault in `Update` and for a fault contained in a bus delivery alike (§9.5). The trigger is any exception in those two paths, not only an isolation violation; no `ModIsolationException` is involved. The paths in §9.5 that containment does not cover behave as they are described there.

The gameplay systems are mod-origin: the `dualfrontier.vanilla.scenario` mod registers them (`ScenarioMod.Initialize`), so a throw from one of them quarantines the whole scenario mod, whose systems are then skipped until a commit of the mod menu unloads the mod or the game ends. A released game says `hotReload: false` for it, so it comes back only at a restart (§9.7). W4_COMPOSITION_ROOT_BRIEF section 16.2, ruling R2, accepts quarantine semantics for gameplay systems because there is no game yet.

### §10.4 System addition checklist (engine and mod authors)

Before committing a new system: inherits `SystemBase`; carries `[SystemAccess(reads, writes)]` and an explicit `[TickRate]`; every component the class touches is listed in `reads` or `writes`, every component it writes in `writes`, and nothing else is listed (`DFK012_A`, `DFK012_B`); subscriptions in `OnInitialize`, released in `OnDispose`; no `async`/`await`/`Task`; no direct references to other systems (buses only); component access via `NativeWorld.AcquireSpan<T>()`/`BeginBatch<T>()` (Path α) or `SystemBase.ManagedStore<T>()` (Path β) — never a managed `World` (none exists in production post-cutover); integration test under `ParallelSystemScheduler`. Unsatisfied items reject the PR.

---

## §11 Threat model

The mod system is not a sandbox. A mod runs in-process with full .NET access. Isolation is **structural and architectural**, not security-grade. The threat model documents what the architecture catches and what it does not.

### §11.1 Architectural threats: caught

| Threat | Mechanism |
|---|---|
| A mod system throws in `Update`, or a mod subscriber in a contained bus delivery | `SystemExecutionContext.RouteFault` → the scheduler, which reports to `ModFaultHandler` and quarantines the mod; unload via the §9.4 chain at the next `Apply`; the core does not crash (§9.5). |
| Mod calls `GetSystem<T>()` | Surface removed at К8.3+К8.4 — no `GetSystem` exists on any mod-reachable type. |
| Mod casts `IModApi` to `RestrictedModApi` | Structural unreachability (D-3, §4.5): `internal sealed`, internal construction, assembly outside the mod compile surface. |
| Mod registers a system conflicting with another mod's writes | `ContractValidator` Phase B `WriteWriteConflict`, naming both mods and the component. |
| Two mods replace the same system | Phase H `BridgeReplacementConflict` (§6.2). |
| Mod requires a capability nobody provides | Phase C `MissingCapability` (§3.5). |
| Mod system touches a component its `[SystemAccess]` does not declare | `CapabilityViolationException` from `SystemContextView` → contained mod fault (§10.1, §10.3). In `src/` and `mods/` the build refuses it first (`DFK012_A`). A system derived from `SystemBase` has the check of the build only |
| Mod publishes/subscribes without the declared capability | `CapabilityViolationException` from `EnforceCapability` (empty-capability manifests short-circuit with a warning — §3.6). |
| Mod defines contract/event types in a regular assembly | Phase E `ContractTypeInRegularMod` (D-4, §5.7). |

### §11.2 Architectural threats: not caught (explicitly out of scope)

- **`Process.Kill(0)` / `Environment.Exit(1)`.** The .NET runtime gives mods full process access; no AppDomain or process isolation (would break the in-process performance assumptions).
- **Network sockets, arbitrary file reads, shell commands.** Same reason.
- **Unbounded memory or CPU consumption.** Performance budgets are advisory, not enforced.
- **State mutation through legitimately acquired spans.** A mod holding a `kernel.write:` capability writes whatever it wants into those cells; correctness of *values* is review territory, not runtime enforcement.
- **Reflection over loaded assemblies.** A determined mod can locate kernel types in the Default ALC at runtime (§1.4 honesty) — the cost of in-process execution.

### §11.3 The contract: best-effort structural isolation

Dual Frontier's mod system promises: a well-behaved mod cannot *accidentally* crash the engine, corrupt state, or break other mods; a mod that faults in `Update` or in a contained bus delivery does not take the process down: its systems are skipped, and it is unloaded at the next `ModIntegrationPipeline.Apply`. The first fault is written to standard error, and the game shows a mark and the reason (§9.5). A malicious mod can break the game, and the user accepts that risk by installing it. This is the contract operating systems offer processes, scaled down: ring 3 is enforced; ring 0 is reachable through deliberate effort.

### §11.4 Required tests

The realized suites (`tests/DualFrontier.Modding.Tests/`): capability registry emission + violation path (`Capability/`); bridge-replacement Phase H scenarios (`Validator/PhaseHBridgeReplacementTests`); cross-ALC type identity (`Sharing/CrossAlcTypeIdentityTests`); WeakReference unload — closed at M7.3, asserting `IsAlive == false` within timeout on real-mod fixtures with the production GC-pump pattern mirrored (`Pipeline/M73Step7Tests`, `M73Phase2DebtTests`); regular-mod cycle rejection (`Pipeline/RegularModTopologicalSortTests`); inter-mod version constraints (`Validator/PhaseGInterModVersionTests`); pipeline atomicity (`Pipeline/ModIntegrationPipelineTests` — build failure leaves the old scheduler intact; unload removes mod systems); pause/resume and unload-chain step failures (`Pipeline/M71PauseResumeTests`, `M72UnloadChainTests`). The Phase-2-era runtime isolation-guard suite was retired with the guard; isolation is exercised structurally through the loader/ALC suites. Standing stop conditions (Phase 0 re-entry, unchanged): capability cross-check cost > 5 s per mod load; WeakReference unload tests flaky at any rate above 0%; capability enforcement bypassed using documented .NET features.

---

## §12 Error kinds — the `ValidationErrorKind` registry

`ValidationErrorKind` (`src/DualFrontier.Application/Modding/ValidationError.cs`) has **exactly sixteen members**. (Resolved: the retired MOD_PIPELINE quoted a 4-member Phase-2-era snapshot of the same file; the listing below is the code truth. The count was fifteen until ID-A added `ComponentRegistrationFailed`.) Carriers: `ValidationError(ModId, Kind, Message, ConflictingModId?, ConflictingComponent?)` and the flag `FileAtFault`, which marks an error that a missing, unreadable or unfit file causes; what is not marked is a defect — blocking; `ValidationWarning(ModId, Message)` — non-blocking advisory shown alongside success (`ValidationError.cs`).

| Member | Introduced | Meaning / producing check |
|---|---|---|
| `IncompatibleContractsVersion` | baseline | `requiresContractsVersion` unsatisfiable by the current build, in a manifest without `apiVersion` (Phase A, §7 axis 1); the strict-v3 parse gate reuses this semantic in its rejection message (§2.2). |
| `WriteWriteConflict` | baseline | Two systems declare writes to the same component type (Phase B). |
| `CyclicDependency` | baseline | Dependency cycle among shared or regular mods (§5.5); also the kind used when a local `DependencyGraph.Build()` fails at apply (`ModIntegrationPipeline.cs`). |
| `MissingDependency` | baseline | Required mod id absent from the load batch and not active (optional deps downgrade to warnings); also the umbrella kind for manifest-read/assembly-load/`Initialize` failures (§8.2 note). |
| `IncompatibleVersion` | M5 | `apiVersion` or `dependencies[i].version` constraint not satisfied (Phases A+G). |
| `MissingCapability` | M3 | A `capabilities.required` token provided by neither kernel nor listed dependency (Phase C). |
| `SharedModWithEntryPoint` | M4 | `kind: "shared"` with a non-empty entry point or an `IMod` implementation (Phase F). |
| `ContractTypeInRegularMod` | M4 | Regular mod exports `IModContract`/`IEvent` types (Phase E, D-4). |
| `BridgeReplacementConflict` | M6 | Two mods replace the same FQN, both in the batch or one of them already active (Phase H, §6.2). |
| `ProtectedSystemReplacement` | M6 | `replaces` names a system not `Replaceable = true` (§6.2). |
| `UnknownSystemReplacement` | M6 | `replaces` names an FQN found in no assembly of the engine, of an active mod or of the batch (§6.2). |
| `MissingManagedStorageAttribute` | К8.3+К8.4 | `RegisterManagedComponent<T>` without `[ManagedStorage]` — caught at registration before the store is created (§4.1). |
| `FastTierContractViolation` | К10.2 | Fast-tier subscriber violates the bounded-execution contract (tier semantics: [EVENT_BUS.md](./EVENT_BUS.md)). |
| `BusTierMismatch` | К10.2 | Manifest tier-specific capability vs the event type's `[EventTier]` disagree (§3.2). |
| `BackgroundCoalesceMissing` | К10.2 | Background-tier event type missing its coalesce-function declaration (§3.2). |
| `ComponentRegistrationFailed` | ID-A | A mod claimed a Path α component that could not be given a native type id during stage [4] of `Apply`. Three producers: the component's memory layout changed while a store for its identity is already live (re-adoption is refused by the layout fingerprint, and by native at a differing size), another mod that registered the same type first, also one that has left since, and a pipeline built against a world with no `ComponentTypeRegistry` bound. Fails the mod's load through the ordinary funnel — the batch rolls back and the identities the batch created are withdrawn (§8.3). |

**Not every violation is a `ValidationErrorKind`.** Runtime capability misses surface as `CapabilityViolationException` (§3.6, §4.3); field operation failures as `FieldOperationFailedException` (`DualFrontier.Core.Interop`); manifest-parse failures and Path β / field registration failures as `InvalidOperationException` naming the path/type (§2.3, §4.1) — but **component-type** registration at `Apply` is a typed kind, `ComponentRegistrationFailed` above, not an exception the caller must catch; quiescence timeout exists as `PipelineQuiescenceTimeoutException` (`SimulationStateController.cs`).

**Documented-but-reserved names (no enum member exists):** `QuiescentStatePreconditionViolated`, `PipelineQuiescenceTimeout`, `LayerCapabilityMismatch`, `VulkanModResourceCleanupFailed` (К10.3 v2 era) and `FieldRegistrationConflict`, `InvalidFieldDimensions`, `FieldCapabilityMismatch`, `ComputePipelineCompilationFailed`, `ComputePipelineRegistrationConflict`, `ComputeUnsupportedWarning` (K9/compute era). Their enum entries land with the implementations that need them — [docs/ROADMAP.md](../ROADMAP.md) §V substrate / §Native foundation tracks.

---

## Cross-references

| Document | Relation | Note |
|---|---|---|
| [MODDING.md](./MODDING.md) | defers-to | Mod-author guide; owns the SDK reference-set statement and tutorials; its examples must satisfy §2/§3 here. |
| [EVENT_BUS.md](./EVENT_BUS.md) | defers-to | Bus tiers, dispatch/flush semantics, current/target native-bus wiring; §3.2/§12 declare only the capability-side of tiers. |
| [KERNEL_ARCHITECTURE.md](./KERNEL_ARCHITECTURE.md) | defers-to | Part 0 К-L9 (vanilla = mods), К-L18 (quiescent state), К-L3/К-L3.1 (storage paths), К-L17 (layer tokens). |
| ENGINE_LIFECYCLE_AND_TRANSACTIONS.md | cites | Transition vocabulary; the §9.1 commit/reclaim law framing; the fenced state-machine and fault-surfacing targets. |
| [ANALYZER_RULES.md](./ANALYZER_RULES.md) | defers-to | Shipped analyzer registry (detecting rules; severities); deferral tables for the access-completeness family. |
| [ECS.md](./ECS.md) | cites | `NativeWorld` span/batch access surface referenced by §10. |
| [THREADING.md](./THREADING.md) | cites | Scheduler thread model, `DependencyGraph` edge-building, async ban. |
| [FIELDS.md](./FIELDS.md) | defers-to | Field storage contract behind `IModFieldApi`; field failure modes. |
| [VULKAN_SUBSTRATE.md](./VULKAN_SUBSTRATE.md) | cites | V resource cleanup primitive (step 3.6), compute substrate that will implement `ComputePipelines`. |
| [CONTRACTS.md](./CONTRACTS.md) | cites | Bus/marker conventions; `ContractsVersion` evolution rules. |
| [ARCHITECTURE.md](./ARCHITECTURE.md) | cites | Layer map; mods live above Domain through `IModApi`. |
| EXECUTION_AUTHORITY_MATRIX.md | cites | Cutover gates for the native-bus authority switch referenced in §9.6. |
| PERSISTENCE_SNAPSHOT_CONTRACT.md (AUTHORED draft) | cites | Owner of the D-6 missing-mod policy implementation (§9.8). |
| [docs/ROADMAP.md](../ROADMAP.md) | defers-to | Open and deferred work (analyzer scan, field registry wiring, compute surface). |
| [FRAMEWORK.md](../governance/FRAMEWORK.md) | governance | Ratification and amendment protocol. |

## Amendment protocol

This document changes by ratified amendment per [FRAMEWORK.md](../governance/FRAMEWORK.md) §7: propose the diff with code anchors re-verified at the amendment HEAD, obtain Crystalka ratification, bump the register version. Deviation discovered in implementation is escalated ("stop, document, wait for the lock") — never resolved by improvisation in code. Locked decisions (the five strategic locks and D-1…D-7) reopen only by explicit amendment naming the lock.

## Change history

| Version | Date | Change |
|---|---|---|
| **1.12.0** | 2026-12-24 | **MINOR -- UI_2B1.** §8.1 and §9.2: the choice of mods where no scene runs, and what a start makes of it; a chosen mod that is gone from the disk is named and can be taken out. §1.2, §1.3, §1.5, §5.2, §8.1, §8.4, §8.5 and §9.4: the shared context belongs to one session and goes with it. §9.7: what a start loads, and what it does with a chosen mod that is refused. |
| **1.11.0** | 2026-12-24 | **MINOR -- UI_2A.** §2.1 to §2.3 and §7: a manifest may say what the mod does (`description`, one text or one for each language); Contracts 2.3.0. §1.5, §3.4 and §10.2: the capability ledger and the context of a system can tell two loads of one mod apart. §3.6, §4.1, §4.2, §5.6, §8.1 and §9.4: what a mod registered, its contracts and its files are kept for each load; a queued event has an owner. §1.5, §3.4, §4.1, §4.2, §5.6, §8.1 to §8.5, §9.1, §9.2, §9.4 and §9.5: a change that brings a mod in is one transaction; an old version runs until the new one is proven, is hidden meanwhile and released behind the commit; faults belong to a load; the last code of a mod has a context, takes back only what its instance gave, leaves no handler behind, and a throw in it is a warning; nobody waits for the memory of a mod that one which stays still needs, directly or through one that has left. §8.1 and §9.2: who is loaded anew with a mod that comes in or is reloaded; the mark for a newer version on the disk, and when the folder is read again; what a refusal leaves of the choice; the key and the button of a reload. §8.3: the hand-over of a component holds for a managed one only. |
| **1.10.0** | 2026-12-23 | **MINOR -- UI_1.** §9.2 to §9.5 and §9.7: the menu waits for the tick, a commit runs in steps between frames, a reload is asked for by name, a fault is data, and a commit takes out the mods at fault. The menu takes out neither a root mod nor a loaded shared one. §8.2 and §8.4 follow. §9.7: the optional mods of the distribution keep `hotReload: true`. §9.2, §9.5, §10.3 and §11.3: F10 opens the menu, and the game shows a fault by a mark and in the menu. §2.2 and §2.3: a version that cannot be read makes the manifest unreadable. §2.3, §8.2 to §8.5 and §9.2: what the manifests show is judged before anything is unloaded or loaded, and mods leave by their dependencies. §9.4: an unload takes every handler of the mod off the bus. §9.5: a fault after the unload. §9.2, §9.5 and §9.7: what the menu says after a refusal, when the mark of a fault goes, and how a mod comes back. §9.6: the menu path waits for the tick and does not ask about the pipeline slots. §9.2: the optional dependency that gives a required capability. §1.3: the assemblies of mods are loaded from memory, so their files may change while the game runs. |
| **1.9.0** | 2026-12-23 | **MINOR -- GRAPH_B.** §10.1: a system of a mod is refused a component it does not declare; what that check does not see. §11: the row for it. §10.1 and §10.4: the build checks the same over `src/` and `mods/` (`DFK012_A`, `DFK012_B`). §10.1: the limits that come from threads; the context of a seeder ends with the seeding. |
| **1.8.0** | 2026-12-23 | **MINOR -- GRAPH_A.** §2.2 and §2.3: what a legal mod id is. §4.3: the registry says who owns a field. §5.3: types built on an absent optional mod. §7: the form of a version. §9.2: a repeated id in the menu. Accepted by the operator on 2026-12-23. §5.3: a regular mod with types that do not load is refused unless an optional dependency is absent, and then a warning names them; a shared mod holds no `IMod`, exported or not. §9.5: the fault text gives the causes. |
| **1.7.1** | 2026-12-23 | **PATCH -- DIST_1.** §12 names the flag `FileAtFault` of a validation error. |
| **1.7.0** | 2026-12-23 | **MINOR -- MOD_HANDLER_FAULT.** §4.2 and §9.5: a handler belongs to the mod whose API subscribed it, so its fault is contained also when `IMod.Initialize` subscribed it. |
| **1.6.1** | 2026-12-23 | **PATCH -- DEVBRIDGE_1.** §9.5 names the one reader of `Health`. |
| **1.6.0** | 2026-12-22 | **MINOR -- LEDGER_1.** §8.2 and §8.3: `Apply` is one transaction with one way out — whatever the stage of a failure, the active mods still run in the same graph and nothing of the batch is left; §8.3 says what is. Dependencies, conflicts and `replaces` see the active mods (§3.5, §6, §7). A bare contracts version is a caret floor (§2.2, §7). A shared mod without exports is valid (§5.4). The fault path (§9.5, with §8.5, §9.2, §9.4, §10.3 and §11) follows the code: a fault in a system or in an event handler quarantines the mod until it is unloaded, the first one is written to standard error, a core fault is written with its stack, and `UnloadAll` goes in reverse load order. One id names one mod (§1.5); the API accepts registrations while `IMod.Initialize` runs and nothing after the release (§4.1); Phase G judges shared mods too (§7); a replaced bridge holds no write, and one that cannot come back does not keep an unloaded mod running (§6, §9.4); component ids stay once the systems of a batch have begun to initialize (§8.3); and `FailedModIds` names the whole batch (§8.4). Line numbers into source files that moved are gone; files and members are named. Section 12 names the third cause of `ComponentRegistrationFailed`. Section 5.5: a cycle through an active mod is a cycle. |
| **1.5.1** | 2026-12-22 | **PATCH -- REV_6 (CORPUS_REVISION_1).** Three pointers follow the split of ROADMAP: open and deferred work there, closed milestones in the ROADMAP history report. No rule changes. |
| **1.5.0** | 2026-12-22 | **MINOR -- REV_5A (CORPUS_REVISION_1).** Sections 9.5 and 10.3 state the fault path as built: `SystemExecutionContext.RouteFault` from the scheduler catch and from bus delivery, quarantine on the scheduler path, the Degraded reason, the unload at the next `Apply`, the uncontained paths, and that nothing surfaces a fault (F-97); section 11 promises the same. Sections 0 and 4.2 route events to the one `DomainEventBus`; `[SystemAccess]` declares reads and writes only; sections 8.5, 9.4 and 9.6 name the production callers of `UnloadAll`, `RegisterRestrictedModApi` and `SimulationStateController`; section 8.3 names what a rollback leaves behind (F-83). The Mod API law is K-L21. Sections 1, 2, 4.1, 7, 8.2 and 9.7 follow the tree: ten mod projects and the scenario mod's game references, `apiVersion` and its default, the factory overload, contracts `2.2.0`, the boot caller of `Apply`, and the built Release manifest rewrite. |
| 1.4.3 | 2026-11-22 | **PATCH -- REV_3 (CORPUS_REVISION_1).** The F-ledger left `docs/ROADMAP.md` for `docs/LEDGER.md` (live rows) and `docs/LEDGER_ARCHIVE.md` (CLOSED rows); the 1.3.1 row below cross-references F-60, a CLOSED row, at `docs/LEDGER_ARCHIVE.md`. Pointer correction; no rule changes. |
| 1.4.2 | 2026-11-21 | **PATCH -- REV_0.** A note closes section 10.3 recording the fault-policy inversion W4 ratified and recorded nowhere a reader of this document would find it: the ten gameplay systems moved out of the composition root into `dualfrontier.vanilla.scenario`, carry `Mod` origin, and so fall under the soft-unload row -- a fault quarantines the scenario mod for the session instead of crashing the process (W4_COMPOSITION_ROOT_BRIEF section 16.2, ruling R2). The note also states that the scheduler's per-system catch is live, which the older detection wording of sections 9.5 and 10.3 predates. No rule changed. |
| 1.4.1 | 2026-08-31 | **PATCH — W4_COMPOSITION_ROOT.** The §9.5 F-60 paragraph is corrected to CLOSED. It had said a reloaded mod does not resume its own component state and that unload leaks the mod ALC; both were true when W3 measured them and neither is true now — ID-A closed the reload half by re-keying component identity, and F60A closed the leak half after bisection re-attributed it from the component registry to a lazy `Type`-keyed cache on the tick path. The two test names cited were renamed by those cascades; the paragraph now names the facts that exist and assert reclamation. |
| 1.4.0 | 2026-08-20 | **ID_A_COMPONENT_IDENTITY post-review correction (PR #50, Codex P2).** §12 registry **fifteen → sixteen** members: NEW `ComponentRegistrationFailed`, produced when a mod claims a Path α component that cannot take a native type id at load — a layout change while a store for its identity is live, or a composition with no `ComponentTypeRegistry` bound. §12's closing paragraph narrowed: manifest-parse and field registration still surface as `InvalidOperationException`, but component-type registration at `Apply` is now a typed kind routed through `PipelineResult.Errors` and the §8.3 rollback funnel. The implementation landed at ID-A without this registry being updated in the same change; corrected here rather than left to drift. **MINOR** — a new member in a documented registry, none removed or repurposed. |
| **1.3.1** | 2026-08-20 | **PATCH — PR #49 Codex review correction.** The §9.4 reload paragraph added at 1.3.0 claimed a reloaded mod resumes its state. Measurement against a PRODUCTION-FAITHFUL world says otherwise: component type ids are keyed on the per-ALC `Type` object with no per-mod removal at unload, so a reloaded mod re-seeds and the stale registry entry keeps the old ALC alive (full step-7 timeout, `ModUnloadTimeout`). Corrected to the measured behaviour, cross-referenced to ledger row F-60 (`docs/LEDGER_ARCHIVE.md`), and scoped honestly — it affects every mod that defines a component, not just Weather. A false claim withdrawn, not a rule changed. |
| **1.3.0** | 2026-08-20 | **MINOR — W3_WEATHER_SLICE C8.** §3.4: per-mod owner registration is LIVE (both `Apply` passes) and `RemoveOwner` gives regular-mod symmetry on rollback and unload, with the nested-owner-id hazard stated and the shared-persists asymmetry justified. §3.5: NEW third Phase-C satisfiability arm for owner-namespaced tokens — ledger-resolved ownership compared for EQUALITY, dependency still mandatory, provider `provided` deliberately not required (the G4 defect-in-waiting, closed). §4: publish/subscribe tokens documented as owner-namespaced, and the first strictly-gated on-disk mod named. §5.7: the Weather pair recorded as the live D-4 reference, with the two shape details that bite authors. §9.4: NEW unload step 2.5 (owner removal) + the shared-mod REUSE rule that makes reload of a shared-dependent mod possible at all. EVT-2026-08-20-W3_WEATHER_SLICE. |
| 0.1.1 | 2026-07-17 | HALT-1-ratified review corrections (CORPUS_CLOSURE_INVERSION_B, D1 R2-4..R2-8): §2.2/§7 `EffectiveApiVersion` claim corrected to the real Phase-A dual-path mechanism (the property has zero production callers); §5.4 phantom "loader warning" retired to convention-only truth; §9.4 step-3 Path β reclamation gains the `RegisterRestrictedModApi`-unwired honesty clause (reclamation rides ALC collection at steps 6-7 today); §7 `VersionConstraint` anchor widened to `:7-38,100-110`; §10.1 deferral-registry phrasing aligned to ANALYZER_RULES §5's unassigned-ID candidate record. |
| (candidate) | 2026-07-15 | Authored as the merged successor of MOD_OS_ARCHITECTURE v1.12.0 + MOD_PIPELINE v0.3 + ISOLATION v1.1.2; one unload chain, one fault timing, one capability grammar, one enum registry, commit/reclaim split adopted; all code claims re-verified at HEAD `35364c2`. |

Pre-merge history lives in git and in the three historical predecessors; per-decision provenance (D-1…D-7 options) is preserved verbatim in `historical/MOD_OS_ARCHITECTURE.md` §12.