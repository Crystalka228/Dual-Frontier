using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// How long the fault of a mod lasts (MOD_OS_ARCHITECTURE section 9.5, the fault path): from the
/// first throw, in a system or in an event handler, until the mod is unloaded, and no longer.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ModFaultLifetimeTests
{
    private const string Faulty = "tests.fault.faulty";
    private const string Healthy = "tests.fault.healthy";

    [Fact]
    public void AModLoadedAgainAfterItsFault_Ticks()
    {
        using var h = new ApplyHarness();
        ApplyFaultySystem(h, new Trace { Throws = true });
        h.Tick();

        h.Pipeline.UnloadMod(Faulty);
        var again = new Trace();
        ApplyFaultySystem(h, again);
        h.Tick();
        h.Tick();

        again.Ticks.Should().Be(2);
    }

    [Fact]
    public void AFaultedModThatApplyUnloaded_TicksWhenLoadedAgain()
    {
        using var h = new ApplyHarness();
        ApplyFaultySystem(h, new Trace { Throws = true });
        h.Tick();

        h.Apply().Success.Should().BeTrue();
        h.ActiveIds().Should().BeEmpty("Apply first unloads the mods that faulted");
        var again = new Trace();
        ApplyFaultySystem(h, again);
        h.Tick();

        again.Ticks.Should().Be(1);
    }

    /// <summary>
    /// The batch below faults inside its own Apply and is then refused. The faulted-mod list alone
    /// would not show that the skip was left behind, so the case loads the mod again.
    /// </summary>
    [Fact]
    public void AFaultOfARefusedBatch_DoesNotOutliveIt()
    {
        using var h = new ApplyHarness();
        h.Add(Faulty, api =>
        {
            api.RegisterSystem(_ => new FaultySystem(new Trace { HandlerThrows = true }));
            api.RegisterWorldSeeder(_ =>
            {
                api.Publish(new SyncSignal());
                throw new InvalidOperationException("deliberate seeder failure");
            });
        }, new[] { typeof(FaultySystem) });
        h.Apply(Faulty).Success.Should().BeFalse();
        h.Pipeline.GetFaultHandlerForTests().GetFaultedMods().Should().BeEmpty();

        var again = new Trace();
        ApplyFaultySystem(h, again);
        h.Tick();

        again.Ticks.Should().Be(1);
    }

    /// <summary>
    /// The system subscribes past the mod API, which keeps no record of it. Its handlers go with the mod all the
    /// same, also with one that never became active, and those of another mod stay.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHandlersOfAMod_LeaveWithIt_HoweverItSubscribed(bool isRefused)
    {
        using var h = new ApplyHarness();
        var faulty = new Trace { HandlerThrows = true };
        var other = new Trace();
        h.Add(Healthy, api => api.RegisterSystem(_ => new FaultySystem(other)), new[] { typeof(FaultySystem) });
        h.Apply(Healthy).Success.Should().BeTrue();
        h.Add(Faulty, api =>
        {
            api.RegisterSystem(_ => new SubscribingSystem(faulty));
            if (isRefused)
                api.RegisterWorldSeeder(_ => throw new InvalidOperationException("deliberate seeder failure"));
        });
        h.Apply(Faulty).Success.Should().Be(!isRefused);

        h.Pipeline.UnloadMod(Faulty);
        h.Services.Pawns.Publish(new SyncSignal());
        h.Services.Pawns.Publish(new DeferredSignal());
        h.Tick();

        faulty.Handled.Should().Be(0);
        h.Faults.ReadFaults().Should().BeEmpty();
        other.Handled.Should().Be(2);
    }

    /// <summary>
    /// Code that a mod has left running can still throw under its id. A skip that began then would meet the next
    /// load, and a session that is degraded for a mod which is gone would never recover.
    /// </summary>
    [Fact]
    public void AFaultAfterTheUnload_DoesNotSkipTheNextLoad()
    {
        using var h = new ApplyHarness();
        ApplyFaultySystem(h, new Trace());
        int load = h.Pipeline.GetActiveModForTests(Faulty)!.Load;
        SystemExecutionContext late = h.Scheduler.ContextOfMod("a thread of the mod", Faulty, load);
        h.Pipeline.UnloadMod(Faulty);
        var degraded = new List<string>();
        h.Scheduler.OnModQuarantined = (modId, _) => degraded.Add(modId);
        late.RouteFault(new InvalidOperationException("late"), out _).Should().Be(FaultDisposition.ContainedMod);

        degraded.Should().BeEmpty();
        h.Faults.GetFaultedMods().Should().BeEmpty();
        h.Faults.GetLastFault(Faulty)!.IsCounted.Should().BeFalse();
        var again = new Trace();
        ApplyFaultySystem(h, again);
        h.Tick();

        again.Ticks.Should().Be(1);
        h.Faults.ReadFaults().Should().BeEmpty("it is active again");

        late.RouteFault(new InvalidOperationException("later still"), out _);
        h.Tick();
        again.Ticks.Should().Be(2, "that thread belongs to the load that has left");
    }

    [Fact]
    public void AFaultCausedByTheUnloadItself_EndsWithIt()
    {
        using var h = new ApplyHarness();
        h.Add(Faulty,
            api => api.RegisterSystem(_ => new FaultySystem(new Trace { HandlerThrows = true })),
            new[] { typeof(FaultySystem) },
            unload: () => h.Services.Pawns.Publish(new SyncSignal()));
        h.Apply(Faulty).Success.Should().BeTrue();

        h.Pipeline.UnloadMod(Faulty);

        h.Pipeline.GetFaultHandlerForTests().GetFaultedMods().Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AThrowingEventHandler_SkipsTheSystemsOfItsMod(bool deferred)
    {
        using var h = new ApplyHarness();
        var faulty = new Trace { HandlerThrows = true };
        var healthy = new Trace();
        ApplyFaultySystem(h, faulty);
        h.Add(Healthy, api => api.RegisterSystem(_ => new HealthySystem(healthy)), new[] { typeof(HealthySystem) });
        h.Apply(Healthy).Success.Should().BeTrue();

        if (deferred)
            h.Services.Pawns.Publish(new DeferredSignal());
        else
            h.Services.Pawns.Publish(new SyncSignal());
        h.Tick();
        int afterTheFault = faulty.Ticks;
        h.Tick();
        h.Tick();

        faulty.Handled.Should().Be(1);
        faulty.Ticks.Should().Be(afterTheFault);
        healthy.Ticks.Should().Be(3);
        h.Pipeline.GetFaultHandlerForTests().GetFaultedMods().Should().Equal(Faulty);
    }

    [Fact]
    public void UnloadAll_GoesInReverseLoadOrder()
    {
        using var h = new ApplyHarness();
        var unloaded = new List<string>();
        foreach (string id in new[] { "tests.order.first", "tests.order.second", "tests.order.third" })
        {
            h.Add(id, _ => { }, unload: () => unloaded.Add(id));
            h.Apply(id).Success.Should().BeTrue();
        }

        h.Pipeline.UnloadAll();

        unloaded.Should().Equal("tests.order.third", "tests.order.second", "tests.order.first");
    }

    private static void ApplyFaultySystem(ApplyHarness h, Trace trace)
    {
        h.Add(Faulty, api => api.RegisterSystem(_ => new FaultySystem(trace)), new[] { typeof(FaultySystem) });
        PipelineResult result = h.Apply(Faulty);
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    internal sealed class Trace
    {
        public bool Throws { get; init; }
        public bool HandlerThrows { get; init; }
        public int Ticks;
        public int Handled;
    }

    internal sealed record SyncSignal : IEvent;

    [Deferred]
    internal sealed record DeferredSignal : IEvent;

    internal struct FaultyState : IComponent { }

    internal struct HealthyState : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(FaultyState) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class FaultySystem : SystemBase
    {
        private readonly Trace _trace;

        public FaultySystem(Trace trace) => _trace = trace;

        protected override void OnInitialize()
        {
            Services.Pawns.Subscribe<SyncSignal>(_ => Handle());
            Services.Pawns.Subscribe<DeferredSignal>(_ => Handle());
        }

        public override void Update(float delta)
        {
            _trace.Ticks++;
            if (_trace.Throws)
                throw new InvalidOperationException("deliberate system fault");
        }

        private void Handle()
        {
            _trace.Handled++;
            if (_trace.HandlerThrows)
                throw new InvalidOperationException("deliberate handler fault");
        }
    }

    /// <summary>The same handlers on a system that writes nothing, so that it goes beside the other one.</summary>
    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    internal sealed class SubscribingSystem : SystemBase
    {
        private readonly Trace _trace;

        public SubscribingSystem(Trace trace) => _trace = trace;

        protected override void OnInitialize()
        {
            Services.Pawns.Subscribe<SyncSignal>(_ => Handle());
            Services.Inventory.Subscribe<DeferredSignal>(_ => Handle());
        }

        public override void Update(float delta) { }

        private void Handle()
        {
            _trace.Handled++;
            throw new InvalidOperationException("deliberate handler fault");
        }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(HealthyState) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class HealthySystem : SystemBase
    {
        private readonly Trace _trace;

        public HealthySystem(Trace trace) => _trace = trace;

        public override void Update(float delta) => _trace.Ticks++;
    }
}
