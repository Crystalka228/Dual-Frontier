---
register_id: DOC-D-DEVBRIDGE_1_BRIEF
project: Dual Frontier
category: D
tier: 3
lifecycle: EXECUTED
owner: Volodymyr (Crystalka)
version: '1.0'
first_authored: '2026-12-22'
last_modified: '2026-12-23'
content_language: en
next_review_due: null
title: 'DEVBRIDGE_1 -- a development bridge: one C ABI contract with two providers, a client, a command line and an MCP server, so that an agent can start the engine, see a frame, step the simulation and read its state without a person at the screen'
authored_by: Claude Opus (architect session)
basis: 'operator request of 2026-12-22 (rulings H-7 to H-10 and H-14 in /mnt/Work/Temporal/ledger1-run/RULINGS.md); recon B1 and B2 of 2026-12-22 (/mnt/Work/Temporal/devbridge1-run/recon/); architect rulings J-1 to J-8 (/mnt/Work/Temporal/devbridge1-run/RULINGS.md)'
---

# DEVBRIDGE_1 -- Execution Brief

A visual check of the engine needs a person who looks at a window. Done = one command starts the game on a
virtual display, returns a picture of it, steps it by an exact number of ticks, reads any component by name,
and ends with a verdict in plain words; the same is offered to an agent as MCP tools; and a build
without the bridge contains no trace of it.

Worktree `/mnt/Work/_wt/df-devbridge-1`, branch `claude/devbridge-1`. A conflict with a standing document this
cascade does not amend is a halt; with the tree, the tree wins and the difference is recorded.

## 1. Mission [CORE]

| D | Artifact | Owner |
| - | -------- | ----- |
| D1 | `df_devbridge.h`, the native provider, the managed mirror, a test that compares all three | U-CONTRACT |
| D2 | frame capture in the Runtime and a PNG encoder | U-CAPTURE |
| D3 | the seam in the simulation loop (work between ticks, an exact step, an acknowledged pause) and a read-only probe of the session | U-LOOP |
| D4 | `src/DualFrontier.DevBridge`: the managed provider, the socket host, its place in the Launcher, the build switch | U-HOST |
| D5 | `tools/DualFrontier.DevBridge.Client` and the command line on it: start, attach, calls, verdict, image comparison | U-CLIENT |
| D6 | `tools/DualFrontier.DevBridge.Mcp` and `.mcp.json` | U-MCP |
| D7 | documents, the ledger, the closing landing, the live proof | architect |

## 2. Established facts [CORE]

(RV) = re-verified by the unit that relies on it, before its first edit.

1. (RV) B1 items 1 to 6: one frame is in flight, the image is complete after the frame fence; the
   swapchain has no transfer usage; the shared allocator frees nothing; the BCL has no PNG encoder.
2. (RV) B1 items 11 to 15: the loop has no step, a pause is not acknowledged, and only the simulation thread
   between ticks may read the world.
3. (RV) B1 items 8 to 10: under Xvfb the software driver needs `VK_LOADER_DRIVERS_SELECT='*lvp*'`, the real card
   `MESA_VK_WSI_DEBUG=sw`; plain Xvfb fails. No frame has been drawn that way yet.
4. (RV) B2 items 1 to 10: the conventions of the C ABI; Rule 5 forbids native code to call managed code but
   through the one trampoline; `[DllImport]` lives in Core.Interop.
5. (RV) B2 items 14 to 19: `ModelContextProtocol.Core` 2.5.0, Apache-2.0, runs on net10.0.

## 3. Phase 0 -- preconditions and checkpoint [CORE]

1. **Facts.** The (RV) facts of section 2. Fact 3 is proven first, by the architect, with the Launcher as it is.
2. **Baseline.** The gates of LEDGER_1 at its closing commit; `validate --armed` exit 0.
3. **Validation.** As above; otherwise H3.
4. **Shape read.** The files of the unit's set, whole, before the first edit.
5. **Mandatory reads.** The recon items of the unit's row; IDENTITY_AND_ABI_CONTRACT 3 and 4;
   CONCURRENCY_AND_MEMORY_MODEL 1, 4 and 6; RESOURCE_OWNERSHIP_AND_LIFETIME 4 to 6; CODING_STANDARDS 2 to 7.

## 4. Topology [CORE]

| Unit | Model / effort | Wave |
| ---- | -------------- | ---- |
| U-CONTRACT | opus / high | 1 |
| U-CAPTURE | opus / high | 1 |
| U-LOOP | opus / high | 1 |
| U-HOST | opus / high | 2 |
| U-CLIENT | sonnet / high | 3 |
| U-MCP | sonnet / medium | 4 |

Lenses, opus / high: A, threads, shutdown, memory and the unchanged engine when the bridge is off; B, the
contract, the client, the documents and the exclusion from a distribution. Then a lens over the repairs.

## 5. Wave R

Done: B1 and B2.

## 6. Checkpoints [CORE]

- After wave 1 the engine without the bridge behaves and draws as before: suite, SmokeTest, Launcher smoke.
- After wave 2: a picture of the running game exists, made by the bridge, and a person or an agent who opens it sees
  colonists on the map.
- At the end, live, with logs and pictures kept in the run home: start, picture, pause, step of N ticks and a second
  picture that differs, camera, a component read by name, a comparison that passes and one that fails, a stop
  with the verdict "as intended", and a killed engine with the verdict "breakage".
- A build without the switch has no DevBridge assembly and no exported bridge function.

## 7. Execution / writer specifications [CORE]

### 7.1 The contract (D1)
`native/DualFrontier.Core.Native/include/df_devbridge.h`. Its own version, 1.0, beside the ABI version. One table
type: `struct_size`, `version`, `ctx`, and one function, `call(ctx, op, req, req_len, out, out_cap, out_len)`, which
returns `df_status`. Every operation has a number, a request struct, a reply form (a fixed struct, or UTF-8
JSON, or raw bytes) and the thread it runs on, all stated in the header. The numbers are grouped by provider
and by thread. A buffer that is too small returns the size it needs. An operation a provider does not have
returns `DF_ERR_UNSUPPORTED`. The native provider is one source file behind the CMake option `DF_DEVBRIDGE`,
off by default; it exports one function that fills a table. It answers: entity count, the table of
component types (id, size, count), entities that hold a component, raw bytes of a component, the list of fields.
The mirror lives in Core.Interop. The test parses the header and compares every number, field and size with
the mirror; a second test asks each provider for each operation it claims.

### 7.2 The picture (D2)
`RuntimeOptions` gains a switch; only with it does the swapchain ask for transfer usage. A `FrameCapture` object
owns its allocator and one reused buffer, records its copy between the sprites and the end of the command
buffer, and is read after the frame fence. Without the switch the frame makes the same Vulkan calls as today.
`PngEncoder` beside `PngDecoder`, proven by a round trip. A pixel test on the off-screen target of LEDGER_1.

### 7.3 Time (D3)
Work queued from outside runs on the simulation thread between ticks, also while paused. A step is lawful only
while paused, runs exactly N ticks through the same method the loop uses, looks at the cancel signal between
ticks, and answers with the tick reached. A pause answers when no tick is running. The bridge and the mod menu
are two owners of the pause: one cannot resume what the other holds. The session offers one read-only probe: tick,
health, active and faulted mods with the first message, systems with phase and owner.

### 7.4 The host (D4)
The assembly references Application and Core.Interop and no game assembly. It opens after the renderer is
ready and before the loop starts, closes after the frame loop and before the session. A socket in a private
directory (0700), one client at a time, length-prefixed frames of the same structs. The host calls both
tables; native never calls managed. It decodes a component by reflection over its fields and keeps no `Type`.
It keeps the last log lines. The flag is `--dev-bridge=<path>`; the build property is `DevBridge`, off by default,
and without it neither the reference nor the call is compiled.

### 7.5 The client (D5)
A library that starts the game on a virtual display (software driver by default, the real card on request),
attaches, calls, and closes. It ends every run with a verdict (H-14): as intended, an expected failure, or a
breakage with what, where, why, the last frame and the log tail. Image comparison: size, count and greatest
difference of pixels, a picture of the difference. The command line keeps an engine running between calls.

### 7.6 The server (D6)
The eleven tools of B2 item 21, thin over the client. Nothing but the protocol on standard output. A lost engine
is an answer, not an exception. The settings of Claude Code are the operator's to write; the document gives the lines.

## 8. Kind-specific: phase execution [KIND: phase-execution]

The first version promises equal pictures for tick 0 on one machine with a small tolerance; what holds after
N ticks is measured and written down. Input injection, layers and an off-screen path are not in it.

## 9. S-LOCK invariants [CORE]

None is added. K-L2, K-L7, K-L17 to K-L20 and Rule 5 hold as they are.

## 10. Census discipline [CORE]

Units report the pins they move; the integrator sets them, with a census delta in the same commit.

## 11. Commit plan [CORE]

C1 enrolls this brief; one commit for each of D1 to D6 in wave order, each with the documents it changes; the
repairs by theme; `governance(closure): DEVBRIDGE_1 EVT -- the engine can be seen without a person at the screen`.

## 12. REGISTER cascade [CORE]

New ids: DOC-D-DEVBRIDGE_1_BRIEF, one document for the assembly under `src/`, one for the tools. Amended: the
documents of B2 item 27. Ledger: what the first version leaves out gets a row where nothing else holds it.

## 13. Halt conditions (H-series) [CORE]

- **H1** a Phase 0 fact does not match, and the difference is not mutable surface
  (`RESERVED_SURFACE_MUTABILITY.md` section 3).
- **H2** a gate regresses against the baseline, or the engine without the bridge changes its behaviour.
- **H3** `validate --armed` is nonzero.
- **H4** the shape of 7.1 needs native code to call managed code.
- **H5** a register value outside the closed vocabularies of `FRAMEWORK.md` section 14 is needed.
- **H6** a decision is needed that neither the tree, the standing law nor this brief holds.
- Standing rails: `CODING_STANDARDS.md` sections 8.3 and 8.4; derived registers by `sync` only;
  `AUDIT_TRAIL.yaml` append-only.

## 14. Closure protocol and report [CORE]

`DEVELOPMENT_SYSTEM.md` section 5, with the whole chain once before the push. The report shows the pictures. The
pull request waits for the operator.

## 15. Out of scope [CORE]

The distribution project (DIST_1), the interface work (UI_1), a network channel of any kind, changes to a game
mechanic.

---

**End of DEVBRIDGE_1_BRIEF.md v1.0**
