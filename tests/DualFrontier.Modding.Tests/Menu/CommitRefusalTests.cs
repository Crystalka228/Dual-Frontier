using System;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Menu;

/// <summary>
/// <see cref="ModMenuController.Commit"/> answers with a result. A mod that throws after its load
/// must not take the controller out of step with the pipeline: the session stays open and the
/// simulation paused, so that the player can take the mod out and commit again.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class CommitRefusalTests
{
    private const string Failing = "tests.commit.failing";
    private const string TakenOut = "tests.commit.takenout";

    [Fact]
    public void AThrowingSeeder_IsAFailedCommit_AndTheSessionStaysOpen()
    {
        using var h = new ApplyHarness();
        h.Add(Failing, api => api.RegisterWorldSeeder(
            _ => throw new InvalidOperationException("deliberate seeder failure")));
        var controller = new ModMenuController(h.Pipeline, new Mods(Failing));
        controller.BeginEditing();
        controller.Toggle(Failing).Should().Be(ToggleResult.Toggled);

        CommitResult result = controller.Commit();

        result.Success.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.ModId == Failing);
        controller.IsEditing.Should().BeTrue();
        h.Pipeline.IsRunning.Should().BeFalse();
        h.ActiveIds().Should().BeEmpty();

        controller.Toggle(Failing);
        controller.Commit().Success.Should().BeTrue();
        h.Pipeline.IsRunning.Should().BeTrue();
    }

    /// <summary>
    /// What leaves goes behind the commit, so a refused one has not touched it. The player gives up the mod that was
    /// refused, and the rest of his choice comes true.
    /// </summary>
    [Fact]
    public void ARefusedCommit_LeavesWhatWasToBeTakenOut()
    {
        using var h = new ApplyHarness();
        h.Add(TakenOut, _ => { }, manifest: Mods.Manifest(TakenOut));
        h.Apply(TakenOut).Success.Should().BeTrue();
        h.Add(Failing, _ => throw new InvalidOperationException("deliberate failure"));
        var controller = new ModMenuController(h.Pipeline, new Mods(Failing, TakenOut));
        controller.BeginEditing();
        controller.Toggle(TakenOut);
        controller.Toggle(Failing);

        CommitResult first = controller.Commit();

        first.Success.Should().BeFalse();
        first.NewlyInactiveModIds.Should().BeEmpty();
        EditableModInfo row = controller.GetEditableState().Should().ContainSingle(r => r.ModId == TakenOut).Subject;
        row.IsCurrentlyActive.Should().BeTrue();
        row.Change.Should().Be(ModChange.TakeOut);

        controller.Toggle(Failing);
        CommitResult second = controller.Commit();

        second.Success.Should().BeTrue();
        second.NewlyInactiveModIds.Should().Equal(TakenOut);
        h.ActiveIds().Should().BeEmpty();
    }

    /// <summary>
    /// A commit that only takes out is no apply, so nothing refuses it (MOD_OS_ARCHITECTURE section 9.2, hot reload
    /// through the menu). Otherwise the player could never take out a mod whose replaced core system is broken.
    /// </summary>
    [Fact]
    public void AModLeaves_AlsoWhenTheCoreSystemItReplacedCannotComeBack()
    {
        using var h = new ApplyHarness();
        h.Registry.SetCoreSystems([new ApplyAgainstActiveModsTests.ThrowingBridge()]);
        var replacing = new ModManifest
        {
            Id = TakenOut, Name = TakenOut, Version = "1.0.0", HotReload = true,
            Replaces = [typeof(ApplyAgainstActiveModsTests.ThrowingBridge).FullName!],
        };
        h.Apply(h.Add(TakenOut, _ => { }, manifest: replacing)).Success.Should().BeTrue();
        var controller = new ModMenuController(h.Pipeline, new Mods(TakenOut));
        controller.BeginEditing();
        controller.Toggle(TakenOut).Should().Be(ToggleResult.Toggled);

        CommitResult result = controller.Commit();

        result.Success.Should().BeTrue();
        result.NewlyInactiveModIds.Should().Equal(TakenOut);
        h.ActiveIds().Should().BeEmpty();
    }

    [Fact]
    public void ACommitThatIsGivenUp_SaysWhatWentWrong()
    {
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        h.Add(Failing, _ => { }, manifest: Mods.Manifest(Failing));
        var controller = new ModMenuController(h.Pipeline, new Mods(Failing));
        controller.BeginEditing();
        controller.Toggle(Failing);
        controller.BeginCommit();
        for (int frame = 0; frame < 20 && controller.Progress?.Step.Stage != ModChangeStage.Scheduling; frame++)
            controller.Update();
        controller.Progress!.Value.Step.Stage.Should().Be(ModChangeStage.Scheduling, "the mod has started and is not in yet");

        controller.Abandon().Should().Contain(warning => warning.Kind == ValidationWarningKind.UnloadIncomplete);
    }

    private sealed class Mods : IModDiscoverer
    {
        private readonly string[] _ids;

        public Mods(params string[] ids) => _ids = ids;

        public static ModManifest Manifest(string id)
            => new() { Id = id, Name = id, Version = "1.0.0", HotReload = true };

        public ModDiscovery Discover()
            => ModDiscovery.Of(Array.ConvertAll(_ids, id => new DiscoveredModInfo(id, Manifest(id))));
    }
}
