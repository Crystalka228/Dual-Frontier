using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.ECS;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

public sealed record M72UnloadTestEvent(int Value) : IEvent;

public sealed record M72TestContract(string Marker) : IModContract;

/// <summary>
/// The unload chain of one mod up to the unload of its context, and its best-effort rule: a step
/// that fails becomes a warning, the later steps run, and the mod leaves the active set
/// (MOD_OS_ARCHITECTURE section 9.4, the unload chain).
/// </summary>
[Collection("GameLoopSerial")]
public sealed class M72UnloadChainTests
{
    private const string TestModId = "tests.regular.m72fullsurface";

    [Fact]
    public void UnloadMod_WhenRunning_ThrowsInvalidOperationException_WithCanonicalMessage()
    {
        using var h = new ApplyHarness();
        h.Pipeline.Resume();

        Action act = () => h.Pipeline.UnloadMod("any.mod.id");

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("Pause the scheduler before unloading mods");
    }

    [Fact]
    public void UnloadMod_OnNonActiveMod_ReturnsEmptyWarnings_NoThrow()
    {
        using var h = new ApplyHarness();

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod("tests.regular.nonexistent");

        warnings.Should().BeEmpty();
    }

    [Fact]
    public void UnloadMod_DropsBusSubscriptions_Step1()
    {
        using var h = new ApplyHarness();
        var subscribingMod = new SubscribingMod();
        InjectAndApply(h, subscribingMod);

        h.Pipeline.UnloadMod(TestModId);

        h.Services.Pawns.Publish(new M72UnloadTestEvent(42));
        subscribingMod.HandlerCallCount.Should().Be(0,
            "step 1 must remove the subscription from the bus before the mod is gone");
    }

    [Fact]
    public void UnloadMod_RevokesContracts_Step2()
    {
        using var h = new ApplyHarness();
        InjectAndApply(h, new ContractPublishingMod());

        h.Contracts.TryGet<M72TestContract>(out _).Should().BeTrue(
            "the contract must be present immediately after Apply for the test to be meaningful");

        h.Pipeline.UnloadMod(TestModId);

        h.Contracts.TryGet<M72TestContract>(out M72TestContract? contract).Should().BeFalse(
            "step 2 must revoke the mod's contract registrations");
        contract.Should().BeNull();
    }

    [Fact]
    public void UnloadMod_RemovesSystemsFromRegistry_Step3()
    {
        using var h = new ApplyHarness();
        InjectAndApply(h, new SystemRegisteringMod());

        h.Pipeline.UnloadMod(TestModId);

        foreach (SystemRegistration reg in h.Registry.GetAllSystems())
        {
            reg.ModId.Should().NotBe(TestModId,
                "step 3 must remove every system attributed to the unloaded mod");
        }
    }

    [Fact]
    public void UnloadMod_RebuildsSchedulerWithoutModSystems_Step4_5()
    {
        using var h = new ApplyHarness(new CoreSurvivorSystem());
        InjectAndApply(h, new SystemRegisteringMod());

        h.Schedules<M72TestSystem>().Should().BeTrue(
            "the mod's system must be in the scheduler immediately after Apply");
        h.Schedules<CoreSurvivorSystem>().Should().BeTrue();

        h.Pipeline.UnloadMod(TestModId);

        h.Schedules<M72TestSystem>().Should().BeFalse(
            "steps 4–5 must rebuild the scheduler without the mod's systems");
        h.Schedules<CoreSurvivorSystem>().Should().BeTrue(
            "kernel-origin systems must survive a per-mod unload");
    }

    [Fact]
    public void UnloadMod_CallsAlcUnload_Step6()
    {
        using var h = new ApplyHarness();
        InjectAndApply(h, new ContractPublishingMod());

        h.Loader.GetLoaded().Should().Contain(TestModId);

        h.Pipeline.UnloadMod(TestModId);

        h.Loader.GetLoaded().Should().NotContain(TestModId,
            "step 6 must call ModLoader.UnloadMod which removes the mod from _loaded");
    }

    [Fact]
    public void UnloadMod_Step2Throws_StepsContinueAndWarningCollected()
    {
        // Step 2 is the one a test can break: the contract store is the only collaborator behind an
        // interface.
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        InjectAndApply(h, new SystemRegisteringMod());

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        warnings.Should().ContainSingle(w => w.ModId == TestModId);
        warnings[0].Message.Should().Contain("Unload step 2 failed");
        warnings[0].Message.Should().Contain("MOD_OS_ARCHITECTURE section 9.4");

        foreach (SystemRegistration reg in h.Registry.GetAllSystems())
            reg.ModId.Should().NotBe(TestModId,
                "step 3 must run even after step 2 throws (best-effort)");
        h.Loader.GetLoaded().Should().NotContain(TestModId,
            "step 6 must run even after step 2 throws (best-effort)");
    }

    [Fact]
    public void UnloadMod_StepThrows_ModRemovedFromActiveSet()
    {
        // A second unload that does nothing shows that the mod left the active set.
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        InjectAndApply(h, new SystemRegisteringMod());

        IReadOnlyList<ValidationWarning> first = h.Pipeline.UnloadMod(TestModId);
        first.Should().NotBeEmpty(
            "the test setup must produce at least one step-failure warning");

        IReadOnlyList<ValidationWarning> second = h.Pipeline.UnloadMod(TestModId);
        second.Should().BeEmpty(
            "after the first unload the mod is no longer in _activeMods regardless of step failures");
    }

    [Fact]
    public void UnloadMod_ReturnsWarning_WithModIdAndStepNumber()
    {
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        InjectAndApply(h, new SystemRegisteringMod());

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        ValidationWarning w = warnings.Should().ContainSingle().Subject;
        w.ModId.Should().Be(TestModId);
        w.Message.Should().Contain($"step 2 failed for mod '{TestModId}'");
    }

    [Fact]
    public void UnloadAll_DelegatesToUnloadModForEach_AccumulatesWarnings()
    {
        // Mods without systems: two mods that register one system type cannot be active together.
        using var h = new ApplyHarness(new ApplyHarnessOptions { RevokingContractsFails = true });
        InjectAndApply(h, new EmptyMod(), modId: "tests.regular.m72.alpha");
        InjectAndApply(h, new EmptyMod(), modId: "tests.regular.m72.beta");

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadAll();

        warnings.Should().HaveCount(2,
            "each per-mod chain produces one step-2 warning under the throwing store");
        warnings.Should().Contain(w => w.ModId == "tests.regular.m72.alpha");
        warnings.Should().Contain(w => w.ModId == "tests.regular.m72.beta");
        h.Loader.GetLoaded().Should().BeEmpty(
            "every mod must be removed regardless of step-level failures");
    }

    [Fact]
    public void UnloadAll_OnEmptyActiveSet_RebuildsKernelOnlyScheduler()
    {
        using var h = new ApplyHarness(new CoreSurvivorSystem());

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadAll();

        warnings.Should().BeEmpty();
        h.Schedules<CoreSurvivorSystem>().Should().BeTrue(
            "with no active mods the scheduler must hold the kernel-only graph");
    }

    [Fact]
    public void UnloadAll_PreservesM71Guard_ThrowsWhenRunning()
    {
        using var h = new ApplyHarness();
        h.Pipeline.Resume();

        Action act = () => h.Pipeline.UnloadAll();

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("Pause the scheduler before unloading mods");
    }

    private static void InjectAndApply(ApplyHarness h, IMod mod, string? modId = null)
    {
        string id = modId ?? TestModId;
        IReadOnlyList<Type> declared = mod is SystemRegisteringMod
            ? new[] { typeof(M72TestSystem) }
            : Array.Empty<Type>();

        PipelineResult result = h.Apply(h.Add(id, mod, declared));
        result.Success.Should().BeTrue(
            "the test fixture must apply cleanly so the unload step under test is meaningful " +
            $"(errors: {ApplyHarness.Describe(result)})");
    }

    private sealed class SubscribingMod : IMod
    {
        public int HandlerCallCount;

        public void Initialize(IModApi api)
        {
            api.Subscribe<M72UnloadTestEvent>(_ => HandlerCallCount++);
        }

        public void Unload() { }
    }

    private sealed class ContractPublishingMod : IMod
    {
        public void Initialize(IModApi api)
        {
            api.PublishContract(new M72TestContract("m72-marker"));
        }

        public void Unload() { }
    }

    private sealed class SystemRegisteringMod : IMod
    {
        public void Initialize(IModApi api)
        {
            api.RegisterSystem<M72TestSystem>();
        }

        public void Unload() { }
    }

    private sealed class EmptyMod : IMod
    {
        public void Initialize(IModApi api) { }
        public void Unload() { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(DualFrontier.Contracts.Attributes.TickRates.NORMAL)]
    public sealed class M72TestSystem : SystemBase
    {
        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(DualFrontier.Contracts.Attributes.TickRates.NORMAL)]
    public sealed class CoreSurvivorSystem : SystemBase
    {
        public override void Update(float delta) { }
    }
}
