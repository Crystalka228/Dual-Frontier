using DualFrontier.Runtime.Ui;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>What a text or a mark means, for the painter to give it a colour.</summary>
internal enum Tone
{
    Quiet,
    Plain,
    Good,
    Bad,
    Warning,
    Accent,
}

/// <summary>The colours and the text styles of the menu.</summary>
internal static class MenuStyle
{
    /// <summary>
    /// Over the game behind the panel. The card mixes light and not the numbers of sRGB, so on a dark ground this looks
    /// like 0.78 in a browser.
    /// </summary>
    public static readonly UiColour Dim = new(0x030912EB);

    public static readonly UiColour Panel = UiColour.Rgb(0x081423);
    public static readonly UiColour Raised = UiColour.Rgb(0x0C1D31);
    public static readonly UiColour Hovered = UiColour.Rgb(0x0A192B);
    public static readonly UiColour RowLine = UiColour.Rgb(0x0D2238);
    public static readonly UiColour Line = UiColour.Rgb(0x15314D);
    public static readonly UiColour LineHovered = UiColour.Rgb(0x1E4468);
    public static readonly UiColour Edge = UiColour.Rgb(0x23557F);
    public static readonly UiColour High = UiColour.Rgb(0xE8F5FF);
    public static readonly UiColour Body = UiColour.Rgb(0xBFD8EE);
    public static readonly UiColour Middle = UiColour.Rgb(0x86A9C9);
    public static readonly UiColour Low = UiColour.Rgb(0x6388AB);
    public static readonly UiColour Off = UiColour.Rgb(0x456585);
    public static readonly UiColour Accent = UiColour.Rgb(0x45C8FF);
    public static readonly UiColour AccentHovered = UiColour.Rgb(0x86DCFF);
    public static readonly UiColour AccentPressed = UiColour.Rgb(0x2A9DD2);
    public static readonly UiColour OnAccent = UiColour.Rgb(0x04121F);
    public static readonly UiColour Good = UiColour.Rgb(0x4BE0B0);
    public static readonly UiColour Warning = UiColour.Rgb(0xFFBE55);
    public static readonly UiColour Bad = UiColour.Rgb(0xFF6474);

    public static readonly UiTextStyle Title = new(UiFont.Title, 30f, 1.5f);
    public static readonly UiTextStyle Summary = new(UiFont.Text, 15f);
    public static readonly UiTextStyle Pill = new(UiFont.MediumText, 13f);
    public static readonly UiTextStyle Column = new(UiFont.Text, 13f);
    public static readonly UiTextStyle Group = new(UiFont.MediumText, 13f);
    public static readonly UiTextStyle RowName = new(UiFont.SemiboldText, 16f);
    public static readonly UiTextStyle RowId = new(UiFont.Mono, 12f);
    public static readonly UiTextStyle RowVersion = new(UiFont.Mono, 12.5f);
    public static readonly UiTextStyle RowState = new(UiFont.Text, 14f);
    public static readonly UiTextStyle Tag = new(UiFont.MediumText, 12f);
    public static readonly UiTextStyle DetailsName = new(UiFont.BoldText, 22f);
    public static readonly UiTextStyle DetailsId = new(UiFont.Mono, 12.5f);
    public static readonly UiTextStyle BoxTitle = new(UiFont.SemiboldText, 15f);
    public static readonly UiTextStyle Sentence = new(UiFont.Text, 15f);
    public static readonly UiTextStyle Verbatim = new(UiFont.Text, 14f);
    public static readonly UiTextStyle VerbatimKind = new(UiFont.Mono, 12.5f);
    public static readonly UiTextStyle Fact = new(UiFont.Text, 14f);
    public static readonly UiTextStyle Footer = new(UiFont.Text, 15f);
    public static readonly UiTextStyle FooterSecond = new(UiFont.Text, 13f);
    public static readonly UiTextStyle Button = new(UiFont.SemiboldText, 15f);
    public static readonly UiTextStyle MessageTitle = new(UiFont.SemiboldText, 20f);
    public static readonly UiTextStyle Hint = new(UiFont.Text, 13.5f);
    public static readonly UiTextStyle HintKey = new(UiFont.MediumMono, 12.5f);

    /// <summary>The ground of a switch that is on.</summary>
    public static readonly UiColour SwitchedOn = UiColour.Rgb(0x123146);

    /// <summary>
    /// The ground of a row or a box with that meaning. Opaque, because a trace of a colour that is mixed on the card
    /// comes out differently on a target that is not sRGB.
    /// </summary>
    public static UiColour GroundOf(Tone tone) => tone switch
    {
        Tone.Good => UiColour.Rgb(0x0D222D),
        Tone.Bad => UiColour.Rgb(0x1E1B2A),
        Tone.Warning => UiColour.Rgb(0x1B2027),
        Tone.Accent => UiColour.Rgb(0x0C2132),
        _ => Raised,
    };

    public static UiColour Of(Tone tone) => tone switch
    {
        Tone.Good => Good,
        Tone.Bad => Bad,
        Tone.Warning => Warning,
        Tone.Accent => Accent,
        Tone.Plain => Body,
        _ => Low,
    };
}
