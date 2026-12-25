using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The unload of a mod at fault is not undone, so a refusal that manifests can show comes before it, and a later one
/// says what has already left (MOD_OS_ARCHITECTURE section 9.2, hot reload through the menu).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class EarlyRefusalTests
{
    private const string Out = "tests.early.out";
    private const string In = "tests.early.in";
    private const string AtFault = "tests.early.fault";
    private const string Absent = "tests.early.absent";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABatchThatItsManifestsRefuse_UnloadsNothing_NotEvenAModAtFault(bool inSteps)
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(Out), MenuHarness.Manifest(AtFault));
        menu.Fault(AtFault);
        menu.Put(MenuHarness.Manifest(In, needs: [ModDependency.Required(Absent), ModDependency.Optional("tests.early.nowhere")]));

        PipelineResult result = Apply(menu.Engine.Pipeline, menu.PathOf(In), inSteps);

        result.Success.Should().BeFalse();
        result.Errors.Should().ContainSingle(error => error.ModId == In && error.Kind == ValidationErrorKind.MissingDependency);
        result.FailedModIds.Should().Equal(In);
        result.Warnings.Should().ContainSingle(warning => warning.Kind == ValidationWarningKind.OptionalDependencyAbsent);
        result.UnloadedAtFault.Should().BeEmpty();
        menu.Engine.ActiveIds().Should().Equal(Out, AtFault);
        menu.Engine.Faults.GetFault(AtFault)!.IsCounted.Should().BeTrue();
        menu.Engine.Loader.GetLoaded().Should().BeEquivalentTo(Out, AtFault);

        // And it can go on from there.
        menu.Put(MenuHarness.Manifest(In));
        Apply(menu.Engine.Pipeline, menu.PathOf(In), inSteps).UnloadedAtFault.Should().Equal(AtFault);
        menu.Engine.ActiveIds().Should().Equal(Out, In);
    }

    /// <summary>
    /// The mod at fault leaves with the same call, so a batch that counts on it has no provider. That is known
    /// before it leaves.
    /// </summary>
    [Fact]
    public void ABatchThatNeedsAModAtFault_IsRefusedWhileThatOneIsStillThere()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(AtFault));
        menu.Fault(AtFault);
        menu.Put(MenuHarness.Manifest(In, needs: ModDependency.Required(AtFault)));

        menu.Engine.Apply(menu.PathOf(In)).Success.Should().BeFalse();

        menu.Engine.ActiveIds().Should().Equal(AtFault);
    }

    /// <summary>The menu shows the disk as it was when it opened, and the player has the folder open beside it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADiskThatChangedSinceTheChoice_RefusesTheCommitBeforeTheFirstUnload(bool inSteps)
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(Out), MenuHarness.Manifest(AtFault), MenuHarness.Manifest("tests.early.reloaded"));
        menu.Fault(AtFault);
        menu.Put(MenuHarness.Manifest(In));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Out);
        menu.Controller.Toggle(In);
        menu.Controller.Reload("tests.early.reloaded");
        List<ModChange> chosen = Changes();
        menu.Put(MenuHarness.Manifest(In, needs: ModDependency.Required(Absent)));

        CommitResult result = Commit(menu.Controller, inSteps);

        result.Success.Should().BeFalse();
        result.Errors.Should().ContainSingle().Which.ModId.Should().Be(In);
        result.NewlyInactiveModIds.Should().BeEmpty();
        result.UnloadedAtFault.Should().BeEmpty();
        menu.Engine.ActiveIds().Should().Equal(Out, AtFault, "tests.early.reloaded");
        menu.Controller.State.Should().Be(ModMenuState.Editing);
        Changes().Should().Equal(chosen, "nothing has happened, so nothing of the choice is lost");

        menu.Delete(In);
        Commit(menu.Controller, inSteps).Errors.Should().ContainSingle().Which.ModId.Should().Be(In, "its folder is gone");
        menu.Engine.ActiveIds().Should().HaveCount(3);
        menu.Controller.Toggle(In);
        Commit(menu.Controller, inSteps).NewlyInactiveModIds.Should().Equal(AtFault, Out);

        List<ModChange> Changes() => menu.Controller.GetEditableState().Select(row => row.Change).ToList();
    }

    /// <summary>
    /// Only the code of the mod shows this reason, and the mod at fault has left by then. The one that the player takes
    /// out waits for the commit, so it is still there.
    /// </summary>
    [Fact]
    public void ALaterRefusal_SaysWhatHasAlreadyLeft()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Out), MenuHarness.Manifest(AtFault));
        menu.Fault(AtFault);
        menu.Put(MenuHarness.Manifest(In), _ => throw new InvalidOperationException("deliberate failure"));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Out);
        menu.Controller.Toggle(In);

        CommitResult result = menu.Controller.Commit();

        result.Success.Should().BeFalse();
        result.NewlyInactiveModIds.Should().Equal(AtFault);
        result.UnloadedAtFault.Should().Equal(AtFault);
        menu.Engine.ActiveIds().Should().Equal(Out);
        menu.Row(Out).Change.Should().Be(ModChange.TakeOut, "the player still wants it");
    }

    /// <summary>
    /// The mod faults after the menu has opened, and its manifest lets it come back only after a restart. The refused
    /// commit has taken it out, and the next one must not try to load it again.
    /// </summary>
    [Fact]
    public void AModThatCannotComeBack_LeavesTheChoiceWithTheRefusedCommitThatUnloadedIt()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(AtFault, hotReload: false));
        menu.Put(MenuHarness.Manifest(In), _ => throw new InvalidOperationException("deliberate failure"));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(In);
        menu.Fault(AtFault);

        menu.Controller.Commit().UnloadedAtFault.Should().Equal(AtFault);

        menu.Row(AtFault).IsPendingActive.Should().BeFalse();
        menu.Row(AtFault).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
    }

    /// <summary>What needs such a mod cannot come in any more, so it is not offered to a commit that would refuse it.</summary>
    [Fact]
    public void WhatNeedsAModThatCannotComeBack_LeavesTheChoiceToo()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(AtFault, hotReload: false));
        menu.Put(MenuHarness.Manifest(In, needs: ModDependency.Required(AtFault)));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(In).Should().Be(ToggleResult.Toggled);
        menu.Fault(AtFault);
        menu.Controller.Commit().Success.Should().BeFalse();
        menu.Engine.ActiveIds().Should().Equal(AtFault);

        menu.Pending().Should().BeEmpty();
        CommitResult second = menu.Controller.Commit();

        second.Success.Should().BeTrue();
        second.UnloadedAtFault.Should().Equal(AtFault);
    }

    /// <summary>The same when only its folder is gone: the next commit warns of the one and does not ask for the other.</summary>
    [Fact]
    public void WhatNeedsAModThatIsNotOnTheDiskAnyMore_LeavesTheChoiceToo()
    {
        using var menu = new DiskMenu();
        menu.Start(MenuHarness.Manifest(AtFault));
        menu.Put(MenuHarness.Manifest(In, needs: ModDependency.Required(AtFault)));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(In).Should().Be(ToggleResult.Toggled);
        menu.Fault(AtFault);
        menu.Delete(AtFault);
        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Row(In).Change.Should().Be(ModChange.None);
        CommitResult second = menu.Controller.Commit();

        second.Success.Should().BeTrue();
        second.UnloadedAtFault.Should().Equal(AtFault);
        second.Warnings.Should().ContainSingle().Which.ModId.Should().Be(AtFault);
    }

    /// <summary>Such a fault has no unload that would end it, and it would keep the mark on the screen for ever.</summary>
    [Fact]
    public void ACommit_EndsTheFaultOfAModThatIsNotActive()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Out));
        menu.Fault("tests.early.stranger");
        menu.Controller.BeginEditing();
        menu.Engine.Faults.ReadFaults().Should().ContainSingle().Which.IsCounted.Should().BeTrue();

        menu.Controller.Commit().Success.Should().BeTrue();

        menu.Engine.Faults.ReadFaults().Should().ContainSingle().Which.IsCounted.Should().BeFalse();
        menu.Engine.Faults.GetFaultedMods().Should().BeEmpty();
    }

    private static PipelineResult Apply(ModIntegrationPipeline pipeline, string path, bool inSteps)
    {
        if (!inSteps)
            return pipeline.Apply([path]);
        ModIntegrationPipeline.ApplyRun run = pipeline.BeginApply([path]);
        while (run.Advance())
            Thread.Sleep(run.Next.Pause);
        return run.Result!;
    }

    private static CommitResult Commit(ModMenuController controller, bool inSteps)
    {
        if (!inSteps)
            return controller.Commit();
        controller.BeginCommit().Should().BeTrue();
        SpinWait.SpinUntil(() =>
        {
            controller.Update();
            return controller.State != ModMenuState.Committing;
        }, TimeSpan.FromSeconds(60)).Should().BeTrue();
        return controller.LastCommit!;
    }
}
