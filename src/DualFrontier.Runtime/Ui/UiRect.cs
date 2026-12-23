namespace DualFrontier.Runtime.Ui;

/// <summary>A rectangle in the units of the design, y down (<see cref="UiViewport"/>).</summary>
public readonly record struct UiRect(float Left, float Top, float Width, float Height)
{
    public float Right => Left + Width;
    public float Bottom => Top + Height;

    /// <summary>Whether the point lies inside; the right and the bottom edge do not belong to it.</summary>
    public bool Contains(float x, float y) => x >= Left && x < Right && y >= Top && y < Bottom;
}
