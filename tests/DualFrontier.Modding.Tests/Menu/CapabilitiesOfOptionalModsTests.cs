using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// A mod can require a capability that only an optional dependency of it gives. Then it cannot come in without that
/// one, and the menu has to treat the dependency like any other that is needed.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class CapabilitiesOfOptionalModsTests
{
    private const string User = "tests.gives.user";
    private const string Giver = "tests.gives.giver";
    private const string Other = "tests.gives.other";
    private const string OfTheGiver = "mod.tests.gives.giver.publish:Some.Event";
    private const string OfNobody = "kernel.publish:Some.Event";

    [Fact]
    public void ItsGiverRuns_AndIsTakenOut_SoTheModGoesAlong()
    {
        using var menu = new DiskMenu();
        menu.Start(Giving(Giver, OfTheGiver));
        menu.Put(Using(OfTheGiver, Giver));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(User).Should().Be(ToggleResult.Toggled);

        menu.Row(Giver).Switch.Others.Should().Equal(User);
        menu.Controller.Toggle(Giver).Should().Be(ToggleResult.NeedsOthers);
        menu.Controller.Toggle(Giver, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Pending().Should().BeEmpty();
        menu.Controller.Commit().Success.Should().BeTrue();
    }

    [Theory]
    [InlineData(OfTheGiver)]
    [InlineData(OfNobody)]
    public void ItsGiverIsOff_SoItComesWithTheMod_AndLeavesWithIt(string token)
    {
        using var menu = new DiskMenu();
        menu.Put(Giving(Giver, token));
        menu.Put(Using(token, Giver));
        menu.Controller.BeginEditing();

        menu.Row(User).Switch.Should().BeEquivalentTo(new ModSwitch([], [Giver]));
        menu.Controller.Toggle(User, withOthers: true);
        menu.Controller.Toggle(User);
        menu.Pending().Should().BeEmpty();

        menu.Controller.Toggle(User, withOthers: true);
        menu.Controller.Commit().Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().Equal(Giver, User);
    }

    /// <summary>The player can do something about this, so it is not a matter for the author of the mod.</summary>
    [Fact]
    public void ItsGiverIsNotThere_SoTheMenuNamesIt()
    {
        using var menu = new DiskMenu();
        menu.Put(Using(OfTheGiver, Giver));
        menu.Controller.BeginEditing();

        menu.Row(User).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsMod, Giver));
    }

    [Fact]
    public void WhatNobodyInItsListGives_IsAMatterForItsAuthor()
    {
        using var menu = new DiskMenu();
        menu.Put(Giving(Giver, OfTheGiver));
        menu.Put(Using(OfNobody, Giver));
        menu.Controller.BeginEditing();

        menu.Row(User).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsCapability));
    }

    [Fact]
    public void AnOptionalModThatGivesNothingItAsksFor_StaysOptional()
    {
        using var menu = new DiskMenu();
        menu.Put(Giving(Giver, OfTheGiver));
        menu.Put(Giving(Other, OfNobody));
        menu.Put(Using(OfTheGiver, Giver, Other));
        menu.Controller.BeginEditing();

        menu.Row(User).Switch.Others.Should().Equal(Giver);
    }

    /// <summary>One of them is enough, and the one that runs needs no switch.</summary>
    [Fact]
    public void OfTwoThatCanGiveIt_TheOneThatRunsIsTaken()
    {
        using var menu = new DiskMenu();
        menu.Start(Giving(Other, OfNobody));
        menu.Put(Giving(Giver, OfNobody));
        menu.Put(Using(OfNobody, Giver, Other));
        menu.Controller.BeginEditing();

        menu.Row(User).Switch.Others.Should().BeEmpty();
        menu.Controller.Toggle(User);
        menu.Row(Other).Switch.Others.Should().Equal(User);
    }

    /// <summary>The token begins with both ids, and it belongs to the mod with the longer one.</summary>
    [Fact]
    public void WhereOneIdBeginsAnother_TheOwnerIsTaken()
    {
        const string Longer = Giver + ".contracts";
        const string Token = $"mod.{Longer}.publish:Some.Event";
        using var menu = new DiskMenu();
        menu.Put(Giving(Giver, OfTheGiver));
        menu.Put(Giving(Longer, Token));
        menu.Put(Using(Token, Giver, Longer));
        menu.Controller.BeginEditing();

        menu.Row(User).Switch.Others.Should().Equal(Longer);
        menu.Controller.Toggle(User, withOthers: true);
        menu.Controller.Commit().Success.Should().BeTrue();
    }

    /// <summary>A shared mod runs no code, so the load does not ask what gives it its capabilities, and nobody else does.</summary>
    [Fact]
    public void ASharedModThatRequiresACapability_IsTakenWithoutIt()
    {
        const string Library = "tests.gives.library";
        using var menu = new DiskMenu();
        menu.Put(new ModManifest
        {
            Id = Library,
            Name = Library,
            Version = "1.0.0",
            Kind = ModKind.Shared,
            Dependencies = [ModDependency.Optional(Giver)],
            Capabilities = ManifestCapabilities.Parse([OfNobody, OfTheGiver], []),
        });
        menu.Controller.BeginEditing();

        menu.Row(Library).Switch.Should().BeEquivalentTo(new ModSwitch([], []));
        menu.Controller.Toggle(Library);
        CommitResult result = menu.Controller.Commit();

        result.Success.Should().BeTrue(string.Join("; ", result.Errors));
        menu.Engine.Pipeline.GetSharedMods().Should().ContainSingle();
    }

    private static ModManifest Giving(string modId, string token) => new()
    {
        Id = modId, Name = modId, Version = "1.0.0", HotReload = true, Capabilities = ManifestCapabilities.Parse([], [token]),
    };

    private static ModManifest Using(string token, params string[] optional) => new()
    {
        Id = User,
        Name = User,
        Version = "1.0.0",
        HotReload = true,
        Dependencies = System.Array.ConvertAll(optional, id => ModDependency.Optional(id)),
        Capabilities = ManifestCapabilities.Parse([token], []),
    };
}
