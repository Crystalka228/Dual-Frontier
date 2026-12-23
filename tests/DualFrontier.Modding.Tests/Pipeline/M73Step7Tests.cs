using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Bus;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Fixtures;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// Step 7 of <see cref="ModIntegrationPipeline.UnloadMod"/>: it waits for the load context of the mod
/// to be collected and warns when it is not (MOD_OS_ARCHITECTURE section 9.4, the unload chain). The
/// release of a mod loaded from disk is covered in <c>M73Phase2DebtTests</c>.
/// </summary>
// The unload calls a native primitive that is one for the process and refuses concurrent callers, so
// the suites that unload mods run one after the other.
[Collection("GameLoopSerial")]
public sealed class M73Step7Tests
{
    private const string TestModId = "tests.regular.m73step7";

    [Fact]
    public void UnloadMod_Step7_HappyPath_NoTimeoutWarning()
    {
        var h = Harness.Build();
        InjectAndApply(h, new EmptyMod());

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        warnings.Should().BeEmpty(
            "an empty in-memory ALC must release inside the 10 s spin and emit no ModUnloadTimeout warning");
    }

    [Fact]
    public void UnloadMod_Step7_TimeoutPath_EmitsModUnloadTimeoutWarning()
    {
        // The reference held here is what a leak looks like to step 7.
        var h = Harness.Build();
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        warnings.Should().ContainSingle(
            "every other step succeeds for an EmptyMod");
        warnings[0].Message.Should().Contain("ModUnloadTimeout");
        GC.KeepAlive(alcRetainer);
    }

    [Fact]
    public void UnloadMod_Step7_TimeoutWarning_HasCanonicalShape()
    {
        var h = Harness.Build();
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        ValidationWarning w = warnings.Should().ContainSingle().Subject;
        w.ModId.Should().Be(TestModId);
        w.Message.Should().Contain("ModUnloadTimeout",
            "this word tells a leaked reference from a step that failed");
        w.Message.Should().Contain(TestModId,
            "the warning must name the offending mod by id");
        w.Message.Should().Contain("MOD_OS_ARCHITECTURE section 9.4, the unload chain: step 7");
        w.Message.Should().Contain("10000 ms",
            "the warning must record how long step 7 waited");
        GC.KeepAlive(alcRetainer);
    }

    [Fact]
    public void UnloadMod_Step7_AfterEarlierStepFailure_StillRunsAndTimesOut()
    {
        // Step 2 throws and the held context makes step 7 time out, so both leave their warning.
        var h = Harness.Build(throwingContractStore: true);
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> warnings = h.Pipeline.UnloadMod(TestModId);

        warnings.Should().HaveCount(2,
            "one warning for the throw of step 2 and one for the timeout of step 7");
        warnings.Should().Contain(w => w.Message.Contains("step 2 failed"),
            "step 2 failure must surface even though step 7 also times out");
        warnings.Should().Contain(w => w.Message.Contains("ModUnloadTimeout"),
            "step 7 must run whatever the earlier steps did");
        GC.KeepAlive(alcRetainer);
    }

    [Fact]
    public void UnloadMod_Step7_Timeout_ModRemovedFromActiveSet_OnRetryReturnsEmpty()
    {
        var h = Harness.Build();
        InjectAndApply(h, new EmptyMod());
        object alcRetainer = CaptureContextAndDropMod(h.Pipeline, TestModId);

        IReadOnlyList<ValidationWarning> first = h.Pipeline.UnloadMod(TestModId);
        first.Should().NotBeEmpty(
            "the test setup must produce at least one ModUnloadTimeout warning on the first call");
        first[0].Message.Should().Contain("ModUnloadTimeout");

        IReadOnlyList<ValidationWarning> second = h.Pipeline.UnloadMod(TestModId);

        second.Should().BeEmpty(
            "after the first unload the mod is no longer in _activeMods regardless of step 7 timeout");
        GC.KeepAlive(alcRetainer);
    }

    // --- Test helpers -----------------------------------------------------

    /// <summary>
    /// Returns the load context of an active mod, to be kept alive with
    /// <see cref="GC.KeepAlive(object)"/> until the end of the test. Not inlined, so that the context is
    /// all the caller's frame holds of the mod.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object CaptureContextAndDropMod(
        ModIntegrationPipeline pipeline,
        string modId)
    {
        LoadedMod loaded = pipeline.GetActiveModForTests(modId)
            ?? throw new InvalidOperationException(
                $"GetActiveModForTests returned null for '{modId}'; the test fixture did not apply.");
        return loaded.Context;
    }

    // --- Harness ----------------------------------------------------------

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

        public static Harness Build(bool throwingContractStore = false)
        {
            var loader = new ModLoader();
            var registry = new ModRegistry();
            registry.SetCoreSystems(Array.Empty<SystemBase>());
            var validator = new ContractValidator();
            IModContractStore contractStore = throwingContractStore
                ? new ThrowingRevokeAllContractStore(new ModContractStore())
                : new ModContractStore();
            var services = new GameServices();
            using var nativeWorld = new NativeWorld();
            var ticks = new TickScheduler();
            var graph = new DependencyGraph();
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
        var manifest = new ModManifest
        {
            Id = id,
            Name = id,
            Version = "1.0.0",
            Author = "Test",
        };
        var context = new ModLoadContext(id);
        var loaded = new LoadedMod(id, manifest, mod, context, Array.Empty<Type>());
        h.Loader.RegisterLoaded(loaded);

        PipelineResult result = h.Pipeline.Apply(new[] { id });
        result.Success.Should().BeTrue(
            "the test fixture must apply cleanly so the step under test is meaningful " +
            $"(errors: {string.Join("; ", System.Linq.Enumerable.Select(result.Errors, e => e.Message))})");
    }

    // --- Test seam: throwing contract store -------------------------------

    /// <summary>A contract store that makes step 2 of the unload fail.</summary>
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

    // --- Test fixture mods ------------------------------------------------

    private sealed class EmptyMod : IMod
    {
        public void Initialize(IModApi api) { }
        public void Unload() { }
    }
}
