using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// A running mod can hold what a mod that it names gave it before that one left. So it is loaded anew when that one is
/// put in, as it is for a reload (MOD_OS_ARCHITECTURE section 9.2, hot reload through the menu).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class HoldersOfAModPutInTests
{
    private const string Library = "tests.holders.library";
    private const string One = "tests.holders.one";
    private const string Far = "tests.holders.far";
    private const string Other = "tests.holders.other";

    /// <summary>The mod at fault can leave with the commit that brings it back, or with one before it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModThatComesBackAfterAFault_IsLoadedTogetherWithThoseThatNeedIt(bool hasLeftBefore)
    {
        ModManifest library = MenuHarness.Manifest(Library), one = MenuHarness.Manifest(One, needs: ModDependency.Required(Library));
        using var menu = new MenuHarness();
        menu.Start(library, one);
        IMod before = menu.Engine.Pipeline.GetActiveModForTests(One)!.Instance;
        menu.Fault(Library);
        menu.Controller.BeginEditing();
        if (hasLeftBefore)
        {
            menu.Controller.Commit().UnloadedAtFault.Should().Equal(Library);
            menu.PutCode(library);
            menu.Controller.BeginEditing();
        }
        else
        {
            menu.PutVersion(library);
        }
        menu.PutVersion(one);

        menu.Row(Library).Switch.Others.Should().Equal(One);
        menu.Controller.Toggle(Library).Should().Be(ToggleResult.NeedsOthers);
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Change.Should().Be(ModChange.Reload);
        CommitResult result = menu.Controller.Commit();

        result.Success.Should().BeTrue();
        result.Warnings.Should().BeEmpty();
        result.ReloadedModIds.Should().BeEquivalentTo(hasLeftBefore ? [One] : new[] { Library, One });
        menu.Engine.Pipeline.GetActiveModForTests(One)!.Instance.Should().NotBeSameAs(before);
    }

    [Fact]
    public void AModThatIsPutIn_TakesAlongThoseThatNameItAsOptional_AlsoOverOthers()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)),
            MenuHarness.Manifest(Far, needs: ModDependency.Optional(One)),
            MenuHarness.Manifest(Other));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();

        menu.Row(Library).Switch.Others.Should().Equal(Far, One);
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Change.Should().Be(ModChange.Reload);
        menu.Row(Far).Change.Should().Be(ModChange.Reload);
        menu.Row(Other).Change.Should().Be(ModChange.None);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModThatNamesIt_AndMayNotBeReloaded_IsAnObstacle(bool isAtFault)
    {
        using var menu = new MenuHarness();
        ModManifest one = MenuHarness.Manifest(One, hotReload: false, needs: ModDependency.Optional(Library));
        if (isAtFault)
        {
            menu.Start(MenuHarness.Manifest(Library), one);
            menu.Fault(Library);
        }
        else
        {
            menu.Start(one);
            menu.Put(MenuHarness.Manifest(Library));
        }
        menu.Put(MenuHarness.Manifest(Other, needs: ModDependency.Required(Library)));
        menu.Controller.BeginEditing();

        menu.Row(Library).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeededByMod, One));
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.RejectedNeededByMod);
        menu.Row(Other).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Library));
    }

    /// <summary>What a mod brings along is put in too, and somebody can hold something of it.</summary>
    [Fact]
    public void AModThatOnlyComesAlong_TakesThoseThatNameItToo()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Put(MenuHarness.Manifest(Other, needs: ModDependency.Required(Library)));
        menu.Controller.BeginEditing();

        menu.Row(Other).Switch.Others.Should().BeEquivalentTo(Library, One);
        menu.Controller.Toggle(Other, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Change.Should().Be(ModChange.Reload);

        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);
        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
    }

    [Fact]
    public void AMarkThePlayerMade_StaysWhenTheModPutInIsDroppedAgain()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Library).Should().Be(ToggleResult.Toggled, "the one that names it is marked already");

        menu.Controller.Toggle(Library).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Change.Should().Be(ModChange.Reload);
    }

    [Fact]
    public void TheMarkOfSuchAMod_TakenAway_TakesTheOtherOneBackToo()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Reload!.Others.Should().Equal([Library], "it cannot go on beside it as it runs");
        menu.Controller.Reload(One, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
    }

    /// <summary>The new version of the one that came along is what the other mod was put in for.</summary>
    [Fact]
    public void AModThatCountsOnTheNewVersion_LeavesTogetherWithTheModPutIn()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)));
        menu.PutManifest(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Put(MenuHarness.Manifest(Other, needs: ModDependency.Required(One, VersionConstraint.Parse("^2.0.0"))));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);

        menu.Row(Library).Switch.Others.Should().Equal(Other);
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
    }

    /// <summary>The mod runs, so putting it back is no load. But the one that it names comes in anew meanwhile.</summary>
    [Fact]
    public void AModThatIsPutBack_BesideOneThatIsLoadedAnew_IsLoadedAnewToo()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Library).Should().Be(ToggleResult.Toggled, "nobody that stays names it");

        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Change.Should().Be(ModChange.Reload);
    }

    /// <summary>
    /// The mod came back only because the version of the other one that runs needs it. The new version does not, and
    /// both are loaded anew.
    /// </summary>
    [Fact]
    public void AReloadOfAModThatCameBackForAnotherOne_DoesNotLetItGo()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Library), MenuHarness.Manifest(One, needs: ModDependency.Required(Library)));
        menu.PutManifest(MenuHarness.Manifest(One, version: "2.0.0"));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(One, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Controller.Reload(Library, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Row(Library).Change.Should().Be(ModChange.Reload);
        menu.Row(One).Change.Should().Be(ModChange.Reload);
    }

    /// <summary>
    /// The new version does without a mod that the one that runs needs. The player has taken that mod out, and then the
    /// new version does not come.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheVersionThatRuns_IsNotLeftWithoutAModThatItNeeds(bool bySwitchingOff)
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Other),
            MenuHarness.Manifest(One, needs: [ModDependency.Optional(Library), ModDependency.Required(Other)]));
        menu.PutManifest(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        if (bySwitchingOff)
            menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        else
            menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled, "the new version does not need it");

        if (bySwitchingOff)
        {
            menu.Row(Library).Switch.Others.Should().Equal(One);
            menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
            menu.Row(One).Change.Should().Be(ModChange.TakeOut);
        }
        else
        {
            menu.Row(One).Reload!.Others.Should().Equal(Other);
            menu.Controller.Reload(One, withOthers: true).Should().Be(ToggleResult.Toggled);
            menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
        }
    }

    /// <summary>The mark that is taken away takes others with it, and somebody counts on one of those.</summary>
    [Fact]
    public void AMark_StaysWhenAChosenModCountsOnOneThatWouldGoWithIt()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Library),
            MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)),
            MenuHarness.Manifest(Far, needs: ModDependency.Optional(Library)));
        menu.PutManifest(MenuHarness.Manifest(Far, version: "2.0.0", needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Other, needs: ModDependency.Required(Far, VersionConstraint.Parse("^2.0.0"))));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Reload!.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeededByMod, Other));
    }
}
