using System;
using DualFrontier.Application.Modding;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// <see cref="ModIntegrationPipeline.Pause"/>, <see cref="ModIntegrationPipeline.Resume"/> and the refusals
/// of a running pipeline (MOD_OS_ARCHITECTURE section 9.3, no live-tick reload).
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class M71PauseResumeTests
{
    [Fact]
    public void Pipeline_DefaultState_IsRunningFalse()
    {
        // The composition root applies the root mods to a new pipeline without a call of Pause.
        using var h = new ApplyHarness();

        h.Pipeline.IsRunning.Should().BeFalse(
            "fresh ModIntegrationPipeline must be in the paused state by default");
    }

    [Fact]
    public void Pause_SetsIsRunningToFalse()
    {
        using var h = new ApplyHarness();
        h.Pipeline.Resume();

        h.Pipeline.Pause();

        h.Pipeline.IsRunning.Should().BeFalse();
    }

    [Fact]
    public void Resume_SetsIsRunningToTrue()
    {
        using var h = new ApplyHarness();

        h.Pipeline.Resume();

        h.Pipeline.IsRunning.Should().BeTrue();
    }

    [Fact]
    public void Pause_Idempotent_NoThrow()
    {
        using var h = new ApplyHarness();

        Action act = () =>
        {
            h.Pipeline.Pause();
            h.Pipeline.Pause();
        };

        act.Should().NotThrow();
        h.Pipeline.IsRunning.Should().BeFalse();
    }

    [Fact]
    public void Resume_Idempotent_NoThrow()
    {
        using var h = new ApplyHarness();

        Action act = () =>
        {
            h.Pipeline.Resume();
            h.Pipeline.Resume();
        };

        act.Should().NotThrow();
        h.Pipeline.IsRunning.Should().BeTrue();
    }

    [Fact]
    public void Apply_WhenRunning_ThrowsInvalidOperationException_WithCanonicalMessage()
    {
        using var h = new ApplyHarness();
        h.Pipeline.Resume();

        Action act = () => h.Pipeline.Apply(Array.Empty<string>());

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("Pause the scheduler before applying mods");
    }

    [Fact]
    public void Apply_WhenPaused_Succeeds()
    {
        using var h = new ApplyHarness();

        PipelineResult result = h.Pipeline.Apply(Array.Empty<string>());

        result.Success.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.LoadedModIds.Should().BeEmpty();
    }

    [Fact]
    public void Apply_AfterResumeThenPause_Succeeds()
    {
        using var h = new ApplyHarness();
        h.Pipeline.Resume();
        h.Pipeline.Pause();

        PipelineResult result = h.Pipeline.Apply(Array.Empty<string>());

        result.Success.Should().BeTrue();
    }

    [Fact]
    public void UnloadAll_WhenRunning_ThrowsInvalidOperationException_WithCanonicalMessage()
    {
        using var h = new ApplyHarness();
        h.Pipeline.Resume();

        Action act = () => h.Pipeline.UnloadAll();

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("Pause the scheduler before unloading mods");
    }

    [Fact]
    public void UnloadAll_WhenPaused_Succeeds()
    {
        using var h = new ApplyHarness();

        Action act = () => h.Pipeline.UnloadAll();

        act.Should().NotThrow();
    }

    [Fact]
    public void Apply_OnFreshPipelineWithoutPauseResume_DoesNotThrow_RegressionGuard()
    {
        using var h = new ApplyHarness();

        Action act = () => h.Pipeline.Apply(Array.Empty<string>());

        act.Should().NotThrow();
    }
}
