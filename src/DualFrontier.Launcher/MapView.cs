using System;
using System.Numerics;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Runtime.Sprite;

namespace DualFrontier.Launcher;

/// <summary>
/// Shows the whole map: its middle in the middle of the window, as large as the window allows. The size
/// comes from the scenario of the distribution manifest, in tiles.
/// </summary>
internal sealed class MapView
{
    private readonly Vector2 _worldSize;

    public MapView(int mapWidthTiles, int mapHeightTiles)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(mapWidthTiles);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(mapHeightTiles);
        _worldSize = new Vector2(mapWidthTiles, mapHeightTiles) * RenderCommandDispatcher.WorldUnitsPerTile;
    }

    /// <summary>The view of the map that the simulation makes from this scenario.</summary>
    public static MapView Of(ScenarioConfig scenario) => new(scenario.MapWidth, scenario.MapHeight);

    public void Centre(Camera2D camera)
    {
        camera.Position = _worldSize * 0.5f;
        camera.Rotation = 0f;
    }

    /// <summary>Sets the zoom for a window of this size and leaves the position alone.</summary>
    public void FitTo(Camera2D camera, Vector2 viewport)
    {
        camera.ViewportSize = viewport;
        camera.Zoom = MathF.Min(viewport.X / _worldSize.X, viewport.Y / _worldSize.Y);
    }
}
