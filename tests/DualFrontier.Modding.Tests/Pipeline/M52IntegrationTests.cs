using System;
using System.IO;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Modding.Tests.Sharing;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The two version refusals of the validator, for mods that are loaded from disk by
/// <see cref="ModIntegrationPipeline.Apply"/> (MOD_OS_ARCHITECTURE section 7, three SemVer axes).
/// </summary>
public sealed class M52IntegrationTests
{
    private const string KernelAxis = "MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 1";
    private const string InterModAxis = "MOD_OS_ARCHITECTURE section 7, three SemVer axes: axis 3";

    [Fact]
    public void Apply_WithIncompatibleApiVersion_RejectsBatchWithIncompatibleVersion()
    {
        using var h = new ApplyHarness();
        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.BadApiVersion,
        });

        result.Success.Should().BeFalse();
        ValidationError err = result.Errors.Should().ContainSingle(e =>
            e.Kind == ValidationErrorKind.IncompatibleVersion &&
            e.ModId == "tests.regular.badapi").Subject;
        err.Message.Should().Contain(KernelAxis);
        result.LoadedModIds.Should().BeEmpty();
    }

    [Fact]
    public void Apply_WithIncompatibleDepVersion_RejectsBatchWithIncompatibleVersion()
    {
        using var h = new ApplyHarness();
        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.DepsBadVersion,
            TestModPaths.DependedOn,
        });

        result.Success.Should().BeFalse();
        ValidationError err = result.Errors.Should().ContainSingle(e =>
            e.Kind == ValidationErrorKind.IncompatibleVersion &&
            e.ModId == "tests.regular.depsbadver").Subject;
        err.Message.Should().Contain("tests.regular.dependedon",
            "the diagnostic must name the provider mod");
        err.Message.Should().Contain(InterModAxis);
        result.LoadedModIds.Should().BeEmpty();
    }

    [Fact]
    public void Apply_WithCascadeFailure_SurfacesBothErrors()
    {
        // The provider is refused for its own reason, and the dependent's constraint on it fails
        // too. The author sees both at once.
        using var h = new ApplyHarness();
        PipelineResult result = h.Pipeline.Apply(new[]
        {
            TestModPaths.BadApiVersion,
            TestModPaths.DependsOnBadApi,
        });

        result.Success.Should().BeFalse();
        result.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.IncompatibleVersion &&
            e.ModId == "tests.regular.badapi" &&
            e.Message.Contains(KernelAxis));
        result.Errors.Should().Contain(e =>
            e.Kind == ValidationErrorKind.IncompatibleVersion &&
            e.ModId == "tests.regular.donbadapi" &&
            e.Message.Contains(InterModAxis));
        result.LoadedModIds.Should().BeEmpty();
    }
}
