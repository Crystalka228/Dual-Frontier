---
register_id: DOC-F-TOOLS-DEVBRIDGE
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-12-23
last_modified: 2026-12-24
content_language: en
next_review_due: null
title: DevBridge client, command line and server module
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-24
last_review_event: 'UI_2B1 2026-12-24: a start into the main menu and its check, the scene beside the tick of a run, settings apart from those of the user.'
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
  the code from the run's record. The signal that ends the group does not interrupt the keeper's wait: a wait
  that is interrupted as the engine dies can lose the code. When the keeper was killed nobody sees the end, and
  the verdict says so.
- **One home for the judging.** `Runs/TrackedRun` holds a run over several calls: what an answer means
  (a success, a refusal, a failure), what earlier calls saw, the whole stop and the comparison of
  pictures. `Verdicts/` holds the words and the match with an announced failure. `Runs/RunStore` is the state
  directory. The command line and the server call them and keep no rule of their own about what is a breakage;
  a new front end does the same.
- **One home for the limits and the texts.** `Limits` holds what a caller may ask for (ticks, entities, lines
  of the log, tolerance, zoom, seconds, how often a key or a button is sent, notches of the wheel) with the defaults, `WholeNumber` the sentence for a number outside, and
  `Replies/ReplyText` the text below a verdict. An argument outside its limit is refused before the engine is
  asked; whether a place is inside the window, and whether a key has that name, only the engine knows. One answer lists 1000 entities or lines at most: `--offset` leads to the other entities, and the
  whole log is `engine.log` in the directory of the run.
- **A crash, a kill and an end nobody saw** are three failures (`engine-crashed`, `killed-from-outside`,
  `exit-unseen`). A test that wants a crash by a signal sends SIGABRT twice, with a short pause between
  (`kill -ABRT $pid; sleep 0.3; kill -ABRT $pid`): .NET swallows the first SIGSEGV or SIGABRT that comes from
  outside, and two that wait together are one. SIGKILL and SIGTERM are kills from outside.
- **A start that the computer or the folder does not allow** is one line of the Launcher behind
  `[CANNOT START]`. The first line of the verdict carries that sentence: `BREAKAGE: the engine cannot
  start: ...`. Only a line that begins with the marker counts, and only exit code 1 belongs to it; with
  another code the verdict says both. `start-failed:TEXT` matches the sentence.
- **A scene comes and goes.** The engine can start in its main menu (`--menu`, `menu`) and run one scene after
  another over the same connection. While none runs, pictures, keys, the mouse, the status and the log work, and
  what asks the simulation is refused, which is wrong use and no failure. After a start into the menu
  the tools ask the status once, and a scene that runs there is a breakage. They do not look at the pause then and
  say so; it holds the first scene at tick 0. A pause that the tool holds when a scene ends holds the next one too.
- **The tick of a run belongs to a scene.** `engine.json` keeps the number of the scene beside the last tick, and of
  two commands the pair that is later counts: the tick of a new scene is lower than the last of the one before. Only
  the status tells the number. A lower tick in any other answer counts as a later scene, and tick 0 in a picture as
  no news, because a picture says that where no scene runs too.
- **The settings of the user stay untouched.** Every run gets an `XDG_CONFIG_HOME` of its own, `config/` in the
  directory of the run, unless the caller of the library names another folder (`ConfigHome`).
- **At tick 0** the window shows an empty map, because colonists are drawn from the first tick on.
- **One client at a time.** The engine closes a second connection at once. The client tries again
  for a few seconds before it reports that, because a tool that follows another can arrive before
  the engine has noticed that the first one left.
- **What counts as a failure.** An engine that ends unasked or badly, stops answering, breaks the
  contract, runs degraded (one failure for each reason) or has to be killed, a step that ran fewer ticks than
  asked, a start that did not show its pause or did not lead to the menu it was sent to, a picture that differs
  from its reference, a picture that stays the same when a change was announced (`--expect-difference`,
  `expect_difference`), and a tool that itself failed. A request the engine refuses is wrong use and leaves the
  run as it was.
- **What is one failure.** An engine dies once. A hang lasts until the thread that hung answers again, and a
  lost connection until the engine answers at all. A second thread that hangs is a second failure only when
  the bridge has answered something since the first: before that the whole engine may hang. Two operations of
  the contract that fail are two failures, also with one message. The same difference from the same reference is
  one, wherever it is drawn. When the tool has to kill the engine because of a hang, a lost connection or a failed
  bridge, the kill is no failure of its own.
- **An announced failure** excuses the first failure of the run that it fits, and nothing beside it. The
  text after the colon must occur in what was seen of that failure: the mod and its message, the operation of
  the contract that failed (`bridge-failed:FrameCapture`), the names of the pictures, the exit code. For a
  crash that includes the line of the log with the last word of the process (`[FATAL]`, `[CANNOT START]`, an unhandled exception, a
  fail-fast), and no other line. It is judged at every command and becomes due only when the run is stopped: one
  that never came is then a breakage.
- **A stop can be interrupted** and called again. That it asked the engine to quit is saved before the
  request goes out, so the end is then still one that was asked for.
- **Several commands can work on one run.** Before a command judges an end it reads `engine.json` again. An end
  that a stop asked for, or a kill by `stop --force`, is no failure for the others: they answer WRONG USE and say
  what the stop did. Of two stops at once one gives the verdict. Nobody writes `engine.json`, the last
  picture or the verdict of a run that has been closed; a failure that a command saw too late is said by
  that command, with a line `NOT WRITTEN:`.
- **A file that cannot be written** changes no verdict. It is said below it, on a line `NOT WRITTEN:`.
- A request answered with "pending" was not done and is sent again until a deadline; a request
  that was taken is waited for.

## Commands

`start`, `status`, `shot`, `pause`, `resume`, `step`, `camera`, `key`, `move`, `click`, `wheel`,
`components`, `entities`, `read`, `log`, `compare`, `stop`. `--help` gives each with its options and examples.

Every command takes `--json` (one object, the verdict first), `--state` (the state directory)
and `--wait` (seconds to wait for the engine).

`start` looks for the Launcher in the repository around the current directory, the Release build first.
`--build debug|release` takes that build and no other, and the answer of a start names the Launcher it took.
A build beside a Launcher that is named (`--launcher`, `DF_LAUNCHER`) is wrong use. `--menu` starts in the main
menu; a Launcher without one ends with exit code 2 and a sentence. A Release build writes
`hotReload: false` into the manifests of the scene's mods, so they can be restarted in a Debug build only.

## Exit codes

| Code | Verdict |
| ---- | ------- |
| 0 | as intended |
| 1 | breakage |
| 2 | wrong use, a file named by the caller that cannot be used, or a run that another command is ending; this command changed nothing |
| 3 | the announced failure, confirmed |

## Configuration and files

| Name | Meaning |
| ---- | ------- |
| `DF_LAUNCHER` | the Launcher's directory or DLL, when it is not the one of the surrounding repository; not together with a build |
| `DF_DEVBRIDGE_STATE` | the state directory; default `$XDG_RUNTIME_DIR/df-devbridge`, else `~/.cache/df-devbridge` |
| `engine.json` in the state directory | the run that goes on |
| `runs/<id>/` in the state directory | socket, the player's files (`config/`), logs, record, pictures and verdict of one run; the last ten are kept, and every one whose engine or display lives |

There is no configuration file.

## The server for agents

`tools/DualFrontier.DevBridge.Mcp` offers an agent what the command line offers a shell. It speaks the Model
Context Protocol on standard input and output, is built on `ModelContextProtocol.Core` and the client library,
and holds one engine at a time, from `game_start` to `game_stop`; every other tool takes the session that
`game_start` returns.

| Tool | Parameters besides `session` |
| ---- | ---------------------------- |
| `game_start` (no session) | `paused` (default true), `menu`, `gpu`, `build`, `expect_failure` |
| `game_stop` | none |
| `screenshot` | `max_width` |
| `sim_pause` | `paused` |
| `sim_step` | `ticks` |
| `camera` | `x`, `y`, `zoom` (none: read) |
| `key_send` | `key`, `action`, `modifiers`, `count` |
| `mouse_send` | `action`, `x`, `y`, `button`, `count`, `notches` |
| `entities_query` | `component`, `limit`, `offset` (no component: the component types) |
| `component_read` | `entity`, `component` |
| `status` | none |
| `log_tail` | `lines`, `contains` |
| `frame_compare` | `reference`, `save_reference`, `tolerance`, `max_different`, `expect_difference` |

The window of the game has a fixed size, so `game_start` takes no width or height.

What the code does not show:

- **Standard output is the protocol.** The server's own messages go to standard error, and what the engine
  prints goes to the run's `engine.log`.
- **The client leaving ends the engine**, also in the middle of a call, and the run gets its `verdict.txt`. The
  engine has 10 seconds for each answer then and 20 to end. A server that is killed takes its engine with it,
  because the run is never released from its keeper; that run has no verdict.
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
| `--launcher` | the Launcher's directory or DLL; default `DF_LAUNCHER`, else the build of the repository; `game_start` then takes no `build` |
| `--state` | the state directory; default that of the command line |
| `--references` | the reference pictures; default `references/` in the state directory |
| `--start-timeout`, `--wait`, `--quit-timeout` | seconds to wait for a start, for the engine, and for it to end |
| `--display-script`, `--engine-script` | bash scripts in place of Xvfb and the Launcher, for the tests |

### In Claude Code

`.mcp.json` in the root of the repository names the server. It starts the SDK of the user (`~/.dotnet`), because
no `dotnet` is on the path of every session. Claude Code asks the user once whether a server of the project may run;
that answer, and any permission to call its tools without a question, is the user's and never an agent's.

- Build first: the native library with the bridge, then `dotnet build DualFrontier.sln -c Release -p:DevBridge=true`
  ([DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md) section 3). After a build without the property the
  server still starts, and `game_start` answers with the commands that are missing.
- Reconnect the server after a rebuild.

## Tests

`tests/DualFrontier.DevBridge.Client.Tests`: the library and the command line, with a fake engine that speaks
the socket protocol from the contract structs, and shell scripts in place of the display server and the
Launcher. No test needs a display. A run against the real engine is made by hand.
`Fakes/StandInEngine` is the one home of those scripts and of their rules: how an engine is told to end, what
it says last, and that its bridge opens only once it runs. A new test project takes it as a linked source.

`tests/DualFrontier.DevBridge.Mcp.Tests` starts the built server as a process and speaks the protocol
to it, with the same fake engine and scripts.
