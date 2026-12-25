using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;

namespace DualFrontier.Core.Scheduling;

/// <summary>
/// What the scheduler must know about a system to run it: who owns it and how often it is due. The modding layer
/// writes it from its registrations, so Core does not depend on that layer.
///
/// <para>
/// The table of these is keyed by the system instance and is replaced whole with the graph, so what stands here
/// leaves with the mod. A cadence or a store kept in a table keyed by <see cref="System.Type"/> would hold the
/// load context of the mod instead.
/// </para>
/// </summary>
/// <param name="Origin">Decides what a fault of the system does.</param>
/// <param name="ModId">The owning mod; null for a core system.</param>
/// <param name="TicksPerUpdate">
/// The cadence of <c>[TickRate]</c>, always positive. It has no default, so a forgotten argument does not compile
/// instead of making a system that runs on every tick.
/// </param>
/// <param name="ModLoad">Which load of the mod the system belongs to; 0 for the core and for a mod without a number.</param>
/// <param name="Stores">Finds the managed stores of that load; null leaves the question to the resolver of the scheduler.</param>
internal sealed record SystemMetadata(
    SystemOrigin Origin, string? ModId, int TicksPerUpdate, int ModLoad = 0, IManagedStorageResolver? Stores = null);
