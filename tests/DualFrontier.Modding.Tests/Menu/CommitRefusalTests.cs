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

    [Fact]
    public void AThrowingSeeder_IsAFailedCommit_AndTheSessionStaysOpen()
    {
        using var h = new ApplyHarness();
        h.Add(Failing, api => api.RegisterWorldSeeder(
            _ => throw new InvalidOperationException("deliberate seeder failure")));
        var controller = new ModMenuController(h.Pipeline, new OneMod(Failing));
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

    private sealed class OneMod : IModDiscoverer
    {
        private readonly string _id;

        public OneMod(string id) => _id = id;

        public IReadOnlyList<DiscoveredModInfo> Discover()
            => new[] { new DiscoveredModInfo(_id, new ModManifest { Id = _id, HotReload = true }) };
    }
}
