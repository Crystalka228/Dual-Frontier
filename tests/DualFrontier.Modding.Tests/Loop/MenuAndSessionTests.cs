using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Distribution;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// The mod menu of a composed session: it waits for the tick without holding the thread that draws, it can be
/// interrupted by the end of the game, and what the start and the mods had to say can be read.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class MenuAndSessionTests
{
    private const string Mod = "tests.session.menu";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public void TheMenu_OpensWhenTheRunningTickHasEnded_AndDoesNotWaitItself()
    {
        using var system = new SlowSystem();
        using EngineSession session = Compose();
        Load(session, system);
        session.Loop.Start();
        system.WaitUntilInTick();

        session.Controller.BeginEditing();
        session.Controller.Update();

        session.Controller.State.Should().Be(ModMenuState.WaitingForTick);
        session.Controller.IsEditing.Should().BeFalse();
        session.Controller.Toggle(Mod).Should().Be(ToggleResult.Busy);
        session.Loop.IsPaused.Should().BeTrue();

        system.LetGo();
        SpinWait.SpinUntil(() =>
        {
            session.Controller.Update();
            return session.Controller.IsEditing;
        }, Patience).Should().BeTrue();
        system.InTick.Should().BeFalse();
        int ticks = system.Ticks;
        session.Controller.Toggle(Mod);
        session.Controller.Commit().NewlyInactiveModIds.Should().Equal(Mod);
        system.Ticks.Should().Be(ticks);
        session.Loop.IsPaused.Should().BeFalse();
    }

    [Fact]
    public void AMenuThatIsClosedWhileItWaits_LetsTheSimulationGoOn()
    {
        using var system = new SlowSystem();
        using EngineSession session = Compose();
        Load(session, system);
        session.Loop.Start();
        system.WaitUntilInTick();
        session.Controller.BeginEditing();

        session.Controller.Cancel();

        session.Controller.State.Should().Be(ModMenuState.Closed);
        session.Loop.IsPaused.Should().BeFalse();
        system.LetGo();
        SpinWait.SpinUntil(() => system.Ticks > 2, Patience).Should().BeTrue();
    }

    /// <summary>
    /// The window can be closed between any two steps. Each length of the way is tried, until one is the whole.
    /// The seeder comes late enough that every kind of step lies before it.
    /// </summary>
    [Fact]
    public void AGameThatEndsInTheMiddleOfACommit_EndsWell()
    {
        bool committed = false;
        for (int frames = 0; !committed; frames++)
        {
            var log = new StringWriter();
            var steps = new System.Collections.Generic.List<ShutdownStep>();
            EngineSession session = Compose(new ShutdownTransactionHooks
            {
                Log = new EngineLog(() => TextWriter.Null, () => log),
                OnStep = steps.Add,
            }, WithTheWeather());
            Load(session, new QuietSystem());
            session.Loop.Start();
            Open(session);
            session.Controller.Toggle(Mod).Should().Be(ToggleResult.Toggled);
            session.Controller.Toggle(WeatherOnDisk.Weather, withOthers: true).Should().Be(ToggleResult.Toggled);
            session.Controller.BeginCommit();
            for (int i = 0; i < frames; i++)
                Step(session.Controller);
            committed = session.Controller.State == ModMenuState.Closed;

            session.Dispose();

            string at = $"after {frames} steps: {log}";
            steps.Should().EndWith([ShutdownStep.WorldDisposed], at);
            log.ToString().Should().Contain("session closed").And.Contain(", 0 warning(s)", at);
            Field<ModLoader>(Pipeline(session), "_loader").GetLoaded().Should().BeEmpty(at);
            session.Controller.BeginEditing();
            session.Controller.State.Should().Be(ModMenuState.Closed);
        }
    }

    [Fact]
    public void WhatTheStartWarnedAbout_CanBeReadAfterIt()
    {
        using var mods = new TemporaryMods(EngineComposer.ModsDirectoryName);
        mods.CopyFixture("Fixture.RegularMod_MissingOptional");
        string broken = Directory.CreateDirectory(Path.Combine(mods.Root, "broken")).FullName;
        File.WriteAllText(Path.Combine(broken, "mod.manifest.json"), "{ \"id\": ");
        var log = new StringWriter();
        using EngineSession session = Compose(
            new ShutdownTransactionHooks { Log = new EngineLog(() => TextWriter.Null, () => log) },
            Path.GetDirectoryName(mods.Root)!, "tests.regular.missopt");

        ValidationWarning warning = session.Start.Warnings.Should().ContainSingle().Subject;
        warning.ModId.Should().Be("tests.regular.missopt");
        warning.Kind.Should().Be(ValidationWarningKind.OptionalDependencyAbsent);
        warning.OtherModId.Should().Be("tests.regular.absent");
        ModDiscoveryProblem problem = session.Start.Problems.Should().ContainSingle().Subject;
        problem.Paths.Should().Equal(broken);
        problem.Reason.Should().NotBeNullOrEmpty();
        problem.Message.Should().EndWith(problem.Reason);
        session.Dispose();
        log.ToString().Should().Contain("[START][WARNING][tests.regular.missopt] ").And.Contain($"[START][WARNING][mods] {problem.Message}");
    }

    [Fact]
    public void AFault_CanBeReadWhileTheModRunsAndAfterItLeft_WithTheTick()
    {
        using EngineSession session = Compose();
        Load(session, new ThrowingSystem());
        long before = session.FaultRevision;
        var scheduler = Field<DualFrontier.Core.Scheduling.ParallelSystemScheduler>(session, "_scheduler");
        scheduler.ExecuteTick(0.1f);
        scheduler.ExecuteTick(0.1f);

        ModFault fault = session.ReadFaults().Should().ContainSingle().Subject;
        fault.Should().Be(new ModFault(
            new ModFaultReport(
                Mod, typeof(ThrowingSystem).FullName, ModActivity.Update, EventType: null,
                "System.InvalidOperationException", "deliberate fault"),
            FirstTick: 0, LastTick: 0, Count: 1, IsCounted: true));
        session.FaultRevision.Should().BeGreaterThan(before);

        Pipeline(session).UnloadMod(Mod);
        session.ReadFaults().Should().Equal(fault with { IsCounted = false });
    }

    [Fact]
    public void AFaultThatAHostReports_DegradesTheSession_UntilTheModLeaves()
    {
        using EngineSession session = Compose();
        Load(session, new QuietSystem());

        Field<ModLoader>(Pipeline(session), "_loader").HandleModFault(Mod, new ModIsolationException("reached too far"));

        session.Health.Reasons.Should().ContainSingle().Which.ModId.Should().Be(Mod);
        ModFault fault = session.ReadFaults().Should().ContainSingle().Subject;
        fault.First.System.Should().BeNull();
        fault.FirstMessage.Should().Be($"{typeof(ModIsolationException)}: reached too far");
        Pipeline(session).UnloadMod(Mod);
        session.Health.Should().BeSameAs(EngineHealth.Normal);
    }

    private static void Open(EngineSession session)
    {
        session.Controller.BeginEditing();
        SpinWait.SpinUntil(() =>
        {
            session.Controller.Update();
            return session.Controller.IsEditing;
        }, Patience).Should().BeTrue();
    }

    private static void Step(ModMenuController controller)
    {
        long before = controller.Revision;
        SpinWait.SpinUntil(() =>
        {
            controller.Update();
            return controller.Revision != before || controller.State == ModMenuState.Closed;
        }, Patience).Should().BeTrue();
    }

    // The fixtures lie beside the tests, and a folder with the two mods alone is what the menu shall find.
    private static string WithTheWeather()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "WeatherAlone");
        foreach (string mod in new[] { "dualfrontier.weather.contracts", "DualFrontier.Mod.Weather" })
        {
            string folder = Path.Combine(root, EngineComposer.ModsDirectoryName, mod);
            if (!Directory.Exists(folder))
                TemporaryMods.CopyFixtureFiles(mod, Directory.CreateDirectory(folder).FullName);
        }
        return root;
    }

    private static EngineSession Compose(
        ShutdownTransactionHooks? hooks = null, string? root = null, params string[] rootMods)
    {
        DistributionManifest manifest = EmptyDistribution.Manifest with { RootMods = rootMods };
        return EngineComposer.CreateSession(new PresentationBridge(), manifest, root ?? AppContext.BaseDirectory, hooks);
    }

    private static void Load<T>(EngineSession session, T system) where T : SystemBase
    {
        ModIntegrationPipeline pipeline = Pipeline(session);
        ApplyHarness.AddTo(
            Field<ModLoader>(pipeline, "_loader"), Mod, api => api.RegisterSystem(_ => system), new[] { typeof(T) },
            MenuHarness.Manifest(Mod));
        PipelineResult result = pipeline.Apply(new[] { Mod });
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static ModIntegrationPipeline Pipeline(EngineSession session)
        => Field<ModIntegrationPipeline>(session, "_pipeline");

    private static T Field<T>(object owner, string name)
        => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    internal struct State : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(State) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class QuietSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(State) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class ThrowingSystem : SystemBase
    {
        public override void Update(float delta) => throw new InvalidOperationException("deliberate fault");
    }

    /// <summary>Stays in its first tick until the test lets it go.</summary>
    [SystemAccess(reads: new Type[0], writes: new[] { typeof(State) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class SlowSystem : SystemBase, IDisposable
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _go = new();
        private int _ticks;
        private volatile bool _inTick;

        public int Ticks => Volatile.Read(ref _ticks);

        public bool InTick => _inTick;

        public void WaitUntilInTick() => _entered.Wait(Patience).Should().BeTrue();

        public void LetGo() => _go.Set();

        public override void Update(float delta)
        {
            _inTick = true;
            _entered.Set();
            _go.Wait(Patience);
            Interlocked.Increment(ref _ticks);
            _inTick = false;
        }

        public new void Dispose() => _go.Set();
    }
}
