using System.Collections.Generic;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>What the menu shows as a whole.</summary>
internal enum MenuPhase
{
    /// <summary>The simulation has not come to a stop, so there is no list yet.</summary>
    Waiting,

    /// <summary>The player chooses.</summary>
    Choosing,

    /// <summary>The menu has asked whether others may be turned off with a mod, and waits for the answer.</summary>
    Asking,

    /// <summary>A commit runs.</summary>
    Changing,

    /// <summary>The disk could not be read, and the game goes on behind the menu.</summary>
    DiskFailure,
}

/// <summary>Which part of the menu the keys go to.</summary>
internal enum MenuFocus
{
    List,
    Restart,
    Secondary,
    Primary,
}

/// <summary>
/// Everything the painter draws, and nothing it does not. <see cref="ModMenuScreen"/> changes it, and only when
/// something changes, so that a picture at rest makes no texts anew.
/// </summary>
internal sealed class MenuPicture
{
    public MenuPhase Phase { get; set; }

    public MenuList List { get; set; } = MenuList.Empty;

    public string Summary { get; set; } = "";

    /// <summary>The tick the simulation stands at; null while it runs.</summary>
    public string? Tick { get; set; }

    /// <summary>The number of the selected row; -1 without rows.</summary>
    public int Selected { get; set; } = -1;

    public float Scroll { get; set; }

    public MenuTarget Hovered { get; set; }

    /// <summary>What the button of the mouse went down on and has not come up from.</summary>
    public MenuTarget Pressed { get; set; }

    public MenuFocus Focus { get; set; }

    public MenuDetails? Details { get; set; }

    /// <summary>
    /// What became of the last commit when it was refused, until the player does something about it. It stands above
    /// all else in the footer. Empty otherwise.
    /// </summary>
    public IReadOnlyList<ChangeClause> Refusal { get; set; } = [];

    /// <summary>What Apply will do. <see cref="FooterLine"/> goes before it where both are there.</summary>
    public IReadOnlyList<ChangeClause> Plan { get; set; } = [];

    /// <summary>The first line of the footer when it is not the plan.</summary>
    public string? FooterLine { get; set; }

    public Tone FooterTone { get; set; }

    /// <summary>The smaller line below it.</summary>
    public string? FooterSecond { get; set; }

    /// <summary>What holds of every choice. It stands behind <see cref="FooterSecond"/>, or gives way to it.</summary>
    public string? FooterNote { get; set; }

    public required string SecondaryLabel { get; set; }

    public required string PrimaryLabel { get; set; }

    public bool SecondaryWorks { get; set; }

    public bool PrimaryWorks { get; set; }

    /// <summary>How much of a commit is done, from 0 to 1.</summary>
    public float Progress { get; set; }

    /// <summary>The label of the button of a restart; null when the selected row has none.</summary>
    public string? Restart { get; set; }

    /// <summary>Whether that button can mark now; when it cannot, a press of it still says why.</summary>
    public bool RestartWorks { get; set; }

    /// <summary>Whether the question of the menu is one about a restart, and not one about turning mods off.</summary>
    public bool AsksForRestart { get; set; }

    /// <summary>What the disk said.</summary>
    public string? Failure { get; set; }

    /// <summary>How far the panel has come in, from 0 to 1.</summary>
    public Transition Entry;

    /// <summary>The upper edge of the highlight, from the upper edge of the first row.</summary>
    public Transition Highlight;
}
