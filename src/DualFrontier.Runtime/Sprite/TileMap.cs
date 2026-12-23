using System.Numerics;

namespace DualFrontier.Runtime.Sprite;

/// <summary>
/// A grid of tiles over one atlas: a region and a tint per tile, one sprite per tile. The map does not
/// own the atlas.
/// </summary>
public sealed class TileMap : IDisposable
{
    private readonly AtlasRegion[] _regions;
    private readonly uint[] _tints;
    private bool _disposed;

    public int Width { get; }
    public int Height { get; }
    public float TileSize { get; }
    public SpriteTexture Atlas { get; }
    public int TotalTiles => Width * Height;

    public TileMap(int width, int height, float tileSize, SpriteTexture atlas)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be positive.");
        }
        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be positive.");
        }
        if (tileSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tileSize), "Tile size must be positive.");
        }
        ArgumentNullException.ThrowIfNull(atlas);

        Width = width;
        Height = height;
        TileSize = tileSize;
        Atlas = atlas;

        int count = width * height;
        _regions = new AtlasRegion[count];
        _tints = new uint[count];
        for (int i = 0; i < count; i++)
        {
            _tints[i] = SpriteVertex.WhiteTint;
        }
    }

    /// <summary>Sets the region of a tile and keeps its tint, white by default.</summary>
    public void SetTile(int x, int y, AtlasRegion region)
    {
        ValidateCoords(x, y);
        _regions[y * Width + x] = region;
    }

    public void SetTile(int x, int y, AtlasRegion region, uint tintRgba)
    {
        ValidateCoords(x, y);
        int idx = y * Width + x;
        _regions[idx] = region;
        _tints[idx] = tintRgba;
    }

    public AtlasRegion GetTile(int x, int y)
    {
        ValidateCoords(x, y);
        return _regions[y * Width + x];
    }

    public uint GetTint(int x, int y)
    {
        ValidateCoords(x, y);
        return _tints[y * Width + x];
    }

    /// <summary>
    /// Adds every tile to the renderer's open batch, visible or not: <paramref name="camera"/> is not
    /// consulted. The batch must have room for <see cref="TotalTiles"/>.
    /// </summary>
    public void Submit(SpriteRenderer renderer, Camera2D camera)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(camera);

        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                int idx = y * Width + x;
                var region = _regions[idx];
                var tint = _tints[idx];

                var sprite = new Sprite(
                    Texture: Atlas,
                    Region: region,
                    Transform: new SpriteTransform(
                        Position: new Vector2(x * TileSize, y * TileSize),
                        Scale: new Vector2(TileSize, TileSize),
                        Rotation: 0f,
                        TintRgba: tint));
                renderer.Submit(sprite);
            }
        }
    }

    private void ValidateCoords(int x, int y)
    {
        if ((uint)x >= Width || (uint)y >= Height)
        {
            throw new ArgumentOutOfRangeException(
                $"Tile coordinates ({x},{y}) out of TileMap bounds {Width}x{Height}.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
    }
}
