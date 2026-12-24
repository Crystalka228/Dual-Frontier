using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using Xunit;

namespace DualFrontier.Core.Tests.Bus;

/// <summary>
/// While a mod is exchanged, two loads of it are on the bus side by side. What the bus holds of one of them
/// leaves without the other: its handlers and its queued events.
/// </summary>
public sealed class HandlersOfALoadTests : IDisposable
{
    private static int s_staticCalls;

    private readonly NativeWorld _world = new();
    private readonly GameServices _session = new();
    private readonly List<string> _heard = new();

    public HandlersOfALoadTests()
    {
        SystemExecutionContext.PopContext();
        s_staticCalls = 0;
    }

    public void Dispose()
    {
        SystemExecutionContext.PopContext();
        _world.Dispose();
    }

    private IGameServices Services => _session;

    [Fact]
    public void DroppingOneLoad_LeavesTheOtherLoadOfTheSameMod()
    {
        Listen("a.mod", 1, "earlier load");
        Listen("a.mod", 2, "later load");
        Listen("another.mod", 1, "another mod");
        Listen(null, 0, "the core");

        Services.DropHandlersOf("a.mod", 1).Should().Be(2);
        Services.Pawns.Publish(new Ping());
        Services.Pawns.Publish(new Queued("any"));
        _session.FlushDeferred();

        _heard.Should().Equal(
            "later load", "another mod", "the core", "later load", "another mod", "the core");
        Services.DropHandlersOf("a.mod", 1).Should().Be(0);
        Services.DropHandlersOf("a.mod", 2).Should().Be(2);
    }

    [Fact]
    public void DroppingAMod_TakesEveryLoad()
    {
        Listen("a.mod", 1, "earlier load");
        Listen("a.mod", 2, "later load");

        Services.DropHandlersOf("a.mod").Should().Be(4);
    }

    /// <summary>
    /// The delegates are equal, because a static method has no target. Were the second one passed over, the later
    /// load would lose its handler with the release of the earlier one, and nothing would say so.
    /// </summary>
    [Fact]
    public void TheSameStaticHandler_SubscribedByTwoLoads_IsTwoSubscriptions()
    {
        In("a.mod", 1, () => Services.Pawns.Subscribe<Ping>(CountStatic));
        In("a.mod", 2, () => Services.Pawns.Subscribe<Ping>(CountStatic));

        Services.Pawns.Publish(new Ping());
        s_staticCalls.Should().Be(2);

        Services.DropHandlersOf("a.mod", 1).Should().Be(1);
        Services.Pawns.Publish(new Ping());
        s_staticCalls.Should().Be(3);
    }

    /// <summary>
    /// A rebuild of the graph makes new contexts for systems that stay, so the loads are compared and not the
    /// contexts.
    /// </summary>
    [Fact]
    public void TheSameHandler_SubscribedTwiceByOneLoad_IsOne()
    {
        In("a.mod", 1, () => Services.Pawns.Subscribe<Ping>(CountStatic));
        In("a.mod", 1, () => Services.Pawns.Subscribe<Ping>(CountStatic));
        Services.Pawns.Publish(new Ping());
        s_staticCalls.Should().Be(1);
        Services.DropHandlersOf("a.mod").Should().Be(1);

        Services.Pawns.Subscribe<Ping>(CountStatic);
        Services.Pawns.Subscribe<Ping>(CountStatic);
        Services.Pawns.Publish(new Ping());
        s_staticCalls.Should().Be(2);
    }

    /// <summary>
    /// A system may take its handler off before it subscribes it. In the load that comes, that must not reach the
    /// handler of the load that still runs.
    /// </summary>
    [Fact]
    public void Unsubscribing_DoesNotTakeTheEqualHandlerOfTheOtherLoad()
    {
        In("a.mod", 1, () => Services.Pawns.Subscribe<Ping>(CountStatic));

        In("a.mod", 2, () => Services.Pawns.Unsubscribe<Ping>(CountStatic));
        Services.Pawns.Publish(new Ping());
        s_staticCalls.Should().Be(1);

        In("a.mod", 2, () => Services.Pawns.Subscribe<Ping>(CountStatic));
        In("a.mod", 1, () => Services.Pawns.Unsubscribe<Ping>(CountStatic));
        Services.DropHandlersOf("a.mod", 1).Should().Be(0);
        Services.DropHandlersOf("a.mod", 2).Should().Be(1);
    }

    /// <summary>
    /// A synchronous handler runs in the context of the publisher, so one that takes itself off does it there.
    /// </summary>
    [Fact]
    public void Unsubscribing_InAContextOfAnotherOwner_StillTakesTheHandler()
    {
        In("a.mod", 1, () => Services.Pawns.Subscribe<Ping>(CountStatic));
        In("another.mod", 2, () => Services.Pawns.Unsubscribe<Ping>(CountStatic));
        Services.DropHandlersOf("a.mod").Should().Be(0);

        In("a.mod", 1, () => Services.Pawns.Subscribe<Ping>(CountStatic));
        Services.Pawns.Unsubscribe<Ping>(CountStatic);
        Services.DropHandlersOf("a.mod").Should().Be(0);
    }

    [Fact]
    public void QueuedEventsOfALoad_AreDropped_AndTheOthersKeepTheirOrder()
    {
        Services.Pawns.Subscribe<Queued>(e => _heard.Add(e.Name));
        In("a.mod", 1, () => Services.Pawns.Publish(new Queued("earlier load, first")));
        In("a.mod", 2, () => Services.Pawns.Publish(new Queued("later load, first")));
        In("a.mod", 2, () => Services.Pawns.Publish(new Queued("later load, second")));
        In("another.mod", 2, () => Services.Pawns.Publish(new Queued("another mod")));
        In("a.mod", 2, () => Services.Pawns.Publish(new Queued("later load, third")));
        In("a.mod", 1, () => Services.Pawns.Publish(new Queued("earlier load, second")));

        Services.DropDeferredOf("a.mod", 2).Should().Be(3);
        Services.DropDeferredOf("a.mod", 2).Should().Be(0);
        _session.FlushDeferred();

        _heard.Should().Equal("earlier load, first", "another mod", "earlier load, second");
    }

    [Fact]
    public void AnEventQueuedWithNoContext_Stays()
    {
        Services.Pawns.Subscribe<Queued>(e => _heard.Add(e.Name));
        Services.Pawns.Publish(new Queued("nobody"));
        In(null, 0, () => Services.Pawns.Publish(new Queued("the core")));
        In("a.mod", 0, () => Services.Pawns.Publish(new Queued("a mod without a number")));

        Services.DropDeferredOf("a.mod", 0).Should().Be(1);
        _session.FlushDeferred();

        _heard.Should().Equal("nobody", "the core");
    }

    private static void CountStatic(Ping evt) => s_staticCalls++;

    private void Listen(string? modId, int load, string name) => In(modId, load, () =>
    {
        Services.Pawns.Subscribe<Ping>(_ => _heard.Add(name));
        Services.Pawns.Subscribe<Queued>(_ => _heard.Add(name));
    });

    private void In(string? modId, int load, Action body)
    {
        SystemExecutionContext.PushContext(new SystemExecutionContext(
            "a system", modId is null ? SystemOrigin.Core : SystemOrigin.Mod, modId, new NullModFaultSink(), _world,
            modLoad: load));
        try
        {
            body();
        }
        finally
        {
            SystemExecutionContext.PopContext();
        }
    }

    internal sealed record Ping : IEvent;

    [Deferred]
    internal sealed record Queued(string Name) : IEvent;
}
