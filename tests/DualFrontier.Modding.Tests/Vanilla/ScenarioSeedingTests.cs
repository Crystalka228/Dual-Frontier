using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Components.Items;
using DualFrontier.Components.Pawn;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Math;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Vanilla;

/// <summary>
/// The placement rules of the starting colony. They run through the pipeline and not against the
/// seeder class: the seeder is a mod type, and a direct reference would test a second copy of it in
/// the default load context. Each test asks for its colony through a <see cref="ScenarioConfig"/>.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ScenarioSeedingTests
{
    private static ScenarioConfig Scenario(
        int pawns = 8,
        int food = 5,
        int water = 3,
        int beds = 2,
        int decorations = 1,
        int width = 30,
        int height = 30,
        int obstacles = 40,
        int factorySeed = 42,
        int itemSeed = 43,
        int obstacleSeed = 42) => new(
            Id: "seeding-tests",
            WorldSeed: 0,
            MapWidth: width,
            MapHeight: height,
            ObstacleCount: obstacles,
            ObstacleSeed: obstacleSeed,
            FactorySeed: factorySeed,
            ItemFactorySeed: itemSeed,
            Counts: new ScenarioCounts(pawns, food, water, beds, decorations));

    // ---- The colonists ----

    [Fact]
    public void EveryColonistHasEverySkillKindRolledWithinRange()
    {
        ScenarioConfig scenario = Scenario();
        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        List<EntityId> colonists = ScenarioHarness.Ids<IdentityComponent>(h.World);
        colonists.Should().HaveCount(scenario.Counts.Pawns);

        foreach (EntityId colonist in colonists)
        {
            h.World.TryGetComponent(colonist, out SkillsComponent skills).Should().BeTrue();
            skills.IsInitialized.Should().BeTrue("skills were rolled, not left at the default");
            foreach (SkillKind kind in Enum.GetValues<SkillKind>())
            {
                skills.LevelOf(kind).Should().BeInRange(0, SkillsComponent.MaxLevel,
                    $"skill {kind} must be rolled into the legal band");
            }
        }
    }

    [Fact]
    public void ColonistsAreOnlyPlacedOnPassableTiles()
    {
        // Dense, because with few obstacles a wrong placement would pass by luck.
        ScenarioConfig scenario = Scenario(pawns: 8, obstacles: 300, width: 30, height: 30);
        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        HashSet<GridVector> blocked = ScenarioHarness.ObstacleTiles(scenario);
        blocked.Should().NotBeEmpty("the premise of this test is that some tiles are impassable");

        foreach (GridVector tile in ScenarioHarness.TilesOf<IdentityComponent>(h.World))
            blocked.Should().NotContain(tile, $"a colonist stands on impassable tile {tile.X},{tile.Y}");
    }

    // ---- The items ----

    [Fact]
    public void EachItemKindGetsExactlyTheRequestedCount()
    {
        ScenarioConfig scenario = Scenario(pawns: 4, food: 7, water: 5, beds: 3, decorations: 2);
        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        ScenarioHarness.Ids<ConsumableComponent>(h.World).Should().HaveCount(7, "food");
        ScenarioHarness.Ids<WaterSourceComponent>(h.World).Should().HaveCount(5, "water");
        ScenarioHarness.Ids<BedComponent>(h.World).Should().HaveCount(3, "beds");
        ScenarioHarness.Ids<DecorativeAuraComponent>(h.World).Should().HaveCount(2, "decorations");
    }

    [Fact]
    public void ItemsCarryTheComponentValuesTheScenarioImplies()
    {
        ScenarioConfig scenario = Scenario(pawns: 2, food: 1, water: 1, beds: 1, decorations: 1);
        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        ConsumableComponent food = One<ConsumableComponent>(h);
        food.RestoresKind.Should().Be(NeedKind.Satiety);
        food.RestorationAmount.Should().BeApproximately(0.4f, 1e-6f);
        food.Charges.Should().Be(1);

        One<WaterSourceComponent>(h).RestorationAmount.Should().BeApproximately(0.5f, 1e-6f);

        BedComponent bed = One<BedComponent>(h);
        bed.Occupant.Should().BeNull("a freshly seeded bed is unclaimed");
        bed.SleepRestorationPerTick.Should().BeApproximately(0.005f, 1e-6f);

        DecorativeAuraComponent decor = One<DecorativeAuraComponent>(h);
        decor.Radius.Should().Be(3);
        decor.ComfortPerTick.Should().BeApproximately(0.001f, 1e-6f);
    }

    [Fact]
    public void ItemsAreNeverPlacedOnAColonistTile()
    {
        // At this density two independent shuffles would almost certainly collide.
        ScenarioConfig scenario = Scenario(pawns: 20, food: 20, water: 10, beds: 10, decorations: 5,
                                           width: 12, height: 12, obstacles: 0);
        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        var colonistTiles = new HashSet<GridVector>(ScenarioHarness.TilesOf<IdentityComponent>(h.World));
        colonistTiles.Should().HaveCount(scenario.Counts.Pawns);

        foreach (GridVector tile in ItemTiles(h))
        {
            colonistTiles.Should().NotContain(tile,
                "the excluded set is what keeps items off colonist tiles");
        }
    }

    [Fact]
    public void ItemsAreOnlyPlacedOnPassableTiles()
    {
        ScenarioConfig scenario = Scenario(pawns: 2, food: 6, water: 4, beds: 3, decorations: 2,
                                           obstacles: 300, width: 30, height: 30);
        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        HashSet<GridVector> blocked = ScenarioHarness.ObstacleTiles(scenario);
        foreach (GridVector tile in ItemTiles(h))
            blocked.Should().NotContain(tile, $"an item sits on impassable tile {tile.X},{tile.Y}");
    }

    // ---- Determinism ----

    [Fact]
    public void TheSameSeedsProduceTheSameColony()
    {
        ScenarioConfig scenario = Scenario();

        (List<GridVector> tiles, List<string> names) a = SeedAndDescribe(scenario);
        (List<GridVector> tiles, List<string> names) b = SeedAndDescribe(scenario);

        a.tiles.Should().Equal(b.tiles, "placement is a pure function of the declared seeds");
        a.names.Should().Equal(b.names, "so is name generation");
    }

    [Fact]
    public void DifferentSeedsProduceADifferentColony()
    {
        // A seeder that ignored its seeds would pass the determinism test above.
        (List<GridVector> tiles, List<string> _) a = SeedAndDescribe(Scenario(factorySeed: 42, itemSeed: 43));
        (List<GridVector> tiles, List<string> _) b = SeedAndDescribe(Scenario(factorySeed: 7, itemSeed: 8));

        a.tiles.Should().NotEqual(b.tiles, "the seeds are the only source of variation, so they must vary it");
    }

    // ---- The degenerate and the impossible ----

    [Fact]
    public void AScenarioAskingForNothingSeedsNothing()
    {
        ScenarioConfig scenario = Scenario(pawns: 0, food: 0, water: 0, beds: 0, decorations: 0);
        using var h = new ScenarioHarness(scenario);

        h.Apply().Success.Should().BeTrue("an empty colony is a legal colony");

        ScenarioHarness.AllStartingEntities(h.World).Should().BeEmpty();
    }

    [Fact]
    public void AScenarioThatCannotFitIsRefusedAndSeedsNothing()
    {
        // Every tile is blocked. The seeder checks its pool before it creates the first entity.
        ScenarioConfig scenario = Scenario(pawns: 20, food: 0, water: 0, beds: 0, decorations: 0,
                                           width: 4, height: 4, obstacles: 400);
        using var h = new ScenarioHarness(scenario);

        PipelineResult result = h.Apply();

        result.Success.Should().BeFalse();
        ValidationError error = result.Errors.Should().ContainSingle().Subject;
        error.ModId.Should().Be("dualfrontier.vanilla.scenario");
        error.Message.Should().Contain("seeding-tests", "the refusal names the scenario that asked")
            .And.Contain("20 colonists", "and how many it asked for");
        h.Pipeline.GetActiveMods().Should().BeEmpty();
        ScenarioHarness.AllStartingEntities(h.World).Should().BeEmpty();
    }

    // ---- Reload ----

    [Fact]
    public void AReloadKeepsTheTerrain()
    {
        // The mod builds a new grid at each load, and a new grid is passable everywhere. The seeder
        // does not run again on a seeded world, so the terrain cannot depend on it. The starting
        // tiles were chosen by the first load and prove nothing about the second; movement does,
        // because a pathfinder on an empty grid soon crosses a blocked tile at this density.
        ScenarioConfig scenario = Scenario(
            pawns: 12, food: 4, water: 3, beds: 2, decorations: 1,
            width: 40, height: 40, obstacles: 900);

        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        h.Pipeline.UnloadMod("dualfrontier.vanilla.scenario");
        h.Apply().Success.Should().BeTrue();

        for (int i = 0; i < 60; i++)
            h.Scheduler.ExecuteTick(1f / 30f);

        HashSet<GridVector> blocked = ScenarioHarness.ObstacleTiles(scenario);
        List<GridVector> occupied = ScenarioHarness.TilesOf<IdentityComponent>(h.World);

        occupied.Should().NotBeEmpty("the colony survives the reload");
        occupied.Should().OnlyContain(t => !blocked.Contains(t),
            "a reload rebuilds the grid, so it must re-scatter the terrain too -- a colonist " +
            "standing on an obstacle means the second grid was left wholly passable");
    }

    /// <summary>
    /// The menu loads the new version beside the one that runs. Its seeder finds the seeded world, and its grid gets
    /// the terrain, as after an unload; a version that is refused has changed neither.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExchangeOfTheMod_GoesOnWithTheColonyAndTheTerrain(bool isRefused)
    {
        ScenarioConfig scenario = Scenario(
            pawns: 12, food: 4, water: 3, beds: 2, decorations: 1,
            width: 40, height: 40, obstacles: 900);
        using var h = new ApplyHarness(new ApplyHarnessOptions { Scenario = scenario });
        h.Apply(ScenarioHarness.ScenarioPath).Success.Should().BeTrue();
        int entities = h.World.EntityCount;
        var arriving = new List<string> { ScenarioHarness.ScenarioPath };
        if (isRefused)
        {
            // It breaks when the systems of the new version have started.
            arriving.Add(h.Add("tests.breaks", api => api.RegisterWorldSeeder(
                _ => throw new InvalidOperationException("deliberate seeder failure"))));
        }

        PipelineResult result = h.Exchange(arriving, "dualfrontier.vanilla.scenario");

        result.Success.Should().Be(!isRefused, ApplyHarness.Describe(result));
        result.Warnings.Should().BeEmpty();
        h.World.EntityCount.Should().Be(entities, "a seeded world is not seeded again");
        for (int i = 0; i < 60; i++)
            h.Scheduler.ExecuteTick(1f / 30f);
        HashSet<GridVector> blocked = ScenarioHarness.ObstacleTiles(scenario);
        List<GridVector> occupied = ScenarioHarness.TilesOf<IdentityComponent>(h.World);
        occupied.Should().HaveCount(12).And.OnlyContain(tile => !blocked.Contains(tile));
    }

    [Fact]
    public void AColonistLessScenarioIsStillSeededOnlyOnce()
    {
        // The check for a seeded world must not rest on colonists: a scenario may have none.
        ScenarioConfig scenario = Scenario(
            pawns: 0, food: 6, water: 4, beds: 3, decorations: 2);

        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        int foodAfterFirst = ScenarioHarness.Ids<ConsumableComponent>(h.World).Count;
        foodAfterFirst.Should().Be(6, "the first apply seeds exactly what was asked for");

        h.Pipeline.UnloadMod("dualfrontier.vanilla.scenario");
        h.Apply().Success.Should().BeTrue();

        ScenarioHarness.Ids<ConsumableComponent>(h.World).Should().HaveCount(6,
            "a reload resumes a world, it does not stock it again -- and it must reach that " +
            "conclusion without a colonist to read it from");
        ScenarioHarness.Ids<WaterSourceComponent>(h.World).Should().HaveCount(4);
        ScenarioHarness.Ids<BedComponent>(h.World).Should().HaveCount(3);
        ScenarioHarness.Ids<DecorativeAuraComponent>(h.World).Should().HaveCount(2);
    }

    // ---- Helpers ----

    private static (List<GridVector> Tiles, List<string> Names) SeedAndDescribe(ScenarioConfig scenario)
    {
        using var h = new ScenarioHarness(scenario);
        h.Apply().Success.Should().BeTrue();

        var names = new List<string>();
        foreach (EntityId colonist in ScenarioHarness.Ids<IdentityComponent>(h.World))
        {
            h.World.TryGetComponent(colonist, out IdentityComponent identity).Should().BeTrue();
            names.Add(h.World.Resolve(identity.Name) ?? string.Empty);
        }

        var tiles = new List<GridVector>();
        foreach (EntityId id in ScenarioHarness.AllStartingEntities(h.World))
        {
            h.World.TryGetComponent(id, out DualFrontier.Components.Shared.PositionComponent p)
                .Should().BeTrue();
            tiles.Add(p.Position);
        }

        return (tiles, names);
    }

    private static List<GridVector> ItemTiles(ScenarioHarness h)
    {
        var tiles = new List<GridVector>();
        tiles.AddRange(ScenarioHarness.TilesOf<ConsumableComponent>(h.World));
        tiles.AddRange(ScenarioHarness.TilesOf<WaterSourceComponent>(h.World));
        tiles.AddRange(ScenarioHarness.TilesOf<BedComponent>(h.World));
        tiles.AddRange(ScenarioHarness.TilesOf<DecorativeAuraComponent>(h.World));
        return tiles;
    }

    private static T One<T>(ScenarioHarness h) where T : unmanaged, IComponent
    {
        List<EntityId> ids = ScenarioHarness.Ids<T>(h.World);
        ids.Should().ContainSingle($"exactly one {typeof(T).Name} was requested");
        h.World.TryGetComponent(ids[0], out T value).Should().BeTrue();
        return value;
    }
}
