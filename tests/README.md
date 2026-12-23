# tests/

The test projects, the console executables and the fixture mods. What each project covers is in
[TESTING_STRATEGY](/docs/methodology/TESTING_STRATEGY.md) section 2; how to run them, in
section 8. Read section 8 before the first run: piping `dotnet test` can hang the shell.

## What a newcomer trips over

- Build the native library first
  ([DEVELOPMENT_HYGIENE](/docs/methodology/DEVELOPMENT_HYGIENE.md) section 3). Without it the
  managed build succeeds and tests fail with `DllNotFoundException`.
- The Runtime suite needs a Vulkan loader and, for window tests, a reachable X display. Without
  them those tests skip and do not fail. `DualFrontier.Runtime.SmokeTest` is run by hand.
- Some classes must not run in parallel. The native singletons are one per process, so a class
  that changes one joins the `SharedNativeSingleton` collection (TESTING_STRATEGY section 2.8).
- In the Modding suite, classes that run a real game loop or a real native unload join
  `GameLoopSerial`: the loop tests have wall-clock budgets, and the unload is process-wide.
- A test that loads a mod takes its pipeline from `ApplyHarness` (`DualFrontier.Modding.Tests/Pipeline`),
  which is wired like the composition root. What a test needs otherwise is an option there, with its
  reason; a pipeline put together in the test can pass on a wiring the game does not have.
- The mod menu is tested in `DualFrontier.Modding.Tests/Screen` over `MenuHarness`. `Scenes` reaches each of its states by
  name; to look at one, draw it in the game with the development bridge.
- The `Fixture.*` projects are mods for the loader to load, not libraries. The Modding tests
  reference them with `ReferenceOutputAssembly=false`, so their types never enter the default
  load context. A new fixture needs the same edge, or a targeted run uses a stale or missing
  copy. The one exception is `Fixture.VanillaMod_HotReloadOverride`, which its test builds itself.
  `Fixture.FaultyMod` serves the distribution tests too: they put it into a copy of the published game.
- `Shared/` is no project. It holds the helpers that several test projects need, as sources that a
  project links: the root of the repository and git (`Repository`, `Git`), a child process with a
  limit on its time and its output (`BoundedChildProcess`), the `dotnet` program (`DotnetHost`), a
  temporary directory (`TempDirectory`), a virtual display (`VirtualDisplay`), a canvas that records what a view draws
  (`RecordingCanvas`, which needs a reference to Runtime) and the attributes for tests that need Unix. A project
  names each file it uses, `<Compile Include="..\Shared\Git.cs" LinkBase="Shared" />`, and the
  namespace once, `<Using Include="DualFrontier.Tests.Shared" />`. `Git` needs `Repository` and
  `BoundedChildProcess`. `DualFrontier.Governance.Tests` has its own way to the root, the one of the
  tool it tests.
- A new Vulkan struct that crosses P/Invoke gets a `Marshal.SizeOf` test against its size in
  the Vulkan specification, in `DualFrontier.Runtime.Tests/Vulkan`.

---
register_id: DOC-F-TESTS
project: Dual Frontier
category: F
tier: 4
lifecycle: Live
owner: Crystalka
version: Live
first_authored: 2026-04-20
last_modified: 2026-12-23
content_language: en
next_review_due: null
title: Tests module index
review_cadence: on-source-commit+quarterly
last_review_date: 2026-12-23
last_review_event: 'UI_1 2026-12-23: the shared virtual display; the recording canvas; the tests of the mod menu.'
reviewer: Crystalka
---
