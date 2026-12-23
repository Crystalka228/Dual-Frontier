using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Core.Tests.Bus;

/// <summary>
/// <see cref="DomainEventBus"/> remembers the delivery mode of each event type that is published.
/// A mod's event type lives in a collectible load context, so that memory must not keep the type
/// alive. The event type here is emitted into a collectible assembly, and the bus outlives it.
/// </summary>
public sealed class DomainEventBusTypeCacheTests
{
    [Fact]
    public void Publish_DoesNotKeepTheEventTypeAlive()
        => AssertCollectedAfterPublish(deferred: false);

    [Fact]
    public void PublishAndFlushOfADeferredType_DoNotKeepTheEventTypeAlive()
        => AssertCollectedAfterPublish(deferred: true);

    private static void AssertCollectedAfterPublish(bool deferred)
    {
        var bus = new DomainEventBus();

        WeakReference eventType = PublishCollectibleEvent(bus, deferred);
        for (int attempt = 0; attempt < 100 && eventType.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        eventType.IsAlive.Should().BeFalse(
            "a publish must not be what keeps a collectible event type alive");
        GC.KeepAlive(bus);
    }

    // A separate frame, so that no local of the test method holds the type.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PublishCollectibleEvent(DomainEventBus bus, bool deferred)
    {
        AssemblyBuilder assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName("CollectibleEvent_" + Guid.NewGuid().ToString("N")),
            AssemblyBuilderAccess.RunAndCollect);
        TypeBuilder builder = assembly.DefineDynamicModule("main").DefineType(
            "CollectibleEvent",
            TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
            typeof(ValueType));
        builder.AddInterfaceImplementation(typeof(IEvent));
        builder.DefineField("Value", typeof(int), FieldAttributes.Public);
        if (deferred)
        {
            builder.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(DeferredAttribute).GetConstructor(Type.EmptyTypes)!, Array.Empty<object>()));
        }
        Type eventType = builder.CreateType();

        MethodInfo publish = typeof(DomainEventBus).GetMethod(nameof(DomainEventBus.Publish))!
            .MakeGenericMethod(eventType);
        object evt = Activator.CreateInstance(eventType)!;
        publish.Invoke(bus, new[] { evt });
        publish.Invoke(bus, new[] { evt });
        bus.FlushDeferred();

        return new WeakReference(eventType);
    }
}
