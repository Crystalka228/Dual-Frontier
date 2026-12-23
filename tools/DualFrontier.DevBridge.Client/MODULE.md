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
title: DevBridge client, command line and server module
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
- **One home for the judging.** `Runs/TrackedRun` holds a run over several calls: what an answer means
  (a success, a refusal, a failure), what earlier calls saw, the merge at the stop and the comparison of
  pictures. `Runs/RunStore` is the state directory. The command line and the server call them and keep no
  rule of their own about what is a breakage; a new front end does the same.
- **Seen live.** .NET swallows one SIGSEGV or SIGABRT sent from outside, so a test that wants a crash by a
  signal sends SIGABRT twice, or SIGKILL. At tick 0 the window shows an empty map, because colonists are
  drawn from the first tick on.
- **One client at a time.** The engine closes a second connection at once. The client tries again
  for a few seconds before it reports that, because a tool that follows another can arrive before
  the engine has noticed that the first one left.
- **What counts as a failure.** An engine that ends unasked, stops answering, breaks the
  contract, runs degraded or has to be killed, a picture that differs from its reference, and a picture
  that stays the same when a change was announced (`--expect-difference`, `expect_difference`). A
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

## The server for agents

`tools/DualFrontier.DevBridge.Mcp` offers an agent what the command line offers a shell. It speaks the Model
Context Protocol on standard input and output, is built on `ModelContextProtocol.Core` and the client library,
and holds one engine at a time, from `game_start` to `game_stop`; every other tool takes the session that
`game_start` returns.

| Tool | Parameters besides `session` |
| ---- | ---------------------------- |
| `game_start` (no session) | `paused` (default true), `gpu`, `expect_failure` |
| `game_stop` | none |
| `screenshot` | `max_width` |
| `sim_pause` | `paused` |
| `sim_step` | `ticks` |
| `camera` | `x`, `y`, `zoom` (none: read) |
| `entities_query` | `component`, `limit`, `offset` (no component: the component types) |
| `component_read` | `entity`, `component` |
| `status` | none |
| `log_tail` | `lines`, `contains` |
| `frame_compare` | `reference`, `save_reference`, `tolerance`, `max_different`, `expect_difference` |

The window of the game has a fixed size, so `game_start` takes no width or height.

What the code does not show:

- **Standard output is the protocol.** The server's own messages go to standard error, and what the engine
  prints goes to the run's `engine.log`.
- **The client leaving ends the engine**, also in the middle of a call. A server that is killed takes its
  engine with it, because the run is never released from its keeper.
- **One state directory with the command line.** Runs, their verdicts and the references are kept there.
  The server does not take over an engine that the command line keeps: it names the run and refuses to
  start a second one. The command line does not see the server's engine.
- **A wrong parameter or a refused request** is an answer that begins `WRONG USE:`; a broken run is an
  answer that begins with its verdict. Neither is an error of the protocol.
- **References** are PNG files named without a path, in one directory. A name that leads out of it, or a
  link, is refused.
- **A scaled picture** takes one pixel of each block and never mixes them, so a detail narrower than the
  factor can vanish. The full picture is kept in the run directory.

### Parameters of the server

| Parameter | Meaning |
| --------- | ------- |
| `--launcher` | the Launcher's directory or DLL; default `DF_LAUNCHER`, else the build of the repository |
| `--state` | the state directory; default that of the command line |
| `--references` | the reference pictures; default `references/` in the state directory |
| `--start-timeout`, `--wait`, `--quit-timeout` | seconds to wait for a start, for the engine, and for it to end |
| `--display-script`, `--engine-script` | bash scripts in place of Xvfb and the Launcher, for the tests |

### Adding it to Claude Code

The settings of Claude Code are the operator's to write. Build the server and the game first
(`dotnet build DualFrontier.sln -c Release -p:DevBridge=true`, after the native library with the bridge).

`.mcp.json` in the root of the repository:

```json
{
  "mcpServers": {
    "df-devbridge": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["tools/DualFrontier.DevBridge.Mcp/bin/Release/net10.0/DualFrontier.DevBridge.Mcp.dll"]
    }
  }
}
```

In the operator's own `~/.claude/settings.json`, to approve the server and to stop the question before
each call:

```json
{
  "enabledMcpjsonServers": ["df-devbridge"],
  "permissions": { "allow": ["mcp__df-devbridge"] }
}
```

`dotnet` must resolve to an SDK that runs `net10.0` in the environment of Claude Code. Reconnect the server
after a rebuild.

## Tests

`tests/DualFrontier.DevBridge.Client.Tests`: the library and the command line, with a fake engine that speaks
the socket protocol from the contract structs, and shell scripts in place of the display server and the
Launcher. No test needs a display. A run against the real engine is made by hand.

`tests/DualFrontier.DevBridge.Mcp.Tests` starts the built server as a process and speaks the protocol
to it, with the same fake engine and scripts.
