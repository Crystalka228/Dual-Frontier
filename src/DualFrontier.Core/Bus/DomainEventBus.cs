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
/// unload of a mod takes all its handlers out (<see cref="DropHandlersOf"/>).
/// </para>
/// </summary>
internal sealed class DomainEventBus
{
    private readonly ConditionalWeakTable<Type, StrongBox<DeliveryMode>> _modeCache = new();

    private readonly ConcurrentDictionary<Type, List<Subscription>> _handlers = new();
    private readonly ConcurrentQueue<DeferredItem> _deferred = new();

    /// <summary>
    /// Subscribes a handler. A handler that is subscribed already, compared by target and method, is
    /// not added again.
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
                    if (list[i].Original.Equals(handler))
                        return;
                }
                list.Add(sub);
                return;
            }
        }
    }

    /// <summary>
    /// Removes a handler, compared by target and method. A handler that is not subscribed is not an
    /// error.
    /// </summary>
    public void Unsubscribe<TEvent>(Action<TEvent> handler) where TEvent : IEvent
    {
        if (handler is null) throw new ArgumentNullException(nameof(handler));
        Type eventType = typeof(TEvent);
        if (!_handlers.TryGetValue(eventType, out List<Subscription>? list))
            return;

        lock (list)
        {
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].Original.Equals(handler))
                {
                    list.RemoveAt(i);
                    break;
                }
            }

            ForgetIfEmpty(eventType, list);
        }
    }

    /// <summary>
    /// Removes every handler that was subscribed in a context of the mod, whichever way it came, and returns how
    /// many there were. A system that subscribes through <c>SystemBase.Services</c> leaves no other record.
    /// </summary>
    public int DropHandlersOf(string modId)
    {
        if (modId is null) throw new ArgumentNullException(nameof(modId));
        int dropped = 0;
        foreach (KeyValuePair<Type, List<Subscription>> entry in _handlers)
        {
            lock (entry.Value)
            {
                dropped += entry.Value.RemoveAll(
                    sub => string.Equals(sub.CapturedContext?.ModId, modId, StringComparison.Ordinal));
                ForgetIfEmpty(entry.Key, entry.Value);
            }
        }
        return dropped;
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
            _deferred.Enqueue(new DeferredItem(eventType, evt));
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

        var batch = new List<DeferredItem>();
        while (_deferred.TryDequeue(out DeferredItem item))
            batch.Add(item);

        foreach (DeferredItem item in batch)
        {
            if (!_handlers.TryGetValue(item.EventType, out List<Subscription>? list))
                continue;

            Subscription[] snapshot;
            lock (list)
                snapshot = list.ToArray();

            foreach (Subscription sub in snapshot)
                InvokeDeferred(sub, item.Evt);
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

    private readonly record struct DeferredItem(Type EventType, IEvent Evt);

    private sealed record Subscription(
        Delegate Original,
        Action<IEvent> Invoker,
        SystemExecutionContext? CapturedContext);
}
