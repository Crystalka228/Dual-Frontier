using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Launcher.ModMenu;
using DualFrontier.Modding.Tests.Menu;
using DualFrontier.Runtime.Input;
using DualFrontier.Runtime.Ui;
using Xunit;

namespace DualFrontier.Modding.Tests.Screen;

/// <summary>The mark over the running game when a mod breaks while the menu is closed.</summary>
[Collection("GameLoopSerial")]
public sealed class GameNoticesTests
{
    [Fact]
    public void WithoutAFault_NothingIsDrawn()
    {
        using var screen = new ScreenHarness(Scenes.Game());

        screen.Frame().Frame().Screen.View.Should().BeNull();
    }

    [Fact]
    public void AFault_ShowsTheNameAndTheKey_UntilTheMenuIsOpened()
    {
        using var screen = new ScreenHarness(Scenes.Game());
        screen.Frame();
        Scenes.WithAFault(screen.Mods, "deliberate fault");

        screen.Frame().Draw().Texts.Should().Equal("Example Mod", "has stopped", "F10", "why");
        screen.Frame(3600f).Screen.View.Should().NotBeNull("it waits for the player");
        Scenes.WithAFault(screen.Mods, "deliberate fault", times: 5);
        ulong before = screen.Screen.View!.Revision;
        screen.Frame().Screen.View!.Revision.Should().Be(before, "the count of a fault is not in it");

        screen.Press(Key.F10).Frame().Draw();
        screen.Press(Key.Escape).Frame().Screen.View.Should().BeNull();
    }

    /// <summary>The list comes when the tick in progress has ended, and whoever closes the menu before has seen nothing.</summary>
    [Fact]
    public void AFault_IsSeenWhenTheListIsDrawn_AndNotWhenTheKeyIsPressed()
    {
        var hold = new Hold { IsStill = true };
        var mods = new MenuHarness(hold);
        mods.Start(Scenes.Manifest(Scenes.Broken, "Example Mod"));
        using var screen = new ScreenHarness(Scenes.WithAFault(mods, "deliberate fault"));
        hold.IsStill = false;

        screen.Frame().Press(Key.F10).Frame().Draw().Texts.Should().NotContain("Example Mod");
        screen.Press(Key.Escape).Frame().Draw().Texts.Should().Contain("Example Mod", "the menu had no list yet");

        hold.IsStill = true;
        screen.Press(Key.F10).Press(Key.Escape).Frame().Draw().Texts.Should().Contain("Example Mod", "no frame came between");

        screen.Press(Key.F10).Frame().Draw().Texts.Should().Contain("Example Mod");
        screen.Press(Key.Escape).Frame().Screen.View.Should().BeNull();
    }

    /// <summary>The last tick can break a mod while the menu waits for it. The list shows it.</summary>
    [Fact]
    public void AFaultOfTheTickInProgress_IsSeenInTheListThatFollowsIt()
    {
        var hold = new Hold { IsStill = true };
        var mods = new MenuHarness(hold);
        mods.Start(Scenes.Manifest(Scenes.Broken, "Example Mod"));
        using var screen = new ScreenHarness(mods);
        hold.IsStill = false;
        screen.Frame().Press(Key.F10).Frame().Draw();
        Scenes.WithAFault(mods, "in the tick in progress");
        hold.IsStill = true;

        screen.Frame().Read().Should().Contain("in the tick in progress");

        screen.Press(Key.Escape).Frame().Screen.View.Should().BeNull();
    }

    [Fact]
    public void ANewFault_ShowsItAgain_AlsoOneOfTheSameModAfterItCameBack()
    {
        MenuHarness mods = Scenes.WithAFault(Scenes.Game(), "deliberate fault");
        using var screen = new ScreenHarness(mods);
        screen.Frame().Press(Key.F10).Draw();
        screen.Press(Key.Escape).Frame();

        mods.Fault(Scenes.World);
        screen.Frame().Read().Should().Contain("Vanilla World").And.NotContain("Example Mod");
        mods.Fault(Scenes.Base);
        screen.Frame().Read().Should().Contain("2 mods have stopped");
        screen.Press(Key.F10).Press(Key.Enter).FinishCommit();
        screen.Frame(60f).Screen.View.Should().BeNull("they have left");
    }

    /// <summary>It lies in the corner of the window, which in a wide one is beside the design.</summary>
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1024, 768)]
    [InlineData(2560, 1080)]
    public void TheMark_IsSmall_InTheUpperRightCorner(uint width, uint height)
    {
        using var screen = new ScreenHarness(Scenes.WithAFault(Scenes.Game(), "deliberate fault"), Language.Russian);
        screen.Window = (width, height);

        UiRect mark = screen.Frame().Draw().All[0].Area;

        UiRect window = UiViewport.Fit(width, height).Window;
        mark.Width.Should().BeLessThan(380f);
        mark.Height.Should().BeLessThan(50f);
        (window.Right - mark.Right).Should().BeApproximately(24f, 0.01f);
        (mark.Top - window.Top).Should().BeApproximately(24f, 0.01f);
    }

    [Fact]
    public void ALongName_IsCut_AndTheRestStays()
    {
        MenuHarness mods = Scenes.Game();
        const string Long = "tests.long";
        mods.Put(Scenes.Manifest(Long, new string('W', 200)));
        mods.Engine.Apply(Long).Success.Should().BeTrue();
        using var screen = new ScreenHarness(mods, Language.Russian);
        mods.Fault(Long);

        string[] shown = [.. screen.Frame().Draw().Texts];

        shown[0].Should().EndWith("…");
        shown[1..].Should().Equal("остановлен", "F10", "почему");
    }

    private sealed class Hold : ISimulationHold
    {
        public bool IsStill { get; set; }

        public void Take()
        {
        }

        public void Release()
        {
        }
    }
}
