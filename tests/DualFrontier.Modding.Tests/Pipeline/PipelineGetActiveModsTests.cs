using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Modding;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// <see cref="ModIntegrationPipeline.GetActiveMods"/> is a snapshot: it shows the active set of the moment
/// and does not change afterwards.
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class PipelineGetActiveModsTests
{
    [Fact]
    public void GetActiveMods_OnFreshPipeline_ReturnsEmpty()
    {
        using var h = new ApplyHarness();

        IReadOnlyList<ActiveModInfo> result = h.Pipeline.GetActiveMods();

        result.Should().NotBeNull();
        result.Should().BeEmpty();
    }

    [Fact]
    public void GetActiveMods_AfterApply_ContainsLoadedMod()
    {
        using var h = new ApplyHarness();
        PipelineResult applyResult = h.Apply(AddReloadable(h, "tests.pipread.alpha"));
        applyResult.Success.Should().BeTrue(ApplyHarness.Describe(applyResult));

        IReadOnlyList<ActiveModInfo> result = h.Pipeline.GetActiveMods();

        result.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new
            {
                ModId = "tests.pipread.alpha",
                Manifest = new { Id = "tests.pipread.alpha", HotReload = true },
            });
    }

    [Fact]
    public void GetActiveMods_AfterUnloadMod_NoLongerContainsRemoved()
    {
        using var h = new ApplyHarness();
        string mod = AddReloadable(h, "tests.pipread.beta");
        h.Apply(mod).Success.Should().BeTrue();

        h.Pipeline.UnloadMod(mod);

        h.Pipeline.GetActiveMods().Should().BeEmpty(
            "UnloadMod must remove the mod from the active-set snapshot");
    }

    [Fact]
    public void GetActiveMods_ReturnsFreshList_NotLiveView()
    {
        using var h = new ApplyHarness();
        string a = AddReloadable(h, "tests.pipread.snap.a");
        string b = AddReloadable(h, "tests.pipread.snap.b");
        h.Apply(a).Success.Should().BeTrue();

        IReadOnlyList<ActiveModInfo> captured = h.Pipeline.GetActiveMods();
        captured.Should().HaveCount(1);

        h.Apply(b).Success.Should().BeTrue();

        captured.Should().HaveCount(1,
            "captured list must be a fresh snapshot, not a live view of _activeMods");
        h.Pipeline.GetActiveMods().Should().HaveCount(2,
            "a fresh GetActiveMods call after the second Apply must reflect both mods");
    }

    private static string AddReloadable(ApplyHarness h, string id)
        => h.Add(id, _ => { }, manifest: new ModManifest
        {
            Id = id,
            Name = id,
            Version = "1.0.0",
            HotReload = true,
        });
}
