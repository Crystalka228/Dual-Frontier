namespace DualFrontier.Runtime.Ui;

/// <summary>How a line of text is set.</summary>
/// <param name="Font">The face.</param>
/// <param name="Size">The em in units of the design, as the font size of a style sheet.</param>
/// <param name="Spacing">Added after every letter.</param>
public readonly record struct UiTextStyle(UiFont Font, float Size, float Spacing = 0f);
