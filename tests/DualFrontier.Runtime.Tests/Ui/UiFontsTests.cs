using AwesomeAssertions;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Runtime.Tests.Ui;

/// <summary>How text is measured, broken into lines and cut.</summary>
public sealed class UiFontsTests
{
    private static readonly UiTextStyle Text = new(UiFont.Text, 16f);

    // Every letter of this one has the same width, so a width in letters can be written down.
    private static readonly UiTextStyle Mono = new(UiFont.Mono, 10f);
    private const float MonoLetter = 6f;

    private static UiFonts Fonts => UiFiles.Fonts;

    [Fact]
    public void A_line_is_as_long_as_its_letters_and_their_spacing()
    {
        Fonts.Measure("", Text).Should().Be(0f);
        Fonts.Measure("abcd", Mono).Should().BeApproximately(4 * MonoLetter, 0.001f);
        Fonts.Measure("abcd", Mono with { Spacing = 1.5f }).Should().BeApproximately((4 * MonoLetter) + 6f, 0.001f);
        Fonts.Measure("abcd", Mono with { Size = 20f }).Should().BeApproximately(8 * MonoLetter, 0.001f);
    }

    [Theory]
    [InlineData("AV")]
    [InlineData("То")]
    public void Kerning_brings_two_letters_together(string pair)
    {
        float apart = Fonts.Measure(pair.AsSpan(0, 1), Text) + Fonts.Measure(pair.AsSpan(1), Text);

        Fonts.Measure(pair, Text).Should().BeLessThan(apart);
    }

    [Fact]
    public void A_character_of_two_units_is_one_box()
    {
        Fonts.Measure("\U0001F600", Text).Should().Be(Fonts.Measure("中", Text));
        Fonts.Measure("\uD83D", Text).Should().Be(Fonts.Measure("中", Text), "half of a pair is no reason to fail");
    }

    [Fact]
    public void A_face_knows_which_characters_it_has()
    {
        foreach (UiFont font in Enum.GetValues<UiFont>())
        {
            "aЖё«…".ToCharArray().Should().OnlyContain(character => Fonts.Has(character, font));
            "中\uE000\uFFFF".ToCharArray().Should().OnlyContain(character => !Fonts.Has(character, font));
        }
    }

    [Fact]
    public void White_space_no_face_has_is_a_space()
        => Fonts.Measure("a\tb", Text).Should().Be(Fonts.Measure("a b", Text));

    [Theory]
    [InlineData("one two three", 7, "one two|three")]
    [InlineData("one two three", 6, "one|two|three")]
    [InlineData("one   two", 5, "one|two")]
    [InlineData("one two  ", 7, "one two")]
    [InlineData("abcdefgh ij", 3, "abc|def|gh|ij")]
    [InlineData("ab abcdefgh", 4, "ab|abcd|efgh")]
    [InlineData("a\nb\r\nc", 9, "a|b|c")]
    [InlineData("abc\r\nd", 3, "abc|d")]
    [InlineData("a\n\nb", 9, "a||b")]
    [InlineData("a\n", 9, "a")]
    [InlineData("  a b", 3, "  a|b")]
    [InlineData("a\u00A0b c", 3, "a\u00A0b|c")]
    [InlineData("ab", 0, "a|b")]
    [InlineData("", 9, "")]
    public void Lines_break_between_words(string text, int letters, string lines)
    {
        ReadOnlySpan<char> rest = text;
        var found = new List<string>();
        while (!rest.IsEmpty)
        {
            found.Add(Fonts.NextLine(ref rest, Mono, (letters * MonoLetter) + 0.01f).ToString());
        }

        string.Join('|', found).Should().Be(lines);
        Fonts.CountLines(text, Mono, (letters * MonoLetter) + 0.01f).Should().Be(found.Count);
    }

    [Fact]
    public void No_line_is_wider_than_asked_and_no_word_is_lost()
    {
        const string text =
            "Система ExampleSystem читает компонент ManaComponent, но не объявила его. Игра продолжается без этого мода.";
        const float width = 150f;
        ReadOnlySpan<char> rest = text;
        var lines = new List<string>();
        while (!rest.IsEmpty)
        {
            lines.Add(Fonts.NextLine(ref rest, Text, width).ToString());
        }

        lines.Should().OnlyContain(line => Fonts.Measure(line, Text) <= width);
        string.Join(' ', lines).Should().Be(text);
    }

    [Theory]
    [InlineData("abcdef", 6, 6)]
    [InlineData("abcdef", 5, 4)]
    [InlineData("ab cdef", 4, 2)]
    [InlineData("abcdef", 1, 0)]
    public void A_line_without_room_keeps_what_leaves_room_for_an_ellipsis(string text, int letters, int kept)
        => Fonts.Fit(text, Mono, (letters * MonoLetter) + 0.01f).Should().Be(kept);

    [Theory]
    [InlineData("Weather Contracts")]
    [InlineData("Мод остановлен на тике 1204")]
    public void A_line_fits_its_own_width(string text)
        => Fonts.Fit(text, Text, Fonts.Measure(text, Text)).Should().Be(text.Length);
}
