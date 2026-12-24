using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Weather;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// A commit that gives the thread back after each step, so that the thread can draw in between. It does the same
/// as the one that does not.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class SteppedCommitTests
{
    private const string Out = "tests.steps.out";
    private const string In = "tests.steps.in";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    [Fact]
    public void ACommitInSteps_AnswersLikeTheOneAtOnce_AndNamesEachStepBeforeIt()
    {
        using MenuHarness inSteps = WithOneToTakeOutAndOneToPutIn();
        using MenuHarness atOnce = WithOneToTakeOutAndOneToPutIn();
        CommitResult expected = atOnce.Controller.Commit();

        var steps = new List<(ModChangeStage, string?)>();
        inSteps.Controller.BeginCommit().Should().BeTrue();
        inSteps.Engine.ActiveIds().Should().Equal([Out], "nothing happens before the first frame has shown it");
        Drive(inSteps.Controller, progress =>
        {
            (ModChangeStage, string?) step = (progress.Step.Stage, progress.Step.ModId);
            if (steps.Count == 0 || steps[^1] != step)
                steps.Add(step);
            progress.Total.Should().Be(2);
        });

        inSteps.Controller.LastCommit.Should().BeEquivalentTo(expected);
        inSteps.Controller.IsEditing.Should().BeFalse();
        inSteps.Engine.Pipeline.IsRunning.Should().BeTrue();
        inSteps.Engine.ActiveIds().Should().Equal(In);
        steps.Should().Equal(
            [
                (ModChangeStage.Checking, null),
                (ModChangeStage.Starting, In),
                (ModChangeStage.Scheduling, null),
                (ModChangeStage.Seeding, In),
                (ModChangeStage.Unloading, Out),
                (ModChangeStage.WaitingForMemory, Out),
            ],
            "nothing is taken out before what comes in has worked");
    }

    /// <summary>The mods are real ones, so their loads and the wait for memory are there as well.</summary>
    [Fact]
    public void RealMods_GoInAndOutInSteps_AndTheirMemoryComesBack()
    {
        using var weather = new WeatherHarness();
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();
        controller.Toggle(WeatherOnDisk.Weather, withOthers: true);
        controller.BeginCommit();
        var loaded = new List<string?>();
        Drive(controller, progress =>
        {
            if (progress.Step.Stage == ModChangeStage.Loading)
                loaded.Add(progress.Step.ModId);
        });
        loaded.Should().Equal(WeatherOnDisk.Contracts, WeatherOnDisk.Weather);
        controller.LastCommit!.NewlyActiveModIds.Should().Equal(WeatherOnDisk.Weather);
        weather.Tick(20);
        WeakReference context = ContextOf(weather);

        controller.BeginEditing();
        controller.Toggle(WeatherOnDisk.Weather);
        controller.BeginCommit();
        Drive(controller, _ => { });

        controller.LastCommit!.Warnings.Should().BeEmpty();
        controller.LastCommit.NewlyInactiveModIds.Should().Equal(WeatherOnDisk.Weather);
        context.IsAlive.Should().BeFalse();
    }

    [Fact]
    public void WhileACommitRuns_NothingElseChangesTheMods()
    {
        using MenuHarness menu = WithOneToTakeOutAndOneToPutIn();
        ModMenuController controller = menu.Controller;
        controller.BeginCommit();
        controller.Update();

        controller.BeginCommit().Should().BeFalse();
        controller.Toggle(In).Should().Be(ToggleResult.Busy);
        controller.Reload(Out).Should().Be(ToggleResult.Busy);
        controller.CanToggle(In).Should().BeFalse();
        controller.Cancel();
        controller.BeginEditing();
        ((Action)(() => controller.Commit())).Should().Throw<InvalidOperationException>();
        ((Action)(() => menu.Engine.Apply())).Should().Throw<InvalidOperationException>();
        ((Action)(() => menu.Engine.Pipeline.UnloadMod(Out))).Should().Throw<InvalidOperationException>();
        ((Action)(() => menu.Engine.Pipeline.UnloadAll())).Should().Throw<InvalidOperationException>();

        controller.State.Should().Be(ModMenuState.Committing);
        Drive(controller, _ => { });
        controller.LastCommit!.Success.Should().BeTrue();
        menu.Engine.Pipeline.Pause();
        menu.Engine.Pipeline.UnloadAll().Should().BeEmpty("the end of the commit lets others in again");
    }

    [Fact]
    public void ARefusedCommitInSteps_LeavesTheSessionOpen()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Out));
        menu.Put(MenuHarness.Manifest(In), _ => throw new InvalidOperationException("deliberate failure"));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Out);
        menu.Controller.Toggle(In);
        menu.Controller.BeginCommit();
        Drive(menu.Controller, _ => { });

        menu.Controller.State.Should().Be(ModMenuState.Editing);
        menu.Controller.LastCommit!.Errors.Should().ContainSingle(error => error.ModId == In);
        menu.Row(In).Change.Should().Be(ModChange.PutIn);
        menu.Engine.Pipeline.IsRunning.Should().BeFalse();
        menu.Engine.ActiveIds().Should().Equal(Out);
    }

    /// <summary>
    /// A mod that is exchanged is loaded and released, so it counts twice, and the count ends at the total. The mods are
    /// real ones: one of memory has no step for its load.
    /// </summary>
    [Fact]
    public void TheProgressOfAReload_CountsTheLoadAndTheRelease()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();
        controller.Reload(WeatherOnDisk.Weather);
        controller.BeginCommit();
        var seen = new List<(ModChangeStage, int)>();

        Drive(controller, progress =>
        {
            progress.Total.Should().Be(2);
            (ModChangeStage, int) at = (progress.Step.Stage, progress.Done);
            if (seen.Count == 0 || seen[^1] != at)
                seen.Add(at);
        });

        controller.LastCommit!.ReloadedModIds.Should().Equal(WeatherOnDisk.Weather);
        seen.Should().Equal(
            (ModChangeStage.Loading, 0), (ModChangeStage.Checking, 1), (ModChangeStage.Starting, 1),
            (ModChangeStage.Scheduling, 1), (ModChangeStage.Unloading, 1), (ModChangeStage.WaitingForMemory, 2));
    }

    /// <summary>
    /// A mod whose memory stays: the steps come back at once and wait for the time of the next one, so the
    /// frames go on, and the commit ends with a warning.
    /// </summary>
    [Fact]
    public void AModThatIsHeld_DoesNotHoldTheFrames()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        object held = weather.Pipeline.GetActiveModForTests(WeatherOnDisk.Weather)!.Context;
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();
        controller.Toggle(WeatherOnDisk.Weather);
        controller.BeginCommit();
        int frames = 0;

        Drive(controller, _ => frames++);

        controller.LastCommit!.Success.Should().BeTrue();
        controller.LastCommit.Warnings.Should().ContainSingle()
            .Which.Kind.Should().Be(ValidationWarningKind.MemoryNotReleased);
        frames.Should().BeGreaterThan(200, "a frame that waited for the memory itself would be one of a hundred");
        GC.KeepAlive(held);
    }

    [Fact]
    public void TheMenuTellsAScreen_WhenItHasToBeLaidOutAgain()
    {
        using MenuHarness menu = WithOneToTakeOutAndOneToPutIn();
        long before = menu.Controller.Revision;
        menu.Controller.GetEditableState();
        menu.Controller.Update();
        menu.Controller.Revision.Should().Be(before);

        menu.Controller.Toggle(In);
        menu.Controller.Revision.Should().BeGreaterThan(before);
        before = menu.Controller.Revision;
        menu.Controller.BeginCommit();
        menu.Controller.Revision.Should().BeGreaterThan(before);
    }

    private static MenuHarness WithOneToTakeOutAndOneToPutIn()
    {
        var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Out));
        menu.Put(
            MenuHarness.Manifest(In, needs: ModDependency.Optional("tests.steps.absent")),
            api => api.RegisterWorldSeeder(_ => { }));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Out).Should().Be(ToggleResult.Toggled);
        menu.Controller.Toggle(In).Should().Be(ToggleResult.Toggled);
        return menu;
    }

    /// <summary>Frames until the commit has ended. Each sees what it does next, as a screen would.</summary>
    private static void Drive(ModMenuController controller, Action<CommitProgress> frame)
    {
        SpinWait.SpinUntil(() =>
        {
            controller.Update();
            if (controller.Progress is not { } progress)
                return true;
            frame(progress);
            Thread.Sleep(1);
            return false;
        }, Patience).Should().BeTrue();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ContextOf(WeatherHarness weather)
        => new(weather.Pipeline.GetActiveModForTests(WeatherOnDisk.Weather)!.Context);
}
