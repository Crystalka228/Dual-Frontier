using System;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// A second click takes back what the first one did, also what it did to other mods, and also beside a mod that is
/// at fault.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ComeAndGoTogetherTests
{
    private const string Library = "tests.together.library";
    private const string Deeper = "tests.together.deeper";
    private const string One = "tests.together.one";
    private const string Two = "tests.together.two";

    [Fact]
    public void AModThatOnlyCameWithAnotherOne_LeavesWithIt()
    {
        using MenuHarness menu = WithTwoUsersOfALibrary();
        menu.Controller.Toggle(One, withOthers: true).Should().Be(ToggleResult.Toggled);
        Pending(menu).Should().BeEquivalentTo(One, Library, Deeper);

        menu.Row(One).Switch.Others.Should().BeEmpty("nobody has to be asked about it");
        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);

        Pending(menu).Should().BeEmpty();
    }

    [Fact]
    public void ItStays_WhileAnotherChosenModNeedsIt()
    {
        using MenuHarness menu = WithTwoUsersOfALibrary();
        menu.Controller.Toggle(One, withOthers: true);
        menu.Controller.Toggle(Two).Should().Be(ToggleResult.Toggled);

        menu.Controller.Toggle(One);
        Pending(menu).Should().BeEquivalentTo(Two, Library, Deeper);
        menu.Controller.Toggle(Two);

        Pending(menu).Should().BeEmpty();
    }

    [Fact]
    public void ItStays_WhenThePlayerHasSwitchedItOnHimself()
    {
        using MenuHarness menu = WithTwoUsersOfALibrary();
        menu.Controller.Toggle(One, withOthers: true);
        menu.Controller.Toggle(Library, withOthers: true);
        Pending(menu).Should().BeEmpty("the one that needs it goes too, and so does what it needs");
        menu.Controller.Toggle(Library, withOthers: true);
        menu.Controller.Toggle(One);

        menu.Controller.Toggle(One);

        Pending(menu).Should().BeEquivalentTo(Library, Deeper);
    }

    /// <summary>The first click brought the mod back that the player had taken out, so the second takes it out again.</summary>
    [Fact]
    public void ARunningModThatWasTakenOut_AndCameBackForAnotherOne_IsOutAgain()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Library));
        menu.Put(MenuHarness.Manifest(One, needs: ModDependency.Required(Library)));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library);

        menu.Controller.Toggle(One, withOthers: true);
        menu.Row(Library).Change.Should().Be(ModChange.None);
        menu.Controller.Toggle(One);

        menu.Row(Library).Change.Should().Be(ModChange.TakeOut);
    }

    /// <summary>
    /// The mod runs and goes on without its provider, which is at fault. Two clicks change nothing about that,
    /// whether the provider can come back or not.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OffAndOnAgain_BesideAProviderAtFault_IsNoChange(bool providerCanComeBack)
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Library, hotReload: providerCanComeBack),
            MenuHarness.Manifest(One, needs: ModDependency.Required(Library, VersionConstraint.Parse("^1.0.0"))));
        menu.Fault(Library);
        menu.Controller.BeginEditing();

        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Switch.Obstacles.Should().BeEmpty();
        menu.Row(One).Switch.Others.Should().BeEmpty();
        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(Library).Change.Should().Be(ModChange.TakeOut);
        menu.Controller.Commit().NewlyInactiveModIds.Should().Equal(Library);

        // Now the provider is gone altogether, and that changes nothing either.
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(One);
        menu.Controller.Toggle(One).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Controller.Commit().Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().Equal(One);
    }

    /// <summary>
    /// The same for the provider: chosen again it takes along the mod that holds something of it, and dropped again it
    /// leaves the others where they were.
    /// </summary>
    [Fact]
    public void AProviderAtFault_ThatIsChosenAndDroppedAgain_TakesNobodyAlong()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Library), MenuHarness.Manifest(One, needs: ModDependency.Required(Library)));
        menu.Fault(Library);
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Row(One).Change.Should().Be(ModChange.Reload);

        menu.Row(Library).Switch.Others.Should().BeEmpty();
        menu.Controller.Toggle(Library);

        menu.Row(One).Change.Should().Be(ModChange.None);
        menu.Row(Library).Change.Should().Be(ModChange.TakeOut);
    }

    /// <summary>A provider that is well and was taken out by the player is another matter.</summary>
    [Fact]
    public void AProviderThatThePlayerTookOut_HasToComeBackWithTheMod()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Library), MenuHarness.Manifest(One, needs: ModDependency.Required(Library)));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Row(One).Switch.Others.Should().Equal(Library);
        menu.Controller.Toggle(One).Should().Be(ToggleResult.NeedsOthers);
        menu.Controller.Toggle(One, withOthers: true).Should().Be(ToggleResult.Toggled);

        menu.Controller.GetEditableState().Should().OnlyContain(row => row.Change == ModChange.None);
    }

    /// <summary>But a mod that is loaded anew needs its provider, whatever became of that.</summary>
    [Fact]
    public void AReloadBesideAProviderAtFault_BringsTheProviderBack()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Library), MenuHarness.Manifest(One, needs: ModDependency.Required(Library)));
        menu.Fault(Library);
        menu.Controller.BeginEditing();

        menu.Row(One).Reload!.Others.Should().Equal(Library);

        menu.PutVersion(MenuHarness.Manifest(Library));
        menu.PutVersion(MenuHarness.Manifest(One, needs: ModDependency.Required(Library)));
        menu.Controller.Reload(One, withOthers: true).Should().Be(ToggleResult.Toggled);
        CommitResult result = menu.Controller.Commit();
        result.Success.Should().BeTrue();
        result.UnloadedAtFault.Should().Equal(Library);
        result.ReloadedModIds.Should().Equal([Library, One], "the one at fault does not wait for the commit");
        result.NewlyInactiveModIds.Should().BeEmpty();
        result.Warnings.Should().BeEmpty();
        menu.Engine.ActiveIds().Should().BeEquivalentTo(Library, One);
    }

    /// <summary>
    /// A provider can be loaded behind the mods that need it, when the start does it and not the menu. It still has to
    /// leave behind them.
    /// </summary>
    [Fact]
    public void AProviderThatCameBack_StillLeavesAfterTheModsThatNeedIt()
    {
        using var menu = new MenuHarness();
        menu.Start(
            MenuHarness.Manifest(Library),
            MenuHarness.Manifest(One, needs: ModDependency.Required(Library)),
            MenuHarness.Manifest(Two, needs: ModDependency.Optional(Library)));
        menu.Fault(Library);
        menu.Controller.BeginEditing();
        menu.Controller.Commit().UnloadedAtFault.Should().Equal(Library);
        menu.PutCode(MenuHarness.Manifest(Library));
        menu.Engine.Pipeline.Pause();
        menu.Engine.Apply(Library).Success.Should().BeTrue();
        menu.Engine.ActiveIds().Should().Equal(One, Two, Library);

        menu.Engine.Pipeline.InOrderOfLeaving([Library, One, Two]).Should().Equal(Two, One, Library);
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Two);
        menu.Controller.Toggle(Library, withOthers: true).Should().Be(ToggleResult.Toggled);
        menu.Controller.Commit().NewlyInactiveModIds.Should().Equal(Two, One, Library);
    }

    /// <summary>The same at the end of the game and for mods at fault, which leave without the menu.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithoutTheMenu_TheOrderIsTheSame(bool atFault)
    {
        using var h = new ApplyHarness();
        var left = new System.Collections.Generic.List<string>();
        ModManifest user = MenuHarness.Manifest(One, needs: ModDependency.Required(Library));
        h.Apply(Add(MenuHarness.Manifest(Library)), Add(user)).Success.Should().BeTrue();
        h.Pipeline.UnloadMod(Library);
        h.Apply(Add(MenuHarness.Manifest(Library))).Success.Should().BeTrue();
        left.Clear();

        if (atFault)
        {
            h.Faults.ReportFault(Faults.Report(Library, "boom"));
            h.Faults.ReportFault(Faults.Report(One, "boom"));
            h.Apply().UnloadedAtFault.Should().Equal(One, Library);
        }
        else
        {
            h.Pipeline.UnloadAll();
        }

        left.Should().Equal(One, Library);

        string Add(ModManifest manifest)
            => h.Add(manifest.Id, _ => { }, manifest: manifest, unload: () => left.Add(manifest.Id));
    }

    private static MenuHarness WithTwoUsersOfALibrary()
    {
        var menu = new MenuHarness();
        menu.PutManifest(MenuHarness.Manifest(Deeper));
        menu.PutManifest(MenuHarness.Manifest(Library, needs: ModDependency.Required(Deeper)));
        menu.PutManifest(MenuHarness.Manifest(One, needs: ModDependency.Required(Library)));
        menu.PutManifest(MenuHarness.Manifest(Two, needs: ModDependency.Required(Library)));
        menu.Controller.BeginEditing();
        return menu;
    }

    private static string[] Pending(MenuHarness menu)
        => menu.Controller.GetEditableState().Where(row => row.IsPendingActive).Select(row => row.ModId).ToArray();
}
