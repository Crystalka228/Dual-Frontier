using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Interop.Marshalling;

namespace DualFrontier.DevBridge;

/// <summary>
/// Reads components of a type that is known only at run time. The generic methods below are closed over
/// it by reflection. The runtime files a method closed over a type of a mod under the load context of the
/// mod, so nothing here outlives an unload.
/// </summary>
internal static class ComponentAccess
{
    /// <summary>The component of the entity, or null when it has none.</summary>
    public static object? Read(Type type, NativeWorld world, EntityId entity)
        => Invoke(nameof(ReadBoxed), [type], world, entity);

    /// <summary>The living entities that hold the component, packed, by rising index.</summary>
    public static ulong[] LivingHolders(Type type, NativeWorld world)
        => (ulong[])Invoke(nameof(LivingHoldersOf), [type], world)!;

    /// <summary>The bytes of one component and the number of stored rows.</summary>
    public static (int Size, int Rows) Measure(Type type, NativeWorld world)
        => ((int, int))Invoke(nameof(MeasureOf), [type], world)!;

    /// <summary>The elements of a struct that is <paramref name="count"/> values in a row.</summary>
    public static Array Elements(object buffer, Type elementType, int count)
        => (Array)Invoke(nameof(ElementsOf), [buffer.GetType(), elementType], buffer, count)!;

    private static object? Invoke(string method, Type[] types, params object[] arguments)
        => typeof(ComponentAccess)
            .GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(types)
            .Invoke(null, BindingFlags.DoNotWrapExceptions, binder: null, arguments, culture: null);

    private static object? ReadBoxed<T>(NativeWorld world, EntityId entity) where T : unmanaged
        => world.TryGetComponent(entity, out T value) ? value : null;

    private static (int Size, int Rows) MeasureOf<T>(NativeWorld world) where T : unmanaged
        => (Unsafe.SizeOf<T>(), world.GetComponentCount<T>());

    private static ulong[] LivingHoldersOf<T>(NativeWorld world) where T : unmanaged
    {
        var alive = new List<EntityId>();
        using (SpanLease<T> lease = world.AcquireSpan<T>())
        {
            foreach (int index in lease.Indices)
            {
                // Negative: the entity is dead and its row awaits the flush (К-L22).
                int version = lease.Versions[index];
                if (version >= 0)
                    alive.Add(new EntityId(index, version));
            }
        }
        alive.Sort((a, b) => a.Index.CompareTo(b.Index));

        var packed = new ulong[alive.Count];
        for (int i = 0; i < packed.Length; i++)
            packed[i] = EntityIdPacking.Pack(alive[i]);
        return packed;
    }

    private static TElement[] ElementsOf<TBuffer, TElement>(object buffer, int count)
        where TBuffer : struct
        where TElement : struct
    {
        ref TElement first = ref Unsafe.As<TBuffer, TElement>(ref Unsafe.Unbox<TBuffer>(buffer));
        var elements = new TElement[count];
        for (int i = 0; i < count; i++)
            elements[i] = Unsafe.Add(ref first, i);
        return elements;
    }
}
