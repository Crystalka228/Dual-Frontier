using System;
using System.IO;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Bus;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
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
        var pipeline = BuildPipeline();
        PipelineResult result = pipeline.Apply(new[]
        {
            M52FixturePaths.BadApiVersion,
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
        var pipeline = BuildPipeline();
        PipelineResult result = pipeline.Apply(new[]
        {
            M52FixturePaths.DepsBadVersion,
            M51FixturePaths.DependedOn,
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
        var pipeline = BuildPipeline();
        PipelineResult result = pipeline.Apply(new[]
        {
            M52FixturePaths.BadApiVersion,
            M52FixturePaths.DependsOnBadApi,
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

    private static ModIntegrationPipeline BuildPipeline()
    {
        var loader = new ModLoader();
        var registry = new ModRegistry();
        registry.SetCoreSystems(Array.Empty<SystemBase>());
        var validator = new ContractValidator();
        var contractStore = new ModContractStore();
        IGameServices services = new GameServices();
        using var nativeWorld = new NativeWorld();
        var ticks = new TickScheduler();
        var graph = new DependencyGraph();
        graph.Build();
        var scheduler = SchedulerTestFixture.BuildIsolated(graph.GetPhases(), ticks, nativeWorld);
        return new ModIntegrationPipeline(
            loader, registry, validator, contractStore, services, scheduler, new ModFaultHandler());
    }
}

internal static class M52FixturePaths
{
    private static readonly string FixturesRoot =
        Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static string BadApiVersion => Path.Combine(FixturesRoot, "Fixture.RegularMod_BadApiVersion");
    public static string DepsBadVersion => Path.Combine(FixturesRoot, "Fixture.RegularMod_DepsBadVersion");
    public static string DependsOnBadApi => Path.Combine(FixturesRoot, "Fixture.RegularMod_DependsOnBadApi");
}
