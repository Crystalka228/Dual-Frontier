using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Bridge.Commands;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Randomness;
using DualFrontier.Modding.Tests.Distribution;
using DualFrontier.Modding.Tests.Pipeline;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// Suites that cannot share the process with others: they wait a bounded time for the thread of a
/// real <see cref="GameLoop"/>, which CPU-heavy suites beside them would starve, or they unload mods
/// through the native primitive, which refuses concurrent callers.
/// </summary>
[CollectionDefinition("GameLoopSerial", DisableParallelization = true)]
public sealed class GameLoopSerialCollection
{
}

/// <summary>
/// Production-side coverage of <see cref="EngineComposer.CreateSession"/> — the composition root
/// the Launcher's Program consumes. The harness is CreateSession itself: production wiring is the
/// unit under test.
///
/// <para>
/// The composer builds engine parts only and then loads the mods that the distribution manifest
/// declares, so an empty root set gives an empty world. The colony comes from the scenario mod and is
/// asserted in <c>ScenarioWaveGateTests</c>; the menu and the pipeline have suites of their own.
/// </para>
/// </summary>
[Collection("GameLoopSerial")]
public sealed class EngineComposerIntegrationTests
{
    private static readonly ScenarioConfig SmallScenario = new(
        Id: "composer-tests",
        WorldSeed: 0,
        MapWidth: 40,
        MapHeight: 40,
        ObstacleCount: 20,
        ObstacleSeed: 42,
        FactorySeed: 42,
        ItemFactorySeed: 43,
        Counts: new ScenarioCounts(Pawns: 6, Food: 4, Water: 2, Beds: 2, Decorations: 1));

    private static DistributionManifest Manifest(params string[] rootMods) => new(
        ManifestVersion: DistributionManifest.SupportedVersion,
        Product: new ProductInfo("tests.composer", "Composer Tests", "1.0.0"),
        RootMods: rootMods,
        Scenario: SmallScenario,
        AssetRoots: Array.Empty<string>(),
        SaveNamespace: "tests.composer",
        MinEngineCapabilities: Array.Empty<string>());

    private const string ScenarioAssembly = "DualFrontier.Mod.Vanilla.Scenario";
    private const string ScenarioModId = "dualfrontier.vanilla.scenario";

    private static EngineSession Compose(
        Distribution d, PresentationBridge? bridge = null, params string[] rootMods)
        => EngineComposer.CreateSession(bridge ?? new PresentationBridge(), Manifest(rootMods), d.Root);

    /// <summary>
    /// A throwaway distribution root. The composer derives the mods root from it, so a test that
    /// wants an empty, a populated, or an absent mods directory says so by shaping this.
    /// </summary>
    private sealed class Distribution : IDisposable
    {
        private readonly TempDirectory _directory = new();

        public string Root => _directory.Path;
        public string ModsRoot => _directory.File(EngineComposer.ModsDirectoryName);

        /// <summary>A root whose mods/ directory exists.</summary>
        public static Distribution WithModsDirectory()
        {
            Distribution d = new();
            Directory.CreateDirectory(d.ModsRoot);
            return d;
        }

        /// <summary>A root without a mods/ directory, as a first launch can find it.</summary>
        public static Distribution WithoutModsDirectory() => new();

        /// <summary>Writes a discoverable manifest-only mod directory (no assembly).</summary>
        public void WriteManifestOnlyMod(string directoryName, string id)
            => TestManifest.Write(Path.Combine(ModsRoot, directoryName), id);

        /// <summary>Copies a mod this test project's build deployed into its Fixtures/ tree.</summary>
        public void CopyDeployedFixture(string assemblyName)
            => TemporaryMods.CopyFixtureFiles(
                assemblyName, Directory.CreateDirectory(Path.Combine(ModsRoot, assemblyName)).FullName);

        public void Dispose() => _directory.Dispose();
    }

    [Fact]
    public void CreateSession_KeysTheRandomServiceByTheWorldSeedAndTheSimulationTick()
    {
        const int Seed = 42;
        using var d = Distribution.WithModsDirectory();
        var bridge = new PresentationBridge();
        DistributionManifest manifest = Manifest() with
        {
            Scenario = SmallScenario with { WorldSeed = Seed },
        };
        using EngineSession session = EngineComposer.CreateSession(bridge, manifest, d.Root);

        int tick = 0;
        session.Loop.Start();
        bool advanced = SpinWait.SpinUntil(
            () =>
            {
                bridge.DrainCommands(command =>
                {
                    if (command is TickAdvancedCommand advance) tick = advance.Tick;
                });
                return tick > 0;
            },
            TimeSpan.FromSeconds(10));
        session.Loop.Stop();
        bridge.DrainCommands(command =>
        {
            if (command is TickAdvancedCommand advance) tick = advance.Tick;
        });

        advanced.Should().BeTrue("the loop has to move for the tick to be observable");
        var services = (IGameServices)typeof(EngineSession)
            .GetField("_services", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(session)!;
        var entity = new EntityId(3, 1);
        services.Random.Stream(typeof(object), entity).NextUInt64().Should().Be(
            new RandomService(Seed, () => tick).Stream(typeof(object), entity).NextUInt64());
    }

    [Fact]
    public void CreateSession_ReturnsSessionWithLoopAndController()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);

        session.Should().NotBeNull();
        session.Loop.Should().NotBeNull();
        session.Controller.Should().NotBeNull();
    }

    [Fact]
    public void CreateSession_ReturnedController_BeginEditingSucceedsAndPauses()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);

        Action act = () => session.Controller.BeginEditing();

        act.Should().NotThrow();
        session.Controller.IsEditing.Should().BeTrue();
    }

    [Fact]
    public void CreateSession_ReturnedLoop_StartStopRoundTripsCleanly()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);

        Action roundTrip = () =>
        {
            session.Loop.Start();
            session.Loop.Stop();
        };

        roundTrip.Should().NotThrow();
    }

    [Fact]
    public void CreateSession_WithNoRootMods_DrawsNothing()
    {
        var bridge = new PresentationBridge();
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d, bridge);

        var observed = new List<IRenderCommand>();
        bridge.DrainCommands(observed.Add);

        observed.Should().BeEmpty(
            "the engine composes no content; every entity in the world arrives through a mod");
    }

    [Fact]
    public void CreateSession_WithEmptyModsRoot_GetEditableStateReturnsEmpty()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);
        session.Controller.BeginEditing();

        session.Controller.GetEditableState().Should().BeEmpty();
    }

    [Fact]
    public void CreateSession_WithModsRootContainingFixture_GetEditableStateReturnsFixture()
    {
        using var d = Distribution.WithModsDirectory();
        const string id = "tests.composer.fixture";
        d.WriteManifestOnlyMod("tests.composer.fixture", id);

        using EngineSession session = Compose(d);
        session.Controller.BeginEditing();

        IReadOnlyList<EditableModInfo> rows = session.Controller.GetEditableState();
        rows.Should().ContainSingle();
        rows[0].ModId.Should().Be(id);
        rows[0].IsCurrentlyActive.Should().BeFalse("no mod was declared in the root set");
        rows[0].IsPendingActive.Should().BeFalse();
        rows[0].CanToggle.Should().BeTrue();
    }

    [Fact]
    public void CreateSession_WithNoModsDirectory_GetEditableStateReturnsEmpty_NoThrow()
    {
        // First-launch safety: an installation with no mods/ directory must still compose.
        using var d = Distribution.WithoutModsDirectory();
        Directory.Exists(d.ModsRoot).Should().BeFalse("this test's premise is that it is absent");

        EngineSession session = null!;
        Action compose = () => session = Compose(d);
        compose.Should().NotThrow();

        using (session)
        {
            session.Controller.BeginEditing();
            session.Controller.GetEditableState().Should().BeEmpty();
        }
    }

    [Fact]
    public void TheModsRootIsTheModsDirectoryOfTheDistributionRoot()
    {
        // The root comes from where the manifest was found and not from the working directory of
        // the process. Both halves are pinned: the name, and that no other directory is searched.
        EngineComposer.ModsDirectoryName.Should().Be("mods");

        using var d = Distribution.WithModsDirectory();
        d.WriteManifestOnlyMod("inside", "tests.composer.inside");

        // A manifest directory sitting beside mods/ rather than inside it must not be found.
        TestManifest.Write(Path.Combine(d.Root, "outside"), "tests.composer.outside");

        using EngineSession session = Compose(d);
        session.Controller.BeginEditing();

        session.Controller.GetEditableState().Select(r => r.ModId)
            .Should().Equal(
                new[] { "tests.composer.inside" },
                "discovery reads <distributionRoot>/mods and nothing else");
    }

    [Fact]
    public void CreateSession_LoadsEveryRootModTheManifestDeclares()
    {
        // No host opens the mod menu, so what composition does not load is never loaded.
        using var d = Distribution.WithModsDirectory();
        d.CopyDeployedFixture(ScenarioAssembly);

        using EngineSession session = Compose(d, bridge: null, ScenarioModId);
        session.Controller.BeginEditing();

        IReadOnlyList<EditableModInfo> rows = session.Controller.GetEditableState();
        rows.Should().ContainSingle();
        rows[0].ModId.Should().Be(ScenarioModId);
        rows[0].IsCurrentlyActive.Should().BeTrue(
            "a declared root mod is loaded during composition, not left for the menu to apply");
    }

    [Fact]
    public void CreateSession_RefusesWhenADeclaredRootModIsAbsent()
    {
        // A distribution that lacks part of its root set is broken and not degraded.
        using var d = Distribution.WithModsDirectory();

        Action compose = () => Compose(d, bridge: null, "dualfrontier.absent");

        compose.Should().Throw<CannotStartException>()
            .WithMessage($"the game is incomplete: there are no mods in '{d.ModsRoot}'; unpack the game again")
            .Which.DeveloperHint.Should().Contain("dotnet build DualFrontier.sln");
    }

    /// <summary>
    /// The host asks before it opens a window, so the answer has to be that of the start, word for word.
    /// </summary>
    [Fact]
    public void Probe_RefusesWhatTheStartWouldRefuse_WithoutASession()
    {
        using var d = Distribution.WithModsDirectory();
        AssertSameRefusal("dualfrontier.absent");

        d.WriteManifestOnlyMod("needy", "tests.composer.needy");
        AssemblyFile.Write(Path.Combine(d.ModsRoot, "needy", "tests.composer.needy.dll"), "Df.Test.Absent");
        AssertSameRefusal("dualfrontier.absent");
        AssertSameRefusal("tests.composer.needy");

        d.WriteManifestOnlyMod("copy-of-needy", "tests.composer.needy");
        AssertSameRefusal("tests.composer.needy");

        void AssertSameRefusal(string rootMod)
        {
            Action probe = () => EngineComposer.Probe(Manifest(rootMod), d.Root);
            Action start = () => Compose(d, bridge: null, rootMod);
            string refusal = start.Should().Throw<CannotStartException>().Which.Message;
            probe.Should().Throw<CannotStartException>().Which.Message.Should().Be(refusal);
        }
    }

    [Fact]
    public void Probe_RefusesANativeLibraryOfAnotherVersion()
    {
        using var d = Distribution.WithModsDirectory();

        Action probe = () => EngineComposer.Probe(Manifest(), d.Root, abiVersion: () => int.MaxValue);

        probe.Should().Throw<BootstrapFailedException>();
    }

    [Fact]
    public void Probe_FindsNothingAgainstAGameThatStarts()
    {
        using var d = Distribution.WithModsDirectory();
        d.CopyDeployedFixture(ScenarioAssembly);
        d.WriteManifestOnlyMod("optional", "tests.composer.optional");

        Action probe = () => EngineComposer.Probe(Manifest(ScenarioModId), d.Root);

        probe.Should().NotThrow("a mod that no root mod is, is none of its business");
    }

    [Fact]
    public void CreateSession_NamesTheOneRootModThatIsAbsent()
    {
        using var d = Distribution.WithModsDirectory();
        d.WriteManifestOnlyMod("present", "tests.composer.present");

        Action compose = () => Compose(d, bridge: null, "tests.composer.present", "dualfrontier.absent");

        compose.Should().Throw<CannotStartException>()
            .WithMessage("the game is incomplete: the mod 'dualfrontier.absent' is missing*found: tests.composer.present*",
                "the refusal names the id the distribution declared, not a path derived from it");
    }

    /// <summary>
    /// The unreadable manifest can be the one of the absent mod, and only its text says what is wrong with it.
    /// </summary>
    [Theory]
    [InlineData(false, "the game is incomplete: there are no mods in '*' (")]
    [InlineData(true, "the game is incomplete: the mod 'dualfrontier.absent' is missing*found: tests.composer.present*(")]
    public void CreateSession_SaysWhyAManifestCannotBeRead_WhenARootModIsAbsent(bool withAnotherMod, string begins)
    {
        using var d = Distribution.WithModsDirectory();
        if (withAnotherMod)
            d.WriteManifestOnlyMod("present", "tests.composer.present");
        string broken = Directory.CreateDirectory(Path.Combine(d.ModsRoot, "broken")).FullName;
        File.WriteAllText(Path.Combine(broken, "mod.manifest.json"), """{ "manifestVersion": "3" }""");

        Action compose = () => Compose(d, bridge: null, "dualfrontier.absent");

        compose.Should().Throw<CannotStartException>().WithMessage(
            $"{begins}The manifest in '{broken}' cannot be read: *required field 'id'*); unpack the game again");
    }

    [Fact]
    public void CreateSession_NamesAGameAssemblyThatARootModNeedsAndTheDistributionLacks()
    {
        using var d = Distribution.WithModsDirectory();
        d.WriteManifestOnlyMod("needy", "tests.composer.needy");
        AssemblyFile.Write(Path.Combine(d.ModsRoot, "needy", "tests.composer.needy.dll"), "Df.Test.Absent");

        Action compose = () => Compose(d, bridge: null, "tests.composer.needy");

        compose.Should().Throw<CannotStartException>()
            .WithMessage($"the game is incomplete:*'{d.Root}': Df.Test.Absent.dll (needed by tests.composer.needy); " +
                         "unpack the game again");
    }

    [Fact]
    public void CreateSession_DoesNotJudgeAModOutsideTheRootSet()
    {
        using var d = Distribution.WithModsDirectory();
        d.CopyDeployedFixture(ScenarioAssembly);
        d.WriteManifestOnlyMod("optional", "tests.composer.optional");
        AssemblyFile.Write(Path.Combine(d.ModsRoot, "optional", "tests.composer.optional.dll"), "Df.Test.Absent");

        Action compose = () => Compose(d, bridge: null, ScenarioModId).Dispose();

        compose.Should().NotThrow("the player's choice is judged when the menu applies it");
    }

    [Fact]
    public void CreateSession_RefusesWhenTwoDirectoriesDeclareTheSameId()
    {
        // A renamed mod directory can leave the old one beside it. Discovery returns filesystem
        // order, so taking either would make the product depend on that order.
        using var d = Distribution.WithModsDirectory();
        d.WriteManifestOnlyMod("copy-a", "tests.composer.twin");
        d.WriteManifestOnlyMod("copy-b", "tests.composer.twin");

        Action compose = () => Compose(d, bridge: null, "tests.composer.twin");

        compose.Should().Throw<CannotStartException>()
            .WithMessage("*tests.composer.twin*")
            .WithMessage("*copy-a*")
            .WithMessage("*copy-b*", "both paths are named so the stale one can be identified");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void CreateSession_RunningLoop_PublishesTickAdvancedCommandsThroughBridge()
    {
        // Each drain empties the bridge, so the count adds up over the polls. The loop has a wide
        // time limit, because one fixed sleep would fail on a loaded machine.
        var bridge = new PresentationBridge();
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d, bridge);

        int tickCommandCount = 0;
        int lastTickValue = -1;
        void Drain() => bridge.DrainCommands(cmd =>
        {
            if (cmd is TickAdvancedCommand tac)
            {
                tickCommandCount++;
                lastTickValue = tac.Tick;
            }
        });

        try
        {
            session.Loop.Start();
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (DateTime.UtcNow < deadline && tickCommandCount < 2)
            {
                Drain();
                if (tickCommandCount < 2) Thread.Sleep(25);
            }
        }
        finally
        {
            session.Loop.Stop();
        }
        Drain();

        tickCommandCount.Should().BeGreaterThanOrEqualTo(2,
            $"expected at least 2 TickAdvancedCommand publishes, observed {tickCommandCount}");
        lastTickValue.Should().BeGreaterThanOrEqualTo(tickCommandCount - 1,
            $"expected monotonic tick values, last={lastTickValue}, count={tickCommandCount}");
    }

    [Fact]
    public void MenuFlow_OpenCommitClose_LeavesEditingFalse()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);

        session.Controller.BeginEditing();
        session.Controller.IsEditing.Should().BeTrue();

        CommitResult commit = session.Controller.Commit();
        commit.Success.Should().BeTrue();
        session.Controller.IsEditing.Should().BeFalse();
    }

    [Fact]
    public void MenuFlow_OpenCancelClose_LeavesEditingFalse()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);

        session.Controller.BeginEditing();
        session.Controller.IsEditing.Should().BeTrue();

        session.Controller.Cancel();
        session.Controller.IsEditing.Should().BeFalse();
    }

    [Fact]
    public void MenuFlow_OpenWithoutCommitOrCancel_StaysEditing()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);

        session.Controller.BeginEditing();
        session.Controller.IsEditing.Should().BeTrue();

        session.Controller.GetEditableState().Should().NotBeNull();
        session.Controller.IsEditing.Should().BeTrue();
    }

    [Fact]
    public void MenuFlow_BeginEditing_PausesGameLoop()
    {
        // The pipeline's own flag does not stop the loop; the hold that the composer gives the menu does
        // (MOD_OS_ARCHITECTURE section 9.2, hot reload through the menu).
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);

        session.Loop.IsPaused.Should().BeFalse("the loop is unpaused at construction");

        session.Controller.BeginEditing();

        session.Loop.IsPaused.Should().BeTrue();
    }

    [Fact]
    public void MenuFlow_Cancel_ResumesGameLoop()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);
        session.Controller.BeginEditing();
        session.Loop.IsPaused.Should().BeTrue("precondition for this test");

        session.Controller.Cancel();

        session.Loop.IsPaused.Should().BeFalse(
            "the end of the session releases the hold on the loop");
    }

    [Fact]
    public void MenuFlow_CommitSuccess_ResumesGameLoop()
    {
        using var d = Distribution.WithModsDirectory();
        using EngineSession session = Compose(d);
        session.Controller.BeginEditing();
        session.Loop.IsPaused.Should().BeTrue("precondition for this test");

        CommitResult result = session.Controller.Commit();

        result.Success.Should().BeTrue("no toggles applied — Commit on a clean session is a no-op");
        session.Loop.IsPaused.Should().BeFalse(
            "the end of the session releases the hold on the loop");
    }

    [Fact]
    public void DefaultModDiscoverer_FindsEveryShippedModInTheProductionModsRoot()
    {
        // Exact on purpose: a mod that joins or leaves mods/ has to be named here
        // (MOD_OS_ARCHITECTURE section 1.1, three mod kinds).
        string modsRoot = Path.Combine(Repository.Root, "mods");
        var discoverer = new DefaultModDiscoverer(modsRoot);

        IReadOnlyList<DiscoveredModInfo> discovered = discoverer.Discover().Mods;

        discovered.Select(x => x.Manifest.Id).Should().BeEquivalentTo(
            "dualfrontier.example",
            "dualfrontier.vanilla.core",
            "dualfrontier.vanilla.combat",
            "dualfrontier.vanilla.magic",
            "dualfrontier.vanilla.inventory",
            "dualfrontier.vanilla.pawn",
            "dualfrontier.vanilla.world",
            "dualfrontier.weather.contracts",
            "dualfrontier.weather",
            ScenarioModId);

        DiscoveredModInfo weatherContracts = discovered.Single(
            x => x.Manifest.Id == "dualfrontier.weather.contracts");
        weatherContracts.Manifest.Kind.Should().Be(ModKind.Shared);
        weatherContracts.Manifest.EntryAssembly.Should().BeEmpty();
        weatherContracts.Manifest.EntryType.Should().BeEmpty();

        DiscoveredModInfo weather = discovered.Single(x => x.Manifest.Id == "dualfrontier.weather");
        weather.Manifest.Kind.Should().Be(ModKind.Regular);
        weather.Manifest.Dependencies.Select(x => x.ModId)
            .Should().Contain("dualfrontier.weather.contracts",
                "a regular mod must LIST the shared vendor whose event type it uses");

        DiscoveredModInfo core = discovered.Single(
            x => x.Manifest.Id == "dualfrontier.vanilla.core");
        core.Manifest.Kind.Should().Be(ModKind.Shared, "it vends the types the slices share");
        core.Manifest.EntryAssembly.Should().BeEmpty("a shared mod has no entry point");
        core.Manifest.EntryType.Should().BeEmpty("a shared mod has no entry point");

        foreach (string slice in new[] { "combat", "magic", "inventory", "pawn", "world" })
        {
            string id = $"dualfrontier.vanilla.{slice}";
            DiscoveredModInfo mod = discovered.Single(x => x.Manifest.Id == id);
            mod.Manifest.Kind.Should().Be(ModKind.Regular);
            mod.Manifest.Dependencies.Should().ContainSingle(
                $"vanilla.{slice} uses no mod but the shared vendor");
            mod.Manifest.Dependencies[0].ModId.Should().Be("dualfrontier.vanilla.core");
        }
    }
}
