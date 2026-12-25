---
register_id: DOC-A-MODDING_V2
project: Dual Frontier
category: A
tier: 1
lifecycle: LOCKED
owner: Crystalka
version: 1.2.1
first_authored: 2026-07-15
last_modified: 2026-12-24
content_language: en
next_review_due: 2027-Q3
title: Writing mods (authored rework; guide, non-normative — every example passes the real v3 schema)
supersedes:
- DOC-A-MODDING
last_modified_commit: 6a67da5
review_cadence: on-change+annual
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24 -- PATCH 1.2.0 -> 1.2.1. The change history says what moved. No lifecycle transition (LOCKED).'
reviewer: Crystalka
provenance_note: Ratified LOCKED v1.0.0 2026-07-17 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION (checklist item [1]). Guide successor of DOC-A-MODDING per EVT-2026-07-15-CORPUS_REWORK_R2_PLATFORM (normative law lives in DOC-A-MOD_OS_ARCHITECTURE); the refusal-list fiction stays retired.
---

# Writing Mods

A practical guide for mod authors: what `IMod`/`IModApi` let you do, what the manifest schema actually accepts, and the one proven pattern for sharing an event type across mods.

> **Ratified successor (LOCKED v1.0.0 per EVT-2026-07-17-CORPUS_CLOSURE_RATIFICATION, 2026-07-17).** Successor of `docs/architecture/historical/MODDING.md` (DOC-A-MODDING, now SUPERSEDED). Produced by the corpus rework of 2026-07-15 (session report: [ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715](../reports/ARCHITECTURE_DECOMPOSITION_CONTRACTS_SESSION_20260715.md)); content verified against code at HEAD `35364c2`.

## Status block

| Field | Value |
|---|---|
| Role | **guide** — non-normative. Every "MUST"/"forbidden" statement is a restatement of law owned elsewhere; on disagreement, the owning doc wins. |
| Successor of | `docs/architecture/historical/MODDING.md` (DOC-A-MODDING) |
| Scope | Writing, packaging, shipping a mod: `IMod`/`IModApi`, `mod.manifest.json` v3 schema, capability tokens, inter-mod contracts, the shared-mod event pattern. |
| Non-goals | Manifest grammar, capability model, ALC lifecycle, unload/reload state machine (MOD_OS_ARCHITECTURE.md law); engine-side pipeline internals. |
| Authority domains | None — worked-examples layer over MOD_OS_ARCHITECTURE.md and CONTRACTS.md. |
| Defers to | MOD_OS_ARCHITECTURE.md — manifest/capability grammar, ALC isolation, unload/reload chain, fault handling. CONTRACTS.md — canonical `IModApi`/`IModContract` surface, bus list. ARCHITECTURE.md — layer map. |

## 1. Why contracts, not references

A mod project references one engine project: `DualFrontier.Contracts`. It does not reference `DualFrontier.Core`, `Systems`, `Components`, `Events`, `AI`, or `Application` — so `using DualFrontier.Core;` does not compile. The rule is named in the codebase as **TechArch 11.8** (`mods/DualFrontier.Mod.Example/README.md` §Rules; `ModIsolationException.cs:10`) and holds in practice: nine of the ten mod projects under `mods/` reference no other engine project; the exception is `dualfrontier.vanilla.scenario`, the product's own composition mod, which also references `Components`, `Systems` and `AI` (MOD_OS_ARCHITECTURE.md §1.4). A mod also references the shared mods it depends on (§9).

A mod interacts with the running game exclusively through `IModApi`, handed to it in `IMod.Initialize`. Slower to write than RimWorld-style Harmony patching, but a mod that only calls declared, versioned surface keeps working across core and other-mod updates.

## 2. `IMod` — the entry point

```csharp
// src/DualFrontier.Contracts/Modding/IMod.cs
public interface IMod
{
    void Initialize(IModApi api);
    void Unload();
}
```

`ModLoader.LoadRegularMod` (`ModLoader.cs`) loads your entry assembly from memory (the file is free again at once, see §11), locates the class implementing `IMod` via reflection, constructs it. `Initialize` must return quickly — other mods' loading waits on it; no blocking I/O. `Unload` must release everything your mod holds; see §11.

## 3. `IModApi` — what a mod may do

`IModApi` (`src/DualFrontier.Contracts/Modding/IModApi.cs`) is the entire surface. The implementation, `RestrictedModApi`, is `internal sealed` — casting the interface to a concrete type is structurally impossible from a mod's ALC (not a runtime check that could be forgotten; see MOD_OS_ARCHITECTURE.md, cast-prevention/structural-barrier rule).

```csharp
public interface IModApi
{
    void RegisterComponent<T>() where T : unmanaged, IComponent;        // Path α — NativeWorld struct storage
    void RegisterManagedComponent<T>() where T : class, IComponent;     // Path β — per-mod managed store, needs [ManagedStorage]
    void RegisterSystem<T>() where T : class;
    void RegisterSystem<T>(Func<ISystemServices, T> factory) where T : class;
    void RegisterWorldSeeder(Action<ISystemContext> seed);

    void Publish<T>(T evt) where T : IEvent;
    void Subscribe<T>(Action<T> handler) where T : IEvent;

    void PublishContract<T>(T contract) where T : IModContract;
    bool TryGetContract<T>(out T? contract) where T : class, IModContract;

    IReadOnlySet<string> GetKernelCapabilities();
    ModManifest GetOwnManifest();
    ScenarioConfig? Scenario { get; }
    void Log(ModLogLevel level, string message);

    IModFieldApi? Fields { get; }
    IModComputePipelineApi? ComputePipelines { get; }
}
```

**Register in `Initialize`, or not at all.** Components, systems and world seeders are accepted while `IMod.Initialize` runs. `Subscribe`, `Publish` and `PublishContract` work until your mod is unloaded, but no longer in `Unload` itself. A call outside its time throws `InvalidOperationException`, which names your mod and the member (MOD_OS_ARCHITECTURE.md §4.1).

Two members need a current-truth correction against the old guide:

- **`Fields`** — doc comment says "null on builds without K9 field storage support." K9 storage itself *is* shipped (`RawTileField<T>`, see [FIELDS](./FIELDS.md)), but the sub-API is gated separately: the sole production construction site, `ModIntegrationPipeline.cs`, calls `new RestrictedModApi(mod.ModId, mod.Manifest, _registry, _contractStore, _services, _kernelCapabilities)` — no `fieldRegistry` argument. `Fields` is `null` in every mod loaded through the production pipeline today, regardless of K9's storage-layer status. Null-check unconditionally.
- **`ComputePipelines`** — always `null` (`RestrictedModApi.cs`, hardwired). The old guide's "null pre-K9 (lands at G0)" is stale terminology: G0 was superseded by the V substrate (Q-G-2); V0/V1 shipped the kernel-side compute path, but mod-facing registration is Planned — see [ROADMAP](../ROADMAP.md) §Native foundation tracks.

`Publish`/`Subscribe` are capability-gated: `RestrictedModApi.EnforceCapability` builds the token `{owner}.{publish|subscribe}:{EventType.FullName}`, where the owner is `mod.<id>` of the mod that vends the type and `kernel` when no owner is registered, and requires it in `capabilities.required` (a mod needs none for a type it registered itself) — *unless* the manifest's capability set is empty entirely, in which case the call is allowed with a console warning ("v1 manifests are accepted in a grace period"). Don't rely on the grace period; declare your tokens (§7).

### 3.1 `ISystemContext` — what a SYSTEM may do per tick

`IModApi` is what your `IMod` gets ONCE, at `Initialize`. A system you register gets something different every tick: `ISystemContext` (`src/DualFrontier.Contracts/Sdk/ISystemContext.cs`), handed to `ISimulationSystem.Initialize` / `Tick` / and available to handlers you subscribe from them. It carries `CurrentTick`, the component surface (`AcquireSpan` / `BeginBatch` / `TryGetComponent` / …), string interning, composites, `Publish`/`Subscribe`, and — since W3 — the entity lifecycle and one presentation primitive:

```csharp
EntityId CreateEntity();                 // mint an entity you own
void     DestroyEntity(EntityId id);     // liveness ends at once; storage is reclaimed on the engine's flush
bool     IsEntityAlive(EntityId id);     // probe before trusting a held id

void     SetAmbientTint(float r, float g, float b, float strength);   // whole-scene colour, 0..1, strength 0 = untinted
```

`SetAmbientTint` is engine-generic: it carries a COLOUR, not a meaning. The engine has no idea whether you are painting a storm, a nightfall, or a damage flash. It needs no world access, so it is safe to call from an event handler as well as from `Tick`. If the host has no renderer attached, it THROWS rather than quietly doing nothing — a mod whose visuals vanish with no diagnostic is the failure being prevented.

Two rules about the context itself, and they differ:

- **Do NOT hold the context, or anything you reach through it, across ticks.** It is a per-tick view; a cached one survives graph rebuilds and hot-reloads that invalidate it. One exception: a system that paints the scene keeps the context it painted with, to take its own tint back in `OnDispose`, which is given none (§11). It is for that call alone and never for the world.
- **DO feel free to hold an `EntityId` across ticks.** An id is world IDENTITY, not an engine reference — the W3 Weather mod keeps its singleton id for the life of the world. Just probe it with `IsEntityAlive` before use, because the entity may be gone.

## 4. Allowed and forbidden actions

| Action | Allowed | Reason |
|---|---|---|
| Publish / subscribe to events | Yes | Through `IModApi`, capability-gated (§3, §7) |
| Register a Path α component | Yes | `RegisterComponent<T>()` — `T : unmanaged, IComponent` |
| Register a Path β component | Yes | `RegisterManagedComponent<T>()` — class + `[ManagedStorage]` |
| Register a system | Yes | Through `IModApi`; requires `[SystemAccess]` |
| Touch a component the system did not declare | No | `ISystemContext` throws `CapabilityViolationException`, and the mod is at fault (MOD_OS_ARCHITECTURE.md §10.1). A read needs `reads` or `writes`, a batch needs `writes`; if you change a map, a set or a composite through its handle, declare the component that holds the handle in `writes`. Touch components only in `Tick` or in the handler of a `[Deferred]` event: any other event is delivered in the middle of the tick, on the thread of the system that published it. List nothing the system does not use: the entry keeps it from running beside others. In this repository the build says both (`DFK012_A`, `DFK012_B`) |
| Publish / retrieve an inter-mod contract | Yes | `PublishContract`/`TryGetContract` — the only mod-to-mod channel |
| Register a field | Depends | `IModApi.Fields` — `null` in production today (§3) |
| Register a compute pipeline | Depends | `IModApi.ComputePipelines` — always `null` today (§3) |
| Obtain a reference to `NativeWorld` or any concrete system | No | Not in the reference surface (§1) |
| Read files from the folder of the mod | No | The assembly does not know its place, and `IModApi` does not say it (§11) |
| Cast `IModApi` to its concrete type | No | `internal sealed`; unresolvable from a mod ALC |
| Reference another mod's assembly directly | No | Different ALCs; use `IModContract` (§8) or a shared mod (§9) |

## 5. What is physically reachable

The old edition of this guide described an `AssemblyLoadContext` that inspects each requested assembly name and explicitly refuses `DualFrontier.Core`/`Systems`/`Components`/`Events`/`Application` by string. **That mechanism does not exist in the current loader.** The whole of `ModLoadContext` (`ModLoadContext.cs:29-54`) is a collectible-ALC constructor plus a two-line `Load` override: if a shared ALC was supplied and already has an assembly of that simple name cached, return it; otherwise return `null` and let the default context resolve it. No blocklist, no name filtering. `SharedAssemblyResolutionTests.ModLoadContext_without_shared_alc_returns_null_for_any_name` pins exactly this: "with no shared ALC supplied, the override must defer all resolution to the default context" — for *any* name.

The real boundary is three-legged: (1) the **compile-time reference surface** (§1) — your project has no reference to `DualFrontier.Core`, so code that needs `World` does not compile; (2) **shared-ALC resolution** for cross-mod types (§9); (3) **internal/sealed types** — `RestrictedModApi` and `ModLoadContext` are both `internal sealed` (`RestrictedModApi.cs`, `ModLoadContext.cs:16`), unresolvable and uncastable from a mod. `ModIsolationException.cs:15-20` states the model: "isolation is now enforced at compile time via `[SystemAccess]`, and the `RestrictedModApi` cast-prevention rule is a structural barrier..., not a runtime check." Treat "only reference Contracts" as a hard rule, not a wall the loader enforces for you. The full isolation model is MOD_OS_ARCHITECTURE.md's domain; this section only flags what an author needs to not get wrong.

## 6. `mod.manifest.json` — the real v3 schema

`manifestVersion` must be the literal string `"3"` — `ManifestParser.Parse` rejects anything else before reading another field. This is the only accepted schema version; there is no grace period for v1/v2 manifests.

Below is a trimmed, working manifest — the actual shape shipped at `mods/DualFrontier.Mod.Vanilla.Combat/mod.manifest.json`, field-for-field:

```json
{
  "manifestVersion": "3", "id": "com.example.voidmagic", "name": "Void Magic",
  "version": "1.2.0", "author": "Example Modder", "kind": "regular",
  "description": { "en": "Adds the magic of the void.", "de": "Bringt die Magie der Leere." },
  "apiVersion": "^2.0.0",
  "entryAssembly": "VoidMagic.dll", "entryType": "VoidMagic.VoidMagicMod",
  "hotReload": true,
  "dependencies": [
    { "id": "com.example.voidmagic.shared" },
    { "id": "com.example.artifactmod", "optional": true }
  ],
  "replaces": [],
  "capabilities": {
    "required": ["mod.com.example.voidmagic.shared.subscribe:VoidMagic.Shared.VoidSpellCastEvent"],
    "provided": []
  }
}
```

Field notes, re-read against `ManifestParser.cs` and `ModManifest.cs`:

- `id`, `name`, `version`, `author` — required strings (`ManifestParser.ReadRequiredString`; `author` optional, defaults `""`). The `version` is three numbers, `MAJOR.MINOR.PATCH`; any other text is refused, such as `1.0` or `1.0.0-beta`. An `id` consists of small letters, digits and dots, with at least one dot; any other is refused. An `id` names one mod: a second mod with the same id is refused, also when one of the two is a shared mod (MOD_OS_ARCHITECTURE.md §1.5).
- `description` — optional: what your mod does, in a sentence or two for a player. Write one text for every language, or an object with a text for each language as above. A language is written like `en`, `ru` or `pt-BR`; who asks for one you did not write gets your English text. Any other form makes the manifest unreadable (MOD_OS_ARCHITECTURE.md §2.2). The mods under `mods/` carry one.
- `kind` — `"regular"` (has an `IMod`, default) or `"shared"` (pure type vendor, no entry point — §9).
- **Contracts-version constraint — two real fields, not one.** `ModManifest` carries both: `RequiresContractsVersion`, the v1-era field — read as a caret constraint, written with a `^` or without one (`ModManifest.EffectiveApiVersion`); it cannot express an exact pin; and `ApiVersion`, the v2 field, a `VersionConstraint` that accepts an optional `^` caret prefix. `ManifestParser.Parse` reads both; Phase A prefers `ApiVersion`, falling back to `RequiresContractsVersion` only when `apiVersion` is absent (default `"2.0.0"`). The major must equal that of `ContractsVersion.Current`, so a `^1.0.0` manifest is refused. **Every shipped manifest except the Example mod's declares `apiVersion` `"^2.0.0"`**; the Example mod omits it and falls back to the `requiresContractsVersion` default — declare `apiVersion` in new manifests; declaring both is pointless since `ApiVersion` wins.
- `entryAssembly` / `entryType` — required for `kind: "regular"`; must be empty for `kind: "shared"` (`ContractValidator` Phase F, `ContractValidator.cs`).
- `hotReload` — opt-in boolean, defaults `false` (`ManifestParser.Parse`).
- `dependencies` — bare id strings or `{ "id", "version", "optional" }` objects, not mixable in one manifest (`ManifestParser.ReadDependencies`). **No separate `optionalDependencies` array** — optionality is the per-entry `"optional": true` flag (real fixture: `tests/Fixture.RegularMod_MissingOptional/mod.manifest.json:11`; read by `ManifestParser.ReadDependencyObject`). A missing required dependency blocks loading; a missing optional one does not. Types of your mod that do not load are left out while an optional dependency is absent, and a warning names them; otherwise your mod is refused for them (MOD_OS_ARCHITECTURE.md section 5.3).
- `replaces` — FQNs of kernel bridge systems this mod supersedes; target must carry `[BridgeImplementation(Replaceable = true)]`; two mods may not replace the same FQN, both in the batch or one of them already active; your replacement may write what the bridge writes (`ContractValidator.cs`; bridge-replacement law in MOD_OS_ARCHITECTURE.md).
- `capabilities.required` / `.provided` — validated by `ManifestCapabilities.Parse`; grammar in §7.

## 7. Capability grammar

Capability tokens are validated by `ManifestCapabilities.Parse` against one compiled pattern (`ManifestCapabilities.cs:24-26`):

```
^(kernel|mod\.[a-z0-9.]+)\.((?:fast|normal|background)\.(?:publish|subscribe)
   |publish|subscribe|read|write
   |field\.(read|write|acquire|conductivity|storage|dispatch)|pipeline\.register
  ):[A-Za-z][A-Za-z0-9_.]+$
```

Plain terms: `<provider>.<verb>:<FullyQualifiedTypeName>`, `<provider>` is `kernel` or `mod.<lowercase-dotted-id>`, `<verb>` is `publish`/`subscribe`/`read`/`write`, a tier-prefixed `fast.`/`normal.`/`background.` + `publish`/`subscribe`, a `field.*` verb, or `pipeline.register`. `ManifestCapabilitiesTests.cs` pins the edge cases: uppercase providers reject, a bare verb with no `:FQN` rejects, `mod.` with no id segment rejects, an FQN starting with a digit rejects.

A manifest with an empty (or absent) `capabilities` block bypasses the gate at runtime with a console warning, not a hard failure (`RestrictedModApi.cs`) — a grace period, not a recommendation; declare the tokens for every event type you publish or subscribe.

**Declaring anything opts you into STRICT enforcement — all of it.** The grace path keys on the whole `capabilities` block being empty, so the moment you declare one token, EVERY publish and subscribe you make is checked against your declared set. Declaring `subscribe` and forgetting `publish` fails harder than declaring nothing at all. `mods/DualFrontier.Mod.Weather` is the first shipped mod in that position and is worth copying from.

**Name the OWNER, not `kernel`.** The runtime token is `{owner-of-the-type}.{verb}:{FQN}`, and the owner of a type vended by a shared mod is `mod.<that-shared-mod-id>` — not `kernel`. So a mod publishing an event from its own contracts mod declares:

```
mod.dualfrontier.weather.contracts.publish:DualFrontier.Mod.Weather.Contracts.WeatherChangedEvent
mod.dualfrontier.weather.contracts.subscribe:DualFrontier.Mod.Weather.Contracts.WeatherChangedEvent
```

and lists `dualfrontier.weather.contracts` in `dependencies`. Both are required and they check different things: the DEPENDENCY is verified at load time (a token owned by a mod you did not list is rejected before your code runs, however real the token is), and the CAPABILITY is verified at the moment you publish or subscribe. You never declare capabilities for types your OWN mod registered — an owner is auto-granted its own types.

The full grammar, tier-capability/bus interaction, and how the kernel's own provided-capability set is built are MOD_OS_ARCHITECTURE.md's domain (manifest-grammar and capability-model sections); this section only pins the validator's actual regex so your manifest passes on the first try.

## 8. Contract discovery between mods

Mods do not reference each other's assemblies. A mod that wants to expose an API publishes an interface deriving from `IModContract` (a plain marker, `IModContract.cs`) via `api.PublishContract<IVoidMagicContract>(new VoidMagicImpl())`; a consumer retrieves it via `if (api.TryGetContract<IVoidMagicContract>(out var voidMagic)) { /* integrate */ }` — no crash, no hard dependency if the provider isn't loaded. `RestrictedModApi.PublishContract`/`TryGetContract` (`RestrictedModApi.cs`) proxy straight to `IModContractStore`; when the provider unloads, its contracts are revoked and later `TryGetContract` calls return `false`.

`IVoidMagicContract` itself has to live somewhere both mods' ALCs resolve to the *same* `Type` — the shared-mod pattern below. `ContractValidator` Phase E (`ContractValidator.cs`) actively rejects a regular mod whose own assembly exports a type implementing `IModContract` or `IEvent`, forcing this pattern rather than letting it compile by accident and break under multi-mod loads.

## 9. The shared-mod pattern — the only way to share an event type

This is the fix for the old guide's broken quickstart: `DualFrontier.Events`/`Components` are not in a mod's reference surface (§1), and `DualFrontier.Contracts` defines only the `IEvent` marker interface, the `IEventBus` interface and the `[EventTier]` attribute — no concrete event type lives there to subscribe to (the only `*Event*` files in `DualFrontier.Contracts` are `IEvent.cs`, `IEventBus.cs` and `EventTierAttribute.cs`). A mod cannot `Subscribe<DeathEvent>` any core event, and cannot `Subscribe<T>` another mod's event type unless that type comes from somewhere both ALCs agree on.

That somewhere is a **shared mod** — `"kind": "shared"`, no `IMod`, no entry point, loaded once into a singleton `SharedModLoadContext` that every regular mod's `ModLoadContext` delegates to for names it recognizes (`ModLoadContext.cs:45-54`). Tested and working (`tests/Fixture.SharedEvents` + `Fixture.PublisherMod` + `Fixture.SubscriberMod`), and SHIPPED as of W3 — `mods/DualFrontier.Mod.Weather.Contracts` + `mods/DualFrontier.Mod.Weather` is a complete working pair to copy from, exercised end to end through the real pipeline by `WeatherWaveGateTests`.

Three things that trip up a first attempt, all learned from building that pair:

- **The shared project's `AssemblyName` must equal its mod id.** Phase F requires a shared manifest to leave `entryAssembly` empty, and the loader then looks for `<id>.dll`. Your ROOT NAMESPACE is unaffected — it stays whatever your types need to be called.
- **Reference the shared project with `<Private>false</Private>` and `CopyLocalLockFileAssemblies=false`.** A private copy of the shared assembly beside your regular mod loads a SECOND `Type` with the same name, and your subscription silently never matches — the exact failure the shared ALC exists to prevent.
- **The shared mod stays loaded for the session.** Nothing leaves the shared ALC before the session ends, so unloading your regular mod does not unload its vendor, and reloading re-uses the resident copy. That is why a reloaded mod still sees the same event types.


```json
// MyFirstMod.Events/mod.manifest.json — the shared mod. No entryAssembly/entryType.
{ "manifestVersion": "3", "id": "com.example.myfirstmod.events",
  "name": "MyFirstMod Shared Events", "version": "1.0.0", "author": "You", "kind": "shared" }
```

```csharp
// MyFirstMod.Events/ItemBlessedEvent.cs
using DualFrontier.Contracts.Core;
namespace MyFirstMod.Events;

public sealed record ItemBlessedEvent(EntityId ItemId) : IEvent;
```

The regular mod references the shared project with `Private=false`, exactly as the test fixtures do (`Fixture.PublisherMod.csproj:13-15`, `Fixture.SubscriberMod.csproj:13-15`):

```xml
<ProjectReference Include="..\MyFirstMod.Events\MyFirstMod.Events.csproj">
  <Private>false</Private>
</ProjectReference>
```

Different reason than the old guide gave for the `Contracts` reference (every project under `mods/` sets `Private=false` on `Contracts` too, so no mod folder carries a second copy of it). For a shared-mod reference specifically, `Private=false` stops your build bundling a redundant copy into your own output folder — a copy that, if ever loaded instead of the shared ALC's, hands you a different `Type` for the "same" event and silently breaks `Subscribe`/`Publish` matching.

```csharp
// MyFirstMod/MyFirstMod.cs
using DualFrontier.Contracts.Modding;
using MyFirstMod.Events;
namespace MyFirstMod;

public sealed class MyFirstMod : IMod
{
    public void Initialize(IModApi api) => api.Subscribe<ItemBlessedEvent>(OnItemBlessed);
    public void Unload() { /* subscription removed automatically — §11 */ }
    private void OnItemBlessed(ItemBlessedEvent e) { /* ... */ }
}
```

## 10. Step-by-step: your first mod

1. **Shared-events project** (skip if you only consume events another mod already vends): `dotnet new classlib -n MyFirstMod.Events -f net10.0`, reference only `DualFrontier.Contracts`, set `<AssemblyName>` to the mod id, add your event type(s), `"kind": "shared"` manifest (§9).
2. **Mod project**: `dotnet new classlib -n MyFirstMod -f net10.0`. Reference `DualFrontier.Contracts` and, if used, the shared-events project with `Private=false`.
3. **Write the `IMod` implementation** — as in §9.
4. **Write `mod.manifest.json`** — `manifestVersion: "3"`, `apiVersion` with a caret range, the shared mod in `dependencies`, and `capabilities.required` naming every event you publish/subscribe under its owner (§7).
5. **Build and place in `mods/com.example.myfirstmod/`** (and `mods/com.example.myfirstmod.events/` if used) — each directory holds its built `.dll` alongside its `mod.manifest.json`.
6. **List the ids in `rootMods` of `game.manifest.json` and launch the game.** The Launcher loads that set, the shared mod included, from the distribution root's `mods/` directory once at boot, and refuses to start if one of them fails. Nothing else is loaded at the start. A mod that lies in `mods/` and is not listed is switched on in the mod menu (F10), until the game is closed; it can be switched off again when its manifest says `hotReload: true` (MOD_OS_ARCHITECTURE.md §9.2).

## 11. Unload and reload

`IMod.Unload` must release everything your mod holds; event subscriptions registered via `Subscribe<T>` are removed automatically as part of the unload chain (`RestrictedModApi.UnsubscribeAll`) — no need to track and unsubscribe yourself. Path β managed-component data does not survive a reload — it lives in a per-mod store collected with the `AssemblyLoadContext`.

**Take back only what this instance gave.** A new version of your mod is started BESIDE the old one, and only when all of it has worked is the old one let go (MOD_OS_ARCHITECTURE.md §9.2). So:

- `Initialize` of the new version runs BEFORE `OnDispose` and `IMod.Unload` of the old one.
- `OnDispose` of a version that was refused runs while the old one goes on.

If your system paints the scene, remember whether THIS instance has painted, and clear the tint in `OnDispose` only then (`WeatherPresentationSystem` in `mods/DualFrontier.Mod.Weather`). What the old version takes back is gone for the new one too, so set such a thing at the first `Tick` or on an event, not in `Initialize`. A synchronous event that you publish in `Initialize` also reaches the handlers of the old version.

When the new version is refused, the old one runs on with its state. What the systems and seeders of the refused one wrote into the world stays there, so a seeder has to look whether its entities exist already.

**You may build over your mod while the game runs.** The game reads your `.dll` once, when it loads the mod, and keeps no hold of the file. Mark the mod in the mod menu with R and press Apply, or switch it off, apply, and switch it on again, and the new version runs; when it does not start, a reload leaves the old one running. While the menu is open it marks a mod as a new version when other bytes lie there, and reads the manifests again then: a dependency that is new in yours shows before you apply. Whenever your mod is loaded, by a reload or by a switch on, every running mod that names yours as a dependency, an optional one too, is loaded anew with it; if one of them says `hotReload: false`, neither goes while the game runs. When `OnDispose` or `IMod.Unload` of the old version throws, the unload goes on, the menu says that something of your mod may have stayed, and the log of the engine has the text of the exception. Put the `.pdb` of the same build beside the `.dll`, or embed the symbols, and the stack trace of a fault has your lines. Two limits: a shared mod stays as it was loaded until the game is started again (§9), and your assembly does not know where it lies. `Assembly.Location` is empty, and `IModApi` offers no way to the folder of your mod, so embed what the code needs as a resource of the assembly.

The exact unload sequence — order, atomic vs. best-effort, timeout behavior — is normative content owned by [MOD_OS_ARCHITECTURE](./MOD_OS_ARCHITECTURE.md); this guide does not restate it, so the two documents cannot drift the way the old MODDING/MOD_PIPELINE/ISOLATION trio did. Practical takeaway: don't leave a reference to your mod's types in another mod's static field — `AssemblyLoadContext.Unload` is collaborative, and a stray external reference is what keeps an assembly pinned after the chain runs.

## Cross-references

| Doc | Relation | Note |
|---|---|---|
| [MOD_OS_ARCHITECTURE](./MOD_OS_ARCHITECTURE.md) | defers-to | Manifest/capability grammar, ALC isolation, unload/reload chain, fault handling — normative for everything this guide demonstrates. |
| [CONTRACTS](./CONTRACTS.md) | defers-to | Canonical `IModApi`/`IModContract` surface and the bus list `Publish`/`Subscribe` route through. |
| [ARCHITECTURE](./ARCHITECTURE.md) | cites | Layer map; the "mods reference only Contracts" row this guide demonstrates in practice. |
| [FIELDS](./FIELDS.md) | cites | `RawTileField<T>` storage backing `IModFieldApi`, when wired. |
| [EVENT_BUS](./EVENT_BUS.md) | cites | Bus tiers (`fast`/`normal`/`background`) that capability tokens and `[EventTier]` name. |

## Amendment protocol

This guide changes freely under normal review — it carries no independent law, so an edit never requires ratification. Post-ratification, edits need only a spot-check that examples still compile; only MOD_OS_ARCHITECTURE.md/CONTRACTS.md changes require re-verifying this doc's examples.

## Change history

| Version | Date | Change |
|---|---|---|
| **1.2.1** | 2026-12-24 | **PATCH -- UI_2B1.** The shared context lasts as long as the session, no longer. |
| **1.2.0** | 2026-12-24 | **MINOR -- UI_2A.** §6: the field `description`. §3.1: the one context a system may keep. §11: a new version starts beside the old one, what `OnDispose` may take back, who is loaded anew along, and when the menu reads your manifest. |
| **1.1.5** | 2026-12-23 | **PATCH -- UI_1.** §10: a mod that is not listed is switched on in the mod menu. §6: what a `version` is. §2, §4 and §11: an author may build over a mod while the game runs, and a mod does not know its folder. |
| **1.1.4** | 2026-12-23 | **PATCH -- GRAPH_B.** The table of what a mod may do: a system touches only the components it declares. Where a system may touch a component. |
| **1.1.3** | 2026-12-23 | **PATCH -- GRAPH_A.** §6: what a legal mod id is; a tilde in a version is refused. §6: what happens to types that do not load. |
| **1.1.2** | 2026-12-22 | **PATCH -- LEDGER_1.** The bare contracts version is read as a caret constraint. §3 says when a registration is accepted, and §6 that an id names one mod and that a conflict of `replaces` counts active mods. Line numbers into source files that moved are gone; files and members are named. |
| **1.1.1** | 2026-12-22 | **PATCH -- REV_5A (CORPUS_REVISION_1).** The examples match the present SDK: the shared-event record carries no bus attribute (none exists), the manifest example declares `apiVersion` `^2.0.0` and an owner-namespaced token with its shared dependency, section 3 lists every `IModApi` member and the owner-namespaced gate, sections 1 and 9 state what the shipped projects reference, and section 10 names the shared assembly by its mod id and loads a mod through `rootMods`. |
| **1.1.0** | 2026-08-20 | **MINOR — W3_WEATHER_SLICE C8.** NEW §3.1 documents `ISystemContext` for mod AUTHORS (the per-tick surface, the W3 entity lifecycle and `SetAmbientTint`, and the hold-the-id / do-not-hold-the-context split). §7 gains the two capability rules W3 made real: declaring ANY token opts a mod into strict enforcement of all of them, and cross-owner tokens name the OWNING shared mod rather than `kernel`, with dependency and capability doing different jobs. §9 records the shipped Weather pair as the copyable reference and the three shape mistakes that break a first attempt (assembly name, `Private=false`, shared-mod session lifetime). EVT-2026-08-20-W3_WEATHER_SLICE. |
| 0.1.1 | 2026-07-17 | HALT-1-ratified review corrections (CORPUS_CLOSURE_INVERSION_B, D1 R2-9..R2-14): apiVersion census corrected 7→6-of-7 (Example omits it); v1-field characterization corrected to code truth (parser strips `^`/`~`, gate is floor-within-major — no exact pin); `*Event*` census gains `IEventBus.cs`; fixture anchor `:9`→`:11`; TechArch 11.8 naming anchor `:16-20`→`:10`; §7 regex restored verbatim (both `?:` non-capturing markers). |
| 0.1.0 (this doc) | 2026-07-15 | Corpus rework: reclassified guide/non-normative; manifest examples corrected to the real v3 schema (`apiVersion`/`requiresContractsVersion` dual path, `dependencies[].optional`, no `optionalDependencies`); quickstart replaced with the verified shared-mod pattern; ALC "refusal list" corrected to the actual compile-time-reference-surface model; unload/reload deferred to MOD_OS_ARCHITECTURE.md. |
| 1.1 | pre-rework | Last state of predecessor `DOC-A-MODDING` (see historical/). |