using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Distribution;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop.Marshalling;
using DualFrontier.Core.Scheduling;
using DualFrontier.Modding.Tests.Sharing;
using DualFrontier.Modding.Tests.Vanilla;
using DualFrontier.Modding.Tests.Weather;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// The Apply transaction (MOD_OS_ARCHITECTURE section 8.3, the commit guarantee): a batch that
/// fails at any stage leaves the active mods running as they were, and leaves nothing of itself.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ApplyTransactionTests
{
    private const string Incumbent = "tests.apply.incumbent";
    private const string Rejected = "tests.apply.rejected";
    private const string Later = "tests.apply.later";

    /// <summary>The stages after loading at which a batch can still fail.</summary>
    public enum FailAt
    {
        ModInitialize,
        GraphBuild,
        SystemInitialize,
        WorldSeeder,
    }

    public static TheoryData<FailAt> EveryStage() => new()
    {
        FailAt.ModInitialize, FailAt.GraphBuild, FailAt.SystemInitialize, FailAt.WorldSeeder,
    };

    [Theory]
    [MemberData(nameof(EveryStage))]
    public void AFailedBatch_IsAResult_AndTheOldGraphStays(FailAt stage)
    {
        using var h = new ApplyHarness();
        ApplyIncumbent(h, new Trace());
        IReadOnlyList<SystemPhase> before = h.Scheduler.Phases;

        PipelineResult result = ApplyRejected(h, new Trace(), stage);

        result.Success.Should().BeFalse();
        result.LoadedModIds.Should().BeEmpty();
        result.FailedModIds.Should().Contain(Rejected);
        if (stage != FailAt.GraphBuild)
            ApplyHarness.Describe(result).Should().Contain(Rejected, "the error names the mod at fault");
        result.Errors.Should().NotBeEmpty().And.OnlyContain(
            e => !e.FileAtFault, "no file causes any of these, and a new copy of the game would help against none");
        h.Scheduler.Phases.Should().BeSameAs(before);
        h.ActiveIds().Should().Equal(Incumbent);
    }

    [Theory]
    [MemberData(nameof(EveryStage))]
    public void AFailedBatch_LeavesTheActiveModRunning(FailAt stage)
    {
        using var h = new ApplyHarness();
        var trace = new Trace();
        ApplyIncumbent(h, trace);

        ApplyRejected(h, new Trace(), stage);

        h.Tick();
        h.Services.Pawns.Publish(new Ping());
        trace.Ticks.Should().Be(1);
        trace.Pings.Should().Be(1);
        trace.Disposed.Should().Be(0);
        h.Contracts.TryGet(out IncumbentContract? _).Should().BeTrue();
        h.Registry.GetModApi(Incumbent).Should().NotBeNull();
        h.Registry.ComponentTypesOf(Incumbent).Should().Equal(typeof(IncumbentState));

        // The next graph is built from the registry, so a system the registry has lost shows only
        // now: the phases checked above would still hold it.
        h.Apply(h.Add(Later, _ => { })).Success.Should().BeTrue();
        h.Tick();
        trace.Ticks.Should().Be(2);
    }

    [Theory]
    [MemberData(nameof(EveryStage))]
    public void AFailedBatch_LeavesNothingOfItself(FailAt stage)
    {
        using var h = new ApplyHarness();
        var trace = new Trace();

        ApplyRejected(h, trace, stage);

        h.Services.Pawns.Publish(new Ping());
        trace.Pings.Should().Be(0, "its subscriptions left the bus");
        trace.Disposed.Should().Be(1, "its systems are torn down");
        h.Contracts.TryGet(out RejectedContract? _).Should().BeFalse();
        h.Registry.GetModApi(Rejected).Should().BeNull();
        h.Registry.TryGetSubScheduler(Rejected).Should().BeNull();
        h.Registry.Resolve<RejectedManagedState>(Rejected).Should().BeNull();
        h.Registry.ComponentTypesOf(Rejected).Should().BeEmpty();
        h.Registry.GetAllSystems().Should().BeEmpty();
        h.Loader.GetLoaded().Should().BeEmpty();
        h.ActiveIds().Should().BeEmpty();
    }

    /// <summary>
    /// From the first <c>Initialize</c> of its systems on, the code of a batch has the world, and the
    /// world is not rolled back. The identity rows of the batch stay with what it may have written.
    /// </summary>
    [Theory]
    [InlineData(FailAt.ModInitialize, false)]
    [InlineData(FailAt.GraphBuild, false)]
    [InlineData(FailAt.SystemInitialize, true)]
    [InlineData(FailAt.WorldSeeder, true)]
    public void ComponentRowsAreWithdrawn_UnlessCodeOfTheBatchHasHadTheWorld(FailAt stage, bool kept)
    {
        using var h = new ApplyHarness();

        ApplyRejected(h, new Trace(), stage);

        h.World.Registry!
            .IsIdentityRegistered("mod." + Rejected, typeof(RejectedState).FullName!)
            .Should().Be(kept);
    }

    /// <summary>
    /// The first system writes the world in its <c>Initialize</c>, and a later one throws. The
    /// entity stays, so its data has to stay within reach of the next load.
    /// </summary>
    [Fact]
    public void WhatASystemOfARefusedBatchWrote_IsFoundByARetry()
    {
        using var h = new ApplyHarness();
        var seen = new List<int>();
        h.Apply(h.Add(Rejected, api =>
        {
            api.RegisterComponent<RejectedState>();
            api.RegisterSystem(_ => new WritingInitializeSystem(seen));
            api.RegisterSystem<ThrowingInitializeSystem>();
        })).Success.Should().BeFalse();
        seen.Should().BeEmpty("the first load found nothing and wrote");

        PipelineResult retry = h.Apply(h.Add(Rejected, api =>
        {
            api.RegisterComponent<RejectedState>();
            api.RegisterSystem(_ => new WritingInitializeSystem(seen));
        }));

        retry.Success.Should().BeTrue(ApplyHarness.Describe(retry));
        seen.Should().Equal(WritingInitializeSystem.Written);
    }

    /// <summary>
    /// The earlier load left its data in the world, and the identity row is the way to it. The
    /// refused reload did not create that row, so it must not take it along.
    /// </summary>
    [Fact]
    public void ARefusedReload_KeepsTheComponentRowOfTheEarlierLoad()
    {
        using var h = new ApplyHarness();
        h.Apply(h.Add(Rejected, api => api.RegisterComponent<RejectedState>())).Success.Should().BeTrue();
        h.Pipeline.UnloadMod(Rejected);

        // The component of the first mod is registered before the second one ends the batch.
        h.Apply(
            h.Add(Rejected, api => api.RegisterComponent<RejectedState>()),
            h.Add(Later, _ => throw new InvalidOperationException("deliberate Initialize failure")))
            .Success.Should().BeFalse();

        h.World.Registry!
            .IsIdentityRegistered("mod." + Rejected, typeof(RejectedState).FullName!)
            .Should().BeTrue();
    }

    /// <summary>The same while the earlier load runs: then its own binding must hold as well.</summary>
    [Fact]
    public void ARefusedExchange_KeepsTheComponentRowOfTheLoadThatRuns()
    {
        using var h = new ApplyHarness();
        h.Apply(h.Add(Rejected, api => api.RegisterComponent<RejectedState>())).Success.Should().BeTrue();
        ComponentTypeRegistry components = h.World.Registry!;
        components.TryGetCachedId(typeof(RejectedState), out uint before).Should().BeTrue();
        h.AddVersion(Rejected, api => api.RegisterComponent<RejectedState>());

        h.Exchange(
            [Rejected, h.Add(Later, _ => throw new InvalidOperationException("deliberate Initialize failure"))], Rejected)
            .Success.Should().BeFalse();

        components.IsIdentityRegistered("mod." + Rejected, typeof(RejectedState).FullName!).Should().BeTrue();
        components.TryGetCachedId(typeof(RejectedState), out uint after).Should().BeTrue();
        after.Should().Be(before);
    }

    [Theory]
    [MemberData(nameof(EveryStage))]
    public void ARefusedBatch_NamesEveryModItHeld(FailAt stage)
    {
        using var h = new ApplyHarness();
        string innocent = h.Add(Later, _ => { });
        string failing = h.Add(Rejected, api => RegisterRejected(api, new Trace(), stage));

        PipelineResult result = h.Apply(innocent, TestModPaths.SharedEvents, failing);

        result.FailedModIds.Should().BeEquivalentTo(Later, "tests.shared.events", Rejected);
    }

    [Fact]
    public void ARefusedSharedMod_IsNamed_WithTheModsBesideIt()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string unloadable = mods.Write("tests.apply.unloadable", "regular");

        h.Apply(TestModPaths.BadSharedModWithIMod).FailedModIds
            .Should().Equal("tests.bad.shared");
        h.Apply(TestModPaths.BadSharedModWithIMod, h.Add(Later, _ => { }), unloadable).FailedModIds
            .Should().BeEquivalentTo("tests.bad.shared", Later, unloadable);
    }

    [Fact]
    public void ARefusedBatch_KeepsItsWarnings()
    {
        using var h = new ApplyHarness();
        const string absent = "tests.apply.absent";
        var manifest = new ModManifest
        {
            Id = Rejected, Name = Rejected, Version = "1.0.0",
            Dependencies = new[] { ModDependency.Optional(absent) },
        };

        PipelineResult result = h.Apply(h.Add(
            Rejected,
            _ => throw new InvalidOperationException("deliberate Initialize failure"),
            manifest: manifest));

        result.Success.Should().BeFalse();
        result.Warnings.Should().ContainSingle(w => w.ModId == Rejected && w.Message.Contains(absent));
    }

    /// <summary>
    /// The unload of a faulted mod comes first and stands. The graph that a refusal puts back is the
    /// one from after it: the earlier one still holds the systems of the mod that has gone.
    /// </summary>
    [Fact]
    public void ARefusalAfterAFaultDrain_DoesNotBringTheDrainedModBack()
    {
        using var h = new ApplyHarness();
        var trace = new Trace();
        ApplyIncumbent(h, trace);
        h.Pipeline.GetFaultHandlerForTests().ReportFault(Faults.Report(Incumbent, "deliberate fault"));

        ApplyRejected(h, new Trace(), FailAt.ModInitialize).Success.Should().BeFalse();
        h.Tick();

        trace.Disposed.Should().Be(1, "the drain must have run for this to mean anything");
        trace.Ticks.Should().Be(0);
        h.ActiveIds().Should().BeEmpty();
    }

    /// <summary>
    /// A mod can put a handler on the unloading of its own context, and the handler can throw. That
    /// is a warning; the other mods still leave, and the id is free for a retry.
    /// </summary>
    [Fact]
    public void AThrowFromTheContextUnload_IsAWarning_AndTheBatchStillLeaves()
    {
        using var h = new ApplyHarness();
        string first = h.Add(Later, _ => { });
        string failing = h.Add(
            Rejected, _ => throw new InvalidOperationException("deliberate Initialize failure"));
        h.Loader.TryGetLoaded(Rejected)!.Context.Unloading +=
            _ => throw new InvalidOperationException("deliberate unloading failure");

        PipelineResult result = h.Apply(first, failing);

        result.Success.Should().BeFalse();
        result.Warnings.Should().ContainSingle(w =>
            w.ModId == Rejected && w.Message.Contains("deliberate unloading failure"));
        h.Loader.GetLoaded().Should().BeEmpty();
        ApplyRejected(h, new Trace(), failAt: null).Success.Should().BeTrue();
    }

    [Theory]
    [MemberData(nameof(EveryStage))]
    public void ACorrectedRetryOfTheSameModLoads(FailAt stage)
    {
        using var h = new ApplyHarness();
        ApplyIncumbent(h, new Trace());
        ApplyRejected(h, new Trace(), stage);
        var trace = new Trace();

        PipelineResult retry = ApplyRejected(h, trace, failAt: null);

        retry.Success.Should().BeTrue(ApplyHarness.Describe(retry));
        h.Tick();
        trace.Ticks.Should().Be(1);
        trace.Seeds.Should().Be(1);
        h.ActiveIds().Should().Equal(Incumbent, Rejected);
    }

    [Theory]
    [MemberData(nameof(EveryStage))]
    public void ARejectedOnDiskMod_ReleasesItsLoadContextAndItsTokens(FailAt stage)
    {
        using var h = new ApplyHarness();
        h.Apply(WeatherHarness.ContractsPath).Success.Should().BeTrue();
        IReadOnlyList<string> tokensBefore = Tokens(h);
        const string weatherId = "dualfrontier.weather";
        WeakReference? weatherContext = null;

        string failing = h.Add(Rejected, api =>
        {
            weatherContext = ContextOf(h, weatherId);
            // The weather mod exports nothing the ledger records, so the test adds an entry under its load.
            h.Pipeline.GetKernelCapabilitiesForTests().RegisterOwner(
                "mod." + weatherId, h.Loader.TryGetLoaded(weatherId)!.Load, typeof(M72UnloadTestEvent).Assembly);
            Tokens(h).Should().NotEqual(tokensBefore);
            RegisterRejected(api, new Trace(), stage);
        });
        PipelineResult result = h.Apply(WeatherHarness.ContractsPath, WeatherHarness.WeatherPath, failing);

        result.Success.Should().BeFalse();
        Tokens(h).Should().Equal(tokensBefore, "the shared vendor keeps its tokens, the rejected mod loses its own");
        weatherContext.Should().NotBeNull("the batch must have loaded the on-disk mod for this to mean anything");
        ModUnloadAssertions.AssertAlcReleasedWithin(weatherContext!, context: $"rejected at {stage}");
    }

    /// <summary>
    /// The same release for the largest shipped mod, rejected by its own seeder: the scenario
    /// below has no free tile for a colonist.
    /// </summary>
    [Fact]
    public void AScenarioThatCannotBeSeeded_ReleasesItsLoadContext()
    {
        using var h = new ApplyHarness();
        h.Registry.SetScenario(new ScenarioConfig(
            Id: "no-room", WorldSeed: 0, MapWidth: 4, MapHeight: 4, ObstacleCount: 400,
            ObstacleSeed: 1, FactorySeed: 1, ItemFactorySeed: 1,
            Counts: new ScenarioCounts(20, 0, 0, 0, 0)));
        WeakReference? context = null;
        string probe = h.Add(Later, _ => context = ContextOf(h, "dualfrontier.vanilla.scenario"));

        PipelineResult result = h.Apply(ScenarioHarness.ScenarioPath, probe);

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should().Contain("dualfrontier.vanilla.scenario").And.Contain("no-room");
        ModUnloadAssertions.AssertAlcReleasedWithin(context!, context: "scenario");
    }

    /// <summary>The assembly loads and holds no entry point, so the loader has a context and no mod.</summary>
    [Fact]
    public void ALoadThatFailsHalfWay_ReleasesItsLoadContext()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        const string id = "tests.apply.halfway";
        const string fixture = "Fixture.RegularMod_DependedOn";
        string path = mods.Write(id, "regular", fixture + ".dll", "No.Such.Type");
        TemporaryMods.CopyFixtureFiles(fixture, path, withManifest: false);

        PipelineResult result = h.Apply(path);

        ApplyHarness.Describe(result).Should().Contain("does not contain an IMod implementation");
        ModUnloadAssertions.AssertAlcReleasedWithin(ContextNamed(id), context: "half-loaded mod");
    }

    [Fact]
    public void ARefusedBatchLeavesInReverseLoadOrder()
    {
        using var h = new ApplyHarness();
        var left = new List<string>();
        string first = h.Add(Later, _ => { }, unload: () => left.Add(Later));
        string second = h.Add(
            Rejected,
            _ => throw new InvalidOperationException("deliberate Initialize failure"),
            unload: () => left.Add(Rejected));

        h.Apply(first, second).Success.Should().BeFalse();

        left.Should().Equal(Rejected, Later);
    }

    /// <summary>
    /// A null list stands for whatever no stage foresees. The mod is loaded by then, so the batch
    /// has to leave on this way out too.
    /// </summary>
    [Fact]
    public void AnUnforeseenThrow_IsAResult_AndTheBatchLeaves()
    {
        using var h = new ApplyHarness();
        var manifest = new ModManifest { Id = Rejected, Name = Rejected, Replaces = null! };

        PipelineResult result = h.Apply(h.Add(Rejected, _ => { }, manifest: manifest));

        result.Success.Should().BeFalse();
        result.FailedModIds.Should().Equal(Rejected);
        h.Loader.GetLoaded().Should().BeEmpty();
    }

    /// <summary>
    /// A handler of the mod faults while the batch is still being applied. The report must not
    /// outlive the mod.
    /// </summary>
    [Fact]
    public void AFaultOfARejectedMod_IsForgotten()
    {
        using var h = new ApplyHarness();
        bool reported = false;
        h.Apply(h.Add(Rejected, api =>
        {
            api.RegisterSystem(_ => new FaultingSubscriber());
            api.RegisterWorldSeeder(context =>
            {
                context.Publish(new Ping());
                reported = h.Pipeline.GetFaultHandlerForTests().GetFaultedMods().Contains(Rejected);
                throw new InvalidOperationException("deliberate seeder failure");
            });
        })).Success.Should().BeFalse();

        reported.Should().BeTrue("the handler must have faulted for this to mean anything");
        h.Pipeline.GetFaultHandlerForTests().GetFaultedMods().Should().BeEmpty();
    }

    [Fact]
    public void ApplyingAModThatIsAlreadyActive_IsRefused_AndTheModKeepsRunning()
    {
        using var h = new ApplyHarness();
        var trace = new Trace();
        ApplyIncumbent(h, trace);

        PipelineResult result = h.Apply(Incumbent);

        result.Success.Should().BeFalse();
        ApplyHarness.Describe(result).Should().Contain("already active");
        h.ActiveIds().Should().Equal(Incumbent);
        h.Loader.GetLoaded().Should().Contain(Incumbent);
        h.Tick();
        trace.Ticks.Should().Be(1);
        trace.Disposed.Should().Be(0);
    }

    [Fact]
    public void AFailedSharedLoad_FailsTheResult()
    {
        using var h = new ApplyHarness();
        using var mods = new TemporaryMods();
        string shared = mods.Write("tests.apply.shared", "shared");

        PipelineResult result = h.Apply(shared, h.Add(Later, _ => { }));

        result.Success.Should().BeFalse("a shared mod that did not load is not a partial success");
        result.FailedModIds.Should().Contain(shared);
        result.Errors.Should().Contain(e => e.ModId == shared && e.Message.Contains("shared mod"));
        h.ActiveIds().Should().BeEmpty();
    }

    /// <summary>
    /// The shared context never unloads, so the assembly of a refused shared mod stays in it. The
    /// compliance scan must judge each shared mod by its own assembly, or one refusal would fail
    /// every later batch that has a shared mod.
    /// </summary>
    [Fact]
    public void ARefusedSharedMod_DoesNotFailALaterBatch()
    {
        using var h = new ApplyHarness();
        h.Apply(TestModPaths.BadSharedModWithIMod).Success.Should().BeFalse();

        PipelineResult result = h.Apply(TestModPaths.SharedEvents, TestModPaths.SubscriberMod);

        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    // --- the mods of these tests ---------------------------------------------

    private static void ApplyIncumbent(ApplyHarness h, Trace trace)
    {
        PipelineResult result = h.Apply(h.Add(Incumbent, api =>
        {
            api.RegisterComponent<IncumbentState>();
            api.Subscribe<Ping>(_ => trace.Pings++);
            api.PublishContract(new IncumbentContract());
            api.RegisterSystem(_ => new IncumbentSystem(trace));
        }));
        result.Success.Should().BeTrue(ApplyHarness.Describe(result));
    }

    private static PipelineResult ApplyRejected(ApplyHarness h, Trace trace, FailAt? failAt)
        => h.Apply(h.Add(Rejected, api => RegisterRejected(api, trace, failAt)));

    /// <summary>Uses every registration a mod can make, then fails where it is told to.</summary>
    private static void RegisterRejected(IModApi api, Trace trace, FailAt? failAt)
    {
        api.RegisterComponent<RejectedState>();
        api.RegisterManagedComponent<RejectedManagedState>();
        api.Subscribe<Ping>(_ => trace.Pings++);
        api.PublishContract(new RejectedContract());
        api.RegisterSystem(_ => new SubscribingSystem(trace));
        api.RegisterWorldSeeder(_ =>
        {
            trace.Seeds++;
            if (failAt == FailAt.WorldSeeder)
                throw new InvalidOperationException("deliberate seeder failure");
        });

        if (failAt == FailAt.SystemInitialize)
            api.RegisterSystem<ThrowingInitializeSystem>();
        if (failAt == FailAt.GraphBuild)
        {
            api.RegisterSystem<CycleSystemA>();
            api.RegisterSystem<CycleSystemB>();
        }
        if (failAt == FailAt.ModInitialize)
            throw new InvalidOperationException("deliberate Initialize failure");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ContextOf(ApplyHarness h, string modId)
        => new(h.Loader.TryGetLoaded(modId)!.Context);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference ContextNamed(string modId)
        => new(AssemblyLoadContext.All.SingleOrDefault(c => c.Name == modId));

    private static IReadOnlyList<string> Tokens(ApplyHarness h)
        => h.Pipeline.GetKernelCapabilitiesForTests().Capabilities
            .OrderBy(t => t, StringComparer.Ordinal).ToList();

    /// <summary>What the code of a mod did, seen from the test.</summary>
    public sealed class Trace
    {
        public int Ticks;
        public int Pings;
        public int Seeds;
        public int Disposed;
    }

    public sealed record Ping : IEvent;
    public sealed record IncumbentContract : IModContract;
    public sealed record RejectedContract : IModContract;

    public struct IncumbentState : IComponent { public int Value; }
    public struct RejectedState : IComponent { public int Value; }
    public struct CycleA : IComponent { public int Value; }
    public struct CycleB : IComponent { public int Value; }

    [ManagedStorage]
    public sealed class RejectedManagedState : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(IncumbentState) })]
    [TickRate(TickRates.REALTIME)]
    public sealed class IncumbentSystem : ISimulationSystem
    {
        private readonly Trace _trace;
        public IncumbentSystem(Trace trace) => _trace = trace;
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) => _trace.Ticks++;
        public void OnDispose() => _trace.Disposed++;
    }

    /// <summary>Subscribes from its own <c>Initialize</c>, which runs during the scheduler rebuild.</summary>
    [SystemAccess(reads: new Type[0], writes: new[] { typeof(RejectedState) })]
    [TickRate(TickRates.REALTIME)]
    public sealed class SubscribingSystem : ISimulationSystem
    {
        private readonly Trace _trace;
        public SubscribingSystem(Trace trace) => _trace = trace;
        public void Initialize(ISystemContext context) => context.Subscribe<Ping>(_ => _trace.Pings++);
        public void Tick(ISystemContext context) => _trace.Ticks++;
        public void OnDispose() => _trace.Disposed++;
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class FaultingSubscriber : ISimulationSystem
    {
        public void Initialize(ISystemContext context)
            => context.Subscribe<Ping>(_ => throw new InvalidOperationException("deliberate handler failure"));
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class ThrowingInitializeSystem : ISimulationSystem
    {
        public void Initialize(ISystemContext context)
            => throw new InvalidOperationException("deliberate system failure");
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    /// <summary>
    /// Reports the values it finds in <c>Initialize</c>, and writes one when there is none.
    /// </summary>
    [SystemAccess(reads: new Type[0], writes: new[] { typeof(RejectedState) })]
    [TickRate(TickRates.REALTIME)]
    public sealed class WritingInitializeSystem : ISimulationSystem
    {
        public const int Written = 7;
        private readonly List<int> _seen;
        public WritingInitializeSystem(List<int> seen) => _seen = seen;

        public void Initialize(ISystemContext context)
        {
            using (SpanScope<RejectedState> states = context.AcquireSpan<RejectedState>())
            {
                foreach (RejectedState state in states.Components)
                    _seen.Add(state.Value);
            }
            if (_seen.Count > 0)
                return;

            using WriteScope<RejectedState> batch = context.BeginBatch<RejectedState>();
            batch.Add(context.CreateEntity(), new RejectedState { Value = Written });
        }

        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    [SystemAccess(reads: new[] { typeof(CycleB) }, writes: new[] { typeof(CycleA) })]
    [TickRate(TickRates.REALTIME)]
    public sealed class CycleSystemA : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }

    [SystemAccess(reads: new[] { typeof(CycleA) }, writes: new[] { typeof(CycleB) })]
    [TickRate(TickRates.REALTIME)]
    public sealed class CycleSystemB : ISimulationSystem
    {
        public void Initialize(ISystemContext context) { }
        public void Tick(ISystemContext context) { }
        public void OnDispose() { }
    }
}
