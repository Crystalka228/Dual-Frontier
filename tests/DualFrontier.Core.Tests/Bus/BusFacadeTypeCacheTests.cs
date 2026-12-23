using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DualFrontier.Application.Bus;
using DualFrontier.Contracts.Core;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Core.Tests.Bus;

/// <summary>
/// <see cref="BusFacade"/> remembers a type id and a tier for each event type it
/// is asked about. A mod's event type lives in a collectible load context, so
/// neither memory may keep the type alive. The event type here is emitted into a
/// collectible assembly, and the facade outlives it.
/// </summary>
public sealed class BusFacadeTypeCacheTests
{
    [Fact]
    public void TypeIdCache_DoesNotKeepTheEventTypeAlive()
        => AssertCollectedAfter(nameof(BusFacade.GetOrAssignTypeId));

    [Fact]
    public void TierCache_DoesNotKeepTheEventTypeAlive()
        => AssertCollectedAfter(nameof(BusFacade.GetTier));

    private static void AssertCollectedAfter(string facadeMethod)
    {
        var facade = new BusFacade(new ManagedBusBridge());

        WeakReference eventType = CallWithCollectibleEventType(facade, facadeMethod);
        for (int attempt = 0; attempt < 100 && eventType.IsAlive; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        eventType.IsAlive.Should().BeFalse(
            "{0} must not be what keeps a collectible event type alive", facadeMethod);
        GC.KeepAlive(facade);
    }

    // A separate frame, so that no local of the test method holds the type.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CallWithCollectibleEventType(BusFacade facade, string facadeMethod)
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
        Type eventType = builder.CreateType();

        MethodInfo method = typeof(BusFacade).GetMethod(facadeMethod)!.MakeGenericMethod(eventType);
        object? first = method.Invoke(facade, null);
        method.Invoke(facade, null).Should().Be(first, "the second call answers from memory");

        return new WeakReference(eventType);
    }
}
