using System.Numerics;
using AwesomeAssertions;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Launcher;
using DualFrontier.Runtime.Sprite;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// The camera shows the map the scenario asks for, whatever its size: its middle in the middle, and all of
/// it in the window.
/// </summary>
public sealed class MapViewTests
{
    [Theory]
    [InlineData(200, 200, 1280, 720)]
    [InlineData(40, 30, 1280, 720)]
    [InlineData(300, 20, 640, 480)]
    [InlineData(20, 300, 640, 480)]
    public void TheWholeMap_FillsTheWindow(int width, int height, int windowWidth, int windowHeight)
    {
        var camera = new Camera2D { Rotation = 1f };
        var view = new MapView(width, height);

        view.Centre(camera);
        view.FitTo(camera, new Vector2(windowWidth, windowHeight));

        Vector2 map = new Vector2(width, height) * RenderCommandDispatcher.WorldUnitsPerTile;
        Vector2 margin = new Vector2(windowWidth, windowHeight) - (map * camera.Zoom);
        camera.Position.Should().Be(map * 0.5f);
        camera.Rotation.Should().Be(0f);
        margin.X.Should().BeGreaterThan(-0.01f);
        margin.Y.Should().BeGreaterThan(-0.01f);
        MathF.Min(margin.X, margin.Y).Should().BeLessThan(0.01f, "otherwise the map could be shown larger");
    }

    /// <summary>The numbers are neither the usual ones nor equal, so a fixed size and exchanged sides both show.</summary>
    [Fact]
    public void TheMapOfTheScenario_IsTheMapThatIsShown()
    {
        var camera = new Camera2D();
        var scenario = new ScenarioConfig(
            Id: "small", WorldSeed: 1, MapWidth: 40, MapHeight: 30, ObstacleCount: 0, ObstacleSeed: 1,
            FactorySeed: 1, ItemFactorySeed: 1, Counts: new ScenarioCounts(0, 0, 0, 0, 0));

        MapView.Of(scenario).Centre(camera);

        camera.Position.Should().Be(new Vector2(20, 15) * RenderCommandDispatcher.WorldUnitsPerTile);
    }

    [Theory]
    [InlineData(0, 200)]
    [InlineData(200, -1)]
    public void AMapWithoutTiles_IsRefused(int width, int height)
        => FluentActions.Invoking(() => new MapView(width, height)).Should().Throw<ArgumentOutOfRangeException>();
}
