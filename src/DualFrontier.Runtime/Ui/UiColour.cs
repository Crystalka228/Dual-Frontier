namespace DualFrontier.Runtime.Ui;

/// <summary>
/// A colour in sRGB, as a style sheet writes it. What is not opaque blends in linear light on an sRGB target, so
/// it comes out lighter over a dark ground than the same alpha in a browser.
/// </summary>
/// <param name="Rgba">0xRRGGBBAA; the alpha is not multiplied in.</param>
public readonly record struct UiColour(uint Rgba)
{
    /// <summary>An opaque colour from 0xRRGGBB.</summary>
    public static UiColour Rgb(uint rgb) => new((rgb << 8) | 0xFF);

    /// <summary>The colour with its alpha multiplied by <paramref name="part"/>, from 0 to 1.</summary>
    public UiColour Fade(float part)
    {
        uint alpha = (uint)MathF.Round((Rgba & 0xFF) * Math.Clamp(part, 0f, 1f));
        return new UiColour((Rgba & 0xFFFFFF00) | alpha);
    }

    public override string ToString() => $"#{Rgba:x8}";
}
