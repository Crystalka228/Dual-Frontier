using System;
using AwesomeAssertions;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>Where the parts of the menu lie, and what a point means.</summary>
public sealed class MenuLayoutTests
{
    private const int Rows = 40;
    private const int Group = 30;

    [Fact]
    public void EveryPartLiesInThePanel_AndTheButtonsApart()
    {
        UiRect panel = MenuLayout.Panel;
        foreach (UiRect part in new[]
        {
            MenuLayout.Header, MenuLayout.List, MenuLayout.Details, MenuLayout.Footer, MenuLayout.Primary, MenuLayout.Secondary,
            MenuLayout.Restart,
        })
        {
            part.Left.Should().BeGreaterThanOrEqualTo(panel.Left);
            part.Right.Should().BeLessThanOrEqualTo(panel.Right);
            part.Top.Should().BeGreaterThanOrEqualTo(panel.Top);
            part.Bottom.Should().BeLessThanOrEqualTo(panel.Bottom);
        }
        MenuLayout.Secondary.Right.Should().BeLessThan(MenuLayout.Primary.Left);
        MenuLayout.List.Right.Should().BeLessThan(MenuLayout.Details.Left);
    }

    /// <summary>What is drawn at the place of a row is what a click there means, wherever the list is scrolled to.</summary>
    [Fact]
    public void APoint_IsTheRowThatIsDrawnThere()
    {
        for (float scroll = 0f; scroll <= MenuLayout.ClampScroll(float.MaxValue, Rows, Group); scroll += 37f)
        {
            for (int row = 0; row < Rows; row++)
            {
                float top = MenuLayout.List.Top - scroll + MenuLayout.RowTop(row, Rows, Group);
                float middle = top + MenuLayout.RowHeight / 2f;
                bool isShown = middle >= MenuLayout.List.Top && middle < MenuLayout.List.Bottom;
                UiRect handle = MenuLayout.SwitchAt(top);

                MenuLayout.At(100f, middle, scroll, Rows, Group)
                    .Should().Be(isShown ? new MenuTarget(MenuPart.Row, row) : default);
                MenuLayout.At(handle.Left + 1f, middle, scroll, Rows, Group)
                    .Should().Be(isShown ? new MenuTarget(MenuPart.Switch, row) : default);
            }
        }
    }

    /// <summary>The button lies at the foot of the details, and is there only while it is shown.</summary>
    [Fact]
    public void TheButtonOfARestart_LiesAtTheFootOfTheDetails_AndIsPointedAtOnlyWhileShown()
    {
        UiRect button = MenuLayout.Restart;
        button.Should().Be(new UiRect(815f, 553f, 190f, 36f));
        button.Left.Should().Be(MenuLayout.Details.Left);
        button.Bottom.Should().Be(MenuLayout.Details.Bottom);
        float x = button.Left + button.Width / 2f, y = button.Top + button.Height / 2f;

        MenuLayout.At(x, y, 0f, Rows, Group, restartShown: true).Should().Be(new MenuTarget(MenuPart.Restart));
        MenuLayout.At(x, y, 0f, Rows, Group).Should().Be(default(MenuTarget));
    }

    [Fact]
    public void TheLineAboveAGroup_AndEverythingBesideTheParts_IsNothing()
    {
        float line = MenuLayout.List.Top + MenuLayout.RowTop(2, rows: 4, group: 2) - MenuLayout.GroupHeight / 2f;

        MenuLayout.At(100f, line, 0f, rows: 4, group: 2).Should().Be(default(MenuTarget));
        MenuLayout.At(100f, MenuLayout.List.Bottom - 1f, 0f, rows: 4, group: 2).Should().Be(default(MenuTarget));
        MenuLayout.At(5f, 5f, 0f, rows: 4, group: 2).Should().Be(default(MenuTarget));
        MenuLayout.At(MenuLayout.Details.Left, MenuLayout.Details.Top, 0f, rows: 4, group: 2).Should().Be(default(MenuTarget));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(4, 4)]
    public void WithOneKindOfRows_ThereIsNoLineBetweenTwo(int rows, int group)
    {
        MenuLayout.HasGroup(rows, group).Should().BeFalse();
        MenuLayout.ContentHeight(rows, group).Should().Be(rows * MenuLayout.RowHeight);
    }

    [Fact]
    public void TheListIsScrolledNoFurtherThanNeeded_AndShowsTheRowWhole()
    {
        for (int row = 0; row < Rows; row++)
        {
            foreach (float from in new[] { 0f, 300f, 5000f })
            {
                float start = MenuLayout.ClampScroll(from, Rows, Group);
                float scroll = MenuLayout.ScrollToShow(row, start, Rows, Group);

                MenuLayout.NearestShown(row, scroll, Rows, Group).Should().Be(row);
                if (MenuLayout.NearestShown(row, start, Rows, Group) == row && row != Group)
                    scroll.Should().Be(start, "a row in sight moves nothing");
            }
        }

        // With the first of a group its line comes into sight as well.
        MenuLayout.ScrollToShow(Group, 5000f, Rows, Group)
            .Should().Be(MenuLayout.RowTop(Group, Rows, Group) - MenuLayout.GroupHeight);
        MenuLayout.ClampScroll(100f, rows: 3, group: 3).Should().Be(0f, "a list that fits is not scrolled");
    }

    [Fact]
    public void TheShippedGame_FitsWithoutScrolling()
        => MenuLayout.ContentHeight(rows: 9, group: 2).Should().BeLessThanOrEqualTo(MenuLayout.List.Height);
}
