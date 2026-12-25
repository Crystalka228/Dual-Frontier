# DualFrontier.DevBridge

## Purpose
The development bridge inside a running engine: a socket through which a tool asks for the state of the
engine, steps the simulation, takes a picture of the window and sends keys and the mouse. It exists for development and is in
no normal build.

## Boundaries
- What is said over the socket is `native/DualFrontier.Core.Native/include/df_devbridge.h` and nothing
  else; the rules around it are
  [IDENTITY_AND_ABI_CONTRACT](../../docs/architecture/IDENTITY_AND_ABI_CONTRACT.md) section 3.7.
- An engine assembly. It references Contracts, Core.Interop and Application, no game assembly and not
  the graphics runtime: the Launcher answers for the window through `IBridgeScreen`.
- It changes the engine only where an operation says so: the pause, a step, the camera, keys and
  the mouse, the end.

## How to start it
- Build with `-p:DevBridge=true`
  ([DEVELOPMENT_HYGIENE](../../docs/methodology/DEVELOPMENT_HYGIENE.md) section 3). Without the property
  this project does not build, and the solution leaves it out.
- `DualFrontier.Launcher --dev-bridge=<path>` makes the socket at that path; `--dev-bridge-paused` holds the
  simulation ahead of its first tick. `--dev-bridge-menu` starts in the main menu, with no scene; the Launcher has no such
  menu and refuses the flag. Any other argument, or half a flag, ends the start with a sentence
  and exit code 2. A bridge build without the flag runs as a normal one.

## What the code does not show
- The host lives as long as the process, and scenes come and go under it: `Attach` before the loop of a session
  starts, `Detach` before the session is closed, both on the main thread. When `Detach` returns, no reading thread looks
  at the scene or posts to its loop. What its simulation thread has begun runs on to the fence and is answered.
- Without a scene the status, the log, pictures, keys and the mouse work, and every request for the simulation
  is refused with a sentence. So is one that waited when its scene ended.
- No tool is served before the first turn of the first scene, unless the engine starts in its menu. A first scene
  that ends without a turn, because its start failed, lets the tools in as well.
- What a request holds of a scene lies in the frame of a method that is never inlined. In the frame of the loop that
  reads messages it would keep an ended session for as long as a tool is silent.
- The directory of the socket must be private (mode 0700). A missing one is made so, any other is
  refused. A socket that a dead engine left is replaced; a file that is no socket is never removed.
- One tool at a time. A second connection is closed at once, and the place is free as soon as the first
  tool has closed its end, even with requests still unread in the pipe. Closing only the sending half
  counts as leaving once everything sent before has been read.
- **The pause outlives the connection.** A command line attaches anew for every call, so an engine paused
  by one call must still stand still for the next. A tool that wants the engine to run on resumes it
  before it leaves. It outlives the scene too: held at the end of one, it holds the next ahead of its first tick.
- What a tool has asked and no thread has begun when it leaves is dropped. What has begun, such as a step,
  runs to its end without a reply.
- A request waits 10 seconds for its thread, then it is dropped and answered as pending. A step of many
  ticks can take longer than that and holds up the requests for the simulation behind it.
- **A picture** gets the next frame, and what is asked behind it is done after that frame. A frame that is lost,
  as while the window changes its size, gives none: the picture then waits for another one, for the same
  10 seconds in all, and everything but a second picture passes it. The tick beside
  it belongs to the scene it shows, not to one that ended before that frame.
- **Input** goes through the queue of the window and is taken before the reply; an event that no screen takes is
  dropped and counted. Its line in the log is out before the reply too.
- The focus of the window is not followed while the bridge is open.
- A window of more than 16,777,208 pixels has no picture, because it would not fit into one message. The
  request is refused before any memory is taken.
- **A tick that throws ends the process**, also inside a step. That step gets no reply, so the tool sees the
  connection end and reads the rest from the exit code. Any other throw is a reply, and the engine goes on.
- At most 32 requests are in flight. The host then stops reading, so even a request that any thread could
  answer waits.
- No engine thread waits for a tool: it leaves its reply in a queue, and a tool that does not read
  loses its connection after 10 seconds. `Close` waits about a second and a half at most and never for
  the simulation.
- The world is read only inside work posted to `GameLoop`, and not while mods are edited. It is asked
  for anew in every piece of work.
- Nothing of a mod is kept: neither a `Type` nor an exception, which holds the load context as well. A
  field holding one would keep the mod loaded for ever. `ModUnloadTests` reads a component and then
  unloads its mod.
- A component is read through its fields, private ones included, and never through a property, because a
  property is code. A text whose handle is stale is null, an empty one is "".
- After its mod is unloaded a component is still listed, since its rows remain, but it cannot be read.
- The log is what went through `Console` since the start: 2000 lines of 1024 characters. The messages of
  native code and the report of an uncaught exception go to the terminal only.
- A window that changes its size fits the camera to the map again and undoes a move of the tool.

## Tests
`tests/DualFrontier.DevBridge.Tests`: `Bridge/` runs real sessions behind a real socket and is compiled in a
bridge build only; `Absence/` proves that a normal build has neither this assembly nor the native export.

---
register_id: DOC-F-SRC-DEVBRIDGE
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
title: DualFrontier.DevBridge module
review_cadence: on-source-commit+quarterly
reviewer: Crystalka
last_review_date: '2026-12-24'
last_review_event: 'UI_2B1 2026-12-24: the bridge without a scene, scene after scene, and a first scene that never ran.'
---
