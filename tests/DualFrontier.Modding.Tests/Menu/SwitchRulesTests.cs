using System.Linq;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Weather;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// What the menu can switch and why not the rest (MOD_OS_ARCHITECTURE sections 9.2 and 9.7), as data that a
/// screen puts into words.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class SwitchRulesTests
{
    private const string Mod = "tests.rules.mod";
    private const string Base = "tests.rules.base";

    [Fact]
    public void ARootMod_StaysIn_AlsoWhereItMayBeReloaded()
    {
        using var menu = new MenuHarness(rootMods: Mod);
        menu.Start(MenuHarness.Manifest(Mod, hotReload: true));
        menu.Controller.BeginEditing();

        EditableModInfo row = menu.Row(Mod);

        row.IsRoot.Should().BeTrue();
        row.CanToggle.Should().BeFalse();
        row.Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.RootMod));
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.RejectedRootMod);
        row.Reload!.IsPossible.Should().BeTrue("a build for development reloads the mods of the game");
    }

    [Fact]
    public void AModWithoutHotReload_NeedsARestart()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod, hotReload: false));
        menu.Controller.BeginEditing();

        EditableModInfo row = menu.Row(Mod);

        row.Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
        row.Reload!.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
        menu.Controller.Reload(Mod).Should().Be(ToggleResult.RejectedHotReloadDisabled);
    }

    /// <summary>One id names one mod, and the one that is loaded came from the folder where it lay then.</summary>
    [Fact]
    public void ALibraryThatStayedLoaded_AndLiesInAnotherFolderNow_NeedsARestart()
    {
        const string Library = "tests.moved.library", Broken = "tests.moved.broken";
        using var menu = new DiskMenu();
        ModManifest library = MenuHarness.Manifest(Library, kind: ModKind.Shared);
        menu.Put(library);

        // Without a class to start it, it refuses the batch, and the library stays loaded and is not active.
        Directory.CreateDirectory(menu.PathOf(Broken));
        new WrittenAssembly(Broken).SaveTo(menu.PathOf(Broken));
        menu.Put(MenuHarness.Manifest(Broken, needs: ModDependency.Required(Library)));
        menu.Engine.Apply(menu.PathOf(Library), menu.PathOf(Broken)).Success.Should().BeFalse();
        menu.Controller.BeginEditing();
        menu.Row(Library).CanToggle.Should().BeTrue("it lies where it was loaded from");
        menu.Controller.Cancel();

        Directory.Move(menu.PathOf(Library), menu.PathOf("tests.elsewhere"));
        menu.Controller.BeginEditing();

        menu.Row(Library).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
        menu.Engine.Apply(menu.PathOf("tests.elsewhere")).Success.Should().BeFalse("the menu says what the pipeline would do");
    }

    /// <summary>
    /// The shared mod is a real one, because only its load tells what stays: nothing takes a shared mod out before
    /// the game ends (MOD_OS_ARCHITECTURE section 5.2, the shared ALC).
    /// </summary>
    [Fact]
    public void ALoadedSharedMod_IsActive_AndCannotBeSwitched()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();

        EditableModInfo contracts = controller.GetEditableState().Single(row => row.ModId == WeatherOnDisk.Contracts);

        contracts.IsCurrentlyActive.Should().BeTrue();
        contracts.IsPendingActive.Should().BeTrue();
        contracts.CanToggle.Should().BeFalse();
        contracts.Reload.Should().BeNull();
        contracts.Switch.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.SharedBase),
            new SwitchObstacle(SwitchObstacleKind.NeededByMod, WeatherOnDisk.Weather));
        controller.CanToggle(WeatherOnDisk.Contracts).Should().BeFalse();
        controller.Toggle(WeatherOnDisk.Contracts).Should().Be(ToggleResult.RejectedSharedBase);

        controller.Toggle(WeatherOnDisk.Weather).Should().Be(ToggleResult.Toggled);
        controller.Commit().Success.Should().BeTrue();
        controller.BeginEditing();
        controller.GetEditableState().Single(row => row.ModId == WeatherOnDisk.Contracts).Switch.Obstacles
            .Should().Equal(new SwitchObstacle(SwitchObstacleKind.SharedBase));
    }

    [Fact]
    public void AModWhoseDependencyIsOff_SaysSo_AndBothGoOnTogether()
    {
        using var weather = new WeatherHarness();
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();

        EditableModInfo row = controller.GetEditableState().Single(mod => mod.ModId == WeatherOnDisk.Weather);
        row.CanToggle.Should().BeTrue();
        row.Switch.Others.Should().Equal(WeatherOnDisk.Contracts);
        controller.Toggle(WeatherOnDisk.Weather).Should().Be(ToggleResult.NeedsOthers);
        controller.GetEditableState().Should().OnlyContain(mod => !mod.IsPendingActive, "nothing was chosen");

        controller.Toggle(WeatherOnDisk.Weather, withOthers: true).Should().Be(ToggleResult.Toggled);
        controller.GetEditableState().Should().OnlyContain(mod => mod.IsPendingActive && mod.Change == ModChange.PutIn);
        CommitResult result = controller.Commit();

        result.Success.Should().BeTrue();
        result.NewlyActiveModIds.Should().Equal(WeatherOnDisk.Weather);
    }

    [Fact]
    public void AModWhoseDependencyIsNowhere_CannotBePutIn()
    {
        using var menu = new MenuHarness();
        menu.PutManifest(MenuHarness.Manifest(Mod, needs: ModDependency.Required(Base)));
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Base));
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.RejectedNeedsMod);
        menu.Controller.Toggle(Mod, withOthers: true).Should().Be(ToggleResult.RejectedNeedsMod);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AModWhoseDependencyIsOfAnotherVersion_CannotBePutIn(bool dependencyRuns)
    {
        using var menu = new MenuHarness();
        ModManifest old = MenuHarness.Manifest(Base, version: "1.4.0");
        if (dependencyRuns)
            menu.Start(old);
        else
            menu.PutManifest(old);
        menu.PutManifest(MenuHarness.Manifest(Mod, needs: ModDependency.Required(Base, VersionConstraint.Parse("^2.0.0"))));
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.NeedsOtherVersion, Base, VersionConstraint.Parse("^2.0.0").ToString()));
    }

    /// <summary>A chosen mod without a folder has no row, and yet the player can take it out.</summary>
    [Fact]
    public void AChosenModThatIsGone_IsNamed_AndCanBeTakenOut()
    {
        const string Runs = "tests.rules.runs";
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(Runs));
        menu.Put(MenuHarness.Manifest(Mod));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.Toggled);
        menu.Controller.ChosenButNotOnDisk.Should().BeEmpty();
        menu.Rounds(2);

        menu.Delete(Mod);
        menu.Put(MenuHarness.Manifest(Runs, version: "1.1.0"));
        menu.Rounds(2);

        menu.Controller.GetEditableState().Should().NotContain(row => row.ModId == Mod);
        menu.Controller.ChosenButNotOnDisk.Should().Equal(Mod);
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.Toggled);
        menu.Controller.ChosenButNotOnDisk.Should().BeEmpty();
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.UnknownMod);
    }

    [Fact]
    public void AnAbsentOptionalDependency_IsNoObstacle()
    {
        using var menu = new MenuHarness();
        menu.PutManifest(MenuHarness.Manifest(Mod, needs: ModDependency.Optional(Base)));
        menu.Controller.BeginEditing();

        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.Toggled);
    }

    /// <summary>
    /// The one that needs the other leaves first: it can hold what the other gave it, and the memory of the other
    /// would not come back while it does.
    /// </summary>
    [Fact]
    public void AModThatAnotherOneNeeds_LeavesTogetherWithIt_AndAfterIt()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Base), MenuHarness.Manifest(Mod, needs: ModDependency.Required(Base)));
        menu.Controller.BeginEditing();

        menu.Row(Base).Switch.Others.Should().Equal(Mod);
        menu.Controller.Toggle(Base).Should().Be(ToggleResult.NeedsOthers);
        menu.Controller.Toggle(Base, withOthers: true).Should().Be(ToggleResult.Toggled);
        CommitResult result = menu.Controller.Commit();

        result.NewlyInactiveModIds.Should().Equal(Mod, Base);
        menu.Engine.ActiveIds().Should().BeEmpty();
    }

    /// <summary>
    /// A mod can hold what another one gave it, whether it needs that one or not. So it is loaded anew with it, and
    /// so is what holds something of that mod in turn.
    /// </summary>
    [Fact]
    public void AReload_TakesAlongAModThatNamesItAsOptional()
    {
        const string Far = "tests.rules.far";
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Base),
            MenuHarness.Manifest(Mod, needs: ModDependency.Optional(Base)),
            MenuHarness.Manifest(Far, needs: ModDependency.Optional(Mod)));
        menu.Controller.BeginEditing();

        menu.Row(Base).Reload!.Others.Should().Equal(Far, Mod);
        menu.Controller.Reload(Base).Should().Be(ToggleResult.NeedsOthers);
        menu.Controller.Reload(Base, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.Reload);

        menu.Row(Mod).Reload!.Others.Should().Equal([Base], "it cannot go on beside the new version of that one");
        menu.Controller.Reload(Mod, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(Base).Change.Should().Be(ModChange.None);
        menu.Row(Mod).Change.Should().Be(ModChange.None);
    }

    [Fact]
    public void AReload_WaitsForAModThatNamesItAsOptional_AndMayNotBeReloaded()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Base), MenuHarness.Manifest(Mod, hotReload: false, needs: ModDependency.Optional(Base)));
        menu.Controller.BeginEditing();

        menu.Row(Base).Reload!.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeededByMod, Mod));
        menu.Controller.Reload(Base, withOthers: true).Should().Be(ToggleResult.RejectedNeededByMod);
    }

    [Fact]
    public void AReload_PassesOverAModThatIsOnlyChosen()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Base));
        menu.Put(MenuHarness.Manifest(Mod, needs: ModDependency.Optional(Base)));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.Toggled);

        menu.Row(Base).Reload!.Others.Should().BeEmpty("a mod that does not run holds nothing");
        menu.Controller.Reload(Base).Should().Be(ToggleResult.Toggled);

        menu.Row(Mod).Change.Should().Be(ModChange.PutIn);
    }

    [Fact]
    public void ASecondReload_TakesAwayTheMarksThatCameAlong()
    {
        const string Far = "tests.rules.far";
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Base),
            MenuHarness.Manifest(Mod, needs: ModDependency.Optional(Base)),
            MenuHarness.Manifest(Far, needs: ModDependency.Required(Mod)));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Base, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Row(Base).Reload!.Others.Should().BeEmpty("nothing stands on a mod that came along only because of it");
        menu.Controller.Reload(Base).Should().Be(ToggleResult.Toggled);

        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
    }

    [Fact]
    public void ASecondReload_KeepsAMarkThePlayerMade()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Base), MenuHarness.Manifest(Mod, needs: ModDependency.Optional(Base)));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Mod).Should().Be(ToggleResult.Toggled);
        menu.Controller.Reload(Base).Should().Be(ToggleResult.Toggled, "the one that holds it is marked already");

        menu.Controller.Reload(Base).Should().Be(ToggleResult.Toggled);

        menu.Row(Base).Change.Should().Be(ModChange.None);
        menu.Row(Mod).Change.Should().Be(ModChange.Reload);
    }

    /// <summary>A mark that the player has taken back is no mark of his any more.</summary>
    [Fact]
    public void ASecondReload_TakesAwayAMarkThePlayerHadMadeAndTakenBack()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Base), MenuHarness.Manifest(Mod, needs: ModDependency.Optional(Base)));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Mod).Should().Be(ToggleResult.Toggled);
        menu.Controller.Reload(Mod).Should().Be(ToggleResult.Toggled);
        menu.Controller.Reload(Base, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Controller.Reload(Base).Should().Be(ToggleResult.Toggled);

        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
    }

    [Fact]
    public void ASecondReload_KeepsAMarkThatAnotherMarkedModTakesAlong()
    {
        const string Other = "tests.rules.other";
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Base),
            MenuHarness.Manifest(Other),
            MenuHarness.Manifest(Mod, needs: [ModDependency.Optional(Base), ModDependency.Optional(Other)]));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Base, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Reload(Other).Should().Be(ToggleResult.Toggled);

        menu.Controller.Reload(Base).Should().Be(ToggleResult.Toggled);

        menu.Row(Base).Change.Should().Be(ModChange.None);
        menu.Row(Other).Change.Should().Be(ModChange.Reload);
        menu.Row(Mod).Change.Should().Be(ModChange.Reload, "it holds what the other one gave it");

        menu.Controller.Reload(Other).Should().Be(ToggleResult.Toggled);
        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
    }

    [Fact]
    public void ASwitchOff_DoesNotTakeThatModAlong()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Base), MenuHarness.Manifest(Mod, needs: ModDependency.Optional(Base)));
        menu.Controller.BeginEditing();

        menu.Row(Base).Switch.Others.Should().BeEmpty();
        menu.Controller.Toggle(Base).Should().Be(ToggleResult.Toggled);

        menu.Row(Mod).Change.Should().Be(ModChange.None);
    }

    [Fact]
    public void AModThatAnotherOneNeeds_StaysWhenThatOneCannotLeave()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Base), MenuHarness.Manifest(Mod, hotReload: false, needs: ModDependency.Required(Base)));
        menu.Controller.BeginEditing();

        menu.Row(Base).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeededByMod, Mod));
        menu.Controller.Toggle(Base, withOthers: true).Should().Be(ToggleResult.RejectedNeededByMod);
        menu.Controller.Reload(Base, withOthers: true).Should().Be(ToggleResult.RejectedNeededByMod);
    }
}
