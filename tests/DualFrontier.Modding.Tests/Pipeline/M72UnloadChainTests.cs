using System;
using System.Collections.Generic;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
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
        var h = Harness.Build();
        h.Pipeline.Resume();

        Action act = () => h.Pipeline.UnloadMod("any.mod.id");

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("Pause the scheduler before unloading mods");
    }

    [Fact]
    public void UnloadMod_OnNonActiveMod_ReturnsEmptyWarnings_NoThrow()
    {
        var h = Harness.Build();

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod("tests.regular.nonexistent");

        warnings.Should().BeEmpty();
    }

    [Fact]
    public void UnloadMod_DropsBusSubscriptions_Step1()
    {
        var h = Harness.Build();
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
        var h = Harness.Build();
        InjectAndApply(h, new ContractPublishingMod());

        h.ContractStore.TryGet<M72TestContract>(out _).Should().BeTrue(
            "the contract must be present immediately after Apply for the test to be meaningful");

        h.Pipeline.UnloadMod(TestModId);

        h.ContractStore.TryGet<M72TestContract>(out M72TestContract? contract).Should().BeFalse(
            "step 2 must revoke the mod's contract registrations");
        contract.Should().BeNull();
    }

    [Fact]
    public void UnloadMod_RemovesSystemsFromRegistry_Step3()
    {
        var h = Harness.Build();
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
        var h = Harness.Build(new CoreSurvivorSystem());
        InjectAndApply(h, new SystemRegisteringMod());

        SchedulerContains<M72TestSystem>(h.Scheduler).Should().BeTrue(
            "the mod's system must be in the scheduler immediately after Apply");
        SchedulerContains<CoreSurvivorSystem>(h.Scheduler).Should().BeTrue();

        h.Pipeline.UnloadMod(TestModId);

        SchedulerContains<M72TestSystem>(h.Scheduler).Should().BeFalse(
            "steps 4–5 must rebuild the scheduler without the mod's systems");
        SchedulerContains<CoreSurvivorSystem>(h.Scheduler).Should().BeTrue(
            "kernel-origin systems must survive a per-mod unload");
    }

    [Fact]
    public void UnloadMod_CallsAlcUnload_Step6()
    {
        var h = Harness.Build();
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
        var h = Harness.Build(throwingContractStore: true);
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
        var h = Harness.Build(throwingContractStore: true);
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
        var h = Harness.Build(throwingContractStore: true);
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
        var h = Harness.Build(throwingContractStore: true);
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
        var h = Harness.Build(new CoreSurvivorSystem());

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadAll();

        warnings.Should().BeEmpty();
        SchedulerContains<CoreSurvivorSystem>(h.Scheduler).Should().BeTrue(
            "with no active mods the scheduler must hold the kernel-only graph");
    }

    [Fact]
    public void UnloadAll_PreservesM71Guard_ThrowsWhenRunning()
    {
        var h = Harness.Build();
        h.Pipeline.Resume();

        Action act = () => h.Pipeline.UnloadAll();

        act.Should().ThrowExactly<InvalidOperationException>()
            .WithMessage("Pause the scheduler before unloading mods");
    }

    // --- Harness ------------------------------------------------------------

    private sealed class Harness
    {
        public ModLoader Loader { get; }
        public ModRegistry Registry { get; }
        public IModContractStore ContractStore { get; }
        public GameServices Services { get; }
        public ParallelSystemScheduler Scheduler { get; }
        public ModIntegrationPipeline Pipeline { get; }

        private Harness(
            ModLoader loader,
            ModRegistry registry,
            IModContractStore contractStore,
            GameServices services,
            ParallelSystemScheduler scheduler,
            ModIntegrationPipeline pipeline)
        {
            Loader = loader;
            Registry = registry;
            ContractStore = contractStore;
            Services = services;
            Scheduler = scheduler;
            Pipeline = pipeline;
        }

        public static Harness Build(params SystemBase[] coreSystems)
            => Build(throwingContractStore: false, coreSystems);

        public static Harness Build(bool throwingContractStore, params SystemBase[] coreSystems)
        {
            var loader = new ModLoader();
            var registry = new ModRegistry();
            registry.SetCoreSystems(coreSystems);
            var validator = new ContractValidator();
            IModContractStore contractStore = throwingContractStore
                ? new ThrowingRevokeAllContractStore(new ModContractStore())
                : new ModContractStore();
            var services = new GameServices();
            using var nativeWorld = new NativeWorld();
            var ticks = new TickScheduler();
            var graph = new DependencyGraph();
            foreach (SystemBase s in coreSystems)
                graph.AddSystem(s);
            graph.Build();
            var scheduler = SchedulerTestFixture.BuildIsolated(graph.GetPhases(), ticks, nativeWorld);
            var pipeline = new ModIntegrationPipeline(
                loader, registry, validator, contractStore, services, scheduler, new ModFaultHandler());
            return new Harness(loader, registry, contractStore, services, scheduler, pipeline);
        }
    }

    private static void InjectAndApply(Harness h, IMod mod, string? modId = null)
    {
        string id = modId ?? TestModId;
        IReadOnlyList<Type> declared = mod is SystemRegisteringMod
            ? new[] { typeof(M72TestSystem) }
            : Array.Empty<Type>();

        var manifest = new ModManifest
        {
            Id = id,
            Name = id,
            Version = "1.0.0",
            Author = "Test",
        };
        var context = new ModLoadContext(id);
        var loaded = new LoadedMod(id, manifest, mod, context, declared);
        h.Loader.RegisterLoaded(loaded);

        PipelineResult result = h.Pipeline.Apply(new[] { id });
        result.Success.Should().BeTrue(
            "the test fixture must apply cleanly so the unload step under test is meaningful " +
            $"(errors: {string.Join("; ", System.Linq.Enumerable.Select(result.Errors, e => e.Message))})");
    }

    private static bool SchedulerContains<T>(ParallelSystemScheduler scheduler) where T : SystemBase
    {
        foreach (SystemPhase phase in scheduler.Phases)
        {
            foreach (SystemBase s in phase.Systems)
            {
                if (s is T) return true;
            }
        }
        return false;
    }

    // --- Test seam: throwing contract store ---------------------------------

    /// <summary>A contract store whose <see cref="RevokeAll"/> always throws.</summary>
    private sealed class ThrowingRevokeAllContractStore : IModContractStore
    {
        private readonly IModContractStore _inner;

        public ThrowingRevokeAllContractStore(IModContractStore inner)
        {
            _inner = inner;
        }

        public void Publish<T>(string modId, T contract) where T : IModContract
            => _inner.Publish<T>(modId, contract);

        public bool TryGet<T>(out T? contract) where T : class, IModContract
            => _inner.TryGet<T>(out contract);

        public void RevokeAll(string modId)
            => throw new InvalidOperationException(
                "Test seam: ThrowingRevokeAllContractStore.RevokeAll always throws.");
    }

    // --- Test fixture mods --------------------------------------------------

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
