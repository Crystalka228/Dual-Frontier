namespace DualFrontier.Runtime.Ui;

/// <summary>Text of several lines, made of the one line a canvas draws.</summary>
public static class UiCanvasText
{
    private const string Ellipsis = "…";

    /// <summary>
    /// Draws text wrapped by words (<see cref="UiFonts.NextLine"/>). Text beyond <paramref name="maxLines"/>
    /// is left out, and the last line then ends in an ellipsis.
    /// </summary>
    /// <param name="canvas">Draws.</param>
    /// <param name="text">A line feed in it begins a new line.</param>
    /// <param name="x">The left edge.</param>
    /// <param name="baseline">Of the first line.</param>
    /// <param name="lineStep">From one baseline to the next.</param>
    /// <param name="width">No line is wider.</param>
    /// <param name="maxLines">At least one.</param>
    /// <param name="style">How it is set.</param>
    /// <param name="colour">Of the letters.</param>
    /// <returns>The number of lines drawn.</returns>
    public static int WrappedText(
        this IUiCanvas canvas, ReadOnlySpan<char> text, float x, float baseline, float lineStep, float width,
        int maxLines, in UiTextStyle style, UiColour colour)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLines);
        int lines = 0;
        while (!text.IsEmpty)
        {
            ReadOnlySpan<char> before = text;
            ReadOnlySpan<char> line = canvas.Fonts.NextLine(ref text, style, width);
            float at = baseline + lines * lineStep;
            lines++;
            if (lines == maxLines && !text.IsEmpty)
            {
                DrawCutLine(canvas, before, x, at, width, style, colour);
                break;
            }
            canvas.Text(line, x, at, style, colour);
        }
        return lines;
    }

    // Here more text follows, on this line or on the next: the ellipsis has to be there even when this line fits.
    private static void DrawCutLine(
        IUiCanvas canvas, ReadOnlySpan<char> text, float x, float baseline, float width, in UiTextStyle style,
        UiColour colour)
    {
        int end = text.IndexOf('\n');
        ReadOnlySpan<char> line = (end < 0 ? text : text[..end]).TrimEnd();
        float room = width - canvas.Fonts.Measure(Ellipsis, style);
        float length = canvas.Fonts.Measure(line, style);
        if (length > room)
        {
            // The canvas adds the ellipsis when the line does not fit; one that would just fit gets less room.
            canvas.Text(line, x, baseline, style, colour, length > width ? width : room);
            return;
        }
        float pen = canvas.Text(line, x, baseline, style, colour);
        canvas.Text(Ellipsis, pen, baseline, style, colour);
    }
}
