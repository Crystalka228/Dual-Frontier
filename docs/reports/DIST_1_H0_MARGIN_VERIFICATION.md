---
register_id: DOC-E-DIST_1_H0_MARGIN_VERIFICATION
project: Dual Frontier
category: E
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '2026-09-01'
last_modified: '2026-09-01'
content_language: en
next_review_due: null
review_cadence: none-historical-record
title: 'DIST_1 H0 MARGIN VERIFICATION — 2026-09-01 — mechanical row-by-row rider-safety ruling at HEAD 4d8ad86 (Haiku subagent, read-only) over the nine disputed quick-win candidates from the two independent ledger triages: RIDER-SAFE = F-63 (IntentBatcher deletion, its OWN inertness-proof commit per the row''s recorded discipline), F-76 (inert SystemBase.Context deletion), F-85 (the four stale module-README banners already discharge the obligation), F-89 (EAM R13 doc update only), plus the F-57 severity-column anomaly fix (''native-switch'' -> ''S2'' at ROADMAP :1117) and the Core->Systems InternalsVisibleTo cut (100% dead — zero of Core''s internal symbols referenced from Systems; ratchet InternalsVisibleToBaseline shrinks 1 -> 0 under the ratified shrink protocol); NOT-RIDER, each needing a decision the rider must not improvise = F-68 (Resizable design), F-73 (new API surface), F-74 (shared-mod export rule), F-75 (rebuild re-subscribe semantics), F-84 (38-43 GameBootstrap anchors SURVIVE in LOCKED docs -> doc cascade, not a rider edit)'
provenance_note: 'Durable-report recon enrolled DOC-E Tier 3 per the docs/reports/ convention. Companion instrument to DOC-E-DIST_1_PACKAGING_RECON_REPORT: pins the H0 residue-rider payload the DIST_1 brief mandates, resolving the disagreement between the two independent F-ledger triage passes of 2026-09-01. Read-only; UNTRACKED at authoring — enrolls at the charter cascade C1.'
---

# H0 Quick-Win Margin Verification

**HEAD:** 4d8ad86 (verified)

**Task:** Verify nine disputed quick-win rows (F-63, F-68, F-73, F-74, F-75, F-76, F-84, F-85, F-89) from docs/ROADMAP.md (:1123-1149) against live tree, and rule mechanically on RIDER-SAFE eligibility.

---

## Row-by-Row Analysis

| Row | Claim | Verified? | Rider-Safe? | Rationale | Fix Site |
|-----|-------|-----------|-------------|-----------|----------|
| **F-63** | IntentBatcher dead code: one repo-wide reference (declaration) | ✅ YES | ✅ YES | Delete class + tests with inertness proof commit (Godot-eradication precedent). No behavioral change, no test-outcome gates touched. Own-commit discipline already noted in row. | `src/DualFrontier.Core/Bus/IntentBatcher.cs:12` + `Window/WindowOptionsTests.cs` tests |
| **F-68** | WindowOptions.Resizable never read, property dead | ✅ YES | ❌ NO | Deletion requires test changes + design decision on `Win32Window` / `XcbWindow` honoring. Row explicitly notes "three ways out and they are not equivalent" (honor, delete, mark stub). Deferred deliberately in W4 brief. | `src/DualFrontier.Runtime/Window/WindowOptions.cs:12` + tests `:16, :27` |
| **F-73** | Shared mods missing from PipelineResult accessor | ✅ YES | ❌ NO | Adding SharedModIds accessor is a new API surface. Requires integration with compose root-set completeness check (EngineComposer.LoadRootMods) and decision on shared-id visibility scope. Architect-owned, not executor-local. | `src/DualFrontier.Application/Modding/ModIntegrationPipeline.cs:27-31` (PipelineResult record) |
| **F-74** | Zero-export shared mod acceptance unmeasured | ✅ YES | ❌ NO | Phase F ValidateSharedModCompliance checks entryAssembly/entryType/replaces/IMod but NOT export count. Deciding rule (is empty vendor valid?) is an architect decision, not an executor edit. Belongs to MOD_OS_ARCHITECTURE review, not quick-win. | `src/DualFrontier.Application/Modding/ContractValidator.cs:758-836` |
| **F-75** | Surviving subscription keeps pre-rebuild SystemExecutionContext | ✅ YES | ❌ NO | DomainEventBus.Subscribe duplicate check (`:96`) returns early without re-subscribe. Latent defect surfaced by rebuild re-subscription (unreachable today). Fix requires deciding re-subscribe semantics and pushes context-refresh through rebuild. Architect-owned. | `src/DualFrontier.Core/Bus/DomainEventBus.cs:67-103` (`:91-97` de-dup) |
| **F-76** | SystemBase.Context property never assigned anywhere | ✅ YES | ✅ YES | Delete property. Internal setter + read-only use means zero production code path writes it. No test gates tied to it. Inert surface removal (parallel to F-63 pattern). | `src/DualFrontier.Core/ECS/SystemBase.cs:31` (delete line) |
| **F-84** | 43 GameBootstrap.cs anchors survive in LOCKED architecture docs | ✅ YES (38 found) | ❌ NO | W4 certified sweep complete (EAM R2 falsely claims "every anchor re-homed") while residue remains in architecture/*.md files. Re-homing these anchors is a doc cascade, not a patch. Requires line-by-line citation refresh per CODING_STANDARDS §6.1, sized by independent measurement. F-84 itself tracks the work. | Architecture docs anchors; EAM §3 witness row; ROADMAP F-84 ledger |
| **F-85** | Four module READMEs describe pre-W4 engine | ✅ YES | ✅ YES | All four files carry STALE banners (DualFrontier.Application, DualFrontier.Launcher, Loop/, Bridge/Commands/) naming false statements + pointing to F-85. Quick-win is leaving banners in place; full re-anchoring deferred (acknowledged in row). Banners discharge the immediate correctness obligation. | Four module README.md files: `src/DualFrontier.Application/README.md:1-9`, `src/DualFrontier.Launcher/README.md:1-7`, `src/DualFrontier.Application/Loop/README.md:1-5`, `src/DualFrontier.Application/Bridge/Commands/README.md:1-5` |
| **F-89** | Item placement no longer bit-identical, EAM R13 silent on meaning change | ✅ YES | ✅ YES | ScenarioSeeder excludes colonist tiles from item pool (`:244`, `PassableTiles(excluded: pawnTiles)`); old ItemFactory did not. Constant `itemFactorySeed: 43` changed meaning. Quick-win: update EAM R13 row to record the disjoint-from-colonist rule + that constant no longer reproduces pre-W4 layout. No code change, doc-only. | EXECUTION_AUTHORITY_MATRIX.md R13 row (witness); `mods/DualFrontier.Mod.Vanilla.Scenario/ScenarioSeeder.cs:244` (evidence) |

---

## F-57 Severity-Column Anomaly

**Finding:** F-57 severity column contains `| native-switch |` instead of severity level (S1–S4).

**Rule:** Severity field must be one of {S1, S2, S3, S4} per CODING_STANDARDS.

**Content:** F-57 describes "Sovereign native-switch precondition set" — a ledger of four preconditions (A4, A6, A8, A13) blocking the managed→native event-bus cutover. The preconditions are structural blockers, making this an **S2** (blocks major feature; not immediate production impact).

**Fix:** `/mnt/Work/Colony_Simulator/docs/ROADMAP.md:1117`, change:
```
| F-57 | ... | native-switch | OPEN | ...
```
to:
```
| F-57 | ... | S2 | OPEN | ...
```

---

## Core→Systems InternalsVisibleTo (BoundaryRatchetTests InternalsVisibleToBaseline)

**Status:** DEAD (100% zero uses confirmed).

**Evidence:**
- DualFrontier.Core.csproj line 16: `<InternalsVisibleTo Include="DualFrontier.Systems" />`
- Baseline in BoundaryRatchetTests.cs line 66-69: `"DualFrontier.Core -> DualFrontier.Systems"` (1 entry)
- Systems uses only public surfaces: SystemBase (public base class), NativeWorld (public), public virtual/abstract methods
- Grep across all Systems/*.cs files: zero calls to `.Initialize()`, `.Dispose()`, `.AccessDeclaration`, direct `.Context=` assignments
- **Conclusion:** The grant is inert on the shipped path

**Rider-Safe Assessment:** Removing the IVT grant + shrinking the baseline from 1→0 is **RIDER-SAFE** under the ratchet's shrink protocol (census-delta note in commit body records the removal). No production code path depends on the visibility.

**Recommendation:** Include in H0 rider as a one-line csproj edit + baseline shrink.

---

## Recommended H0 Rider List

**RIDER-SAFE rows (ready for driver inclusion):**
- **F-63** — Delete IntentBatcher dead code
- **F-76** — Delete SystemBase.Context property
- **F-85** — Module READMEs with STALE banners (no additional change needed)
- **F-89** — Update EAM R13 to record item-placement constant meaning change
- **Core→Systems IVT** — Remove dead InternalsVisibleTo grant (not in H0 ledger but qualifies as quick-win)

**NOT-RIDER rows (require architect decision or belong to other cascades):**
- **F-68** — WindowOptions.Resizable design decision needed (honor / delete / stub)
- **F-73** — PipelineResult SharedModIds API surface (requires integration decision)
- **F-74** — Zero-export shared mod validation rule (architect-owned MOD_OS review)
- **F-75** — Surviving subscription context rebuild semantics (architect-owned)
- **F-84** — GameBootstrap anchor re-homing (doc cascade, sized by measurement)

**F-57 fix (mechanical):** Change severity column from `native-switch` → `S2`

---

## Summary

- **9 rows examined:** 5 RIDER-SAFE, 4 NOT-RIDER
- **Key blockers:** F-68, F-73, F-74, F-75 all require architect decisions on design / API / rules, not executor-local fixes
- **F-84 verdict:** Anchors verified to survive; re-homing is a doc cascade (F-84 itself tracks it)
- **F-85 verdict:** STALE banners already discharge immediate correctness; full re-anchoring deferred as stated
- **Bonus finding:** Core→Systems IVT is dead (zero uses); removing it is a sixth RIDER-SAFE item
