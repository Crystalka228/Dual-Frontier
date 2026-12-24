namespace DualFrontier.Runtime.Ui;

/// <summary>A row of instances that one clip area bounds, and that area in pixels of the window.</summary>
internal readonly record struct UiRun(int First, int Count, UiPixelArea Area);

/// <summary>A rectangle of whole pixels that lies in the window.</summary>
internal readonly record struct UiPixelArea(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    public bool Meets(float left, float top, float right, float bottom)
        => left < Right && right > Left && top < Bottom && bottom > Top;
}
