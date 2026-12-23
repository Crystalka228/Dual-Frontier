using System.Collections.Generic;
using DualFrontier.Contracts.Analyzer;
using DualFrontier.Contracts.Core;
using DualFrontier.Events.Magic;

namespace DualFrontier.Systems.Magic.Internal;

/// <summary>
/// Internal registry of active mana leases. Accessible only to ManaSystem
/// and related Magic systems; it is not exported outside the assembly.
///
/// The lease model it carries is EVENT_BUS section 9 (lease model). The registry
/// is to store the open leases, issue <see cref="LeaseId"/> values, drain mana on
/// each tick, and find expired leases. Every member throws today.
/// </summary>
internal sealed class ManaLeaseRegistry
{
    // TODO(F-103): the open leases, keyed by LeaseId, have no storage.
    // TODO(F-103): leases are not tracked per caster, which ActiveCountForCaster needs.

    /// <summary>
    /// Opens a new mana lease for the caster. The real implementation must
    /// validate invariants (<paramref name="drainPerTick"/> &gt; 0,
    /// <paramref name="min"/> not greater than <paramref name="max"/>),
    /// issue a new <see cref="LeaseId"/> via <see cref="LeaseId.New"/>,
    /// record the <see cref="ManaLease"/> entry in the internal collection,
    /// and return the identifier.
    /// </summary>
    /// <param name="caster">Caster mage from whom mana will be drained.</param>
    /// <param name="drainPerTick">Mana drain per tick.</param>
    /// <param name="min">Minimum lease duration in ticks.</param>
    /// <param name="max">Maximum lease duration in ticks.</param>
    [ReservedStub(
        ReservedStubPurpose.BuildComposition,
        "Inert stub: opens a lease, refuses a drain of zero or less and a minimum above the maximum. " +
        "Awaits EVENT_BUS section 9 (lease model); F-103.")]
    public LeaseId Open(EntityId caster, float drainPerTick, int min, int max)
    {
        throw new NotImplementedException("TODO(F-103): no lease is opened");
    }

    /// <summary>
    /// Closes a lease by identifier. Removes the entry from the internal
    /// collection and returns the total mana drained
    /// (<see cref="ManaLease.TotalDrained"/>), which <c>ManaSystem</c> uses
    /// when publishing <c>ManaLeaseClosed</c>.
    /// </summary>
    /// <param name="id">Identifier of the lease to close.</param>
    /// <param name="reason">Close reason — propagated outward into the
    /// corresponding event.</param>
    [ReservedStub(
        ReservedStubPurpose.BuildComposition,
        "Inert stub: closes a lease and returns the mana it drained, for ManaLeaseClosed. " +
        "Awaits EVENT_BUS section 9 (lease model); F-103.")]
    public float Close(LeaseId id, CloseReason reason)
    {
        throw new NotImplementedException("TODO(F-103): no lease is closed");
    }

    /// <summary>
    /// Drains <c>DrainPerTick</c> from every active lease for one tick.
    /// Returns the list of identifiers of leases that have expired this
    /// tick (reached <c>MaxDurationTicks</c> or the caster ran out of mana)
    /// — <c>ManaSystem</c> publishes <c>ManaLeaseClosed</c> for each of them.
    /// </summary>
    [ReservedStub(
        ReservedStubPurpose.BuildComposition,
        "Inert stub: drains every open lease once and returns those that expired. " +
        "Awaits EVENT_BUS section 9 (lease model); F-103.")]
    public IReadOnlyList<LeaseId> DrainTick()
    {
        throw new NotImplementedException("TODO(F-103): no lease is drained");
    }

    /// <summary>
    /// Tries to retrieve a lease record by identifier. Returns
    /// <c>true</c> if a lease with the given <paramref name="id"/> is open;
    /// otherwise <c>false</c> and <paramref name="lease"/> = <c>null</c>.
    /// </summary>
    /// <param name="id">Identifier of the lease to find.</param>
    /// <param name="lease">Lease record, if found.</param>
    [ReservedStub(
        ReservedStubPurpose.BuildComposition,
        "Inert stub: looks a lease up by its id. " +
        "Awaits EVENT_BUS section 9 (lease model); F-103.")]
    public bool TryGet(LeaseId id, out ManaLease? lease)
    {
        throw new NotImplementedException("TODO(F-103): no lease can be looked up");
    }

    /// <summary>
    /// Returns the number of active leases for the given caster. Used by
    /// <c>ManaSystem</c> to enforce the per-caster limit
    /// (<c>RefusalReason.LeaseCapExceeded</c>).
    /// </summary>
    /// <param name="caster">Caster mage.</param>
    [ReservedStub(
        ReservedStubPurpose.BuildComposition,
        "Inert stub: counts the open leases of a caster, for the LeaseCapExceeded refusal. " +
        "Awaits EVENT_BUS section 9 (lease model); F-103.")]
    public int ActiveCountForCaster(EntityId caster)
    {
        throw new NotImplementedException("TODO(F-103): no lease is counted");
    }
}
