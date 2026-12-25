namespace DualFrontier.Core.Bus;

using DualFrontier.Core.Randomness;

/// <summary>
/// What the systems under <c>src/</c> get from the session: the bus they publish
/// and subscribe through, and the seeded randomness. The bus getters return one
/// object over one <see cref="DomainEventBus"/> (EVENT_BUS section 1): they are
/// names at the call sites and route nothing. It is a transitional bridge (GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY section 4),
/// deleted when the last system under <c>src/</c> leaves
/// <see cref="ECS.SystemBase"/>.
/// </summary>
public interface IGameServices
{
    /// <summary>The bus as the inventory systems name it.</summary>
    IInventoryBus Inventory { get; }

    /// <summary>The bus as the pawn systems name it.</summary>
    IPawnBus Pawns { get; }

    /// <summary>
    /// The only source of chance a system may draw from
    /// (TIME_AND_CONSISTENCY_MODEL section 6).
    /// </summary>
    internal RandomService Random { get; }

    /// <summary>
    /// Takes every handler that a mod has subscribed, in whichever load, off the bus and returns how many there
    /// were. The unload of the mod calls it.
    /// </summary>
    internal int DropHandlersOf(string modId);

    /// <summary>The same for one load of the mod.</summary>
    internal int DropHandlersOf(string modId, int modLoad);

    /// <summary>
    /// Drops the queued events that one load of a mod published and returns how many there were. The caller has
    /// stopped the simulation.
    /// </summary>
    internal int DropDeferredOf(string modId, int modLoad);
}
