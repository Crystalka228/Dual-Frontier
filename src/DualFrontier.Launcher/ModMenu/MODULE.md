---
register_id: DOC-F-SRC-LAUNCHER-MODMENU
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: '2026-12-23'
last_modified: '2026-12-24'
content_language: en
next_review_due: null
title: Launcher mod menu module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-24'
last_review_event: 'UI_2A 2026-12-24: the key and the button of a restart, the description, what a refusal leaves, what a disk that changes under the choice does.'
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
| `ModMenuPainter`, `DetailsPainter`, `MenuStyle` | how it looks |
| `ModWords`, `ChangeWords` | reasons, faults and changes in sentences |
| `MenuTexts`, `EnglishTexts`, `RussianTexts` | every text of the engine, one table for each language |
| `GameNotices` | what stands over the game while the menu is closed |

## What the code does not show

- **A text is added in both tables**, and gets its place in `MenuTextsTests`, which measures it with the fonts of the
  game. A text with a number has its forms behind each other: one and many in English; those of 1, 2 and 5 in Russian.
- **What an exception, a validator or the disk says is not translated.** It stands below the words of the menu, in a
  quieter colour. The whole of it is in the log.
- **The reason beside a switch that cannot be used is never missing**, because the list points to it. When the details
  have no room, the description of the mod gets shorter first, down to three lines, then the text of others, then the
  facts go, then the remarks, and then the reasons but for the weightiest, which end with how many more there are.
  Only after that the description gets down to one line. `DetailsPainter.ShareTheRoom` holds the order.
- **The language** is that of the system: Russian for a system in Russian, Ukrainian or Belarusian, English
  otherwise. The variable `DUALFRONTIER_LANGUAGE` of the environment (`ru` or `en`) goes before it.
- The picture is made anew when `ModMenuController.Revision` or something the player did has changed it, and in every
  frame while a transition runs. Otherwise a frame costs a few comparisons and no memory: a drawing goes through
  lists by number, because an enumerator of an interface lies on the heap.
- A transition delays nothing. `Transition.Seconds` is the length of all of them, and 0 turns them off.
- A commit that went well closes the menu and lets the game go on, so its result stands over the game for some seconds.
  A refused one leaves the menu open at the first mod that was refused. What ran goes on running, but for the mods at
  fault: the footer names what is off and which mods run on in the version from before, above what Apply would do now,
  and the notice says what is off again when the player leaves.
- A refused restart is not a refused switch-on. The row of a mod that runs on still says that it runs, the box says
  that the restart was refused, and the advice names R, which takes the mark away, unless a chosen mod counts on the new
  version. When new code had already started, the footer says that the mods are as before and does not say that nothing
  was changed, because the world may hold what that code wrote: that of a new version, of a mod that was off, or of both.
- An error of the pipeline can name a mod that is no part of the change. It stands at the mods that the commit was to
  bring in and that need that one: they are what the player can turn off again. Where none needs it, no row is refused and
  the footer gives the reason, because the others can be applied as they are. Only an error that names no mod stands at all.
- The disk can forbid what is chosen already (`EditableModInfo.LoadObstacles`). The mark stays and Apply can be pressed;
  what stands in the way is a remark in the details, and in the footer while the row is selected. There it goes before
  what an earlier key had to say, and gives way to the answer of a later one.
- A sentence that sends the player to another mod is true only when that one says something. So `ModWords` gives the
  reason at a mod that holds another one also when no newer version of it lies on the disk.
- The question about others ends when the disk has changed what its answer would do. It has no words for that: the row
  shows what is so now. Of the others, those that run restart and those that are off turn on, each with a sentence of its
  own; `ModMenuScreen.PartsOf` is the one place that tells them apart.
- When a question has gone, the buttons and the keys that press them rest for a moment (`ButtonsRest`): the second half
  of a double click must not press what stands there next.
- Nothing keeps a choice over a new start of the program. The menu says so beside Apply, where the words of the last
  switch leave it room, and always in the result.
- R, and the button below the details, mark a running mod to be loaded anew; Apply does it, and nothing before. A mod
  that may not be loaded anew says why. The button is there for every running regular mod, also one that may not, so
  that the answer can be asked for; a library has none and is loaded with a new scene.
- The colours are those of a design in sRGB. What is translucent needs a value of its own, because the card mixes
  light: `MenuStyle.Dim` is 0.92 where a browser has 0.78.
- Enter, Space, R, Tab, Esc and F10 act once for each press, also when the key is held. During a commit nothing but the
  selection moves.
- The mark of a fault goes when a list with the fault in it was drawn, and not with the press of F10: the list comes
  when the tick in progress has ended. The faults the player has seen are known by mod and tick, because a mod can
  come back and fault again.
- A closed menu hears of no pointer and no size of the window. It asks for the size when it needs it, and points at
  nothing until the pointer moves.

## Tests

`tests/DualFrontier.Modding.Tests/Screen`, over the real controller and without a window. `Scenes` holds every state
of the menu by name, each reached as a player reaches it: a new state belongs there, and `ScenesTests` then measures
it in both languages and several windows. `Published/MenuTests` of
[the distribution](../../../distribution/MODULE.md) uses the menu in the published game and compares pictures.
