using System;
using System.IO;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Sharing;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The dependency stage of <see cref="ModIntegrationPipeline.Apply"/> for regular mods that are loaded from
/// disk: cycles, missing dependencies and the load order.
/// </summary>
public sealed class M51PipelineIntegrationTests
{
    [Fact]
    public void Apply_WithRegularModCycle_RejectsBatchWithCyclicDependency()
    {
        // Both mods throw from Initialize, so a cycle that is found too late shows as another error.
        using var h = new ApplyHarness();
        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.CyclicA,
            TestModPaths.CyclicB,
        });

        result.Success.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.CyclicDependency &&
            e.ModId == "tests.regular.cyca");
        result.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.CyclicDependency &&
            e.ModId == "tests.regular.cycb");
        result.Errors.Should().NotContain(
            e => e.Message.Contains("threw during Initialize"),
            "pass [0.6] must reject the batch before pass 2 reaches IMod.Initialize");
        result.LoadedModIds.Should().BeEmpty();
        result.FailedModIds.Should().Contain("tests.regular.cyca")
            .And.Contain("tests.regular.cycb");
    }

    [Fact]
    public void Apply_WithMissingRequiredDep_RejectsBatchWithMissingDependency()
    {
        using var h = new ApplyHarness();
        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.MissingRequired,
        });

        result.Success.Should().BeFalse();
        ValidationError err = result.Errors.Should().ContainSingle(e =>
            e.Kind == ValidationErrorKind.MissingDependency &&
            e.ModId == "tests.regular.missreq").Subject;
        err.Message.Should().Contain("tests.regular.absent",
            "the diagnostic must name the missing dependency");
        result.LoadedModIds.Should().BeEmpty();
    }

    [Fact]
    public void Apply_WithMissingOptionalDep_LoadsSuccessfullyWithWarning()
    {
        using var h = new ApplyHarness();
        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.MissingOptional,
        });

        result.Success.Should().BeTrue(
            "an optional missing dependency must not block the apply");
        result.LoadedModIds.Should().ContainSingle()
            .Which.Should().Be("tests.regular.missopt");
        ValidationWarning w = result.Warnings.Should().ContainSingle(x =>
            x.ModId == "tests.regular.missopt").Subject;
        w.Message.Should().Contain("tests.regular.absent");
        w.Message.Should().Contain("Optional");
    }

    [Fact]
    public void Apply_WithSatisfiedDeps_LoadsInTopologicalOrder()
    {
        // LoadedModIds is in the order of the load.
        using var h = new ApplyHarness();
        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.DependsOnAnother,  // input order intentionally NOT topological
            TestModPaths.DependedOn,
        });

        result.Success.Should().BeTrue();
        result.LoadedModIds.Should().HaveCount(2);
        result.LoadedModIds[0].Should().Be("tests.regular.dependedon",
            "the dependency target must load first");
        result.LoadedModIds[1].Should().Be("tests.regular.dependson",
            "the dependent must load after its dependency");
        result.Warnings.Should().BeEmpty(
            "no advisories expected when every required dep is present");
    }
}
