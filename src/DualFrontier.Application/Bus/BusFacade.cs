using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Interop;

namespace DualFrontier.Application.Bus;

/// <summary>
/// Sends unmanaged events to the native three-tier bus (К-L15) when
/// <see cref="UseNativeBusForDispatch"/> is set. The switch is off and nothing in
/// production constructs this class: the managed bus carries every event
/// (EVENT_BUS section 4, native tiers). What it remembers per event type is held
/// weakly, because a mod's type must not outlive the mod's load context.
/// </summary>
public sealed class BusFacade
{
    private readonly ManagedBusBridge _bridge;
    private readonly ConditionalWeakTable<Type, StrongBox<uint>> _typeIdCache = new();
    private readonly ConditionalWeakTable<Type, StrongBox<BusTier>> _tierCache = new();

    /// <summary>
    /// When <see langword="false"/>, the default, both publish methods do nothing
    /// and return 0.
    /// </summary>
    public bool UseNativeBusForDispatch { get; set; } = false;

    public BusFacade(ManagedBusBridge bridge)
    {
        _bridge = bridge ?? throw new ArgumentNullException(nameof(bridge));
    }

    /// <summary>
    /// The FNV-1a 32-bit hash of the type's full name, so one name declared in two
    /// assemblies gets one id, and two names may collide.
    /// </summary>
    public uint GetOrAssignTypeId<T>() where T : IEvent
        => _typeIdCache.GetValue(typeof(T), static t => new StrongBox<uint>(Fnv1a32(t.FullName ?? t.Name))).Value;

    /// <summary>
    /// The tier named by <see cref="EventTierAttribute"/>, or
    /// <see cref="BusTier.Normal"/> when the type has none.
    /// </summary>
    public BusTier GetTier<T>() where T : IEvent
        => _tierCache.GetValue(typeof(T), static t =>
            new StrongBox<BusTier>(t.GetCustomAttribute<EventTierAttribute>()?.Tier ?? BusTier.Normal)).Value;

    /// <summary>
    /// Registers the id, tier, payload size and name of the event type in the
    /// native event type registry. Returns <see langword="false"/> when the
    /// registry refuses.
    /// </summary>
    public bool RegisterEventType<T>(IntPtr coalesceFnPtr = default) where T : IEvent
    {
        uint typeId = GetOrAssignTypeId<T>();
        BusTier tier = GetTier<T>();
        int payloadSize = MarshallableSizeOrDefault<T>();
        bool ok = EventTypeRegistryInterop.Register(
            typeId, tier, payloadSize, typeof(T).FullName ?? typeof(T).Name, coalesceFnPtr);
        return ok;
    }

    /// <summary>
    /// Publishes the payload on the tier of its type.
    /// </summary>
    /// <returns>
    /// The native publish result; 0 when
    /// <see cref="UseNativeBusForDispatch"/> is off.
    /// </returns>
    public int Publish<T>(T evt) where T : unmanaged, IEvent
    {
        if (!UseNativeBusForDispatch) return 0;
        uint typeId = GetOrAssignTypeId<T>();
        BusTier tier = GetTier<T>();
        unsafe
        {
            T local = evt;
            return _bridge.PublishViaNative(typeId, tier, (IntPtr)(&local), (uint)sizeof(T));
        }
    }

    /// <summary>
    /// Publishes a Background tier event with a coalesce key: events of one type
    /// that share a key pass through the registered coalesce function and are
    /// dispatched together (К-L15).
    /// </summary>
    /// <param name="evt">The payload.</param>
    /// <param name="coalesceKey">
    /// One value per logical slot; 0 collapses every instance of the type into one.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// The type's tier is not <see cref="BusTier.Background"/>. Only that tier
    /// reads the key, so passing one elsewhere is a programming error.
    /// </exception>
    /// <returns>The native publish result; 0 when
    /// <see cref="UseNativeBusForDispatch"/> is off.</returns>
    public int Publish<T>(T evt, uint coalesceKey) where T : unmanaged, IEvent
    {
        if (!UseNativeBusForDispatch) return 0;
        BusTier tier = GetTier<T>();
        if (tier != BusTier.Background)
        {
            throw new InvalidOperationException(
                $"coalesce_key parameter only valid for Background tier events. " +
                $"Event type {typeof(T).FullName ?? typeof(T).Name} declared с EventTier({tier}).");
        }
        uint typeId = GetOrAssignTypeId<T>();
        unsafe
        {
            T local = evt;
            return _bridge.PublishViaNative(typeId, tier, (IntPtr)(&local), (uint)sizeof(T), coalesceKey);
        }
    }

    /// <summary>
    /// Dispatches the queued Normal tier batch.
    /// </summary>
    public int DrainNormalBatch() => _bridge.DrainNormalBatch();

    /// <summary>
    /// The native subscriber count for this type, whether or not the switch is on.
    /// </summary>
    public int NativeSubscriberCount<T>() where T : IEvent
    {
        uint typeId = GetOrAssignTypeId<T>();
        BusTier tier = GetTier<T>();
        return _bridge.SubscriberCount(tier, typeId);
    }

    private static int MarshallableSizeOrDefault<T>() where T : IEvent
    {
        try { return Marshal.SizeOf<T>(); }
        catch { return 0; }
    }

    private static uint Fnv1a32(string s)
    {
        const uint FNV_OFFSET = 2166136261u;
        const uint FNV_PRIME  = 16777619u;
        uint h = FNV_OFFSET;
        foreach (char ch in s)
        {
            h ^= ch;
            h *= FNV_PRIME;
        }
        return h;
    }
}
