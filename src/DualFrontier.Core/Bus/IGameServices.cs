namespace DualFrontier.Core.Bus;

/// <summary>
/// The bus the systems under <c>src/</c> publish and subscribe through. Its
/// getters return one object over one <see cref="DomainEventBus"/> (EVENT_BUS
/// section 1): they are names at the call sites and route nothing. It is a
/// transitional bridge (GAME_DISTRIBUTION_AND_VANILLA_BOUNDARY section 4),
/// deleted when the last system under <c>src/</c> leaves
/// <see cref="ECS.SystemBase"/>.
/// </summary>
public interface IGameServices
{
    /// <summary>The bus as the inventory systems name it.</summary>
    IInventoryBus Inventory { get; }

    /// <summary>The bus as the pawn systems name it.</summary>
    IPawnBus Pawns { get; }
}
