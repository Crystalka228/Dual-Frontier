using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The author builds while the menu is open. The menu reads the mods folder again when it sees another version of a
/// loaded mod and after a refused commit, and nothing of the choice is lost by it (MOD_OS_ARCHITECTURE section 9.2,
/// hot reload through the menu).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ManifestsThatChangeTests
{
    private const string One = "tests.changes.one";
    private const string Two = "tests.changes.two";
    private const string Needed = "tests.changes.needed";
    private const string Absent = "tests.changes.absent";
    private const string In = "tests.changes.in";

    [Fact]
    public void ANewVersionThatNeedsAnotherMod_SaysSoOnceItIsSeen()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Put(MenuHarness.Manifest(Needed));
        menu.Controller.BeginEditing();
        menu.Row(One).Reload!.Others.Should().BeEmpty();

        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Required(Needed)));
        menu.Rounds(2);

        menu.Row(One).NewVersionOnDisk.Should().BeTrue();
        menu.Row(One).Reload!.Others.Should().Equal(Needed);
        menu.Controller.Reload(One, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Commit().Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().BeEquivalentTo(One, Needed);
    }

    [Fact]
    public void AVersionAfterThat_AndTheOldOneAgain_AreSeenToo()
    {
        using var menu = new DiskMenu();
        ModManifest old = MenuHarness.Manifest(One);
        menu.Start(old);
        menu.Put(MenuHarness.Manifest(Needed));
        menu.Controller.BeginEditing();
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Required(Absent)));
        menu.Rounds(2);
        menu.Row(One).Reload!.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Absent));

        menu.Put(MenuHarness.Manifest(One, version: "3.0.0", needs: ModDependency.Required(Needed)));
        menu.Rounds(2);
        menu.Row(One).Reload!.Should().BeEquivalentTo(new ModSwitch([], [Needed]));

        menu.Put(old);
        menu.Rounds(2);
        menu.Row(One).NewVersionOnDisk.Should().BeFalse();
        menu.Row(One).Reload!.Should().BeEquivalentTo(new ModSwitch([], []));
    }

    /// <summary>The player was faster than the look, so only the commit finds the new manifest.</summary>
    [Fact]
    public void AfterARefusal_WhatTheNewVersionNeedsJoinsTheChoice()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Put(MenuHarness.Manifest(Needed));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Required(Needed)));

        menu.Controller.Commit().Errors.Should().ContainSingle().Which.ModId.Should().Be(One);

        menu.Row(One).Change.Should().Be(ModChange.Reload);
        menu.Row(Needed).Change.Should().Be(ModChange.PutIn);
        menu.Controller.Commit().Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().BeEquivalentTo(One, Needed);
    }

    [Fact]
    public void AMarkThatTheNewVersionForbids_StaysUntilACommitWasRefused_AndThenTheRowSaysWhy()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One), MenuHarness.Manifest(Two));
        menu.Put(MenuHarness.Manifest(In));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Two).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(In).Should().Be(ToggleResult.Toggled);
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0", needs: ModDependency.Required(Absent)));

        menu.Rounds(2);

        menu.Row(One).NewVersionOnDisk.Should().BeTrue();
        menu.Row(One).Change.Should().Be(ModChange.Reload);
        menu.Row(Two).Change.Should().Be(ModChange.TakeOut);
        menu.Row(In).Change.Should().Be(ModChange.PutIn);

        menu.Controller.Commit().Errors.Should().ContainSingle().Which.ModId.Should().Be(One);

        menu.Row(One).Change.Should().Be(ModChange.None, "it runs and stays");
        menu.Row(One).Reload!.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Absent));
        menu.Row(Two).Change.Should().Be(ModChange.TakeOut);
        menu.Row(In).Change.Should().Be(ModChange.PutIn);
        menu.Controller.Commit().Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().BeEquivalentTo(One, In);
    }

    /// <summary>The player has put the other one in, so that stays, and the mark that goes with it as well.</summary>
    [Fact]
    public void AMarkThatCameWithAModPutIn_StaysAsLongAsThatOne()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One, needs: ModDependency.Optional(In)));
        menu.Put(MenuHarness.Manifest(In));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(In, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Put(MenuHarness.Manifest(
            One, version: "2.0.0", needs: [ModDependency.Optional(In), ModDependency.Required(Absent)]));

        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Row(In).Change.Should().Be(ModChange.PutIn);
        menu.Row(One).Change.Should().Be(ModChange.Reload);
        menu.Controller.Toggle(In).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(In).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeededByMod, One));
    }

    /// <summary>It would be taken out and nothing would come for it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMarkedModWhoseFolderIsGone_IsNotTakenOut(bool itIsSeenBefore)
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One));
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0"));
        menu.Controller.BeginEditing();
        menu.Rounds(2);
        menu.Controller.Reload(One).Should().Be(ToggleResult.Toggled);
        menu.Delete(One);
        if (itIsSeenBefore)
            menu.Rounds(2);

        CommitResult refused = menu.Controller.Commit();

        refused.Success.Should().BeFalse();
        refused.Errors.Should().ContainSingle().Which.ModId.Should().Be(One);
        menu.Engine.ActiveIds().Should().Equal(One);
        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(One).Reload!.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NotOnDisk));
        menu.Controller.Commit().Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().Equal(One);
    }

    /// <summary>A read of the folder reads every manifest in it.</summary>
    [Fact]
    public void TheFolderIsReadOnlyWhenThereIsAReason()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(One), MenuHarness.Manifest(Two));
        menu.Rounds(3);
        menu.Reads.Should().Be(0, "the menu is closed");
        menu.Controller.BeginEditing();
        menu.Rounds(5);
        menu.Reads.Should().Be(1, "nothing has changed since it opened");
        long opened = menu.Controller.Revision;

        menu.PutCode(One, ModKind.Regular, isBroken: true);
        menu.Rounds(5);
        menu.Reads.Should().Be(2);
        menu.Controller.Revision.Should().Be(opened + 1);

        menu.Controller.Reload(One);
        menu.Controller.Commit().Success.Should().BeFalse();
        menu.Reads.Should().Be(3);
        menu.Rounds(5);
        menu.Reads.Should().Be(3);

        menu.Controller.Cancel();
        menu.Put(MenuHarness.Manifest(One, version: "2.0.0"));
        menu.Rounds(5);
        menu.Reads.Should().Be(3, "the menu is closed");
    }
}
