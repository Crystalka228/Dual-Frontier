using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Weather;
using Xunit;
using TickRates = DualFrontier.Contracts.Attributes.TickRates;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// The read-only view of a composed session. It answers with values, so that a tool which keeps an
/// answer does not keep a mod loaded (MOD_OS_ARCHITECTURE section 9.4, the unload chain).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class EngineProbeTests
{
    private const string Healthy = "tests.probe.healthy";
    private const string Faulty = "tests.probe.faulty";
    private const string Weather = "dualfrontier.weather";

    [Fact]
    public void AFreshSession_IsAtTickZero_Running_AndEmpty()
    {
        using EngineSession session = Compose();
        EngineProbe probe = session.OpenProbe();

        probe.Tick.Should().Be(0);
        probe.PauseOwners.Should().Be(PauseOwners.None);
        probe.Health.Should().BeSameAs(EngineHealth.Normal);
        probe.ReadMods().Should().BeEmpty();
        probe.ReadSystems().Should().BeEmpty();
        session.OpenProbe().Should().BeSameAs(probe);
    }

    [Fact]
    public void AFaultedMod_IsShownWithItsFirstMessage_AndDegradesTheHealth()
    {
        using EngineSession session = Compose();
        EngineProbe probe = session.OpenProbe();
        Load(session, Healthy, new QuietSystem(), "1.2.3");
        Load(session, Faulty, new ThrowingSystem(), "0.4.0");
        Edit(session);

        SchedulerOf(session).ExecuteTick(0.1f);

        IReadOnlyList<ModStatus> mods = probe.ReadMods();
        mods.Should().HaveCount(2);
        mods[0].Should().Be(new ModStatus(Healthy, "1.2.3", FirstFault: null));
        mods[1].Id.Should().Be(Faulty);
        mods[1].Version.Should().Be("0.4.0");
        mods[1].FirstFault.Should().Contain("deliberate fault");
        probe.Health.Reasons.Should().ContainSingle().Which.ModId.Should().Be(Faulty);
        probe.Tick.Should().Be(1);
    }

    [Fact]
    public void AnUnloadedMod_LeavesTheAnswerAtOnce_WhileTheEditIsStillOpen()
    {
        using EngineSession session = Compose();
        Load(session, Healthy, new QuietSystem(), "1.0.0");
        EngineProbe probe = session.OpenProbe();
        probe.ReadMods().Should().ContainSingle();

        PipelineOf(session).UnloadMod(Healthy);

        probe.ReadMods().Should().BeEmpty();
        probe.ReadSystems().Should().BeEmpty();
    }

    /// <summary>
    /// The mods are real ones in contexts of their own. The answers stay referenced during the unload,
    /// which would time out with a warning if one of them led to a type of the mod.
    /// </summary>
    [Fact]
    public void TheAnswersNameTheSystemsOfAMod_AndDoNotKeepTheModLoaded()
    {
        using EngineSession session = Compose();
        ModIntegrationPipeline pipeline = PipelineOf(session);
        PipelineResult applied = pipeline.Apply(new[] { WeatherHarness.ContractsPath, WeatherHarness.WeatherPath });
        applied.Success.Should().BeTrue(ApplyHarness.Describe(applied));
        EngineProbe probe = session.OpenProbe();
        SchedulerOf(session).ExecuteTick(0.1f);

        IReadOnlyList<SystemStatus> systems = probe.ReadSystems();
        IReadOnlyList<ModStatus> mods = probe.ReadMods();
        IReadOnlyList<ValidationWarning> warnings = pipeline.UnloadMod(Weather);

        systems.Select(system => system.Name).Should().BeEquivalentTo(
            "DualFrontier.Mod.Weather.WeatherSystem", "DualFrontier.Mod.Weather.WeatherPresentationSystem");
        systems.Should().OnlyContain(system => system.Owner == "mod." + Weather);
        systems.Select(system => system.Phase).Should().BeInAscendingOrder().And.StartWith(0);
        mods.Should().ContainSingle().Which.Id.Should().Be(Weather);
        warnings.Should().BeEmpty();
    }

    [Fact]
    public void TheWorldIsLentToPostedWorkOnly_AndNotWhileModsAreEdited()
    {
        using EngineSession session = Compose();
        EngineProbe probe = session.OpenProbe();
        Action outside = () => probe.TryGetWorld(out _);
        outside.Should().Throw<InvalidOperationException>();
        session.Loop.Start();

        (bool Lent, bool HasRegistry) running = Ask(session, () =>
            (probe.TryGetWorld(out NativeWorld? world), world?.Registry is not null));
        session.Controller.BeginEditing();
        (bool Lent, bool HasRegistry) editing = Ask(session, () =>
            (probe.TryGetWorld(out NativeWorld? world), world is not null));
        session.Controller.Cancel();
        (bool Lent, bool HasRegistry) after = Ask(session, () =>
            (probe.TryGetWorld(out NativeWorld? world), world is not null));

        running.Should().Be((true, true));
        editing.Should().Be((false, false));
        after.Should().Be((true, true));
    }

    /// <summary>The menu closes under a pause of the bridge, which must outlast it.</summary>
    [Fact]
    public void ClosingTheModMenu_DoesNotReleaseThePauseOfTheBridge()
    {
        using EngineSession session = Compose();
        SimulationWork<SimulationState> pause = session.Loop.Post(session.Loop.PauseForBridge);
        session.Loop.Start();
        LoopHarness.Answer(pause);

        session.Controller.BeginEditing();
        PauseOwners during = session.OpenProbe().PauseOwners;
        session.Controller.Cancel();

        during.Should().Be(PauseOwners.Bridge | PauseOwners.Engine);
        Ask(session, session.Loop.ReadState).Should().Be(new SimulationState(0, PauseOwners.Bridge));
    }

    /// <summary>The refusal belongs to the first step of the transaction, so its order stays as it is.</summary>
    [Fact]
    public void WorkThatWaitsAtTheShutdown_IsRefusedBeforeTheFencePasses()
    {
        SimulationWork<int>? waiting = null;
        bool? refusedAtFence = null;
        EngineSession session = Compose(new ShutdownTransactionHooks
        {
            OnStep = step =>
            {
                if (step == ShutdownStep.FencePassed)
                    refusedAtFence = waiting!.Completion.IsFaulted;
            },
        });
        waiting = session.Loop.Post(() => 0);

        session.Dispose();

        refusedAtFence.Should().BeTrue();
        session.Loop.Post(() => 0).Completion.IsFaulted.Should().BeTrue();
    }

    private static T Ask<T>(EngineSession session, Func<T> body) => LoopHarness.Answer(session.Loop.Post(body));

    private static EngineSession Compose(ShutdownTransactionHooks? hooks = null)
        => EngineComposer.CreateSession(
            new PresentationBridge(), EmptyDistribution.Manifest, AppContext.BaseDirectory, hooks);

    /// <summary>Opens and commits the mod menu without a change, as the end of every edit does.</summary>
    private static void Edit(EngineSession session)
    {
        session.Controller.BeginEditing();
        session.Controller.Commit().Success.Should().BeTrue();
    }

    private static void Load<T>(EngineSession session, string modId, T system, string version) where T : SystemBase
    {
        ModIntegrationPipeline pipeline = PipelineOf(session);
        ApplyHarness.AddTo(
            Field<ModLoader>(pipeline, "_loader"), modId, api => api.RegisterSystem(_ => system), new[] { typeof(T) },
            new ModManifest { Id = modId, Name = modId, Version = version });
        PipelineResult result = pipeline.Apply(new[] { modId });
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static ModIntegrationPipeline PipelineOf(EngineSession session)
        => Field<ModIntegrationPipeline>(session, "_pipeline");

    private static ParallelSystemScheduler SchedulerOf(EngineSession session)
        => Field<ParallelSystemScheduler>(session, "_scheduler");

    private static T Field<T>(object owner, string name)
        => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    internal struct QuietState : IComponent { }

    internal struct ThrowingState : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(QuietState) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class QuietSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(ThrowingState) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class ThrowingSystem : SystemBase
    {
        public override void Update(float delta) => throw new InvalidOperationException("deliberate fault");
    }
}
