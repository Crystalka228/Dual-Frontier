using System;
using System.Collections.Generic;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Scheduling;

namespace DualFrontier.Application.Modding;

/// <summary>
/// Projects the registrations of <see cref="ModRegistry"/> into what the scheduler has to know about each
/// system: who answers for its faults, where its managed stores are, and how often it runs. It is built anew with
/// every graph.
/// </summary>
internal static class SystemMetadataBuilder
{
    /// <summary>The metadata of every system in force.</summary>
    public static IReadOnlyDictionary<SystemBase, SystemMetadata> Build(ModRegistry registry)
    {
        if (registry is null) throw new ArgumentNullException(nameof(registry));
        return Build(registry, registry.UnitsInForce());
    }

    /// <summary>
    /// The metadata of the systems that <see cref="ModRegistry.SystemsOf"/> gives for the same units. It is keyed
    /// by the instance, so the scheduler finds an entry during a phase without reflection and without comparing
    /// strings.
    /// </summary>
    /// <param name="registry">Holds the core systems.</param>
    /// <param name="units">The loads whose systems are to run. A closed one gives none.</param>
    internal static IReadOnlyDictionary<SystemBase, SystemMetadata> Build(
        ModRegistry registry, IReadOnlyList<ModSubScheduler> units)
    {
        if (registry is null) throw new ArgumentNullException(nameof(registry));
        if (units is null) throw new ArgumentNullException(nameof(units));

        var lookup = new Dictionary<SystemBase, SystemMetadata>();
        foreach (SystemBase system in registry.GetCoreSystemInstances())
            lookup[system] = new SystemMetadata(SystemOrigin.Core, ModId: null, ResolveTicksPerUpdate(system));

        foreach (ModSubScheduler unit in units)
        {
            if (unit.IsClosed)
                continue;
            foreach (SystemBase system in unit.Systems)
            {
                lookup[system] = new SystemMetadata(
                    SystemOrigin.Mod, unit.ModId, ResolveTicksPerUpdate(system), unit.Load, unit);
            }
        }
        return lookup;
    }

    /// <summary>
    /// The cadence of a system in ticks. A missing or non-positive rate counts as
    /// <see cref="TickRates.REALTIME"/>. It asks the <see cref="SystemBase"/> hook and not the type, because an
    /// adapter forwards the rate of the system it wraps; its own <c>[TickRate]</c> is there for DFK013 alone.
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
