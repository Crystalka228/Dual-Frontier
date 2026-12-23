---
register_id: DOC-F-TOOLS-FONT_ATLAS
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: '2026-12-23'
last_modified: '2026-12-23'
content_language: en
next_review_due: null
title: Font atlas tool module
review_cadence: on-source-commit+quarterly
last_review_date: '2026-12-23'
last_review_event: 'UI_1 2026-12-23: written with the tool.'
reviewer: Crystalka
---

# tools/font-atlas

## Purpose

Bakes `assets/fonts/ui.dfatlas`, the glyphs the game draws text with, out of the fonts in `fonts/`. The
result is committed, so nobody needs this tool to build or to play the game.

## Boundaries

- No part of the game. Between the two stands the file alone: `bake_atlas.py` writes it, and `UiAtlas` with
  `UiFace` in `DualFrontier.Runtime` reads it. Both name its version; a change of the layout raises it in both.
- The faces and their order are those of the enumeration `UiFont`. The characters are named in the script.

## Commands

From the root of the repository:

| Command | Result |
| ------- | ------ |
| `python3 -I tools/font-atlas/bake_atlas.py` | writes the atlas; takes about a minute |
| `python3 -I tools/font-atlas/bake_atlas.py --check` | writes nothing; exit code 1 when the committed file is another one |
| `--preview FILE.png` with either | also writes the texels as a picture |

It needs Python with NumPy and Pillow, and Pillow with raqm. The committed file was made with Python 3.14.4,
NumPy 2.3.5, Pillow 12.1.1, FreeType 2.14.2 and raqm 0.10.4. Other versions may draw an outline a little
differently or pack the file in other bytes: then `--check` fails, and `--preview` shows whether it matters.

## What the code does not show

- A texel holds the distance to the outline and not a shade, so one size serves all sizes of text. What is
  larger than the size in the atlas loses sharp corners.
- The title faces have capitals only, and small letters lead to them: the small Cyrillic de of Tektur reads as a
  Latin g. A character that a font does not have comes from Plex Mono, as the arrows of Exo 2 do.
- The first glyph of every face is an empty box, for a character no face has; all such characters in a row are one
  box.
- Kerning is kept by classes: letters whose rows are the same share one, which loses nothing.

## Fonts

| Files | Font | Licence |
| ----- | ---- | ------- |
| `Tektur.ttf` | Tektur, variable | `Tektur-OFL.txt` |
| `Exo2.ttf` | Exo 2, variable | `Exo2-OFL.txt` |
| `PlexMono-Regular.ttf`, `PlexMono-Medium.ttf` | IBM Plex Mono | `PlexMono-OFL.txt` |

All are under the SIL Open Font License 1.1, from the repository google/fonts, unchanged. The atlas is made of
them, so the published game carries the three texts beside it (`distribution/DualFrontier.Distribution.csproj`).
A font that is added needs its text here, and the list of the published files gets it.

## Tests

`UiAtlasTests` and `UiFontsTests` in `tests/DualFrontier.Runtime.Tests`: every face has the characters the game
writes, and a damaged file is refused. That the committed file comes from this script is `--check`, run by hand:
the suite has no Python.
