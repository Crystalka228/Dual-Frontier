using System.Runtime.InteropServices;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// One primitive as the vertex shader reads it. <see cref="VulkanUiPipeline"/> describes the same layout to the
/// driver.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal struct UiInstance
{
    public const int Size = 32;

    /// <summary>Pixels from the top left of the window. For a slanted line, the box around its two ends.</summary>
    public float Left, Top, Width, Height;

    /// <summary>A glyph's place in the atlas, where 65535 is its whole width or height.</summary>
    public ushort AtlasLeft, AtlasTop, AtlasRight, AtlasBottom;

    /// <summary>sRGB with red in the lowest byte; alpha is not multiplied in.</summary>
    public uint Colour;

    public UiPrimitive Primitive;

    /// <summary>The width of a border or a line, in quarters of a pixel.</summary>
    public byte Thickness;

    /// <summary>
    /// How far a cut corner runs along each edge, in pixels. For a slanted line the first is 1 when it runs from
    /// the bottom left to the top right.
    /// </summary>
    public byte CutTopLeft, CutBottomRight;
}

/// <summary>What an instance draws; the numbers are those of the shader.</summary>
internal enum UiPrimitive : byte
{
    Filled = 0,
    Border = 1,
    Glyph = 2,
    Slanted = 3,
}
