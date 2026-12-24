using System;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>Draws on another canvas, fainter and lower: what comes in need not know that it does.</summary>
internal sealed class FadedCanvas : IUiCanvas
{
    private IUiCanvas? _canvas;
    private float _part;
    private float _lower;

    public UiRect Window => _canvas!.Window with { Top = _canvas.Window.Top - _lower };

    public UiFonts Fonts => _canvas!.Fonts;

    /// <summary>Sets where the next drawing goes.</summary>
    /// <param name="canvas">Draws.</param>
    /// <param name="part">What the alpha of every colour is multiplied by.</param>
    /// <param name="lower">How far down everything goes.</param>
    public IUiCanvas Over(IUiCanvas canvas, float part, float lower)
    {
        _canvas = canvas;
        _part = part;
        _lower = lower;
        return this;
    }

    public void Fill(in UiRect area, UiColour colour, UiCut cut = default) => _canvas!.Fill(Lowered(area), colour.Fade(_part), cut);

    public void Border(in UiRect area, float thickness, UiColour colour, UiCut cut = default)
        => _canvas!.Border(Lowered(area), thickness, colour.Fade(_part), cut);

    public void Line(float fromX, float fromY, float toX, float toY, float thickness, UiColour colour)
        => _canvas!.Line(fromX, fromY + _lower, toX, toY + _lower, thickness, colour.Fade(_part));

    public float Text(
        ReadOnlySpan<char> text, float x, float baseline, in UiTextStyle style, UiColour colour,
        float maxWidth = float.PositiveInfinity)
        => _canvas!.Text(text, x, baseline + _lower, style, colour.Fade(_part), maxWidth);

    public void Clip(in UiRect area) => _canvas!.Clip(Lowered(area));

    public void Unclip() => _canvas!.Unclip();

    private UiRect Lowered(in UiRect area) => area with { Top = area.Top + _lower };
}
