using System;
using System.Linq;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Modding.Tests.Pipeline;
using DualFrontier.Modding.Tests.Sharing;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Sdk;

[SystemAccess(reads: new Type[0], writes: new Type[0])]
[TickRate(TickRates.NORMAL)]
public sealed class DisposeRecordingSdkSystem : ISimulationSystem
{
    public static int DisposedCount;
    public static void Reset() => DisposedCount = 0;
    public void Initialize(ISystemContext context) { }
    public void Tick(ISystemContext context) { }
    public void OnDispose() => DisposedCount++;
}

/// <summary>
/// Systems written against the SDK in the real wiring: OnDispose fires when the mod leaves, and the
/// reference mod loads through <see cref="ModIntegrationPipeline.Apply"/> with an API its context can find.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class SdkPipelineTests
{
    [Fact]
    public void SdkSystem_Unload_FiresOnDispose_ThroughSubSchedulerTeardown()
    {
        DisposeRecordingSdkSystem.Reset();
        var registry = new ModRegistry();

        registry.RegisterSystem("test.dispose.mod", typeof(DisposeRecordingSdkSystem));

        registry.RemoveSubScheduler("test.dispose.mod").Should().BeTrue(
            "registration must populate the mod's sub-scheduler (previously done only in tests)");
        DisposeRecordingSdkSystem.DisposedCount.Should().Be(1,
            "RemoveSubScheduler.Teardown must dispose the adapter, firing ISimulationSystem.OnDispose");
    }

    [Fact]
    public void ExampleMod_LoadsAndRegistersApi_ThroughPipeline()
    {
        using var h = new ApplyHarness();

        PipelineResult result = h.Apply(TestModPaths.Of("DualFrontier.Mod.Example"));

        result.Success.Should().BeTrue(
            "the Contracts-only reference mod (component + ISimulationSystem, no mod-defined event) must load; " +
            $"errors: {string.Join("; ", result.Errors.Select(e => $"{e.Kind}:{e.Message}"))}");
        result.Errors.Should().NotContain(e => e.Kind == ValidationErrorKind.ContractTypeInRegularMod,
            "the reference mod no longer defines its own event, so Phase E must not reject it");
        h.Registry.GetModApi("dualfrontier.example").Should().NotBeNull(
            "the pipeline must register the mod's API so an SDK ISimulationSystem's ISystemContext resolves it");
    }
}
