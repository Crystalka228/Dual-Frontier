using System.Collections.Generic;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Projects the registrations of <see cref="ModRegistry"/> into what the scheduler has to know about each
/// system: who answers for its faults, and how often it runs. It is built anew with every graph.
/// </summary>
internal static class SystemMetadataBuilder
{
    /// <summary>
    /// Builds an immutable snapshot of every registered system's metadata.
    /// The returned dictionary is keyed by <see cref="SystemBase"/> instance
    /// (reference equality) so the scheduler can look up the metadata for
    /// a system encountered during phase iteration without paying for
    /// reflection or string comparison.
    /// </summary>
    /// <param name="registry">Source of truth for registered systems.</param>
    /// <returns>
    /// Read-only dictionary mapping each system instance to its
    /// <see cref="SystemMetadata"/>. Systems registered as core have
    /// <c>Origin=Core, ModId=null</c>; mod systems carry their owning
    /// <c>modId</c>.
    /// </returns>
    public static IReadOnlyDictionary<SystemBase, SystemMetadata> Build(ModRegistry registry)
    {
        if (registry is null) throw new System.ArgumentNullException(nameof(registry));

        var lookup = new Dictionary<SystemBase, SystemMetadata>();
        foreach (SystemRegistration reg in registry.GetAllSystems())
        {
            lookup[reg.Instance] = new SystemMetadata(
                reg.Origin, reg.ModId, ResolveTicksPerUpdate(reg.Instance));
        }
        return lookup;
    }

    /// <summary>
    /// Resolves a system's tick cadence from its <c>[TickRate]</c> declaration,
    /// normalising a missing or non-positive rate to
    /// <see cref="TickRates.REALTIME"/>. Reads the
    /// <see cref="SystemBase"/> hook
    /// rather than the concrete type so an SDK system wrapped in
    /// <c>SystemAdapter&lt;T&gt;</c> forwards its INNER rate -- the
    /// adapter's own <c>[TickRate]</c> is there for DFK013 alone.
    ///
    /// <para>
    /// It runs once per system and graph, and the table keeps the result. A cache on the tick path would
    /// have the system type for its key, and would hold the load context of the mod after an unload.
    /// </para>
    /// </summary>
    private static int ResolveTicksPerUpdate(SystemBase system)
    {
        TickRateAttribute? attribute = system.TickRateDeclaration;
        if (attribute is null)
            return TickRates.REALTIME;

        int value = attribute.TicksPerUpdate;
        return value > 0 ? value : TickRates.REALTIME;
    }
}
