using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using AwesomeAssertions;
using DualFrontier.Application.Bridge;
using DualFrontier.Application.Loop;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Loop;

/// <summary>
/// A session as the composer wires it: the fault of a mod degrades it until the mod is unloaded
/// (ENGINE_LIFECYCLE_AND_TRANSACTIONS section 4.1, making Degraded real), and its shutdown says what
/// it did (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1, the eight steps).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class SessionFaultAndShutdownLogTests
{
    private const string Mod = "tests.session.mod";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFaultDegradesTheSession_UntilTheModIsUnloaded(bool inAnEventHandler)
    {
        using EngineSession session = Compose();
        Parts parts = Parts.Of(session);
        parts.Load(Mod, new FaultySystem(throws: !inAnEventHandler));

        if (inAnEventHandler)
            parts.Services.Pawns.Publish(new Signal());
        else
            parts.Scheduler.ExecuteTick(0.1f);

        session.Health.Reasons.Should().ContainSingle().Which.ModId.Should().Be(Mod);

        parts.Pipeline.UnloadMod(Mod);

        session.Health.Should().BeSameAs(EngineHealth.Normal);
    }

    /// <summary>An observer of the health must not break the unload that tells it.</summary>
    [Fact]
    public void AThrowingHealthObserver_IsAWarningOfTheUnload()
    {
        using EngineSession session = Compose();
        Parts parts = Parts.Of(session);
        parts.Load(Mod, new FaultySystem(throws: true));
        parts.Scheduler.ExecuteTick(0.1f);
        session.HealthChanged += _ => throw new InvalidOperationException("observer boom");

        IReadOnlyList<ValidationWarning> warnings = parts.Pipeline.UnloadMod(Mod);

        warnings.Should().ContainSingle(w => w.Message.Contains("observer boom"));
        parts.Pipeline.GetActiveMods().Should().BeEmpty();
    }

    [Fact]
    public void TheShutdownSaysWhatItDroppedUnloadedAndWarnedAbout()
    {
        var log = new StringWriter();
        EngineSession session = Compose(new ShutdownTransactionHooks { Log = LogTo(log) });
        Parts parts = Parts.Of(session);
        parts.Load(Mod, new FaultySystem(throws: false));
        parts.Pipeline.OnModReleased = _ => throw new InvalidOperationException("two\nlines");
        parts.Services.Pawns.Publish(new QueuedSignal());
        parts.Services.Pawns.Publish(new QueuedSignal());

        session.Dispose();

        string[] lines = log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(2);
        lines[0].Should().StartWith($"[SHUTDOWN][WARNING][{Mod}] ").And.EndWith("two lines");
        lines[1].Should().Be(
            "[SHUTDOWN] session closed: 2 deferred event(s) dropped, 1 mod(s) unloaded, 1 warning(s).");
    }

    [Fact]
    public void AnAbortedShutdown_DoesNotClaimToBeClosed()
    {
        var log = new StringWriter();
        EngineSession session = Compose(new ShutdownTransactionHooks
        {
            Log = LogTo(log),
            WorldTeardownOverride = () => new WorldTeardownResult(Destroyed: false, ActiveSpans: 1, ActiveBatches: 0),
            OnAbort = _ => { },
        });

        session.Dispose();

        log.ToString().Should().BeEmpty();
    }

    [Fact]
    public void ALogThatThrows_DoesNotStopTheShutdown()
    {
        var log = new StringWriter();
        log.Dispose();
        var steps = new List<ShutdownStep>();
        EngineSession session = Compose(new ShutdownTransactionHooks { Log = LogTo(log), OnStep = steps.Add });
        Parts parts = Parts.Of(session);
        parts.Load(Mod, new FaultySystem(throws: false));
        parts.Pipeline.OnModReleased = _ => throw new InvalidOperationException("a warning to write");

        session.Dispose();

        steps.Should().EndWith(ShutdownStep.WorldDisposed);
    }

    /// <summary>
    /// The join of the thread uses four of the five seconds, so the pipeline has one left. The clock
    /// moves only when the test moves it, so the machine's load does not matter.
    /// </summary>
    [Fact]
    public void TheTwoWaitsOfTheFence_ShareOneDeadline()
    {
        var clock = new ManualClock();
        ShutdownAbortReport? abort = null;
        EngineSession session = Compose(new ShutdownTransactionHooks
        {
            Clock = clock,
            FenceDeadline = TimeSpan.FromSeconds(5),
            SimFenceOverride = _ =>
            {
                clock.Advance(TimeSpan.FromSeconds(4));
                return true;
            },
            PipelineQuiescentOverride = () =>
            {
                clock.Advance(TimeSpan.FromSeconds(0.5));
                return false;
            },
            OnAbort = report => abort = report,
        });

        session.Dispose();

        abort!.ThreadStopped.Should().BeTrue();
        abort.PipelineQuiescent.Should().BeFalse();
        clock.Elapsed.Should().Be(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void AFenceWhoseJoinUsedTheWholeDeadline_StillAsksThePipelineOnce()
    {
        var clock = new ManualClock();
        var steps = new List<ShutdownStep>();
        EngineSession session = Compose(new ShutdownTransactionHooks
        {
            Clock = clock,
            FenceDeadline = TimeSpan.FromSeconds(5),
            SimFenceOverride = deadline =>
            {
                clock.Advance(deadline);
                return true;
            },
            PipelineQuiescentOverride = () => true,
            OnStep = steps.Add,
            OnAbort = _ => { },
        });

        session.Dispose();

        steps.Should().StartWith(ShutdownStep.FencePassed).And.EndWith(ShutdownStep.WorldDisposed);
    }

    private static EngineLog LogTo(TextWriter writer) => new(() => TextWriter.Null, () => writer);

    private static EngineSession Compose(ShutdownTransactionHooks? hooks = null)
        => EngineComposer.CreateSession(
            new PresentationBridge(), EmptyDistribution.Manifest, AppContext.BaseDirectory, hooks);

    /// <summary>
    /// The parts of a composed session, which keeps them private. The wiring between them is what
    /// these tests are about, so they must come from the composer.
    /// </summary>
    private sealed record Parts(
        ModIntegrationPipeline Pipeline, ParallelSystemScheduler Scheduler, GameServices Services, ModLoader Loader)
    {
        public static Parts Of(EngineSession session)
        {
            var pipeline = Field<ModIntegrationPipeline>(session, "_pipeline");
            return new Parts(
                pipeline,
                Field<ParallelSystemScheduler>(pipeline, "_scheduler"),
                Field<GameServices>(session, "_services"),
                Field<ModLoader>(pipeline, "_loader"));
        }

        public void Load(string modId, FaultySystem system)
        {
            ApplyHarness.AddTo(
                Loader, modId, api => api.RegisterSystem(_ => system), new[] { typeof(FaultySystem) });
            PipelineResult result = Pipeline.Apply(new[] { modId });
            result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        }

        private static T Field<T>(object owner, string name)
            => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;
    }

    private sealed class ManualClock : TimeProvider
    {
        public TimeSpan Elapsed { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;

        public void Advance(TimeSpan by) => Elapsed += by;
    }

    internal sealed record Signal : IEvent;

    [Deferred]
    internal sealed record QueuedSignal : IEvent;

    internal struct State : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(State) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class FaultySystem : SystemBase
    {
        private readonly bool _throws;

        public FaultySystem(bool throws) => _throws = throws;

        protected override void OnInitialize()
            => Services.Pawns.Subscribe<Signal>(_ => throw new InvalidOperationException("deliberate handler fault"));

        public override void Update(float delta)
        {
            if (_throws)
                throw new InvalidOperationException("deliberate system fault");
        }
    }
}
