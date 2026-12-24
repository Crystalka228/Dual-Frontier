using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.ECS;

namespace DualFrontier.Core.Bus;

/// <summary>
/// The managed event bus (EVENT_BUS section 1). An event is delivered inside
/// <see cref="Publish"/>, unless its type carries <see cref="DeferredAttribute"/>: then it waits for
/// <see cref="FlushDeferred"/>, which the scheduler calls after each phase. <see cref="ImmediateAttribute"/>
/// says what happens without it, so the bus does not ask for it. Any thread may call any member.
///
/// <para>
/// A subscription captures the <see cref="SystemExecutionContext"/> it was made in. A deferred
/// handler runs under it, and a fault of the handler is attributed to its owner through it.
/// </para>
///
/// <para>
/// Both maps are keyed by <see cref="Type"/>, and neither keeps a mod's load context alive: the
/// delivery-mode memory holds its keys weakly, and a key of the subscription map goes with its
/// last subscriber. A handler that stays subscribed holds its type whatever the key does, so the
/// unload of a mod takes all its handlers out (<see cref="DropHandlersOf(string)"/>).
/// </para>
/// </summary>
internal sealed class DomainEventBus
{
    private readonly ConditionalWeakTable<Type, StrongBox<DeliveryMode>> _modeCache = new();

    private readonly ConcurrentDictionary<Type, List<Subscription>> _handlers = new();
    private readonly ConcurrentQueue<DeferredItem> _deferred = new();

    /// <summary>
    /// Subscribes a handler. A handler that the same load of the same mod has subscribed already, compared by
    /// target and method, is not added again. Another load is another subscriber even when target and method are
    /// equal, as they are for a static method: each load must keep its handler when the other one leaves.
    /// </summary>
    public void Subscribe<TEvent>(Action<TEvent> handler) where TEvent : IEvent
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        Type eventType = typeof(TEvent);

        SystemExecutionContext? captured = SystemExecutionContext.Current;
        Action<IEvent> invoker = e => handler((TEvent)e);
        var sub = new Subscription(handler, invoker, captured);

        while (true)
        {
            List<Subscription> list = _handlers.GetOrAdd(eventType, _ => new List<Subscription>());

            lock (list)
            {
                // An unsubscribe may have dropped this list while we waited for its lock, and nobody
                // would ever read what is added to a dropped list.
                if (!_handlers.TryGetValue(eventType, out List<Subscription>? current)
                    || !ReferenceEquals(current, list))
                    continue;

                for (int i = 0; i < list.Count; i++)
                {
                    // Equals and not ReferenceEquals: every use of a method name makes a new delegate.
                    if (list[i].Original.Equals(handler) && AreOfOneLoad(list[i].CapturedContext, captured))
                        return;
                }
                list.Add(sub);
                return;
            }
        }
    }

    /// <summary>
    /// Removes a handler, compared by target and method. A handler that is not subscribed is not an
    /// error. Of equal ones the one of the load that runs goes first. One of another owner goes too, because a
    /// synchronous handler that takes itself off runs in the context of the publisher. One of another load of the
    /// mod that runs stays: that load has not asked for it.
    /// </summary>
    public void Unsubscribe<TEvent>(Action<TEvent> handler) where TEvent : IEvent
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        Type eventType = typeof(TEvent);
        if (!_handlers.TryGetValue(eventType, out List<Subscription>? list))
            return;

        SystemExecutionContext? running = SystemExecutionContext.Current;
        lock (list)
        {
            int found = -1;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (!list[i].Original.Equals(handler))
                    continue;

                SystemExecutionContext? owner = list[i].CapturedContext;
                if (AreOfOneLoad(owner, running))
                {
                    found = i;
                    break;
                }
                if (found < 0 && !AreOfOneMod(owner, running))
                    found = i;
            }
            if (found >= 0)
                list.RemoveAt(found);

            ForgetIfEmpty(eventType, list);
        }
    }

    /// <summary>
    /// Removes every handler that was subscribed in a context of the mod, of whichever load and whichever way it
    /// came, and returns how many there were. A system that subscribes through <c>SystemBase.Services</c> leaves
    /// no other record.
    /// </summary>
    public int DropHandlersOf(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return DropHandlers(sub => string.Equals(sub.CapturedContext?.ModId, modId, StringComparison.Ordinal));
    }

    /// <summary>
    /// The same for one load of the mod. The handlers of its other loads stay.
    /// </summary>
    public int DropHandlersOf(string modId, int modLoad)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        return DropHandlers(sub => sub.CapturedContext is { } owner
            && owner.ModLoad == modLoad
            && string.Equals(owner.ModId, modId, StringComparison.Ordinal));
    }

    /// <summary>
    /// Delivers the event to its current subscribers, or queues it when its type is deferred.
    /// </summary>
    public void Publish<TEvent>(TEvent evt) where TEvent : IEvent
    {
        if (evt is null) throw new ArgumentNullException(nameof(evt));
        Type eventType = typeof(TEvent);

        if (GetDeliveryMode(eventType) == DeliveryMode.Deferred)
        {
            SystemExecutionContext? publisher = SystemExecutionContext.Current;
            _deferred.Enqueue(new DeferredItem(eventType, evt, publisher?.ModId, publisher?.ModLoad ?? 0));
            return;
        }

        DeliverSync(eventType, evt);
    }

    /// <summary>
    /// Delivers the queued events. What a handler queues meanwhile waits for the next call, so one
    /// call ends.
    /// </summary>
    public void FlushDeferred()
    {
        if (_deferred.IsEmpty) return;

        // Without the publisher, which the delivery does not ask for: this list is made in every phase that has
        // events.
        var batch = new List<(Type EventType, IEvent Evt)>();
        while (_deferred.TryDequeue(out DeferredItem item))
            batch.Add((item.EventType, item.Evt));

        foreach ((Type eventType, IEvent evt) in batch)
        {
            if (!_handlers.TryGetValue(eventType, out List<Subscription>? list))
                continue;

            Subscription[] snapshot;
            lock (list)
                snapshot = list.ToArray();

            foreach (Subscription sub in snapshot)
                InvokeDeferred(sub, evt);
        }
    }

    /// <summary>
    /// Drops every subscription and every queued event.
    /// </summary>
    public void Clear()
    {
        _handlers.Clear();
        while (_deferred.TryDequeue(out _)) { }
    }

    /// <summary>
    /// Drops the queued events and returns how many there were. The shutdown uses it: behind the fence
    /// no handler may run (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1, step S3).
    /// </summary>
    public int DropDeferred()
    {
        int dropped = 0;
        while (_deferred.TryDequeue(out _)) dropped++;
        return dropped;
    }

    /// <summary>
    /// Drops the queued events that one load of a mod published and returns how many there were. The others keep
    /// their order. The caller has stopped the simulation: an event that is published meanwhile would come
    /// between them. An event that was published in no context belongs to nobody and stays.
    /// </summary>
    public int DropDeferredOf(string modId, int modLoad)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));

        // Once around the queue: what stays goes to its end again.
        int dropped = 0;
        for (int left = _deferred.Count; left > 0 && _deferred.TryDequeue(out DeferredItem item); left--)
        {
            if (item.ModLoad == modLoad && string.Equals(item.ModId, modId, StringComparison.Ordinal))
                dropped++;
            else
                _deferred.Enqueue(item);
        }
        return dropped;
    }

    // No context and a context of the core are one owner: neither has a mod.
    private static bool AreOfOneMod(SystemExecutionContext? one, SystemExecutionContext? other)
        => string.Equals(one?.ModId, other?.ModId, StringComparison.Ordinal);

    private static bool AreOfOneLoad(SystemExecutionContext? one, SystemExecutionContext? other)
        => (one?.ModLoad ?? 0) == (other?.ModLoad ?? 0) && AreOfOneMod(one, other);

    private int DropHandlers(Predicate<Subscription> leaves)
    {
        int dropped = 0;
        foreach (KeyValuePair<Type, List<Subscription>> entry in _handlers)
        {
            lock (entry.Value)
            {
                dropped += entry.Value.RemoveAll(leaves);
                ForgetIfEmpty(entry.Key, entry.Value);
            }
        }
        return dropped;
    }

    // The caller holds the lock of the list. This overload removes the entry only while it still holds this
    // list, so a list that a concurrent Subscribe has put in its place stays.
    private void ForgetIfEmpty(Type eventType, List<Subscription> list)
    {
        if (list.Count == 0)
        {
            ((ICollection<KeyValuePair<Type, List<Subscription>>>)_handlers)
                .Remove(new KeyValuePair<Type, List<Subscription>>(eventType, list));
        }
    }

    private void DeliverSync(Type eventType, IEvent evt)
    {
        if (!_handlers.TryGetValue(eventType, out List<Subscription>? list))
            return;

        Subscription[] snapshot;
        lock (list)
            snapshot = list.ToArray();

        foreach (Subscription sub in snapshot)
        {
            try
            {
                sub.Invoker(evt);
            }
            catch (Exception ex)
            {
                // The fault of a mod is contained and the other subscribers still get the event. A fault
                // of the core, or of a handler that captured no context, ends the delivery
                // (CONCURRENCY_AND_MEMORY_MODEL section 7, exception and fault crossing).
                SystemExecutionContext? ctx = sub.CapturedContext;
                if (ctx is not null && ctx.RouteFault(ex, out _, ModActivity.EventHandler, eventType.ToString()) == FaultDisposition.ContainedMod)
                    continue;
                throw;
            }
        }
    }

    private static void InvokeDeferred(Subscription sub, IEvent evt)
    {
        SystemExecutionContext? ctx = sub.CapturedContext;
        bool pushed = false;
        if (ctx is not null)
        {
            SystemExecutionContext.PushContext(ctx);
            pushed = true;
        }
        try
        {
            sub.Invoker(evt);
        }
        catch (Exception ex)
        {
            // The same rule as in DeliverSync.
            if (ctx is not null && ctx.RouteFault(ex, out _, ModActivity.EventHandler, evt.GetType().ToString()) == FaultDisposition.ContainedMod)
                return;
            throw;
        }
        finally
        {
            if (pushed)
                SystemExecutionContext.PopContext();
        }
    }

    private DeliveryMode GetDeliveryMode(Type eventType) =>
        _modeCache.GetValue(eventType, static t => new StrongBox<DeliveryMode>(ResolveDeliveryMode(t))).Value;

    private static DeliveryMode ResolveDeliveryMode(Type eventType)
    {
        if (eventType.GetCustomAttribute<DeferredAttribute>(inherit: false) is not null)
            return DeliveryMode.Deferred;
        return DeliveryMode.Sync;
    }

    private enum DeliveryMode
    {
        Sync,
        Deferred,
    }

    private readonly record struct DeferredItem(Type EventType, IEvent Evt, string? ModId, int ModLoad);

    private sealed record Subscription(
        Delegate Original,
        Action<IEvent> Invoker,
        SystemExecutionContext? CapturedContext);
}
