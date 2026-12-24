using System;
using DualFrontier.Runtime.Ui;

namespace DualFrontier.Launcher.ModMenu;

/// <summary>What of the menu can be pointed at.</summary>
internal enum MenuPart
{
    None,

    /// <summary>A row of the list, beside its switch.</summary>
    Row,

    /// <summary>The switch of a row.</summary>
    Switch,

    /// <summary>The left button: to cancel, to close, to leave things as they are.</summary>
    Secondary,

    /// <summary>The right button: what Enter does.</summary>
    Primary,

    /// <summary>The button below the details, which marks a mod for a restart.</summary>
    Restart,
}

/// <summary>A place in the menu.</summary>
/// <param name="Part">What it is.</param>
/// <param name="Row">The number of the row; 0 for what is no row.</param>
internal readonly record struct MenuTarget(MenuPart Part, int Row = 0);

/// <summary>
/// Where everything of the menu lies, in units of the design. The painter and the input ask the same numbers, so
/// what is drawn at a place is what a click there means. The buttons have one width for all their labels: nothing
/// moves under the pointer when a label changes, and the input needs no fonts.
/// </summary>
internal static class MenuLayout
{
    public const float RowHeight = 44f;

    /// <summary>The line above the rows that are parts of the game.</summary>
    public const float GroupHeight = 28f;

    /// <summary>The distance of a text from the edge of its area.</summary>
    public const float Margin = 28f;

    public static readonly UiRect Panel = new(40f, 52f, 1200f, 628f);
    public static readonly UiRect Header = new(Panel.Left, Panel.Top, Panel.Width, 85f);
    public static readonly UiRect Footer = new(Panel.Left, 607f, Panel.Width, Panel.Bottom - 607f);
    public static readonly UiRect Middle = new(Panel.Left, Header.Bottom, Panel.Width, Footer.Top - Header.Bottom);
    public static readonly UiRect List = new(Panel.Left + 1f, Header.Bottom + 36f, 745f, Footer.Top - Header.Bottom - 36f);
    public static readonly UiRect Details = new(List.Right + 1f + Margin, Middle.Top + 22f, 396f, Middle.Height - 40f);

    public static readonly UiRect Primary = new(Panel.Right - 1f - Margin - 190f, 622f, 190f, 42f);
    public static readonly UiRect Secondary = new(Primary.Left - 14f - 130f, Primary.Top, 130f, Primary.Height);

    /// <summary>The button at the foot of the details, shown for a mod that runs; the text ends above it.</summary>
    public static readonly UiRect Restart = new(Details.Left, Details.Bottom - 36f, 190f, 36f);

    public const float NameLeft = 69f;
    public const float NameWidth = 383f;
    public const float VersionLeft = 464f;
    public const float VersionWidth = 86f;
    public const float StateLeft = 562f;
    public const float StateWidth = 118f;
    public const float SwitchWidth = 50f;
    public const float SwitchHeight = 22f;

    /// <summary>The room for what the footer says.</summary>
    public static readonly float FooterTextWidth = Secondary.Left - 24f - NameLeft;

    /// <summary>The height of all rows, with the line above the parts of the game.</summary>
    /// <param name="rows">How many rows there are.</param>
    /// <param name="group">The first row that is a part of the game; <paramref name="rows"/> when there is none.</param>
    public static float ContentHeight(int rows, int group) => rows * RowHeight + (HasGroup(rows, group) ? GroupHeight : 0f);

    /// <summary>Whether the line above the parts of the game is there: with nothing before them it says nothing.</summary>
    public static bool HasGroup(int rows, int group) => group > 0 && group < rows;

    /// <summary>The upper edge of a row, from the upper edge of the first one.</summary>
    public static float RowTop(int row, int rows, int group)
        => row * RowHeight + (row >= group && HasGroup(rows, group) ? GroupHeight : 0f);

    /// <summary>The place of the switch in a row whose upper edge is at <paramref name="rowTop"/> in the design.</summary>
    public static UiRect SwitchAt(float rowTop)
        => new(List.Right - Margin - SwitchWidth, rowTop + (RowHeight - SwitchHeight) / 2f, SwitchWidth, SwitchHeight);

    /// <summary>The nearest place the list can be scrolled to.</summary>
    public static float ClampScroll(float scroll, int rows, int group)
        => Math.Clamp(scroll, 0f, Math.Max(0f, ContentHeight(rows, group) - List.Height));

    /// <summary>
    /// The scroll nearest to the given one that shows the whole row, and with the first row of a group the line
    /// above it.
    /// </summary>
    public static float ScrollToShow(int row, float scroll, int rows, int group)
    {
        float top = RowTop(row, rows, group);
        float bottom = top + RowHeight;
        if (row == group && HasGroup(rows, group))
            top -= GroupHeight;
        return ClampScroll(Math.Clamp(scroll, bottom - List.Height, top), rows, group);
    }

    /// <summary>The row nearest to the given one that the list shows whole.</summary>
    public static int NearestShown(int row, float scroll, int rows, int group)
    {
        while (row > 0 && RowTop(row, rows, group) + RowHeight > scroll + List.Height)
            row--;
        while (row < rows - 1 && RowTop(row, rows, group) < scroll)
            row++;
        return row;
    }

    /// <summary>How many rows fit into the list.</summary>
    public static int RowsOfAPage => (int)(List.Height / RowHeight);

    /// <summary>What lies at a place of the design; the button of a restart only while <paramref name="restartShown"/>.</summary>
    public static MenuTarget At(float x, float y, float scroll, int rows, int group, bool restartShown = false)
    {
        if (restartShown && Restart.Contains(x, y))
            return new MenuTarget(MenuPart.Restart);
        if (Primary.Contains(x, y))
            return new MenuTarget(MenuPart.Primary);
        if (Secondary.Contains(x, y))
            return new MenuTarget(MenuPart.Secondary);
        if (!List.Contains(x, y))
            return default;

        float inside = y - List.Top + scroll;
        for (int row = 0; row < rows; row++)
        {
            float top = RowTop(row, rows, group);
            if (inside < top || inside >= top + RowHeight)
                continue;
            bool onSwitch = SwitchAt(List.Top - scroll + top).Contains(x, y);
            return new MenuTarget(onSwitch ? MenuPart.Switch : MenuPart.Row, row);
        }
        return default;
    }
}
