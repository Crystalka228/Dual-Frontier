using System;
using System.Collections.Generic;
using System.Globalization;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Tests.Shared;

/// <summary>
/// A canvas without a graphics card: it keeps what a view draws, in the order it was drawn, as data to read and to
/// compare. Text is measured with the fonts of the game.
/// </summary>
internal sealed class RecordingCanvas : IUiCanvas
{
    private readonly List<Drawn> _drawn = new();
    private UiRect? _clip;

    public RecordingCanvas(UiFonts fonts, uint windowWidth = 1280, uint windowHeight = 720)
    {
        Fonts = fonts;
        Window = UiViewport.Fit(windowWidth, windowHeight).Window;
    }

    public UiRect Window { get; }
    public UiFonts Fonts { get; }
    public IReadOnlyList<Drawn> All => _drawn;

    /// <summary>The lines of text as a player sees them.</summary>
    public IEnumerable<string> Texts
    {
        get
        {
            foreach (Drawn drawn in _drawn)
            {
                if (drawn.Shown is not null)
                {
                    yield return drawn.Shown;
                }
            }
        }
    }

    public static RecordingCanvas Of(IUiView view, UiFonts fonts, uint windowWidth = 1280, uint windowHeight = 720)
    {
        var canvas = new RecordingCanvas(fonts, windowWidth, windowHeight);
        view.Draw(canvas);
        return canvas;
    }

    public void Fill(in UiRect area, UiColour colour, UiCut cut = default)
        => _drawn.Add(new Drawn("fill", area, colour, _clip) { Cut = cut });

    public void Border(in UiRect area, float thickness, UiColour colour, UiCut cut = default)
        => _drawn.Add(new Drawn("border", area, colour, _clip) { Cut = cut, Thickness = thickness });

    public void Line(float fromX, float fromY, float toX, float toY, float thickness, UiColour colour)
        => _drawn.Add(new Drawn("line", new UiRect(fromX, fromY, toX - fromX, toY - fromY), colour, _clip)
        {
            Thickness = thickness,
        });

    public float Text(
        ReadOnlySpan<char> text, float x, float baseline, in UiTextStyle style, UiColour colour,
        float maxWidth = float.PositiveInfinity)
    {
        string shown = text.ToString();
        int fits = Fonts.Fit(text, style, maxWidth);
        if (fits < text.Length)
        {
            shown = fits == 0 && Fonts.Measure("…", style) > maxWidth ? "" : shown[..fits] + "…";
        }
        float width = Fonts.Measure(shown, style);
        float height = Fonts.CapitalHeight(style);
        _drawn.Add(new Drawn("text", new UiRect(x, baseline - height, width, height), colour, _clip)
        {
            Text = text.ToString(),
            Shown = shown,
            Style = style,
        });
        return x + width;
    }

    public void Clip(in UiRect area) => _clip = area;

    public void Unclip() => _clip = null;

    /// <summary>One line for each thing drawn.</summary>
    public override string ToString() => string.Join('\n', _drawn);
}

/// <summary>One thing a view has drawn, in units of the design.</summary>
/// <param name="Kind">fill, border, line or text.</param>
/// <param name="Area">Of a text, from the pen and the height of the capitals; of a line, from its start to its end.</param>
/// <param name="Colour">In sRGB.</param>
/// <param name="Clip">The area it was drawn in, or null.</param>
internal sealed record Drawn(string Kind, UiRect Area, UiColour Colour, UiRect? Clip)
{
    public UiCut Cut { get; init; }
    public float Thickness { get; init; }

    /// <summary>The text as the view gave it.</summary>
    public string? Text { get; init; }

    /// <summary>The same, cut where there was no room for it.</summary>
    public string? Shown { get; init; }
    public UiTextStyle? Style { get; init; }

    public override string ToString()
    {
        string line = string.Create(
            CultureInfo.InvariantCulture,
            $"{Kind} {Area.Left:0.##},{Area.Top:0.##} {Area.Width:0.##}x{Area.Height:0.##} {Colour}");
        if (Style is { } style)
        {
            line += string.Create(CultureInfo.InvariantCulture, $" {style.Font} {style.Size:0.##} \"{Shown}\"");
        }
        return line;
    }
}
