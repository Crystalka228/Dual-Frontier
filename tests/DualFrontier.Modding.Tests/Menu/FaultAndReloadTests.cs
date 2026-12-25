using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Weather;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// The menu and a mod at fault, which the next commit takes out (MOD_OS_ARCHITECTURE section 9.5, the fault path),
/// and the reload of a mod in one session (section 9.2, hot reload through the menu).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class FaultAndReloadTests
{
    private const string Mod = "tests.fault.mod";
    private const string Other = "tests.fault.other";

    [Fact]
    public void AModAtFault_IsTakenOutByACommitThatPutsNothingIn_AndTheResultSaysSo()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod), MenuHarness.Manifest(Other));
        menu.Fault(Mod);
        menu.Controller.BeginEditing();

        EditableModInfo row = menu.Row(Mod);
        row.IsCurrentlyActive.Should().BeTrue();
        row.IsPendingActive.Should().BeFalse("it leaves whatever the player does");
        row.Change.Should().Be(ModChange.TakeOut);
        row.Fault!.First.Text.Should().Be("deliberate fault");
        CommitResult result = menu.Controller.Commit();

        result.Success.Should().BeTrue();
        result.UnloadedAtFault.Should().Equal(Mod);
        result.NewlyInactiveModIds.Should().Equal(Mod);
        menu.Engine.ActiveIds().Should().Equal(Other);

        menu.Controller.BeginEditing();
        menu.Row(Mod).Fault!.IsCounted.Should().BeFalse("the player still wants to know why it left");
    }

    [Fact]
    public void AnApplyThatUnloadsAModAtFault_SaysSo_AlsoWhenItRefusesTheBatch()
    {
        using var h = new ApplyHarness();
        h.Apply(h.Add(Mod, _ => { }), h.Add(Other, _ => { })).Success.Should().BeTrue();
        h.Faults.ReportFault(Faults.Report(Mod, "boom"));
        PipelineResult accepted = h.Apply(h.Add("tests.fault.new", _ => { }));
        h.Faults.ReportFault(Faults.Report(Other, "boom"));
        PipelineResult refused = h.Apply(h.Add("tests.fault.bad", _ => throw new InvalidOperationException()));

        accepted.UnloadedAtFault.Should().Equal(Mod);
        refused.Success.Should().BeFalse();
        refused.UnloadedAtFault.Should().Equal(Other);
    }

    /// <summary>A mod can fault in its own handler while another one is unloaded, after the menu was opened.</summary>
    [Fact]
    public void AModThatFaultsAfterTheMenuOpened_LeavesWithTheSameCommit()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod), MenuHarness.Manifest(Other));
        menu.Controller.BeginEditing();
        menu.Fault(Mod);

        CommitResult result = menu.Controller.Commit();

        result.UnloadedAtFault.Should().Equal(Mod);
        result.NewlyInactiveModIds.Should().Equal(Mod);
        menu.Engine.ActiveIds().Should().Equal(Other);
    }

    [Fact]
    public void AModAtFaultWithoutHotReload_LeavesAndDoesNotComeBack()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod, hotReload: false));
        menu.Fault(Mod);
        menu.Controller.BeginEditing();
        menu.Row(Mod).Switch.Obstacles.Should().Equal(
            new SwitchObstacle(SwitchObstacleKind.AtFault), new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.RejectedHotReloadDisabled);
        menu.Controller.Commit().UnloadedAtFault.Should().Equal(Mod);

        menu.Controller.BeginEditing();

        menu.Row(Mod).Switch.Obstacles.Should().Equal(new SwitchObstacle(SwitchObstacleKind.NeedsRestart));
        menu.Controller.Toggle(Mod).Should().Be(ToggleResult.RejectedHotReloadDisabled);
    }

    /// <summary>The fault of the first load must not follow the mod into the second one.</summary>
    [Fact]
    public void AModAtFaultThatIsChosenAgain_IsLoadedAnew()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        weather.Pipeline.GetFaultHandlerForTests().ReportFault(Faults.Report(WeatherOnDisk.Weather, "boom"));
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();

        controller.Toggle(WeatherOnDisk.Weather).Should().Be(ToggleResult.Toggled);
        CommitResult result = controller.Commit();

        result.Success.Should().BeTrue();
        result.UnloadedAtFault.Should().Equal(WeatherOnDisk.Weather);
        result.ReloadedModIds.Should().Equal(WeatherOnDisk.Weather);
        result.NewlyInactiveModIds.Should().BeEmpty();
        controller.BeginEditing();
        controller.GetEditableState().Single(row => row.ModId == WeatherOnDisk.Weather).Fault.Should().BeNull();
    }

    /// <summary>The mod is a real one: a reload is another load context, and the first one goes behind the commit.</summary>
    [Fact]
    public void AReload_LoadsBesideAndThenReleasesTheOldVersion()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        WeakReference before = ContextOf(weather);
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();

        controller.Reload(WeatherOnDisk.Weather).Should().Be(ToggleResult.Toggled);
        controller.GetEditableState().Single(row => row.ModId == WeatherOnDisk.Weather).Change.Should().Be(ModChange.Reload);
        CommitResult result = controller.Commit();

        result.Success.Should().BeTrue();
        result.Warnings.Should().BeEmpty();
        result.ReloadedModIds.Should().Equal(WeatherOnDisk.Weather);
        result.NewlyActiveModIds.Should().BeEmpty();
        result.NewlyInactiveModIds.Should().BeEmpty();
        before.IsAlive.Should().BeFalse();
        weather.Pipeline.GetActiveMods().Should().ContainSingle();
        weather.Tick(20);
    }

    /// <summary>The apply itself takes the mod out, and what it keeps for a refusal must not hold it.</summary>
    [Fact]
    public void AnApplyThatUnloadsAModAtFault_GetsItsMemoryBack()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        weather.Tick(5);
        WeakReference context = ContextOf(weather);
        weather.Pipeline.GetFaultHandlerForTests().ReportFault(Faults.Report(WeatherOnDisk.Weather, "boom"));

        PipelineResult result = weather.Pipeline.Apply(Array.Empty<string>());

        result.UnloadedAtFault.Should().Equal(WeatherOnDisk.Weather);
        result.Warnings.Should().BeEmpty();
        context.IsAlive.Should().BeFalse();
    }

    [Fact]
    public void AModThatFaultsAfterTheMenuOpened_GivesItsMemoryBack()
    {
        using var weather = new WeatherHarness();
        weather.ApplyWeatherPair().Success.Should().BeTrue();
        weather.Tick(5);
        WeakReference context = ContextOf(weather);
        var controller = new ModMenuController(weather.Pipeline, new WeatherOnDisk());
        controller.BeginEditing();
        weather.Pipeline.GetFaultHandlerForTests().ReportFault(Faults.Report(WeatherOnDisk.Weather, "boom"));

        CommitResult result = controller.Commit();

        result.UnloadedAtFault.Should().Equal(WeatherOnDisk.Weather);
        result.Warnings.Should().BeEmpty();
        context.IsAlive.Should().BeFalse();
    }

    [Fact]
    public void AReloadMarkedTwice_IsNone_AndSoIsAModTakenOutAndPutBack()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod));
        menu.Controller.BeginEditing();

        menu.Controller.Reload(Mod);
        menu.Controller.Reload(Mod);
        menu.Controller.Toggle(Mod);
        menu.Controller.Toggle(Mod);

        menu.Row(Mod).Change.Should().Be(ModChange.None);
        menu.Controller.Commit().ReloadedModIds.Should().BeEmpty();
    }

    /// <summary>
    /// The version that runs goes on, and the player still wants the other one: the mark stays, and the next commit
    /// tries again.
    /// </summary>
    [Fact]
    public void AReloadThatIsRefused_LeavesTheOldVersionRunning()
    {
        using var menu = new MenuHarness();
        int signals = 0;
        menu.Put(MenuHarness.Manifest(Mod), api => api.Subscribe<Signal>(_ => signals++));
        menu.Engine.Apply(Mod).Success.Should().BeTrue();
        IMod running = menu.Engine.Pipeline.GetActiveModForTests(Mod)!.Instance;
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Mod);

        // The disk has the manifest and the code is gone, so the load fails.
        CommitResult refused = menu.Controller.Commit();

        refused.Success.Should().BeFalse();
        refused.ReloadedModIds.Should().BeEmpty();
        refused.NewlyInactiveModIds.Should().BeEmpty();
        refused.UnloadedAtFault.Should().BeEmpty();
        refused.WorldMayHaveChanged.Should().BeFalse();
        menu.Engine.ActiveIds().Should().Equal(Mod);
        menu.Engine.Pipeline.GetActiveModForTests(Mod)!.Instance.Should().BeSameAs(running);
        menu.Engine.Services.Pawns.Publish(new Signal());
        signals.Should().Be(1);
        menu.Row(Mod).Change.Should().Be(ModChange.Reload);

        menu.PutVersion(MenuHarness.Manifest(Mod, version: "2.0.0"));
        CommitResult accepted = menu.Controller.Commit();
        accepted.ReloadedModIds.Should().Equal(Mod);
        accepted.NewlyActiveModIds.Should().BeEmpty();
        accepted.NewlyInactiveModIds.Should().BeEmpty();
        menu.Engine.Pipeline.GetActiveMods().Should().ContainSingle().Which.Manifest.Version.Should().Be("2.0.0");
        menu.Engine.Services.Pawns.Publish(new Signal());
        signals.Should().Be(1, "the handlers of the version before it have left with it");
    }

    /// <summary>The menu says it to the player, because no refusal takes it back.</summary>
    [Fact]
    public void ACommitThatIsRefusedAfterTheStart_SaysThatTheWorldMayHaveChanged()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod));
        menu.PutVersion(
            MenuHarness.Manifest(Mod),
            api => api.RegisterWorldSeeder(_ => throw new InvalidOperationException("deliberate seeder failure")));
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Mod);

        CommitResult refused = menu.Controller.Commit();

        refused.Success.Should().BeFalse();
        refused.WorldMayHaveChanged.Should().BeTrue();
        menu.Engine.ActiveIds().Should().Equal(Mod);
    }

    /// <summary>
    /// A mod at fault is not kept beside its new version: it leaves whatever becomes of that, and can be put in again.
    /// </summary>
    [Fact]
    public void AModAtFault_WhoseNewVersionIsRefused_IsOut_AndCanBePutInAgain()
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod), MenuHarness.Manifest(Other));
        menu.Fault(Mod);
        menu.PutVersion(MenuHarness.Manifest(Mod), _ => throw new InvalidOperationException("deliberate failure"));
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(Mod);

        CommitResult refused = menu.Controller.Commit();

        refused.Success.Should().BeFalse();
        refused.NewlyInactiveModIds.Should().Equal(Mod);
        refused.UnloadedAtFault.Should().Equal(Mod);
        menu.Engine.ActiveIds().Should().Equal(Other);
        menu.Row(Mod).Change.Should().Be(ModChange.PutIn);
        menu.PutCode(MenuHarness.Manifest(Mod));
        menu.Controller.Commit().NewlyActiveModIds.Should().Equal(Mod);
    }

    /// <summary>
    /// The provider faults while the new version of its user starts, and only a restart brings it back. The new version
    /// cannot come in without it; the one that runs has done without it since then, and goes on.
    /// </summary>
    [Fact]
    public void AReloadWhoseProviderCannotComeBack_LosesItsMark_AndTheModStays()
    {
        using var menu = new MenuHarness();
        StartWithAProviderThatFaultsWhileAnotherModStarts(menu, providerCanComeBack: false);
        menu.Controller.BeginEditing();
        menu.Controller.Reload(Mod).Should().Be(ToggleResult.Toggled);

        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Engine.Pipeline.GetModsAtFault().Should().Equal(Other);
        menu.Row(Mod).Change.Should().Be(ModChange.None);
        menu.Row(Mod).IsPendingActive.Should().BeTrue();
        menu.Row(Other).Change.Should().Be(ModChange.TakeOut);
        CommitResult next = menu.Controller.Commit();
        next.Success.Should().BeTrue();
        next.NewlyInactiveModIds.Should().Equal(Other);
        menu.Engine.ActiveIds().Should().Equal(Mod);
    }

    /// <summary>A provider that can come back stays chosen, and then the next commit loads it anew with those that hold it.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AModThatFaultsInARefusedCommit_ComesBackWithThoseThatNameIt_OrNotAtAll(bool theyMayBeReloaded)
    {
        const string New = "tests.fault.new";
        using var menu = new MenuHarness();
        StartWithAProviderThatFaultsWhileAnotherModStarts(menu, providerCanComeBack: true, theyMayBeReloaded);
        menu.Put(MenuHarness.Manifest(New), FaultsTheProviderAndThrows);
        menu.Controller.BeginEditing();
        menu.Controller.Toggle(New).Should().Be(ToggleResult.Toggled);

        menu.Controller.Commit().Success.Should().BeFalse();

        menu.Engine.Pipeline.GetModsAtFault().Should().Equal(Other);
        menu.Row(New).Change.Should().Be(ModChange.PutIn);
        menu.Row(Other).Change.Should().Be(theyMayBeReloaded ? ModChange.Reload : ModChange.TakeOut);
        menu.Row(Mod).Change.Should().Be(theyMayBeReloaded ? ModChange.Reload : ModChange.None);
    }

    private static void StartWithAProviderThatFaultsWhileAnotherModStarts(
        MenuHarness menu, bool providerCanComeBack, bool userMayBeReloaded = true)
    {
        ModManifest user = MenuHarness.Manifest(Mod, userMayBeReloaded, needs: ModDependency.Required(Other));
        menu.Put(
            MenuHarness.Manifest(Other, providerCanComeBack),
            api => api.Subscribe<Signal>(_ => throw new InvalidOperationException("deliberate handler fault")));
        menu.Put(user);
        menu.Engine.Apply(Other, Mod).Success.Should().BeTrue();
        if (userMayBeReloaded)
            menu.PutVersion(user, FaultsTheProviderAndThrows);
    }

    private static void FaultsTheProviderAndThrows(IModApi api)
    {
        api.Publish(new Signal());
        throw new InvalidOperationException("deliberate failure");
    }

    public static TheoryData<Exception> DiskFailures => new()
    {
        new IOException("the disk is gone"),
        new UnauthorizedAccessException("not yours"),
    };

    [Theory]
    [MemberData(nameof(DiskFailures))]
    public void ADiskThatCannotBeRead_OpensNoSession_AndTheNextTryDoes(Exception failure)
    {
        using var menu = new MenuHarness();
        menu.Start(MenuHarness.Manifest(Mod));
        menu.Engine.Pipeline.Resume();
        menu.DiskFailure = failure;

        menu.Controller.BeginEditing();

        menu.Controller.State.Should().Be(ModMenuState.Closed);
        menu.Controller.OpenFailure.Should().Contain(failure.Message);
        menu.Engine.Pipeline.IsRunning.Should().BeTrue("no session has begun, so nothing may have been let go of");

        menu.DiskFailure = null;
        menu.Controller.BeginEditing();
        menu.Controller.State.Should().Be(ModMenuState.Editing);
        menu.Controller.OpenFailure.Should().BeNull();
    }

    private sealed record Signal : IEvent;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ContextOf(WeatherHarness weather)
        => new(weather.Pipeline.GetActiveModForTests(WeatherOnDisk.Weather)!.Context);
}
