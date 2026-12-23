using System;
using System.Collections.Generic;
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
    private const string PutBack = "tests.commit.put-back";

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
    /// A commit unloads before it applies, so a refused one has already changed the active set.
    /// </summary>
    [Fact]
    public void AModThatARefusedCommitUnloaded_CanBePutBack()
    {
        using var h = new ApplyHarness();
        ModManifest manifest = Mods.Manifest(PutBack);
        h.Add(PutBack, _ => { }, manifest: manifest);
        h.Apply(PutBack).Success.Should().BeTrue();
        h.Add(Failing, _ => throw new InvalidOperationException("deliberate failure"));
        var controller = new ModMenuController(h.Pipeline, new Mods(Failing, PutBack));
        controller.BeginEditing();
        controller.Toggle(PutBack);
        controller.Toggle(Failing);
        controller.Commit().Success.Should().BeFalse();

        EditableModInfo row = controller.GetEditableState().Should().ContainSingle(r => r.ModId == PutBack).Subject;
        row.IsCurrentlyActive.Should().BeFalse();

        h.Add(PutBack, _ => { }, manifest: manifest);
        controller.Toggle(Failing);
        controller.Toggle(PutBack);
        CommitResult second = controller.Commit();

        second.Success.Should().BeTrue();
        second.NewlyActiveModIds.Should().Equal(PutBack);
        h.ActiveIds().Should().Equal(PutBack);
    }

    private sealed class Mods : IModDiscoverer
    {
        private readonly string[] _ids;

        public Mods(params string[] ids) => _ids = ids;

        public static ModManifest Manifest(string id)
            => new() { Id = id, Name = id, Version = "1.0.0", HotReload = true };

        public IReadOnlyList<DiscoveredModInfo> Discover()
            => Array.ConvertAll(_ids, id => new DiscoveredModInfo(id, Manifest(id)));
    }
}
