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
/// While a mod is exchanged, two versions of it can throw. A fault belongs to the version that threw: it neither
/// stops the other one nor ends with it (MOD_OS_ARCHITECTURE section 9.5, the fault path).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class FaultsOfALoadTests
{
    private const string Mod = "tests.faults.of.a.load";

    [Fact]
    public void AFaultOfTheOldVersionDuringAReload_DoesNotStopTheNewOne()
    {
        using var h = new ApplyHarness();
        var released = new List<string>();
        h.Pipeline.OnModReleased = released.Add;
        Trace old = new() { HandlerThrows = true }, fresh = new();
        Start(h, old);
        ModFault? during = null;
        h.AddVersion(Mod, api =>
        {
            Register(api, fresh);
            api.Publish(new Signal());
            during = h.Faults.GetFault(Mod);
        });

        PipelineResult result = h.Exchange([Mod], Mod);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
        during.Should().NotBeNull("it must have faulted for this to mean anything");
        h.Tick();
        fresh.Ticks.Should().Be(1, "nothing is wrong with the version that runs");
        during!.ModLoad.Should().Be(LoadOf(h) - 1);
        h.Faults.GetFaultedMods().Should().BeEmpty();
        h.Faults.GetLastFault(Mod).Should().BeNull("the mod is well, and a player must not read that it was stopped");
        released.Should().Equal([Mod], "the host keeps the health of the session by the id");
    }

    /// <summary>Its systems do not run, and the next apply takes it out, whatever became of the version before it.</summary>
    [Fact]
    public void AFaultOfTheNewVersionWhileItStarts_StaysWithIt()
    {
        using var h = new ApplyHarness();
        var released = new List<string>();
        h.Pipeline.OnModReleased = released.Add;
        Trace old = new(), fresh = new() { HandlerThrows = true };
        Start(h, old);
        AddVersion(h, fresh, signalsInASeeder: true);

        h.Exchange([Mod], Mod).Success.Should().BeTrue();

        h.Pipeline.GetModsAtFault().Should().Equal(Mod);
        h.Faults.GetFault(Mod)!.ModLoad.Should().Be(LoadOf(h));
        released.Should().BeEmpty();
        h.Tick();
        (old.Ticks, fresh.Ticks).Should().Be((0, 0));
        h.Apply().UnloadedAtFault.Should().Equal(Mod);
        h.ActiveIds().Should().BeEmpty();
    }

    [Fact]
    public void ARefusal_EndsTheFaultOfTheCandidate_AndLeavesNoRecordOnTheRunningMod()
    {
        using var h = new ApplyHarness();
        var old = new Trace();
        Start(h, old);
        AddVersion(h, new Trace { HandlerThrows = true }, signalsInASeeder: true, failsInASeeder: true);

        h.Exchange([Mod], Mod).Success.Should().BeFalse();

        h.Faults.ReadFaults().Should().BeEmpty();
        h.Faults.GetLastFault(Mod).Should().BeNull();
        h.Tick();
        old.Ticks.Should().Be(1);
    }

    [Fact]
    public void ARefusal_KeepsATrueFaultOfTheOldVersion()
    {
        using var h = new ApplyHarness();
        var old = new Trace { HandlerThrows = true };
        Start(h, old);
        AddVersion(h, new Trace { HandlerThrows = true }, signalsInASeeder: true, failsInASeeder: true);

        h.Exchange([Mod], Mod).Success.Should().BeFalse();

        ModFault? fault = h.Faults.GetFault(Mod);
        fault.Should().NotBeNull("it was no fault of the version that was refused");
        fault!.ModLoad.Should().Be(LoadOf(h));
        fault.IsCounted.Should().BeTrue();
        h.Tick();
        old.Ticks.Should().Be(0, "its systems are skipped until it leaves");
        h.Apply().UnloadedAtFault.Should().Equal(Mod);
    }

    /// <summary>A refusal that took the id for one that has left would pass this fault over as a late one.</summary>
    [Fact]
    public void AfterARefusedReload_ALaterFaultOfTheOldVersion_IsStillContained()
    {
        using var h = new ApplyHarness();
        var old = new Trace();
        Start(h, old);
        AddVersion(h, new Trace(), failsInASeeder: true);
        h.Exchange([Mod], Mod).Success.Should().BeFalse();

        old.TickThrows = true;
        h.Tick();
        h.Tick();

        old.Ticks.Should().Be(1);
        h.Pipeline.GetModsAtFault().Should().Equal(Mod);
    }

    /// <summary>A thread that a version has left behind can throw at any time, and the id is that of the one that runs.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ALateFaultOfAVersionThatHasLeft_DoesNotStopTheOneThatRuns(bool wasReleased)
    {
        using var h = new ApplyHarness();
        Trace old = new(), fresh = new();
        Start(h, old);
        int late = LoadOf(h) + (wasReleased ? 0 : 1);
        AddVersion(h, fresh, failsInASeeder: !wasReleased);
        h.Exchange([Mod], Mod).Success.Should().Be(wasReleased);

        h.Scheduler.ContextOfMod("a thread of the mod", Mod, late)
            .RouteFault(new InvalidOperationException("late"), out _).Should().Be(FaultDisposition.ContainedMod);
        h.Tick();

        h.Faults.ReadFaults().Should().BeEmpty();
        (wasReleased ? fresh : old).Ticks.Should().Be(1);
    }

    [Fact]
    public void AModAtFault_IsNotKept_WhenItsNewVersionIsRefused()
    {
        using var h = new ApplyHarness();
        var old = new Trace { TickThrows = true };
        Start(h, old);
        h.Tick();
        AddVersion(h, new Trace(), failsInASeeder: true);

        PipelineResult result = h.Exchange([Mod], Mod);

        result.Success.Should().BeFalse();
        result.UnloadedAtFault.Should().Equal(Mod);
        h.ActiveIds().Should().BeEmpty();
        h.Faults.GetFaultedMods().Should().BeEmpty();
        h.Faults.GetLastFault(Mod)!.IsCounted.Should().BeFalse("the player still wants to know why it left");
    }

    private static int LoadOf(ApplyHarness h) => h.Pipeline.GetActiveModForTests(Mod)!.Load;

    private static void Start(ApplyHarness h, Trace trace)
        => h.Apply(h.Add(Mod, api => Register(api, trace))).Success.Should().BeTrue();

    private static void AddVersion(
        ApplyHarness h, Trace trace, bool signalsInASeeder = false, bool failsInASeeder = false)
        => h.AddVersion(Mod, api =>
        {
            Register(api, trace);
            api.RegisterWorldSeeder(context =>
            {
                if (signalsInASeeder)
                    context.Publish(new Signal());
                if (failsInASeeder)
                    throw new InvalidOperationException("deliberate seeder failure");
            });
        });

    private static void Register(IModApi api, Trace trace)
    {
        api.RegisterSystem(_ => new TracedSystem(trace));
        api.Subscribe<Signal>(_ =>
        {
            if (trace.HandlerThrows)
                throw new InvalidOperationException("deliberate handler fault");
        });
    }

    private sealed class Trace
    {
        public bool TickThrows;
        public bool HandlerThrows;
        public int Ticks;
    }

    private sealed record Signal : IEvent;

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    private sealed class TracedSystem(Trace trace) : SystemBase
    {
        public override void Update(float delta)
        {
            trace.Ticks++;
            if (trace.TickThrows)
                throw new InvalidOperationException("deliberate system fault");
        }
    }
}
