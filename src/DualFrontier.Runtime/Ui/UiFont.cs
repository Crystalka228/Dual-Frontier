namespace DualFrontier.Runtime.Ui;

/// <summary>The faces of the atlas, numbered in the order the file holds them (tools/font-atlas).</summary>
public enum UiFont
{
    /// <summary>For headings. It has capitals only and shows them for the small letters.</summary>
    Title = 0,

    /// <summary><see cref="Title"/>, heavier.</summary>
    StrongTitle = 1,

    Text = 2,
    MediumText = 3,
    SemiboldText = 4,
    BoldText = 5,

    /// <summary>All letters have one width: for ids, versions and keys.</summary>
    Mono = 6,
    MediumMono = 7,
}
