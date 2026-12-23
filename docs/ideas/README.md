# docs/ideas — Ideas Bank index

*This folder contains Category I idea documents (Tier 5 Speculative per A'.4.5 governance framework).*

*No idea file is here yet. An idea written here is its own `.md` file, a Category I Tier 5 document.*

*Top-level [IDEAS_RESERVOIR.md](../IDEAS_RESERVOIR.md) remains the project-wide index pointing into this folder.*

---

## Purpose

The Ideas Bank captures speculative proposals, brainstorming output, shelved alternatives, and future-feature what-ifs. Friction-free brainstorming surface; nothing here is authoritative.

**Tier 5 properties** (per FRAMEWORK.md §3.2.5):
- No scheduled review cadence — ideas don't go STALE
- Allowed lifecycle: Draft, Live, DEPRECATED, SUPERSEDED (no STALE state)
- Approval gate for entry: none
- Approval gate for promotion out: architectural deliberation milestone

## Promotion path

When an idea matures into an architectural commitment:
1. Deliberation milestone surfaces (analog A'.0.7, K-L3.1)
2. If accepted: Category A spec drafted in `docs/architecture/`; idea entry transitions to SUPERSEDED with cross-reference to resulting spec
3. If rejected: idea transitions to DEPRECATED with rationale

## Authoring

New idea: `docs/ideas/<slug>.md` (kebab-case slug). Register ID `DOC-I-<SLUG_UPPER>`. Write its frontmatter by hand (FRAMEWORK.md §14.3); `sync` of `tools/DualFrontier.Governance` derives the register from it.

## See also

- [docs/governance/FRAMEWORK.md](../governance/FRAMEWORK.md) §3 classification model
- [docs/IDEAS_RESERVOIR.md](../IDEAS_RESERVOIR.md) project-wide index (Category C Tier 2)
- [docs/governance/REGISTER.yaml](../governance/REGISTER.yaml) the register, derived from frontmatter

---
register_id: DOC-G-IDEAS_README
project: Dual Frontier
category: G
tier: 2
lifecycle: Live
owner: Crystalka
version: 1.0
first_authored: 2026-05-12
last_modified: 2026-12-22
content_language: en
next_review_due: 2027-Q3
title: docs/ideas — Ideas Bank index
last_modified_commit: 8ee27fe
review_cadence: on-closure+quarterly
last_review_event: 'REV_6 (CORPUS_REVISION_1) 2026-12-22: reviewed against the tree; the folder holds no idea file, and the tier section, the tool and the register are named correctly.'
last_review_date: 2026-12-22
reviewer: Crystalka
---
