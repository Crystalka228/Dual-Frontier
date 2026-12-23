using System.Numerics;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// Where the design lies in a window. A view is designed for 1280 by 720 units; one factor scales it to the
/// largest size that fits, and it stands in the middle. What the window has beyond that belongs to
/// <see cref="Window"/>, so a view can cover it.
/// </summary>
public readonly record struct UiViewport
{
    public const float DesignWidth = 1280f;
    public const float DesignHeight = 720f;

    private UiViewport(uint width, uint height)
    {
        Width = (int)width;
        Height = (int)height;
        Scale = MathF.Min(width / DesignWidth, height / DesignHeight);
        OffsetX = MathF.Floor((width - DesignWidth * Scale) * 0.5f);
        OffsetY = MathF.Floor((height - DesignHeight * Scale) * 0.5f);
    }

    /// <summary>The size of the window in pixels.</summary>
    public int Width { get; }
    public int Height { get; }

    /// <summary>Pixels in one unit of the design.</summary>
    public float Scale { get; }

    /// <summary>The pixel of the origin of the design.</summary>
    public float OffsetX { get; }
    public float OffsetY { get; }

    /// <summary>The whole window in units of the design; it reaches beyond the design on two sides.</summary>
    public UiRect Window => new(-OffsetX / Scale, -OffsetY / Scale, Width / Scale, Height / Scale);

    public static UiViewport Fit(uint width, uint height)
    {
        ArgumentOutOfRangeException.ThrowIfZero(width);
        ArgumentOutOfRangeException.ThrowIfZero(height);
        return new UiViewport(width, height);
    }

    /// <summary>The place of a pixel of the window in the design, as for the pointer.</summary>
    public Vector2 ToDesign(float x, float y) => new((x - OffsetX) / Scale, (y - OffsetY) / Scale);
}
