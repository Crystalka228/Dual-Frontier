using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The disk forbids what is chosen already: a folder goes, or a new manifest needs what cannot be had. The choice of
/// the player stays, the row says what stands in the way, and nobody is left over in the choice
/// (MOD_OS_ARCHITECTURE section 9.2, hot reload through the menu).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ChoiceOverAChangingDiskTests
{
    private const string One = "tests.disk.one";
    private const string Two = "tests.disk.two";
    private const string Library = "tests.disk.library";
    private const string Other = "tests.disk.other";
    private const string Absent = "tests.disk.absent";

    /// <summary>Its author builds it anew, and the menu reads the folder meanwhile because of another mod.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AChosenModThatIsGoneForAWhile_StaysChosen(bool theFolderGoes, bool byARefusal)
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Put(MenuHarness.Manifest(Two, needs: ModDependency.Required(Library)));
        menu.Put(MenuHarness.Manifest(Other, needs: [ModDependency.Required(Library), ModDependency.Required(Two)]));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library).Should().Be(ToggleResult.Toggled);
        if (theFolderGoes)
            menu.Delete(Library);
        else
            File.WriteAllText(Path.Combine(menu.PathOf(Library), "mod.manifest.json"), "{ half");
        ReadTheFolder(menu, byARefusal);

        menu.Controller.GetEditableState().Should().NotContain(row => row.ModId == Library);
        menu.Row(Two).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Library));
        menu.Row(Other).CanToggle.Should().BeFalse();

        if (!theFolderGoes)
            menu.Delete(Library);
        menu.Put(MenuHarness.Manifest(Library));
        ReadTheFolder(menu, byARefusal: false);

        if (!byARefusal)
            menu.Row(Library).Change.Should().Be(ModChange.PutIn);
        menu.Row(Other).CanToggle.Should().BeTrue();
    }

    // Either by a new version of a mod that runs, or by a commit that its broken code refuses.
    private static void ReadTheFolder(DiskMenu menu, bool byARefusal)
    {
        int reads = menu.Reads;
        if (byARefusal)
        {
            menu.PutCode(One, ModKind.Regular, isBroken: true);
            menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
            menu.Controller.Commit().Success.Should().BeFalse();
        }
        else
        {
            menu.Put(MenuHarness.Manifest(One, version: $"{reads + 1}.0.0"));
            menu.Rounds(2);
        }
        menu.Reads.Should().BeGreaterThan(reads);
    }

    [Fact]
    public void ANewVersionThatCannotCome_IsSaidAtTheMark()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Row(One).LoadObstacles.Should().BeEmpty();

        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Required(Absent)));
        menu.Rounds(2);

        menu.Row(One).Change.Should().Be(ModChange.Reload);
        menu.Row(One).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Absent));

        menu.Delete(One);
        menu.Rounds(2);
        menu.Row(One).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NotOnDisk));

        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Row(One).LoadObstacles.Should().BeEmpty("nothing is to be loaded");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModThatIsToBePutIn_SaysTheSame(bool isAtFault)
    {
        using var menu = new DiskMenu();
        menu.Start(isAtFault ? [MenuHarness.Manifest(Two), MenuHarness.Manifest(One)] : [MenuHarness.Manifest(Two)]);
        if (isAtFault)
            menu.Fault(One);
        else
            menu.Put(MenuHarness.Manifest(One));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);
        menu.Row(One).LoadObstacles.Should().BeEmpty();

        menu.Put(new ModManifest { Id = One, Name = One, Version = "2.0.0", ApiVersion = VersionConstraint.Parse("^99.0.0") });
        menu.Put(MenuHarness.Manifest(Two, version: "2.0.0"));
        menu.Rounds(2);

        menu.Row(One).IsPendingActive.Should().BeTrue();
        menu.Row(One).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsOtherEngine, Version: "^99.0.0"));
        menu.Row(Two).LoadObstacles.Should().BeEmpty();
        menu.Controller.Commit().Success.Should().BeFalse();
    }

    /// <summary>The mod itself is in no circle, and the row has to name the way to it.</summary>
    [Fact]
    public void AChosenModThatLeadsIntoACircle_NamesTheOneItNeeds()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Put(MenuHarness.Manifest(Other, needs: ModDependency.Required(Library)));
        menu.Put(MenuHarness.Manifest(Two, needs: ModDependency.Required(Other)));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Two, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Put(MenuHarness.Manifest(Library, needs: ModDependency.Required(Other)));
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0"));
        menu.Rounds(2);

        menu.Row(Two).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Other));
        menu.Row(Other).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.InACircle, Library));
        menu.Row(Library).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.InACircle, Other));
    }

    /// <summary>A look at the disk is no wish of the player. A key that he presses is one, and the menu says what it does.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModThatThePlayerHasTakenOut_IsNotBroughtBackByTheDisk(bool byARefusal)
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One), MenuHarness.Manifest(Two));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Two).Should().Be(ToggleResult.Toggled);
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Required(Two)));

        if (byARefusal)
            menu.Controller.Commit().Success.Should().BeFalse();
        else
            menu.Rounds(2);

        menu.Row(Two).Change.Should().Be(ModChange.TakeOut);
        if (!byARefusal)
        {
            menu.Row(One).Change.Should().Be(ModChange.Reload);
            menu.Row(One).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Two));
            menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        }
        menu.Row(One).Reload.Should().BeEquivalentTo(new ModSwitch([], [Two]));
        menu.Controller.Reload(One, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(Two).Change.Should().Be(ModChange.None);
        menu.Controller.Commit().Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().BeEquivalentTo(One, Two);
    }

    [Fact]
    public void WhatJoinedForAMark_LeavesWhenARefusalTakesTheMark()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Put(MenuHarness.Manifest(Two));
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Required(Two)));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(Two).Change.Should().Be(ModChange.PutIn);
        menu.Put(MenuHarness.Manifest(
            One, version: "3.0.0", needs: [ModDependency.Required(Two), ModDependency.Required(Absent)]));

        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(Two).Change.Should().Be(ModChange.None);
    }

    [Fact]
    public void ARefusalThatTakesTheMarkOfAHolder_TakesThatOfItsProviderToo()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(Library), MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Put(MenuHarness.Manifest(
            One, version: "2.0.0", needs: [ModDependency.Optional(Library), ModDependency.Required(Absent)]));

        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(Library).Change.Should().Be(ModChange.None, "the other one would hold something old");
    }

    /// <summary>The library left at fault and stays chosen. Its holder may not restart, so it cannot come back.</summary>
    [Fact]
    public void AModThatIsBack_DoesNotReloadAHolderThatMayNot()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(Library), MenuHarness.Manifest(One, hotReload: false, needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Two));
        menu.PutCode(Two, ModKind.Regular, isBroken: true);
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Two).Should().Be(ToggleResult.Toggled);
        menu.Fault(Library);
        menu.Delete(Library);
        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Put(MenuHarness.Manifest(Library));
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", hotReload: false, needs: ModDependency.Optional(Library)));
        menu.Rounds(2);

        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(Library).Change.Should().Be(ModChange.None);
        menu.Row(Library).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeededByMod, One));
    }

    /// <summary>The mark came because the version that runs lacked something, and goes when that is back.</summary>
    [Fact]
    public void AMarkThatThePlayerDidNotMake_GoesWithItsReason()
    {
        using var menu = new DiskMenu();
        menu.Start(
            MenuHarness.Manifest(Other), MenuHarness.Manifest(Two),
            MenuHarness.Manifest(One, needs: [ModDependency.Optional(Library), ModDependency.Required(Other)]));
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);
        menu.Delete(Library);
        menu.Put(MenuHarness.Manifest(Two, version: "2.0.0"));
        menu.Rounds(2);
        menu.Row(One).Change.Should().Be(ModChange.Reload, "the version that runs needs what leaves");

        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Change.Should().Be(ModChange.None);
    }

    /// <summary>The player takes out what only the version that runs needs, and the disk gives yet another one.</summary>
    [Fact]
    public void ARefusal_KeepsTheMarkOfAModThatWouldGoOnWithoutWhatItNeeds()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(Other), MenuHarness.Manifest(One, needs: ModDependency.Required(Other)));
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0"));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);
        menu.Put(MenuHarness.Manifest(One, version: "3.0.0", needs: ModDependency.Required(Absent)));

        menu.Controller.Commit().Success.Should().BeFalse();
        menu.Controller.Commit().Success.Should().BeFalse("a second try does not take the mod out behind its back");

        menu.Row(Other).Change.Should().Be(ModChange.TakeOut, "it is the choice of the player");
        menu.Row(One).Change.Should().Be(ModChange.Reload);
        menu.Row(One).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Absent));

        menu.Controller.Reload(One, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(Other).Change.Should().Be(ModChange.None, "the version that goes on needs it");
    }

    [Fact]
    public void ARefusalOfAVersionForAnotherEngine_TakesTheMark()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Put(new ModManifest { Id = One, Name = One, Version = "2.0.0", ApiVersion = VersionConstraint.Parse("^99.0.0") });

        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Row(One).Change.Should().Be(ModChange.None);
    }

    /// <summary>Beside the other one it would have to be loaded anew, and there is nothing to load.</summary>
    [Fact]
    public void AModThatIsTakenOut_AndGoneFromTheDisk_CannotBePutBackBesideOneThatItNames()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)), MenuHarness.Manifest(Two));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Library).Should().Be(ToggleResult.Toggled);

        menu.Delete(One);
        menu.Put(MenuHarness.Manifest(Two, version: "2.0.0"));
        menu.Rounds(2);

        menu.Row(One).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NotOnDisk));
    }

    [Fact]
    public void NobodyRestartsForAModThatIsGone()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)), MenuHarness.Manifest(Two));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Change.Should().Be(ModChange.Reload);

        menu.Delete(Library);
        menu.Put(MenuHarness.Manifest(Two, version: "2.0.0"));
        menu.Rounds(2);

        menu.Row(One).Change.Should().Be(ModChange.None);
    }

    /// <summary>
    /// The library is back, so the one that names it has to restart with it again. Its new version cannot come in, and
    /// then neither of them may be loaded without the other.
    /// </summary>
    [Fact]
    public void AModThatIsBack_IsNotLoadedBesideAnOldHolder()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(Library)), MenuHarness.Manifest(Two));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Delete(Library);
        menu.Put(MenuHarness.Manifest(Two, version: "2.0.0"));
        menu.Rounds(2);
        menu.Row(One).Change.Should().Be(ModChange.None);

        menu.Put(MenuHarness.Manifest(Library));
        menu.Put(MenuHarness.Manifest(
            One, version: "2.0.0", needs: [ModDependency.Optional(Library), ModDependency.Required(Absent)]));
        menu.Rounds(2);

        menu.Row(Library).Change.Should().Be(ModChange.PutIn);
        menu.Row(One).Change.Should().Be(ModChange.Reload);
        menu.Row(One).LoadObstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Absent));
        menu.Controller.Commit().Success.Should().BeFalse();
        menu.Engine.ActiveIds().Should().BeEquivalentTo(One, Two);
    }

    [Fact]
    public void AModThatOnlyCameBackForAnotherOne_IsTheChoiceOfThePlayerOnceHeMarksIt()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Put(MenuHarness.Manifest(Two, needs: ModDependency.Required(One)));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Two, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Two).Should().Be(ToggleResult.Toggled);

        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);

        menu.Row(One).IsPendingActive.Should().BeTrue();
    }

    /// <summary>The version that runs needs a root mod, the new one does not, and the root mod may not go.</summary>
    [Fact]
    public void ARootModThatWouldBeLeftWithoutWhatItNeeds_HoldsTheModPutIn()
    {
        using var menu = new DiskMenu(One);
        menu.Start(
            MenuHarness.Manifest(Other),
            MenuHarness.Manifest(One, needs: [ModDependency.Optional(Library), ModDependency.Required(Other)]));
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Optional(Library)));
        menu.Put(MenuHarness.Manifest(Library));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled, "the new version does without it");

        menu.Row(Library).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeededByMod, One));
    }

    /// <summary>
    /// Every mod needs all that come before it, and the first one is missing. Whoever asked for it on each way that leads
    /// there would ask twice as often with each mod more. What is counted is the memory that the tried changes take,
    /// because a time depends on what else the computer does.
    /// </summary>
    [Fact]
    public void AMissingModUnderManyThatNeedEachOther_IsAskedForOnce()
    {
        const int Few = 11, Many = 22;

        (CostOfTheRows(Many) / (double)CostOfTheRows(Few)).Should().BeLessThan(100, "it grows with a power of their number and does not double with each of them");

        static long CostOfTheRows(int count)
        {
            using var menu = new MenuHarness();
            string[] ids = [.. Enumerable.Range(0, count).Select(n => $"tests.dense.m{n:00}")];
            for (int n = 0; n < count; n++)
                menu.PutManifest(MenuHarness.Manifest(ids[n], needs: [.. ids.Take(n).DefaultIfEmpty(Absent).Select(id => ModDependency.Required(id))]));
            menu.Controller.BeginEditing();
            menu.Controller.GetEditableState().Should().HaveCount(count).And.OnlyContain(row => !row.CanToggle);

            long before = System.GC.GetAllocatedBytesForCurrentThread();
            menu.Controller.GetEditableState();
            return System.GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }
}
