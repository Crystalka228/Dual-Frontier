using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;
using TickRates = DualFrontier.Contracts.Attributes.TickRates;

namespace DualFrontier.Modding.Tests.Api;

/// <summary>
/// A handler belongs to the mod whose API subscribed it, whatever code was running then
/// (MOD_OS_ARCHITECTURE section 4.2, publish and subscribe semantics). So its fault is the fault of that
/// mod and ends neither the delivery nor the engine.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class HandlerOwnerTests
{
    private const string Faulty = "tests.owner.faulty";
    private const string Bystander = "tests.owner.bystander";

    [Fact]
    public void AHandlerSubscribedInInitialize_ThatThrows_FaultsItsMod_AndTheOthersStillHear()
    {
        using var h = new ApplyHarness();
        int heard = 0;
        MustApply(h,
            h.Add(Faulty, api => api.Subscribe<Signal>(_ => throw new InvalidOperationException("deliberate"))),
            h.Add(Bystander, api => api.Subscribe<Signal>(_ => heard++)));

        Action publish = () => h.Services.Pawns.Publish(new Signal());

        publish.Should().NotThrow();
        heard.Should().Be(1);
        FaultedMods(h).Should().Equal(Faulty);
    }

    [Fact]
    public void ADeferredHandlerSubscribedInInitialize_ThatThrows_DoesNotEndTheTick()
    {
        using var h = new ApplyHarness();
        int heard = 0;
        MustApply(h,
            h.Add(Faulty, api => api.Subscribe<LateSignal>(_ => throw new InvalidOperationException("deliberate"))),
            h.Add(Bystander, api =>
            {
                api.Subscribe<LateSignal>(_ => heard++);
                api.RegisterSystem<Speaker>();
            }));

        Action tick = h.Tick;

        tick.Should().NotThrow();
        heard.Should().Be(1);
        FaultedMods(h).Should().Equal(Faulty);
    }

    [Fact]
    public void AHandlerSubscribedWhileAnotherModsSystemRuns_StillBelongsToItsOwnMod()
    {
        using var h = new ApplyHarness();
        IModApi? faulty = null;
        MustApply(h,
            h.Add(Faulty, api => faulty = api),
            h.Add(Bystander, api => api.RegisterSystem(_ => new Caller(
                () => faulty!.Subscribe<Signal>(_ => throw new InvalidOperationException("deliberate"))))));
        h.Tick();

        h.Services.Pawns.Publish(new Signal());

        FaultedMods(h).Should().Equal(Faulty);
    }

    private static IEnumerable<string> FaultedMods(ApplyHarness h)
        => h.Pipeline.GetFaultHandlerForTests().GetFaultedMods();

    private static void MustApply(ApplyHarness h, params string[] mods)
    {
        PipelineResult result = h.Apply(mods);
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    public sealed record Signal : IEvent;

    [Deferred]
    public sealed record LateSignal : IEvent;

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class Speaker : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) => context.Publish(new LateSignal());
        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class Caller : ISimulationSystem
    {
        private Action? _once;
        public Caller(Action once) => _once = once;
        public void Initialize(ISystemContext context) { }

        public void Tick(ISystemContext context)
        {
            _once?.Invoke();
            _once = null;
        }

        public void OnDispose() { }
    }
}
