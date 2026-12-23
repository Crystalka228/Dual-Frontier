namespace DualFrontier.Runtime.Ui;

/// <summary>
/// What a view draws on. What is drawn later lies above what was drawn before. Lengths and places are in units
/// of the design, from its top left with y down (<see cref="UiViewport"/>).
///
/// <para>
/// On the screen the edges of shapes go to whole pixels, and nothing that has an extent is thinner than one.
/// </para>
/// </summary>
public interface IUiCanvas
{
    /// <summary>The whole window, which reaches beyond the design when its proportions are others.</summary>
    UiRect Window { get; }

    /// <summary>Measures text and breaks it into lines.</summary>
    UiFonts Fonts { get; }

    void Fill(in UiRect area, UiColour colour, UiCut cut = default);

    /// <summary>The border of the shape <see cref="Fill"/> draws with the same numbers, inside its edge.</summary>
    void Border(in UiRect area, float thickness, UiColour colour, UiCut cut = default);

    /// <summary>A line whose middle runs from one point to the other.</summary>
    void Line(float fromX, float fromY, float toX, float toY, float thickness, UiColour colour);

    /// <summary>
    /// One line of text. When it is wider than <paramref name="maxWidth"/> it is cut and ends in an ellipsis.
    /// The characters in a row that the face does not have are one empty box.
    /// </summary>
    /// <returns>Where the pen stands after the last letter.</returns>
    float Text(
        ReadOnlySpan<char> text, float x, float baseline, in UiTextStyle style, UiColour colour,
        float maxWidth = float.PositiveInfinity);

    /// <summary>From here on nothing is drawn outside the area. It replaces the area before it.</summary>
    void Clip(in UiRect area);

    /// <summary>Ends <see cref="Clip"/>.</summary>
    void Unclip();
}
