using System;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>What the keys and the mouse do in the mod menu, in each of its states.</summary>
[Collection("GameLoopSerial")]
public sealed class ModMenuInputTests
{
    private static readonly UiRect Beside = new(4f, 300f, 20f, 20f);

    [Fact]
    public void F10_OpensAndCloses_AndNoOtherKeyOpens()
    {
        using var screen = new ScreenHarness(Scenes.Game());
        foreach (Key key in Enum.GetValues<Key>().Where(key => key != Key.F10))
            screen.Press(key);
        screen.Press(Key.F10, repeat: true);
        screen.Screen.IsOpen.Should().BeFalse();
        screen.Screen.View.Should().BeNull();

        screen.Press(Key.F10);
        screen.Screen.IsOpen.Should().BeTrue();
        screen.Mods.Controller.State.Should().Be(ModMenuState.Editing);
        screen.Press(Key.F10, repeat: true);
        screen.Screen.IsOpen.Should().BeTrue("a held key opens it and does not close it again");

        screen.Press(Key.F10);
        screen.Screen.IsOpen.Should().BeFalse();
        screen.Mods.Controller.State.Should().Be(ModMenuState.Closed);
        screen.Screen.View.Should().BeNull();
    }

    [Fact]
    public void Esc_DropsTheChoice()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Weather).Press(Key.Space).Press(Key.Escape);

        screen.Screen.IsOpen.Should().BeFalse();
        Scenes.Open(screen).Picture.Plan.Should().BeEmpty();
        screen.Selected.Key.Should().Be(Scenes.Weather, "the player finds the row he left");
    }

    [Fact]
    public void TheArrowsMoveTheSelection_AlsoWhenHeld_AndStopAtTheEnds()
    {
        using ScreenHarness screen = Scenes.Many(Language.English);
        int last = screen.Picture.List.Items.Count - 1;

        screen.Press(Key.Up).Picture.Selected.Should().Be(0);
        screen.Press(Key.Down).Press(Key.Down, repeat: true).Picture.Selected.Should().Be(2);
        screen.Press(Key.PageDown).Picture.Selected.Should().Be(2 + MenuLayout.RowsOfAPage);
        screen.Press(Key.PageUp).Picture.Selected.Should().Be(2);
        screen.Press(Key.End).Picture.Selected.Should().Be(last);
        screen.Press(Key.Down).Press(Key.PageDown).Picture.Selected.Should().Be(last);
        screen.Press(Key.Home).Picture.Selected.Should().Be(0);
        screen.Picture.Scroll.Should().Be(0f);
    }

    [Fact]
    public void TheSelectedRow_StaysInSight_WithTheKeysAndTheWheel()
    {
        using ScreenHarness screen = Scenes.Many(Language.English);
        for (int i = 0; i < screen.Picture.List.Items.Count; i++)
            IsInSight(screen.Press(Key.Down));
        for (int i = 0; i < screen.Picture.List.Items.Count; i++)
            IsInSight(screen.Press(Key.Up));

        for (int i = 0; i < 30; i++)
            IsInSight(screen.Wheel(-1, MenuLayout.List));
        screen.Picture.Scroll.Should().BeGreaterThan(1000f);
        screen.Wheel(3, MenuLayout.List).Picture.Scroll.Should().BeGreaterThan(0f);
        IsInSight(screen);
        float scroll = screen.Picture.Scroll;
        screen.Wheel(3, MenuLayout.Details).Picture.Scroll.Should().Be(scroll, "the wheel turns the list only over the list");

        static void IsInSight(ScreenHarness screen)
        {
            UiRect row = screen.RowOf(screen.Selected.Key);
            row.Top.Should().BeGreaterThanOrEqualTo(MenuLayout.List.Top);
            row.Bottom.Should().BeLessThanOrEqualTo(MenuLayout.List.Bottom);
        }
    }

    /// <summary>The pointer does not move, and another row comes below it.</summary>
    [Fact]
    public void WhatIsPointedAt_FollowsTheWheel()
    {
        using ScreenHarness screen = Scenes.Many(Language.English);
        screen.Move(200f, MenuLayout.List.Top + 10f).Picture.Hovered.Should().Be(new MenuTarget(MenuPart.Row, 0));

        screen.Screen.Take(new MouseWheelEvent(-1, 200, (int)MenuLayout.List.Top + 10));

        screen.Picture.Hovered.Should().Be(new MenuTarget(MenuPart.Row, 2));
    }

    [Fact]
    public void Space_Switches_OnceForAPress_AndBackAgain()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Broken).Press(Key.Space).Press(Key.Space, repeat: true).Press(Key.Space, repeat: true);
        screen.Selected.Mod!.Change.Should().Be(ModChange.TakeOut);

        screen.Press(Key.Space).Selected.Mod!.Change.Should().Be(ModChange.None);
    }

    [Fact]
    public void Enter_AppliesWhenThereIsSomethingToApply_AndNeverWhileHeld()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.Press(Key.Enter).Mods.Controller.State.Should().Be(ModMenuState.Editing, "nothing would change");

        screen.GoTo(Scenes.Broken).Press(Key.Space).Press(Key.Enter, repeat: true);
        screen.Mods.Controller.State.Should().Be(ModMenuState.Editing);

        screen.Press(Key.Enter).FinishCommit();
        screen.Mods.Engine.ActiveIds().Should().NotContain(Scenes.Broken);
        screen.Screen.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void Tab_GoesRoundTheButtonsThatWork_AndTheyArePressedWithEnterAndSpace()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.Secondary);
        screen.Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.List, "Apply can do nothing");

        screen.GoTo(Scenes.Broken).Press(Key.Space);
        screen.Press(Key.Tab, KeyModifiers.Shift).Picture.Focus.Should().Be(MenuFocus.Primary);
        screen.Press(Key.Left).Picture.Focus.Should().Be(MenuFocus.Secondary);
        screen.Press(Key.Right).Picture.Focus.Should().Be(MenuFocus.Primary);
        screen.Press(Key.Down).Picture.Focus.Should().Be(MenuFocus.List, "the arrows belong to the list");

        screen.Press(Key.Tab).Press(Key.Space).Screen.IsOpen.Should().BeFalse("the left button leaves");
        Scenes.Open(screen).GoTo(Scenes.Broken).Press(Key.Space).Press(Key.Tab).Press(Key.Tab).Press(Key.Space);
        screen.Mods.Controller.State.Should().Be(ModMenuState.Committing);
        screen.FinishCommit();
    }

    /// <summary>The focus is seen: a ring around the button, and the bar of the row loses its light.</summary>
    [Fact]
    public void TheFocus_CanBeSeen()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        Rings(screen).Should().Be(0);
        screen.Draw().All.Should().Contain(drawn => drawn.Area.Width == 4f && drawn.Colour == MenuStyle.Accent);

        screen.Press(Key.Tab);

        Rings(screen).Should().Be(1);
        screen.Draw().All.Should().NotContain(drawn => drawn.Area.Width == 4f && drawn.Colour == MenuStyle.Accent);

        static int Rings(ScreenHarness screen) => screen.Draw().All.Count(drawn => drawn.Kind == "border" && drawn.Colour == MenuStyle.High);
    }

    [Fact]
    public void AClick_SelectsARow_SwitchesASwitch_AndPressesAButton()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));

        screen.Click(screen.RowOf(Scenes.Weather)).Selected.Key.Should().Be(Scenes.Weather);
        screen.Picture.Plan.Should().BeEmpty("a click on a row is not one on its switch");
        screen.Click(screen.SwitchOf(Scenes.Broken)).Selected.Key.Should().Be(Scenes.Broken);
        screen.Selected.Mod!.Change.Should().Be(ModChange.TakeOut);
        screen.Click(MenuLayout.Primary).FinishCommit();
        screen.Screen.IsOpen.Should().BeFalse();

        Scenes.Open(screen).Click(MenuLayout.Secondary).Screen.IsOpen.Should().BeFalse();
    }

    [Fact]
    public void AClick_HasToEndWhereItBegan()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        UiRect target = screen.SwitchOf(Scenes.Broken);
        float x = target.Left + 5f, y = target.Top + 5f;

        // After each, because a second switch would undo the first.
        screen.Button(true, x, y).Button(false, x - 100f, y).Picture.Plan.Should().BeEmpty();
        screen.Button(true, x - 100f, y).Button(false, x, y).Picture.Plan.Should().BeEmpty();
        screen.Button(true, 4f, 4f).Button(false, x, y).Picture.Plan.Should().BeEmpty();
        screen.Button(true, x, y, MouseButton.Right).Button(false, x, y, MouseButton.Right).Picture.Plan.Should().BeEmpty();

        screen.Button(true, x, y).Move(10f, 10f).Move(x, y).Button(false, x, y);
        screen.Picture.Plan.Should().ContainSingle("the pointer came back before the end");
    }

    [Fact]
    public void AClickBesideThePanel_OrOnADimButton_DoesNothing()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));

        screen.Click(Beside).Click(MenuLayout.Primary).Click(MenuLayout.Details);

        screen.Screen.IsOpen.Should().BeTrue();
        screen.Mods.Controller.State.Should().Be(ModMenuState.Editing);
    }

    [Fact]
    public void WhatIsPointedAt_IsSeen_AndForgottenWhenThePointerLeaves()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        string before = screen.Draw().ToString();

        foreach (UiRect target in new[] { screen.RowOf(Scenes.Weather), screen.SwitchOf(Scenes.Weather), MenuLayout.Secondary })
        {
            screen.Move(target.Left + 3f, target.Top + 3f).Draw().ToString().Should().NotBe(before);
            screen.Screen.Take(new PointerLeftEvent());
            screen.Draw().ToString().Should().Be(before);
        }
    }

    [Fact]
    public void ThePointer_IsWhereItIsInAWindowOfAnotherSize()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.Window = (1024, 768);
        screen.Screen.Take(new WindowResizeEvent(1024, 768));

        screen.Click(screen.SwitchOf(Scenes.Broken)).Picture.Plan.Should().ContainSingle();

        // The window grows below a pointer that rests.
        UiRect button = MenuLayout.Secondary;
        screen.Move(button.Left + 5f, button.Top + 5f).Picture.Hovered.Part.Should().Be(MenuPart.Secondary);
        screen.Window = (1920, 1080);
        screen.Screen.Take(new WindowResizeEvent(1920, 1080));
        screen.Picture.Hovered.Part.Should().NotBe(MenuPart.Secondary);
    }

    [Fact]
    public void TheLossOfTheFocus_EndsAClick_AndNothingElse()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Broken).Press(Key.Space);
        UiRect button = MenuLayout.Primary;

        screen.Move(button.Left + 5f, button.Top + 5f).Button(true, button.Left + 5f, button.Top + 5f);
        screen.Screen.Take(new WindowFocusEvent(false));
        screen.Screen.Take(new WindowFocusEvent(true));
        screen.Button(false, button.Left + 5f, button.Top + 5f);

        screen.Mods.Controller.State.Should().Be(ModMenuState.Editing);
        screen.Picture.Plan.Should().ContainSingle();
    }

    /// <summary>Everything a hand can do, while a commit runs: it goes on to its end, and the menu stays to show it.</summary>
    [Fact]
    public void DuringACommit_NothingClosesTheMenu_AndNothingSwitches()
    {
        using ScreenHarness screen = Scenes.All["commit"](Language.English);

        // After each, because a second F10 would open what the first has closed.
        foreach (Key key in new[] { Key.Escape, Key.F10, Key.Enter, Key.Space, Key.Tab, Key.Enter })
            screen.Press(key).Screen.IsOpen.Should().BeTrue($"{key} waits");
        screen.Click(MenuLayout.Secondary).Click(MenuLayout.Primary).Click(screen.SwitchOf(Scenes.Broken)).Click(Beside);
        screen.Screen.Take(new WindowFocusEvent(false));
        screen.Screen.Take(new WindowResizeEvent(800, 600));

        screen.Screen.IsOpen.Should().BeTrue();
        screen.Mods.Controller.State.Should().Be(ModMenuState.Committing);
        screen.Picture.Phase.Should().Be(MenuPhase.Changing);
        screen.GoTo(Scenes.World).Selected.Key.Should().Be(Scenes.World, "to look at the rows is no harm");
        screen.FinishCommit();
        screen.Screen.IsOpen.Should().BeFalse();
        screen.Mods.Engine.ActiveIds().Should().Contain(Scenes.Weather).And.NotContain(Scenes.Broken);
    }

    /// <summary>A key or a click in every state: none may throw, whatever stands in the list.</summary>
    [Theory]
    [MemberData(nameof(ScenesTests.Names), MemberType = typeof(ScenesTests))]
    public void EveryInput_EndsWellInEveryState(string scene)
    {
        IInputEvent[] all =
        [
            .. Enum.GetValues<Key>().Select(key => new KeyPressedEvent(key)), new KeyReleasedEvent(Key.F10),
            .. new[] { (200, 200), (730, 195), (900, 640), (1100, 640), (2, 2), (-5, 9000) }.SelectMany(at => new IInputEvent[]
            {
                new MouseMovedEvent(at.Item1, at.Item2), new MouseButtonEvent(MouseButton.Left, true, at.Item1, at.Item2),
                new MouseButtonEvent(MouseButton.Left, false, at.Item1, at.Item2), new MouseWheelEvent(-2, at.Item1, at.Item2),
                new MouseWheelEvent(2, at.Item1, at.Item2),
            }),
            new PointerLeftEvent(), new WindowFocusEvent(false), new WindowFocusEvent(true), new WindowResizeEvent(1, 1),
        ];
        foreach (IInputEvent input in all)
        {
            using ScreenHarness screen = Scenes.All[scene](Language.Russian);
            screen.Screen.Take(input);
            screen.Frame();
            if (screen.Screen.View is not null)
                screen.Draw();
        }
    }
}
