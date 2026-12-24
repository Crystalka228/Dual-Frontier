using System;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// What else the manifests say against a change: the engine and the other mods, those that run and those that are
/// chosen. A menu that offered it would have the change refused (MOD_OS_ARCHITECTURE section 9.2, hot reload through
/// the menu).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class SwitchConflictTests
{
    private const string Mod = "tests.conflict.mod";
    private const string Other = "tests.conflict.other";
    private const string Third = "tests.conflict.third";
    private const string Fourth = "tests.conflict.fourth";

    private static readonly VersionConstraint Two = VersionConstraint.Parse("^2.0.0");

    /// <summary>An optional dependency states a version as well.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModThatAnotherOneWantsInAnotherVersion_CannotBePutIn(bool otherRuns)
    {
        using var menu = new MenuHarness();
        ModManifest other = MenuHarness.Manifest(Other, needs: ModDependency.Optional(Mod, Two));
        if (otherRuns)
            menu.Start(other);
        else
            menu.Put(other);
        menu.Put(MenuHarness.Manifest(Mod, version: "1.4.0"));
        menu.Controller.BeginEditing();
        if (!otherRuns)
            menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);

        menu.Row(Mod).Switch.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.NotTheVersionNeeded, Other, "^2.0.0"));
        menu.Controller.Toggle(Mod, withOthers: true).Should().Be(ToggleResult.RejectedDoesNotFit);

        menu.Controller.Toggle(Other);
        menu.Row(Mod).Switch.IsPossible.Should().BeTrue("the one that asks is out");
    }

    /// <summary>A mod at fault that is chosen again comes from the disk, and the disk has a new version by now.</summary>
    [Fact]
    public void ANewVersionOfAModAtFault_HasToFitTheModsThatRun()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Mod),
            MenuHarness.Manifest(Other, needs: ModDependency.Required(Mod, VersionConstraint.Parse("^1.0.0"))));
        menu.Fault(Mod);
        menu.PutManifest(MenuHarness.Manifest(Mod, version: "2.0.0"));
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.NotTheVersionNeeded, Other, "^1.0.0"));
    }

    /// <summary>What a reload brings is the version on the disk, with its own needs, and not the one that runs.</summary>
    [Fact]
    public void AReload_IsJudgedByTheManifestOnTheDisk()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Mod),
            MenuHarness.Manifest(Other, needs: ModDependency.Optional(Mod, VersionConstraint.Parse("^1.0.0"))));
        menu.Controller.BeginEditing();
        menu.Row(Mod).Reload!.IsPossible.Should().BeTrue();
        menu.Controller.Cancel();

        menu.PutManifest(MenuHarness.Manifest(Mod, version: "2.0.0"));
        menu.Controller.BeginEditing();
        menu.Row(Mod).Reload!.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.NotTheVersionNeeded, Other, "^1.0.0"));
        menu.Controller.Reload(Mod).Should().Be(ToggleResult.RejectedDoesNotFit);
        menu.Controller.Cancel();

        menu.PutManifest(MenuHarness.Manifest(Mod, needs: ModDependency.Required(Third)));
        menu.Controller.BeginEditing();
        menu.Row(Mod).Reload!.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Third));
        menu.Controller.Cancel();

        menu.PutManifest(MenuHarness.Manifest(Third));
        menu.Controller.BeginEditing();
        menu.Row(Mod).Reload!.Others.Should().Equal([Other, Third], "one names it, and the new version needs the other");
        menu.Controller.Reload(Mod, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(Third).Change.Should().Be(ModChange.PutIn);
        menu.Controller.Reload(Mod).Should().Be(ToggleResult.Toggled);
        menu.Row(Third).Change.Should().Be(ModChange.None, "only the reload needed it");
    }

    /// <summary>A chosen mod can count on the version that a reload brings, and then the reload cannot be taken back alone.</summary>
    [Fact]
    public void AReloadThatAChosenModCountsOn_StaysMarked()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod));
        menu.PutManifest(MenuHarness.Manifest(Mod, version: "2.0.0"));
        menu.PutManifest(MenuHarness.Manifest(Other, needs: ModDependency.Required(Mod, Two)));
        menu.Controller.BeginEditing();
        menu.Row(Other).Switch.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.NeedsOtherVersion, Mod, "^2.0.0"));

        menu.Controller.Reload(Mod).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);

        menu.Row(Mod).Reload!.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.NotTheVersionNeeded, Other, "^2.0.0"));
    }

    [Theory]
    [InlineData("^99.0.0", null, "^99.0.0")]
    [InlineData(null, "99.0.0", "^99.0.0")]
    [InlineData(null, "none", null)]
    public void AModForAnotherEngine_CannotBePutIn_NorOneThatNeedsIt(string? api, string? contracts, string? shown)
    {
        using var menu = new MenuHarness();
        menu.PutManifest(new ModManifest
        {
            Id = Other, Name = Other, Version = "1.0.0",
            ApiVersion = api is null ? null : VersionConstraint.Parse(api),
            RequiresContractsVersion = contracts ?? new ModManifest().RequiresContractsVersion,
        });
        menu.PutManifest(MenuHarness.Manifest(Mod, needs: ModDependency.Required(Other)));
        menu.Controller.BeginEditing();

        menu.Row(Other).Switch.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.NeedsOtherEngine, Version: shown));
        menu.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Other));
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.RejectedDoesNotFit);
    }

    /// <summary>Neither of the two can be first, and to look for what one needs must come to an end all the same.</summary>
    [Fact]
    public void TwoModsThatNeedEachOther_CannotBePutIn()
    {
        using var menu = new MenuHarness();
        menu.PutManifest(MenuHarness.Manifest(Mod, needs: ModDependency.Required(Other)));
        menu.PutManifest(MenuHarness.Manifest(Other, needs: ModDependency.Required(Mod)));
        menu.PutManifest(MenuHarness.Manifest(Third, needs: ModDependency.Required(Mod)));
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.InACircle, Other));
        menu.Row(Other).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.InACircle, Mod));
        menu.Row(Third).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Mod));
        menu.Controller.Toggle(Mod, withOthers: true).Should().Be(ToggleResult.RejectedDoesNotFit);
    }

    /// <summary>The loader orders by optional dependencies too, so one of them closes a circle over a third mod.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOptionalDependencyThatClosesACircle_IsAnObstacle(bool othersRun)
    {
        using var menu = new MenuHarness();
        ModManifest[] others =
        [
            MenuHarness.Manifest(Other, needs: ModDependency.Optional(Mod)),
            MenuHarness.Manifest(Third, needs: ModDependency.Required(Other)),
        ];
        if (othersRun)
            menu.Start(others);
        else
            Array.ForEach(others, manifest => menu.Put(manifest));
        menu.Put(MenuHarness.Manifest(Mod, needs: ModDependency.Required(Third)));
        menu.Controller.BeginEditing();
        if (!othersRun)
            menu.Controller.Toggle(Third, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.InACircle, Third));
    }

    [Fact]
    public void TwoModsThatReplaceTheSameSystem_DoNotGoTogether()
    {
        using var menu = new MenuHarness();
        menu.PutManifest(new ModManifest { Id = Mod, Name = Mod, Version = "1.0.0", Replaces = ["Some.System"] });
        menu.PutManifest(new ModManifest { Id = Other, Name = Other, Version = "1.0.0", Replaces = ["Some.System"] });
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Other).Should().Be(ToggleResult.Toggled);

        menu.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.ReplacesTheSame, Other));
    }

    /// <summary>
    /// A token names its owner. A dependency of that name may have the type, which only its load shows; without one
    /// nobody has it.
    /// </summary>
    [Theory]
    [InlineData("kernel.publish:Some.Event", false)]
    [InlineData("mod." + Third + ".publish:Some.Event", false)]
    [InlineData("mod." + Other + ".publish:Some.Event", true)]
    public void ACapabilityThatNobodyCanProvide_IsAnObstacle(string token, bool isOffered)
    {
        using var menu = new MenuHarness();
        menu.PutManifest(MenuHarness.Manifest(Other));
        menu.PutManifest(MenuHarness.Manifest(Third));
        menu.PutManifest(new ModManifest
        {
            Id = Mod, Name = Mod, Version = "1.0.0", Dependencies = [ModDependency.Required(Other)],
            Capabilities = ManifestCapabilities.Parse([token], null),
        });
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Obstacles.Should().Equal(
            isOffered ? [] : [new SwitchObstacle(SwitchObstacleKind.NeedsCapability)]);
    }

    [Fact]
    public void ALibraryThatNamesCodeToRun_CannotBePutIn()
    {
        using var menu = new MenuHarness();
        menu.PutManifest(new ModManifest
        {
            Id = Mod, Name = Mod, Version = "1.0.0", Kind = ModKind.Shared, EntryType = "Some.Mod",
        });
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.LibraryWithCode));
    }

    /// <summary>A mod leaves with everything that stands on it: over a third one, and once when two ways lead there.</summary>
    [Fact]
    public void WhatStandsOnAMod_LeavesWithIt_AlsoOverOthers()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Mod),
            MenuHarness.Manifest(Other, needs: ModDependency.Required(Mod)),
            MenuHarness.Manifest(Third, needs: ModDependency.Required(Mod)),
            MenuHarness.Manifest(Fourth, needs: [ModDependency.Required(Other), ModDependency.Required(Third)]));
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Others.Should().BeEquivalentTo(Other, Third, Fourth).And.HaveCount(3);
        menu.Row(Mod).Reload!.Others.Should().BeEquivalentTo(Other, Third, Fourth).And.HaveCount(3);
        menu.Row(Other).Switch.Others.Should().Equal(Fourth);
        menu.Controller.Toggle(Mod, withOthers: true).Should().Be(ToggleResult.Toggled);

        // And back, over the same ways.
        menu.Row(Fourth).Switch.Others.Should().BeEquivalentTo(Mod, Other, Third).And.HaveCount(3);
        menu.Controller.Toggle(Fourth, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
        menu.Controller.Toggle(Mod, withOthers: true);

        menu.Controller.Commit().NewlyInactiveModIds.Should().HaveCount(4)
            .And.StartWith(Fourth).And.EndWith(Mod);
    }

    [Fact]
    public void ALongChain_LeavesFromItsEnd()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Mod),
            MenuHarness.Manifest(Other, needs: ModDependency.Required(Mod)),
            MenuHarness.Manifest(Third, needs: ModDependency.Required(Other)));
        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Others.Should().Equal(Third, Other);
        menu.Controller.Toggle(Mod, withOthers: true);

        menu.Controller.Commit().NewlyInactiveModIds.Should().Equal(Third, Other, Mod);
    }
}
