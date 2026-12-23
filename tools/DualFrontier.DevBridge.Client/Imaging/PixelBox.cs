namespace DualFrontier.DevBridge.Client.Imaging;

/// <summary>The smallest rectangle that holds every differing pixel.</summary>
public sealed record PixelBox(int Left, int Top, int Width, int Height)
{
    public override string ToString() => $"{Width}x{Height} at {Left},{Top}";
}
