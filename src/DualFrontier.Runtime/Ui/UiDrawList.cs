using System.Buffers.Binary;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// The canvas of the graphics card: it turns what is drawn into instances, in the order of the calls and in
/// pixels of one window. What lies outside the window or the clip area takes no place in it. A drawing allocates
/// nothing, but for one with more clip areas than any before it.
/// </summary>
internal sealed class UiDrawList : IUiCanvas
{
    // The shared height is rounded up from three tenths of a pixel on, about where the hinting of a browser
    // does it: small text gains more from height than from its exact proportions.
    private const float GrowFrom = 0.7f;

    // An extent below this keeps its own rounded size, so that all thin lines of a view are equally thick.
    // From here on both edges are rounded, so that neighbours meet without a seam.
    private const float ThinBelow = 4f;

    private const float QuartersOfAPixel = 4f;

    private readonly UiInstance[] _instances;
    private UiRun[] _runs = new UiRun[8];
    private int _closedRuns;
    private int _runStart;
    private UiPixelArea _area;
    private UiViewport _viewport;

    public UiDrawList(UiFonts fonts, int capacity)
    {
        ArgumentNullException.ThrowIfNull(fonts);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        Fonts = fonts;
        _instances = new UiInstance[capacity];
    }

    public UiFonts Fonts { get; }
    public UiRect Window => _viewport.Window;
    public int Count { get; private set; }
    public ReadOnlySpan<UiInstance> Instances => _instances.AsSpan(0, Count);

    /// <summary>The instances cut where the clip area changes. Complete after <see cref="End"/>.</summary>
    public ReadOnlySpan<UiRun> Runs => _runs.AsSpan(0, _closedRuns);

    /// <summary>Empties the list for a window.</summary>
    public void Begin(UiViewport viewport)
    {
        _viewport = viewport;
        _area = WholeWindow();
        Count = 0;
        _closedRuns = 0;
        _runStart = 0;
    }

    public void End() => CloseRun();

    public void Fill(in UiRect area, UiColour colour, UiCut cut = default)
        => AddShape(UiPrimitive.Filled, area, 0f, colour, cut);

    public void Border(in UiRect area, float thickness, UiColour colour, UiCut cut = default)
        => AddShape(UiPrimitive.Border, area, MathF.Max(1f, Snap(thickness * _viewport.Scale)), colour, cut);

    public void Line(float fromX, float fromY, float toX, float toY, float thickness, UiColour colour)
    {
        float half = thickness * 0.5f;
        if (fromY == toY)
        {
            float start = MathF.Min(fromX, toX);
            Fill(new UiRect(start, fromY - half, MathF.Max(fromX, toX) - start, thickness), colour);
        }
        else if (fromX == toX)
        {
            float start = MathF.Min(fromY, toY);
            Fill(new UiRect(fromX - half, start, thickness, MathF.Max(fromY, toY) - start), colour);
        }
        else
        {
            AddSlantedLine(fromX, fromY, toX, toY, thickness, colour);
        }
    }

    /// <summary>
    /// The baseline goes to a whole pixel, and the letters are made taller or lower, by less than a pixel, until
    /// the height most of them share is whole as well: elsewhere their feet and tops blur over two rows. Widths
    /// stay as the font has them, so <see cref="UiFonts.Measure"/> holds in every window.
    /// </summary>
    /// <inheritdoc/>
    public float Text(
        ReadOnlySpan<char> text, float x, float baseline, in UiTextStyle style, UiColour colour,
        float maxWidth = float.PositiveInfinity)
    {
        UiFace face = Fonts.Of(style.Font);
        int shown = float.IsPositiveInfinity(maxWidth) ? text.Length : Fonts.Fit(text, style, maxWidth);
        float size = style.Size * _viewport.Scale;
        float shared = face.SharedHeight * size;
        LineSetting line = new(
            face, style, Pack(colour),
            Top: Snap(_viewport.OffsetY + baseline * _viewport.Scale),
            Size: size,
            Tall: size * MathF.Max(1f, MathF.Floor(shared + GrowFrom)) / shared);

        float pen = x;
        int previous = UiFace.None;
        for (int at = 0; at < shown;)
        {
            int glyph = face.Next(text, ref at);
            pen = AddGlyph(line, pen, previous, glyph);
            previous = glyph;
        }
        if (shown < text.Length)
        {
            int ellipsis = face.IndexOf(UiFonts.Ellipsis);
            if (shown > 0 || face[ellipsis].Advance * style.Size + style.Spacing <= maxWidth)
            {
                pen = AddGlyph(line, pen, previous, ellipsis);
            }
        }
        return pen;
    }

    public void Clip(in UiRect area)
    {
        CloseRun();
        UiPixelArea window = WholeWindow();
        int left = Math.Clamp((int)Snap(ToPixelX(area.Left)), 0, window.Right);
        int top = Math.Clamp((int)Snap(ToPixelY(area.Top)), 0, window.Bottom);
        _area = new UiPixelArea(
            left, top,
            Math.Clamp((int)Snap(ToPixelX(area.Right)), left, window.Right),
            Math.Clamp((int)Snap(ToPixelY(area.Bottom)), top, window.Bottom));
    }

    public void Unclip()
    {
        CloseRun();
        _area = WholeWindow();
    }

    /// <returns>Where the pen stands after the glyph.</returns>
    private float AddGlyph(in LineSetting line, float pen, int previous, int number)
    {
        float fontSize = line.Style.Size;
        pen += line.Face.KerningOf(previous, number) * fontSize;
        ref readonly UiGlyph glyph = ref line.Face[number];
        if (glyph.Width > 0f)
        {
            float left = ToPixelX(pen + glyph.Left * fontSize);
            float top = line.Top + glyph.Top * line.Tall;
            float width = glyph.Width * line.Size;
            float height = glyph.Height * line.Tall;
            if (_area.Meets(left, top, left + width, top + height))
            {
                ref UiInstance instance = ref Next();
                instance.Left = left;
                instance.Top = top;
                instance.Width = width;
                instance.Height = height;
                instance.AtlasLeft = glyph.AtlasLeft;
                instance.AtlasTop = glyph.AtlasTop;
                instance.AtlasRight = glyph.AtlasRight;
                instance.AtlasBottom = glyph.AtlasBottom;
                instance.Colour = line.Colour;
                instance.Primitive = UiPrimitive.Glyph;
            }
        }
        return pen + glyph.Advance * fontSize + line.Style.Spacing;
    }

    private void AddShape(UiPrimitive primitive, in UiRect area, float thickness, UiColour colour, UiCut cut)
    {
        if (!(area.Width > 0f) || !(area.Height > 0f))
        {
            return;
        }
        float left = Snap(ToPixelX(area.Left));
        float top = Snap(ToPixelY(area.Top));
        float width = Extent(area.Width, left, ToPixelX(area.Right));
        float height = Extent(area.Height, top, ToPixelY(area.Bottom));
        if (!_area.Meets(left, top, left + width, top + height))
        {
            return;
        }
        ref UiInstance instance = ref Next();
        instance.Left = left;
        instance.Top = top;
        instance.Width = width;
        instance.Height = height;
        instance.Colour = Pack(colour);
        instance.Primitive = primitive;
        instance.Thickness = ToByte(thickness * QuartersOfAPixel);
        instance.CutTopLeft = ToByte(cut.TopLeft * _viewport.Scale);
        instance.CutBottomRight = ToByte(cut.BottomRight * _viewport.Scale);
    }

    private void AddSlantedLine(float fromX, float fromY, float toX, float toY, float thickness, UiColour colour)
    {
        float left = ToPixelX(MathF.Min(fromX, toX));
        float top = ToPixelY(MathF.Min(fromY, toY));
        float right = ToPixelX(MathF.Max(fromX, toX));
        float bottom = ToPixelY(MathF.Max(fromY, toY));
        float width = MathF.Max(1f, thickness * _viewport.Scale);
        if (!_area.Meets(left - width, top - width, right + width, bottom + width))
        {
            return;
        }
        ref UiInstance instance = ref Next();
        instance.Left = left;
        instance.Top = top;
        instance.Width = right - left;
        instance.Height = bottom - top;
        instance.Colour = Pack(colour);
        instance.Primitive = UiPrimitive.Slanted;
        instance.Thickness = ToByte(width * QuartersOfAPixel);
        instance.CutTopLeft = (fromX < toX) == (fromY < toY) ? (byte)0 : (byte)1;
    }

    private ref UiInstance Next()
    {
        if (Count == _instances.Length)
        {
            throw new InvalidOperationException(
                $"More than {_instances.Length} primitives lie in the window. Draw less, or clip what is hidden.");
        }
        ref UiInstance instance = ref _instances[Count++];
        instance = default;
        return ref instance;
    }

    private void CloseRun()
    {
        if (Count > _runStart)
        {
            if (_closedRuns == _runs.Length)
            {
                Array.Resize(ref _runs, _runs.Length * 2);
            }
            _runs[_closedRuns++] = new UiRun(_runStart, Count - _runStart, _area);
        }
        _runStart = Count;
    }

    private UiPixelArea WholeWindow() => new(0, 0, _viewport.Width, _viewport.Height);

    private float ToPixelX(float x) => _viewport.OffsetX + x * _viewport.Scale;

    private float ToPixelY(float y) => _viewport.OffsetY + y * _viewport.Scale;

    private float Extent(float size, float snappedStart, float end)
    {
        float pixels = size * _viewport.Scale;
        return pixels < ThinBelow ? MathF.Max(1f, Snap(pixels)) : Snap(end) - snappedStart;
    }

    private static byte ToByte(float value) => (byte)Math.Clamp(Snap(value), 0f, byte.MaxValue);

    private static uint Pack(UiColour colour) => BinaryPrimitives.ReverseEndianness(colour.Rgba);

    private static float Snap(float value) => MathF.Floor(value + 0.5f);

    /// <summary>What the glyphs of a line share: the baseline and the two sizes are in pixels.</summary>
    private readonly record struct LineSetting(
        UiFace Face, UiTextStyle Style, uint Colour, float Top, float Size, float Tall);
}
