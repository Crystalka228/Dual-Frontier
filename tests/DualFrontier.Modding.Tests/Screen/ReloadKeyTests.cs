using System;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>The key R and the button below the details: the mark of a restart, and why there is none.</summary>
[Collection("GameLoopSerial")]
public sealed class ReloadKeyTests
{
    private static readonly MenuTexts English = MenuTexts.In(Language.English);

    [Fact]
    public void R_MarksTheSelectedMod_AndASecondR_TakesTheMarkAway()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Broken).Press(Key.R);

        screen.Selected.Mod!.Change.Should().Be(ModChange.Reload);
        screen.Selected.Tag.Should().Be(English[MenuText.WillReload]);
        screen.Read().Should().Contain("Will restart: Example Mod")
            .And.Contain("The world stays, the mod takes the new version from the disk.").And.Contain("Do not restart");
        screen.Picture.PrimaryWorks.Should().BeTrue();

        screen.Press(Key.R, repeat: true).Selected.Mod!.Change.Should().Be(ModChange.Reload, "a held key acts once");
        screen.Press(Key.R);

        screen.Selected.Mod!.Change.Should().Be(ModChange.None);
        screen.Selected.Tag.Should().BeNull();
        screen.Picture.Plan.Should().BeEmpty();
        screen.Picture.Restart.Should().Be(English[MenuText.ReloadButton]);
    }

    [Fact]
    public void WhatIsMarked_IsRestartedByApply()
    {
        MenuHarness mods = Scenes.Game();
        mods.PutVersion(Scenes.Manifest(Scenes.Broken, "Example Mod", version: "0.2.0"));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        screen.GoTo(Scenes.Broken).Press(Key.R).Press(Key.Enter).FinishCommit();

        screen.Screen.IsOpen.Should().BeFalse(screen.Log);
        screen.Screen.Notices.Done.Select(clause => clause.Text).Should().Equal("Restarted: Example Mod");
        mods.Engine.Pipeline.GetActiveMods().Single(mod => mod.ModId == Scenes.Broken).Manifest.Version.Should().Be("0.2.0");
    }

    [Fact]
    public void R_OnAModThatMayNotRestart_SaysWhy()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));

        screen.GoTo(Scenes.World).Press(Key.R);
        screen.Picture.FooterSecond.Should().Be(
            "It cannot be restarted while the scene runs. It is loaded anew when the scene starts again.");
        screen.Picture.Plan.Should().BeEmpty();

        // A mod that does not run has nothing to restart, and the footer stays as it was.
        screen.GoTo(Scenes.Weather);
        string? before = screen.Picture.FooterSecond;
        screen.Press(Key.R).Picture.FooterSecond.Should().Be(before);
        screen.Picture.Restart.Should().BeNull();
        screen.Picture.Plan.Should().BeEmpty();

        using ScreenHarness broken = Scenes.All["at-fault"](Language.English);
        broken.Press(Key.R).Picture.FooterSecond.Should().Be(English[MenuText.StartAnew]);
        broken.Picture.Restart.Should().BeNull("switching it on restarts it");

        using ScreenHarness folder = Scenes.All["broken-folders"](Language.English);
        folder.Press(Key.R).Picture.FooterSecond.Should().Be(English[MenuText.SeeTheReason]);
    }

    /// <summary>A library has no restart to offer, whatever its manifest says; the harness has no shared mod of its own.</summary>
    [Fact]
    public void ALibrary_IsSaidToBeLoadedWithTheNextScene()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        EditableModInfo running = screen.Mods.Row(Scenes.World);
        EditableModInfo library = running with { Manifest = Scenes.Library(Scenes.World, "Library"), Reload = null };
        MenuList list = MenuList.Of([library], [], refusal: null, English);

        new ModWords(list, English).NoRestartOf(list.Items[0]).Should().Be(English[MenuText.ReloadNotWhileRunning]);
    }

    [Fact]
    public void AModThatOneWhichMayNotRestartHolds_SaysSo()
    {
        MenuHarness mods = Scenes.Game();
        mods.Start(
            Scenes.Manifest("tests.beds", "Beds"),
            Scenes.Manifest("tests.user", "Sleepers", hotReload: false, needs: ModDependency.Required("tests.beds")));
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(mods));

        screen.GoTo("tests.beds").Press(Key.R);

        screen.Picture.RestartWorks.Should().BeFalse();
        screen.Picture.FooterSecond.Should().Be(English.With(MenuText.NeededByLocked, "Sleepers"));
        screen.Picture.Plan.Should().BeEmpty();
    }

    [Fact]
    public void TheQuestionOfARestart_NamesWhoRestartsToo()
    {
        using ScreenHarness screen = Scenes.All["question-about-restart"](Language.English);

        screen.Picture.Phase.Should().Be(MenuPhase.Asking);
        screen.Read().Should().Contain("A Mod for More Beds uses Beds and Chairs, so it restarts too.").And.Contain("Keep")
            .And.Contain("Restart").And.NotContain("Turn off together").And.NotContain("Turn them off together?");
        screen.Draw().Texts.Should().Contain(["keep", "restart"]).And.NotContain("turn off together");

        screen.Press(Key.Escape).Picture.Plan.Should().BeEmpty("Keep leaves everything as it was");
        screen.Frame(1f).Press(Key.R).Press(Key.Enter);
        screen.Picture.Plan.Should().ContainSingle().Which.Text.Should().Be("Will restart: A Mod for More Beds and Beds and Chairs");

        // What goes with a mark that is taken away needs no question.
        screen.Frame(1f).Press(Key.R).Picture.Phase.Should().Be(MenuPhase.Choosing);
        screen.Picture.Plan.Should().BeEmpty();
    }

    [Fact]
    public void TheButton_DoesWhatTheKeyDoes()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Broken).Click(MenuLayout.Restart);
        screen.Selected.Mod!.Change.Should().Be(ModChange.Reload);
        screen.Picture.Restart.Should().Be("Do not restart");
        screen.Click(MenuLayout.Restart).Selected.Mod!.Change.Should().Be(ModChange.None);

        screen.Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.Restart);
        screen.Press(Key.Enter).Selected.Mod!.Change.Should().Be(ModChange.Reload);
        screen.Picture.Focus.Should().Be(MenuFocus.Restart, "the button stays, and so do the keys");
        screen.Press(Key.Space).Selected.Mod!.Change.Should().Be(ModChange.None);

        screen.GoTo(Scenes.World);
        screen.Picture.Restart.Should().Be("Restart");
        screen.Picture.RestartWorks.Should().BeFalse();
        screen.Click(MenuLayout.Restart).Picture.FooterSecond.Should().Be(English[MenuText.ReloadNotWhileRunning]);
        screen.Picture.Plan.Should().BeEmpty();
    }

    [Fact]
    public void TabStopsAtTheButton_OnlyWhenItIsShown()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        screen.GoTo(Scenes.Weather).Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.Secondary);
        screen.Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.List);

        screen.GoTo(Scenes.Broken).Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.Restart);
        screen.Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.Secondary);
        screen.Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.List, "Apply can do nothing");
        screen.Press(Key.Tab, KeyModifiers.Shift).Picture.Focus.Should().Be(MenuFocus.Secondary);
        screen.Press(Key.Tab, KeyModifiers.Shift).Picture.Focus.Should().Be(MenuFocus.Restart);
        screen.Press(Key.Tab, KeyModifiers.Shift).Picture.Focus.Should().Be(MenuFocus.List);

        // A button in the off colour is a stop too: a press of it says why.
        screen.GoTo(Scenes.World).Press(Key.Tab).Picture.Focus.Should().Be(MenuFocus.Restart);
        screen.Press(Key.Down).Picture.Focus.Should().Be(MenuFocus.List);
    }

    [Fact]
    public void AClickOnTheButton_IsTheButton()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        UiRect button = MenuLayout.Restart;
        screen.GoTo(Scenes.Broken).Move(button.Left + 5f, button.Top + 5f).Picture.Hovered.Part.Should().Be(MenuPart.Restart);

        screen.Button(true, button.Left + 5f, button.Top + 5f).Picture.Pressed.Part.Should().Be(MenuPart.Restart);
        screen.Button(false, button.Left + 5f, button.Top + 5f).Selected.Mod!.Change.Should().Be(ModChange.Reload);

        screen.GoTo(Scenes.Weather).Move(button.Left + 6f, button.Top + 5f).Picture.Hovered.Part.Should().Be(MenuPart.None);
        screen.Click(button).Picture.Plan.Should().ContainSingle("there is no button to click");
    }

    /// <summary>What the keys say at the foot of the panel.</summary>
    [Fact]
    public void TheKeyR_IsNamedAroundThePanel()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));

        screen.Draw().Texts.Should().Contain(["R", "restart"]);
    }

    /// <summary>A second look into the disk finds the new version, which the row and the details say.</summary>
    [Fact]
    public void ANewVersionOnTheDisk_IsSaidAtTheRowAndInTheDetails()
    {
        using ScreenHarness screen = Scenes.NewVersion(Language.English);

        screen.Selected.Tag.Should().Be("new version");
        screen.Selected.TagTone.Should().Be(Tone.Warning);
        screen.Read().Should().Contain("A newer version of this mod is on the disk. Press R and then Apply to take it.");

        screen.Press(Key.R);

        screen.Selected.Tag.Should().Be("will restart", "a row has one tag, and the mark of a restart wins");
        screen.Read().Should().NotContain("Press R and then Apply");
    }

    /// <summary>A library and a mod that may not restart cannot be told to press R.</summary>
    [Fact]
    public void ANewVersionThatCannotBeTakenNow_SaysWhen()
    {
        using ScreenHarness screen = Scenes.Open(new ScreenHarness(Scenes.Game()));
        EditableModInfo locked = screen.Mods.Row(Scenes.World) with { NewVersionOnDisk = true };
        EditableModInfo library = locked with { Manifest = Scenes.Library(Scenes.World, "Library"), Reload = null };

        Remarks(locked).Should().Equal(English[MenuText.ReloadNotWhileRunning]);
        Remarks(library).Should().Equal(English[MenuText.NewOnDiskShared]);

        static System.Collections.Generic.IReadOnlyList<string> Remarks(EditableModInfo mod)
        {
            MenuList list = MenuList.Of([mod], [], refusal: null, English);
            list.Items[0].Tag.Should().Be(English[MenuText.NewOnDisk]);
            return new ModWords(list, English).DetailsOf(list.Items[0], []).Boxes
                .Single(box => box.Weight == DetailsWeight.Remarks).Sentences;
        }
    }

    [Fact]
    public void ARefusedRestart_LeavesTheOldVersionRunning_AndSaysSo()
    {
        using ScreenHarness screen = Scenes.All["refused-reload"](Language.English);

        screen.Screen.IsOpen.Should().BeTrue(screen.Log);
        screen.Selected.Key.Should().Be(Scenes.Broken);
        screen.Selected.Tag.Should().Be("will restart", "the mark stays for the next try");
        screen.Mods.Engine.ActiveIds().Should().Contain(Scenes.Broken);
        screen.Draw().Texts.Should().Contain(
            ["Nothing was changed", "Example Mod runs on in the version from before.", English[MenuText.RefusedAdvice]]);
        screen.Picture.Details!.Boxes[0].Title.Should().Be("Nothing was changed", "the mod runs, so it was not turned on anew");
        screen.Read().Should().NotContain("Already turned off").And.NotContain("Turned off");
    }

    [Fact]
    public void ARefusalAfterTheStartOfTheNewVersion_SaysThatTheWorldKeepsWhatItWrote()
    {
        using ScreenHarness screen = Scenes.All["refused-reload-after-a-start"](Language.English);

        screen.Picture.FooterSecond.Should().Be(
            "The new version had already started. What it wrote into the world stays. Start the scene again for a clean world.");

        using ScreenHarness earlier = Scenes.All["refused-reload"](Language.English);
        earlier.Read().Should().NotContain("had already started");
    }
}
