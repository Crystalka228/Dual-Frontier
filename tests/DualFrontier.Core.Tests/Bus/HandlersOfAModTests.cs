using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using Xunit;

namespace DualFrontier.Core.Tests.Bus;

/// <summary>
/// The handlers of a mod leave the bus by the context they were subscribed in, because a system can subscribe
/// where nothing else records it (MOD_OS_ARCHITECTURE section 9.4, the unload chain).
/// </summary>
public sealed class HandlersOfAModTests : IDisposable
{
    private readonly NativeWorld _world = new();
    private readonly DomainEventBus _bus = new();
    private readonly List<string> _heard = new();

    public void Dispose()
    {
        SystemExecutionContext.PopContext();
        _world.Dispose();
    }

    [Fact]
    public void OnlyTheHandlersOfTheMod_Leave_OfEveryEvent()
    {
        Subscribe("a.mod", "first system");
        Subscribe("a.mod", "second system");
        Subscribe("a.mod.too", "a mod whose id begins alike");
        Subscribe(null, "the core");
        _bus.Subscribe<Ping>(_ => _heard.Add("nobody"));

        _bus.DropHandlersOf("a.mod").Should().Be(4);
        _bus.Publish(new Ping());
        _bus.Publish(new Queued());
        _bus.FlushDeferred();

        _heard.Should().Equal(
            "a mod whose id begins alike", "the core", "nobody", "a mod whose id begins alike", "the core");
        _bus.DropHandlersOf("a.mod").Should().Be(0);
    }

    [Fact]
    public void AnEventWhoseLastHandlerLeft_CanBeSubscribedAgain()
    {
        Subscribe("a.mod", "first load");
        _bus.DropHandlersOf("a.mod");

        Subscribe("a.mod", "second load");
        _bus.Publish(new Ping());

        _heard.Should().Equal("second load");
    }

    /// <summary>
    /// Without a handler the bus must forget the event as well: its type belongs to the mod and would hold the load
    /// context for the rest of the game.
    /// </summary>
    [Fact]
    public void AnEventOfTheMod_IsNotHeldAfterItsLastHandlerLeft()
    {
        WeakReference type = SubscribeToAnEventOfItsOwn("a.mod");

        _bus.DropHandlersOf("a.mod").Should().Be(1);

        for (int i = 0; i < 50 && type.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        type.IsAlive.Should().BeFalse();
        GC.KeepAlive(_bus);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference SubscribeToAnEventOfItsOwn(string modId)
    {
        Type ofTheMod = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(modId), AssemblyBuilderAccess.RunAndCollect)
            .DefineDynamicModule(modId)
            .DefineType("OfTheMod", TypeAttributes.Public, typeof(object), [typeof(IEvent)])
            .CreateType();
        SystemExecutionContext.PushContext(new SystemExecutionContext(
            "a system", SystemOrigin.Mod, modId, new NullModFaultSink(), _world));
        GetType().GetMethod(nameof(SubscribeTo), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(ofTheMod).Invoke(null, [_bus]);
        SystemExecutionContext.PopContext();
        return new WeakReference(ofTheMod);
    }

    private static void SubscribeTo<TEvent>(DomainEventBus bus) where TEvent : IEvent => bus.Subscribe<TEvent>(_ => { });

    private void Subscribe(string? modId, string name)
    {
        SystemExecutionContext.PushContext(new SystemExecutionContext(
            name, modId is null ? SystemOrigin.Core : SystemOrigin.Mod, modId, new NullModFaultSink(), _world));
        _bus.Subscribe<Ping>(_ => _heard.Add(name));
        _bus.Subscribe<Queued>(_ => _heard.Add(name));
        SystemExecutionContext.PopContext();
    }

    private sealed record Ping : IEvent;

    [Deferred]
    private sealed record Queued : IEvent;
}
