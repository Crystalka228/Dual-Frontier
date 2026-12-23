using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using Xunit;
using TickRates = DualFrontier.Contracts.Attributes.TickRates;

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

        // The first handler stays on the bus: its system subscribed without the mod API.
        var again = new Trace();
        ApplyFaultySystem(h, again);
        h.Tick();

        again.Ticks.Should().Be(1);
    }

    /// <summary>
    /// The system subscribed without the mod API, so its handler is still on the bus after the
    /// unload and can fault under the id of a mod that is not active.
    /// </summary>
    [Fact]
    public void AFaultOfAHandlerThatOutlivedItsMod_DoesNotSkipTheNextLoad()
    {
        using var h = new ApplyHarness();
        ApplyFaultySystem(h, new Trace { HandlerThrows = true });
        h.Pipeline.UnloadMod(Faulty);
        h.Services.Pawns.Publish(new SyncSignal());
        h.Pipeline.GetFaultHandlerForTests().GetFaultedMods().Should().Equal(Faulty);

        var again = new Trace();
        ApplyFaultySystem(h, again);
        h.Tick();

        again.Ticks.Should().Be(1);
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

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(HealthyState) })]
    [TickRate(TickRates.REALTIME)]
    internal sealed class HealthySystem : SystemBase
    {
        private readonly Trace _trace;

        public HealthySystem(Trace trace) => _trace = trace;

        public override void Update(float delta) => _trace.Ticks++;
    }
}
