---
register_id: DOC-F-TOOLS-BRIEFS
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-XX
last_modified: 2026-12-22
content_language: en
next_review_due: null
title: Tools briefs module
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-22
last_review_event: 'REV_5B: rewritten in the short module-document form against the code.'
reviewer: Crystalka
---

# tools/briefs

The execution briefs of past and current cascades. A brief is the specification of one cascade:
its facts, deliverables, writer specifications and halt conditions. When a change needs none:
[DEVELOPMENT_SYSTEM](/docs/methodology/DEVELOPMENT_SYSTEM.md) section 4; what a brief carries:
section 3.3; its form:
[BRIEF_TEMPLATE](/docs/methodology/BRIEF_TEMPLATE.md).

## Boundaries

- A brief cites standing documents and does not restate them. It is not a source of law: where
  a standing document and a brief differ, the standing document wins.
- An EXECUTED brief is a frozen record. Only "Lessons learned" may be appended
  ([FRAMEWORK](/docs/governance/FRAMEWORK.md) section 3). A wrong fact found later goes to the
  [ledger](/docs/LEDGER.md), not into the brief.

## What the files do not show

- A brief's paths and names were true when it was written. Do not repair them, and do not
  take them as the current tree.
- The state of a brief is the `lifecycle` field of its frontmatter, not its name or its text.
- The folder also holds records that are not briefs, and `historical/` holds briefs that were
  superseded or deprecated.
