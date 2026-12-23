---
register_id: DOC-F-SRC-LAUNCHER-MODMENU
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
title: Launcher mod menu module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-23'
last_review_event: 'UI_1 2026-12-23: written with the module.'
---

# DualFrontier.Launcher / ModMenu

## Purpose

What the player sees of the mods: the menu that F10 opens over the running game, the notice of what a change has
done, and the mark that a mod has stopped.

## Boundaries

- The menu decides nothing about mods. `ModMenuController` says what is there, what may be switched and why not
  ([Modding](../../DualFrontier.Application/Modding/README.md)); the menu turns that into pictures and words, and keys
  and clicks into calls. It names no mod.
- It is a screen of the engine and no mod, because it has to work when no mod does.
- It draws on `IUiCanvas` and knows nothing of Vulkan ([Runtime](../../DualFrontier.Runtime/MODULE.md)).

| Part | What it does |
| ---- | ------------ |
| `ModMenuScreen` | keys, mouse and time; makes a `MenuPicture` out of the controller |
| `MenuPicture`, `MenuList`, `MenuDetails` | what is to be seen, as texts and numbers |
| `MenuLayout` | where it lies; the painter and the mouse ask the same numbers |
| `ModMenuPainter`, `MenuStyle` | how it looks |
| `ModWords`, `ChangeWords` | reasons, faults and changes in sentences |
| `MenuTexts`, `EnglishTexts`, `RussianTexts` | every text of the engine, one table for each language |
| `GameNotices` | what stands over the game while the menu is closed |

## What the code does not show

- **A text is added in both tables**, and gets its place in `MenuTextsTests`, which measures it with the fonts of the
  game. A text with a number has its forms behind each other: one and many in English; those of 1, 2 and 5 in Russian.
- **What an exception, a validator or the disk says is not translated.** It stands below the words of the menu, in a
  quieter colour, and gives way when there is no room. The whole of it is in the log.
- **The language** is that of the system: Russian for a system in Russian, Ukrainian or Belarusian, English
  otherwise. The variable `DUALFRONTIER_LANGUAGE` of the environment (`ru` or `en`) goes before it.
- The picture is made anew when `ModMenuController.Revision` or something the player did has changed it, and in every
  frame while a transition runs. Otherwise a frame costs a few comparisons and no memory: a drawing goes through
  lists by number, because an enumerator of an interface lies on the heap.
- A transition delays nothing. `Transition.Seconds` is the length of all of them, and 0 turns them off.
- A commit that went well closes the menu and lets the game go on, so its result stands over the game for some seconds.
  A refused one leaves the menu open at the first mod that was refused.
- Nothing keeps a choice over a restart. The menu says so beside Apply, where the words of the last switch leave it
  room, and always in the result.
- The controller can reload a running mod, and the menu offers it nowhere: it serves authors and not players. A mod at
  fault that is switched on again is loaded anew all the same.
- The colours are those of a design in sRGB. What is translucent needs a value of its own, because the card mixes
  light: `MenuStyle.Dim` is 0.92 where a browser has 0.78.
- Enter, Space, Tab, Esc and F10 act once for each press, also when the key is held. During a commit nothing but the
  selection moves.
- The mark of a fault goes when the menu is opened. The faults the player has seen are known by mod and tick, because
  a mod can come back and fault again.
- A closed menu hears of no pointer and no size of the window. It asks for the size when it needs it, and points at
  nothing until the pointer moves.

## Tests

`tests/DualFrontier.Modding.Tests/Screen`, over the real controller and without a window. `Scenes` holds every state
of the menu by name, each reached as a player reaches it: a new state belongs there, and `ScenesTests` then measures
it in both languages and several windows. `Published/MenuTests` of
[the distribution](../../../distribution/MODULE.md) uses the menu in the published game and compares pictures.
