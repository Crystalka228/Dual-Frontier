namespace DualFrontier.Contracts.Distribution;

/// <summary>
/// The starting-state description a distribution declares and the scenario mod reads.
///
/// <para>
/// This lives in Contracts, not in the engine, because the mod that seeds the world is its
/// consumer: the values travel from <c>game.manifest.json</c> through the host to
/// <c>IModApi.Scenario</c>. The engine itself reads <paramref name="WorldSeed"/> alone.
/// </para>
///
/// <para>
/// <paramref name="WorldSeed"/> keys the draws of the systems (TIME_AND_CONSISTENCY_MODEL section
/// 6, RNG law). The other three seeds are used once, when the world is created, each for the part
/// it names.
/// </para>
/// </summary>
/// <param name="Id">Names the scenario in messages and in the mark that a seeded world carries.</param>
/// <param name="WorldSeed">Seed of the random service that the systems draw from.</param>
/// <param name="MapWidth">Map width in tiles.</param>
/// <param name="MapHeight">Map height in tiles.</param>
/// <param name="ObstacleCount">Number of impassable tiles to scatter.</param>
/// <param name="ObstacleSeed">Seed for obstacle scattering.</param>
/// <param name="FactorySeed">Seed for pawn generation.</param>
/// <param name="ItemFactorySeed">Seed for item placement.</param>
/// <param name="Counts">How many of each starting entity to place.</param>
public sealed record ScenarioConfig(
    string Id,
    int WorldSeed,
    int MapWidth,
    int MapHeight,
    int ObstacleCount,
    int ObstacleSeed,
    int FactorySeed,
    int ItemFactorySeed,
    ScenarioCounts Counts);

/// <summary>
/// The starting entity census for a scenario.
/// </summary>
/// <param name="Pawns">Colonists placed at start.</param>
/// <param name="Food">Consumable items placed at start.</param>
/// <param name="Water">Water sources placed at start.</param>
/// <param name="Beds">Beds placed at start.</param>
/// <param name="Decorations">Decorative items placed at start.</param>
public sealed record ScenarioCounts(
    int Pawns,
    int Food,
    int Water,
    int Beds,
    int Decorations);
