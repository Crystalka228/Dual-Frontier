---
register_id: DOC-F-TOOLS-DEVBRIDGE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-12-23
last_modified: 2026-12-23
content_language: en
next_review_due: null
title: DevBridge client and command line module
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-23
last_review_event: 'DEVBRIDGE_1: written with the two tools.'
reviewer: Crystalka
---

# DualFrontier.DevBridge.Client and DualFrontier.DevBridge.Cli

## Purpose

The tool's end of the development bridge. The client library starts the game on a virtual
display, attaches to its socket, calls every operation of the contract and judges how the run
ended. The command line, `tools/DualFrontier.DevBridge.Cli`, does the same from a shell and keeps
the game running between calls.

## Boundaries

- The contract is `native/DualFrontier.Core.Native/include/df_devbridge.h`; its managed mirror is
  in `DualFrontier.Core.Interop`. A number or a layout is changed there, never here.
- The library knows no agent protocol and prints nothing. A server for agents is built on it.
- It references `DualFrontier.Core.Interop` and `DualFrontier.Runtime` (the PNG encoder and
  decoder) and no engine or game assembly.
- Linux only: the virtual display, `/proc`, `setsid` and `bash`.
- The engine's end of the socket exists only in a Launcher built with `-p:DevBridge=true`
  ([DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md) section 3, build commands).
  Such a build is recognised by the Launcher's dependency list, not by a DLL in its directory.

## What the code does not show

- **Who ends what.** The display and the engine are children of one keeper script in a process
  group of its own. Until the starting tool releases the run, the death of that tool ends the
  group, because its pipe to the keeper closes. After the release the group lives until the
  engine ends; then the keeper takes the display down. A tool signals a process only after it has
  compared the start time it recorded.
- **An exit code is seen only by the keeper.** A later tool is not the engine's parent; it reads
  the code from the run's record.
- **One client at a time.** The engine closes a second connection at once. The client tries again
  for a few seconds before it reports that, because a tool that follows another can arrive before
  the engine has noticed that the first one left.
- **What counts as a failure.** An engine that ends unasked, stops answering, breaks the
  contract, runs degraded or has to be killed, and a picture that differs from its reference. A
  request the engine refuses is wrong use and leaves the run as it was.
- **An announced failure** is judged at every command and becomes due only when the run is
  stopped: one that never came is then a breakage.
- A request answered with "pending" was not done and is sent again until a deadline; a request
  that was taken is waited for.

## Commands

`start`, `status`, `shot`, `pause`, `resume`, `step`, `camera`, `components`, `entities`, `read`,
`log`, `compare`, `stop`. `--help` gives each with its options and examples.

Every command takes `--json` (one object, the verdict first), `--state` (the state directory)
and `--wait` (seconds to wait for the engine).

## Exit codes

| Code | Verdict |
| ---- | ------- |
| 0 | as intended |
| 1 | breakage |
| 2 | wrong use; nothing changed |
| 3 | the announced failure, confirmed |

## Configuration and files

| Name | Meaning |
| ---- | ------- |
| `DF_LAUNCHER` | the Launcher's directory or DLL, when it is not the one of the surrounding repository |
| `DF_DEVBRIDGE_STATE` | the state directory; default `$XDG_RUNTIME_DIR/df-devbridge`, else `~/.cache/df-devbridge` |
| `engine.json` in the state directory | the run that goes on |
| `runs/<id>/` in the state directory | socket, logs, record, pictures and verdict of one run; the last ten are kept |

There is no configuration file.

## Tests

`tests/DualFrontier.DevBridge.Client.Tests`: a fake engine that speaks the socket protocol from
the contract structs, and shell scripts in place of the display server and the Launcher. No test
needs a display. A run against the real engine is made by hand.
