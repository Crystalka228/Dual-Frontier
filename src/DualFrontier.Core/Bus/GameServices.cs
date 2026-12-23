namespace DualFrontier.Core.Bus;

using System;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;

/// <summary>
/// The managed bus of a session: one type-keyed <see cref="DomainEventBus"/>
/// behind <see cref="IGameServices"/>, so an event published under either name
/// reaches every subscriber of its type (EVENT_BUS section 1). The scheduler
/// delivers deferred events through <see cref="IDeferredFlush"/>.
/// </summary>
internal sealed class GameServices : IGameServices, IDeferredFlush
{
    private readonly DomainEventBus _bus = new();
    private readonly UnifiedGenreBus _genre;

    public GameServices() => _genre = new UnifiedGenreBus(_bus);

    /// <inheritdoc/>
    public IInventoryBus Inventory => _genre;

    /// <inheritdoc/>
    public IPawnBus Pawns => _genre;

    /// <summary>
    /// Drops every subscription and every queued deferred event.
    /// </summary>
    public void Clear() => _bus.Clear();

    /// <summary>
    /// Delivers the deferred queue; the scheduler calls it after the barrier of
    /// each phase.
    /// </summary>
    public void FlushDeferred() => _bus.FlushDeferred();

    /// <summary>
    /// Discards the deferred queue without delivering it and returns how many
    /// events it held. The shutdown transaction calls it after its fence
    /// (RESOURCE_OWNERSHIP_AND_LIFETIME section 4.1).
    /// </summary>
    public int DropDeferred() => _bus.DropDeferred();
}

/// <summary>
/// The object every <see cref="IGameServices"/> getter returns: it carries the
/// marker interfaces and forwards to the one <see cref="DomainEventBus"/>.
/// </summary>
internal sealed class UnifiedGenreBus : IInventoryBus, IPawnBus
{
    private readonly DomainEventBus _bus;

    public UnifiedGenreBus(DomainEventBus bus) => _bus = bus;

    public void Subscribe<TEvent>(Action<TEvent> handler) where TEvent : IEvent => _bus.Subscribe(handler);
    public void Unsubscribe<TEvent>(Action<TEvent> handler) where TEvent : IEvent => _bus.Unsubscribe(handler);
    public void Publish<TEvent>(TEvent evt) where TEvent : IEvent => _bus.Publish(evt);
}
