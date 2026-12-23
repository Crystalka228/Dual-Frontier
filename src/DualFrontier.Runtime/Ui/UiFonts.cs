using DualFrontier.Core.Interop;

namespace DualFrontier.Runtime.Ui;

/// <summary>
/// The faces of the atlas and how long text is in them. Lengths are in units of the design and do not depend on
/// the size of the window. No call allocates.
/// </summary>
public sealed class UiFonts
{
    internal const char Ellipsis = '…';

    private readonly UiFace[] _faces;

    internal UiFonts(UiFace[] faces) => _faces = faces;

    /// <summary>Reads the faces of an atlas without what the graphics card needs, for a canvas that only records.</summary>
    /// <exception cref="CannotStartException">The file is missing or damaged.</exception>
    public static UiFonts Load(string atlasPath) => UiAtlas.Load(atlasPath).Fonts;

    /// <summary>How far the pen moves over the whole text, kerning included.</summary>
    public float Measure(ReadOnlySpan<char> text, in UiTextStyle style)
    {
        UiFace face = Of(style.Font);
        float pen = 0f;
        int previous = UiFace.None;
        for (int at = 0; at < text.Length;)
        {
            int glyph = face.Next(text, ref at);
            pen += face.KerningOf(previous, glyph) * style.Size;
            pen += face[glyph].Advance * style.Size + style.Spacing;
            previous = glyph;
        }
        return pen;
    }

    /// <summary>Whether the atlas has the character in the face. What it lacks is drawn as an empty box.</summary>
    public bool Has(char character, UiFont font) => Of(font).IndexOf(character) != UiFace.Box;

    /// <summary>The height of the capitals. Text stands in the middle of a box with its baseline half of it below.</summary>
    public float CapitalHeight(in UiTextStyle style) => Of(style.Font).CapitalHeight * style.Size;

    /// <summary>
    /// Takes the next line off <paramref name="rest"/>: up to a line feed, or as many words as fit the width. The
    /// spaces at a break belong to no line. A word wider than a whole line is broken where the line ends, and a
    /// line has at least one character. A no-break space is no break.
    /// </summary>
    public ReadOnlySpan<char> NextLine(ref ReadOnlySpan<char> rest, in UiTextStyle style, float width)
    {
        UiFace face = Of(style.Font);
        ReadOnlySpan<char> text = rest;
        float pen = 0f;
        int previous = UiFace.None;
        int wordsEnd = 0;
        bool inSpaces = true;
        int at = 0;
        while (at < text.Length)
        {
            int start = at;
            char character = text[at];
            if (character == '\n')
            {
                rest = text[(at + 1)..];
                return text[..at].TrimEnd();
            }

            int glyph = face.Next(text, ref at);
            pen += face.KerningOf(previous, glyph) * style.Size;
            pen += face[glyph].Advance * style.Size + style.Spacing;
            previous = glyph;
            if (IsBreak(character))
            {
                if (!inSpaces)
                {
                    wordsEnd = start;
                }
                inSpaces = true;
                continue;
            }
            inSpaces = false;

            if (pen > width && start > 0)
            {
                int end = wordsEnd > 0 ? wordsEnd : start;
                rest = text[end..].TrimStart(" \t");
                return text[..end];
            }
        }
        rest = default;
        return text.TrimEnd();
    }

    /// <summary>The number of lines <see cref="NextLine"/> makes of a text.</summary>
    public int CountLines(ReadOnlySpan<char> text, in UiTextStyle style, float width)
    {
        int lines = 0;
        while (!text.IsEmpty)
        {
            NextLine(ref text, style, width);
            lines++;
        }
        return lines;
    }

    /// <summary>
    /// The number of characters of the text that a line of this width shows: all, or as many as leave room for an
    /// ellipsis, without spaces before it.
    /// </summary>
    public int Fit(ReadOnlySpan<char> text, in UiTextStyle style, float maxWidth)
    {
        UiFace face = Of(style.Font);
        int ellipsis = face.IndexOf(Ellipsis);
        float ellipsisAdvance = face[ellipsis].Advance * style.Size + style.Spacing;
        float pen = 0f;
        int previous = UiFace.None;
        int kept = 0;
        for (int at = 0; at < text.Length;)
        {
            char character = text[at];
            int glyph = face.Next(text, ref at);
            pen += face.KerningOf(previous, glyph) * style.Size;
            pen += face[glyph].Advance * style.Size + style.Spacing;
            previous = glyph;
            if (pen > maxWidth)
            {
                return kept;
            }
            if (!char.IsWhiteSpace(character)
                && pen + face.KerningOf(glyph, ellipsis) * style.Size + ellipsisAdvance <= maxWidth)
            {
                kept = at;
            }
        }
        return text.Length;
    }

    internal UiFace Of(UiFont font) => _faces[(int)font];

    private static bool IsBreak(char character) => character is ' ' or '\t' or '\r';
}
