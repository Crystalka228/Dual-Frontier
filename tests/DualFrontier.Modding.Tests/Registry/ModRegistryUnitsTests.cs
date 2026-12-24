using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Contracts.Sdk;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Modding;
using DualFrontier.Core.Scheduling;
using DualFrontier.Events.Combat;
using DualFrontier.Modding.Tests.Pipeline;
using Xunit;

namespace DualFrontier.Modding.Tests.Registry;

/// <summary>
/// The registry keeps what each load of a mod registered in a unit of its own, so that two versions of a mod can
/// stand side by side while one takes the place of the other.
/// </summary>
[Collection("GameLoopSerial")]
public sealed class ModRegistryUnitsTests
{
    private const string Mod = "tests.units.mod";
    private const string Other = "tests.units.other";

    private readonly ModRegistry _registry = new();
    private readonly IGameServices _services = new GameServices();

    // ---- Claims ----

    [Fact]
    public void TwoLoadsOfOneMod_MayClaimTheSameComponentType()
    {
        ModSubScheduler earlier = _registry.Open(Mod, 1);
        ModSubScheduler later = _registry.Open(Mod, 2);
        _registry.RegisterComponent(earlier, typeof(Zeta));

        _registry.RegisterComponent(later, typeof(Zeta));
        _registry.RegisterComponent(later, typeof(Alpha));

        earlier.ComponentTypes.Should().Equal(typeof(Zeta));
        later.ComponentTypes.Should().Equal(new[] { typeof(Alpha), typeof(Zeta) }, "the order is that of the names");
    }

    [Fact]
    public void AnotherMod_IsStillRefused()
    {
        _registry.RegisterComponent(_registry.Open(Mod, 1), typeof(Zeta));
        ModSubScheduler other = _registry.Open(Other, 2);

        Action claim = () => _registry.RegisterComponent(other, typeof(Zeta));

        claim.Should().Throw<InvalidOperationException>()
            .WithMessage($"*'{typeof(Zeta).FullName}'*already registered by mod '{Mod}'. Mod '{Other}' cannot claim it.");
        other.ComponentTypes.Should().BeEmpty();
    }

    // ---- Hiding ----

    [Fact]
    public void AHiddenUnit_BlocksNobody_AndGivesNoSystems()
    {
        ModSubScheduler leaving = OpenWithEverything(Mod, 1, out _);
        ModSubScheduler coming = _registry.Open(Other, 2);

        _registry.Hide(leaving);

        _registry.RegisterComponent(coming, typeof(ManagedState));
        coming.ComponentTypes.Should().Equal(typeof(ManagedState));
        _registry.GetAllSystems().Should().BeEmpty();
        SystemMetadataBuilder.Build(_registry).Should().BeEmpty();
        _registry.TryGetSubScheduler(Mod).Should().BeNull();
        _registry.GetModApi(Mod).Should().BeNull();
        _registry.Resolve<ManagedState>(Mod).Should().BeNull();
        _registry.ComponentTypesOf(Mod).Should().BeEmpty();
        _registry.TakePendingSeeders().Should().BeEmpty();
    }

    [Fact]
    public void ShownAgain_ItIsAsBefore()
    {
        ModSubScheduler unit = OpenWithEverything(Mod, 1, out Counter counter);
        ManagedStore<ManagedState> store = unit.Resolve<ManagedState>(Mod)!;
        store.Add(new EntityId(1, 1), new ManagedState());
        SystemRegistration[] before = _registry.GetAllSystems().ToArray();

        _registry.Hide(unit);
        _registry.Show(unit);

        _registry.GetAllSystems().Should().Equal(before);
        _registry.TryGetSubScheduler(Mod).Should().BeSameAs(unit);
        _registry.GetModApi(Mod).Should().BeSameAs(unit.Api).And.NotBeNull();
        _registry.Resolve<ManagedState>(Mod).Should().BeSameAs(store);
        store.Count.Should().Be(1);
        _registry.ComponentTypesOf(Mod).Should().Equal(typeof(ManagedState));
        _registry.TakePendingSeeders().Should().ContainSingle();
        counter.Disposed.Should().Be(0);
        Action claim = () => _registry.RegisterComponent(_registry.Open(Other, 2), typeof(ManagedState));
        claim.Should().Throw<InvalidOperationException>("its claims block again");
    }

    /// <summary>The systems of the version that leaves run until the graph is replaced.</summary>
    [Fact]
    public void AHiddenUnit_StillFindsItsOwnStores()
    {
        ModSubScheduler unit = OpenWithEverything(Mod, 1, out _);

        _registry.Hide(unit);

        unit.Resolve<ManagedState>(Mod).Should().NotBeNull();
        _registry.SystemsOf([unit]).Should().ContainSingle("who names a unit means it");
    }

    // ---- Leaving ----

    /// <summary>
    /// A close that dropped the systems would leave nothing for the teardown, and no <c>OnDispose</c> would run.
    /// </summary>
    [Fact]
    public void AClosedUnit_KeepsItsSystemsUntilItIsTornDown_AndTheyAreDisposedOnce()
    {
        ModSubScheduler unit = OpenWithEverything(Mod, 1, out Counter counter);
        ManagedStore<ManagedState> store = unit.Resolve<ManagedState>(Mod)!;
        store.Add(new EntityId(1, 1), new ManagedState());

        _registry.Close(unit);

        counter.Disposed.Should().Be(0);
        unit.SystemCount.Should().Be(1);
        _registry.GetAllSystems().Should().BeEmpty();
        _registry.SystemsOf([unit]).Should().BeEmpty();
        SystemMetadataBuilder.Build(_registry, [unit]).Should().BeEmpty();
        _registry.TakePendingSeeders().Should().BeEmpty();
        _registry.GetModApi(Mod).Should().BeNull();
        store.Count.Should().Be(0, "a store that a system still holds must keep no component of the mod");
        unit.Resolve<ManagedState>(Mod).Should().BeNull();
        _registry.RegisterComponent(_registry.Open(Other, 2), typeof(ManagedState));

        _registry.TearDown(unit);
        counter.Disposed.Should().Be(1);
        _registry.RemoveSubScheduler(Mod).Should().BeFalse("the unit has left the registry");

        _registry.Close(unit);
        _registry.TearDown(unit);
        counter.Disposed.Should().Be(1);
    }

    [Fact]
    public void TearingDownOneLoad_LeavesTheOther()
    {
        ModSubScheduler earlier = OpenWithEverything(Mod, 1, out Counter ofTheEarlier);
        _registry.Hide(earlier);
        ModSubScheduler later = OpenWithEverything(Mod, 2, out Counter ofTheLater);

        _registry.Close(earlier);
        _registry.TearDown(earlier);

        ofTheEarlier.Disposed.Should().Be(1);
        ofTheLater.Disposed.Should().Be(0);
        _registry.TryGetSubScheduler(Mod).Should().BeSameAs(later);
        later.Resolve<ManagedState>(Mod).Should().NotBeNull();
        later.ComponentTypes.Should().Equal(typeof(ManagedState));
        _registry.GetAllSystems().Should().ContainSingle();
    }

    [Fact]
    public void RemoveModAndThenRemoveSubScheduler_StillDisposeTheSystems()
    {
        OpenWithEverything(Mod, 1, out Counter ofTheFirst);
        OpenWithEverything(Mod, 2, out Counter ofTheSecond);
        OpenWithEverything(Other, 3, out Counter ofAnotherMod, managed: false);

        _registry.RemoveMod(Mod);

        (ofTheFirst.Disposed, ofTheSecond.Disposed).Should().Be((0, 0));
        _registry.GetAllSystems().Should().ContainSingle().Which.ModId.Should().Be(Other);

        _registry.RemoveSubScheduler(Mod).Should().BeTrue();
        _registry.RemoveSubScheduler(Mod).Should().BeFalse();

        (ofTheFirst.Disposed, ofTheSecond.Disposed, ofAnotherMod.Disposed).Should().Be((1, 1, 0));
    }

    /// <summary>Nobody would dispose what a unit took in behind its teardown.</summary>
    [Fact]
    public void AUnitThatHasLeft_TakesNothingIn()
    {
        ModSubScheduler closed = _registry.Open(Mod, 1);
        _registry.Close(closed);
        ModSubScheduler gone = _registry.Open(Mod, 2);
        _registry.TearDown(gone);

        foreach (ModSubScheduler unit in new[] { closed, gone })
        {
            Action system = () => _registry.RegisterSystem(unit, typeof(Reader));
            Action byFactory = () => _registry.RegisterSystem(unit, _ => new Reader());
            Action component = () => _registry.RegisterComponent(unit, typeof(Alpha));
            Action seeder = () => _registry.RegisterWorldSeeder(unit, _ => { });
            foreach (Action late in new[] { system, byFactory, component, seeder })
                late.Should().Throw<InvalidOperationException>().WithMessage($"*{Mod}*has left*");
            unit.SystemCount.Should().Be(0);
        }
    }

    public enum WayOut
    {
        Unload,
        UnloadAll,
        ItsInitializeThrows,
        TheGraphRefuses,
        ASystemThrowsInItsStart,
        ASeederThrows,
        AtFault,
    }

    /// <summary>The pipeline closes and tears down by id, in two calls.</summary>
    [Theory]
    [InlineData(WayOut.Unload)]
    [InlineData(WayOut.UnloadAll)]
    [InlineData(WayOut.ItsInitializeThrows)]
    [InlineData(WayOut.TheGraphRefuses)]
    [InlineData(WayOut.ASystemThrowsInItsStart)]
    [InlineData(WayOut.ASeederThrows)]
    [InlineData(WayOut.AtFault)]
    public void OnEveryWayOutOfThePipeline_ASystemIsDisposedOnce(WayOut way)
    {
        using var h = new ApplyHarness();
        var staying = new Counter();
        var leaving = new Counter();
        var refused = new Counter();
        h.Apply(h.Add(Other, api => api.RegisterSystem(_ => new StayingSystem(staying)))).Success.Should().BeTrue();

        PipelineResult applied = h.Apply(h.Add(Mod, api =>
        {
            api.RegisterSystem(_ => new CountingSystem(leaving));
            if (way == WayOut.TheGraphRefuses)
                api.RegisterSystem(_ => new StayingSystem(refused));
            if (way == WayOut.ASystemThrowsInItsStart)
                api.RegisterSystem(_ => new FailingSystem());
            if (way == WayOut.ASeederThrows)
                api.RegisterWorldSeeder(_ => throw new InvalidOperationException("deliberate failure"));
            if (way == WayOut.ItsInitializeThrows)
                throw new InvalidOperationException("deliberate failure");
        }));

        bool isActive = way is WayOut.Unload or WayOut.UnloadAll or WayOut.AtFault;
        applied.Success.Should().Be(isActive, ApplyHarness.Describe(applied));
        leaving.Disposed.Should().Be(isActive ? 0 : 1);
        if (way == WayOut.AtFault)
        {
            h.Faults.ReportFault(Pipeline.Faults.Report(Mod, "deliberate fault"));
            h.Apply().Success.Should().BeTrue();
            leaving.Disposed.Should().Be(1);
        }
        if (way == WayOut.Unload)
        {
            h.Pipeline.UnloadMod(Mod).Where(w => w.Kind == ValidationWarningKind.UnloadIncomplete).Should().BeEmpty();
            leaving.Disposed.Should().Be(1);
        }
        staying.Disposed.Should().Be(0);

        h.Pipeline.UnloadAll();

        leaving.Disposed.Should().Be(1);
        refused.Disposed.Should().Be(way == WayOut.TheGraphRefuses ? 1 : 0);
        staying.Disposed.Should().Be(1);
        h.Registry.GetAllSystems().Should().BeEmpty();
    }

    // ---- Asking by unit and by id ----

    [Fact]
    public void ASystem_ResolvesTheStoresOfItsOwnLoad()
    {
        using var h = new ApplyHarness();
        ModSubScheduler earlier = OpenIn(h, 1, out Reader ofTheEarlier);
        ModSubScheduler later = OpenIn(h, 2, out Reader ofTheLater);

        Run(h, earlier);
        Run(h, later);

        ofTheEarlier.Seen.Should().NotBeNull().And.BeSameAs(earlier.Resolve<ManagedState>(Mod));
        ofTheLater.Seen.Should().NotBeNull().And.BeSameAs(later.Resolve<ManagedState>(Mod));
        ofTheLater.Seen.Should().NotBeSameAs(ofTheEarlier.Seen);
        SystemMetadata metadata = SystemMetadataBuilder.Build(h.Registry, [later])[ofTheLater];
        metadata.ModLoad.Should().Be(2);
        metadata.Stores.Should().BeSameAs(later);

        static ModSubScheduler OpenIn(ApplyHarness h, int load, out Reader reader)
        {
            ModSubScheduler unit = h.Registry.Open(Mod, load);
            RestrictedModApi api = ApiOf(unit, h.Registry, h.Services);
            api.RegisterManagedComponent<ManagedState>();
            var made = new Reader();
            api.RegisterSystem(_ => made);
            reader = made;
            return unit;
        }

        static void Run(ApplyHarness h, ModSubScheduler unit)
        {
            var graph = new DependencyGraph();
            foreach (SystemRegistration system in h.Registry.SystemsOf([unit]))
                graph.AddSystem(system.Instance);
            graph.Build();
            h.Scheduler.Rebuild(graph.GetPhases(), SystemMetadataBuilder.Build(h.Registry, [unit]));
            h.Tick();
        }
    }

    [Fact]
    public void TheSystemsOfUnits_ComeInTheGivenOrder_BehindTheCore()
    {
        var core = new CountingSystem(new Counter());
        _registry.SetCoreSystems([core]);
        ModSubScheduler first = _registry.Open(Mod, 1), second = _registry.Open(Other, 2);
        var ofTheSecond = new Reader();
        var ofTheFirst = new StayingSystem(new Counter());
        _registry.RegisterSystem(second, _ => ofTheSecond);
        _registry.RegisterSystem(first, _ => ofTheFirst);

        InstancesOf(_registry.SystemsOf([second, first])).Should().Equal(core, ofTheSecond, ofTheFirst);
        InstancesOf(_registry.SystemsOf([first])).Should().Equal(core, ofTheFirst);
        InstancesOf(_registry.GetAllSystems()).Should().Equal(core, ofTheFirst, ofTheSecond);
        SystemMetadataBuilder.Build(_registry, [first]).Keys
            .Should().BeEquivalentTo(new SystemBase[] { core, ofTheFirst });

        static IEnumerable<SystemBase> InstancesOf(IEnumerable<SystemRegistration> systems)
            => systems.Select(s => s.Instance);
    }

    [Fact]
    public void WithTwoLoadsInForce_AQuestionByIdIsAnError()
    {
        _registry.Open(Mod, 1);
        _registry.Open(Mod, 2);

        Action[] questions =
        [
            () => _registry.TryGetSubScheduler(Mod), () => _registry.GetOrCreateSubScheduler(Mod),
            () => _registry.GetModApi(Mod), () => _registry.Resolve<ManagedState>(Mod),
            () => _registry.ComponentTypesOf(Mod), () => _registry.RegisterComponent(Mod, typeof(Alpha)),
        ];

        foreach (Action question in questions)
            question.Should().Throw<InvalidOperationException>().WithMessage("*ask by unit*");
    }

    [Fact]
    public void OneLoad_IsOpenedOnce()
    {
        _registry.Open(Mod, 1);

        Action again = () => _registry.Open(Mod, 1);

        again.Should().Throw<InvalidOperationException>().WithMessage($"*Load 1 of mod '{Mod}'*");
    }

    // ---- What the API does for its load ----

    [Fact]
    public void ASeederView_SpeaksThroughTheApiOfItsLoad()
    {
        ModSubScheduler earlier = _registry.Open(Mod, 1), later = _registry.Open(Mod, 2);
        RestrictedModApi ofTheEarlier = ApiOf(earlier, _registry, _services);
        RestrictedModApi ofTheLater = ApiOf(later, _registry, _services);

        _registry.CreateSeederView(later).Subscribe<Heard>(_ => { });

        ofTheLater.SubscriptionCount.Should().Be(1);
        ofTheEarlier.SubscriptionCount.Should().Be(0);
    }

    [Fact]
    public void AHandlerSubscribedWhileAnotherLoadRuns_BelongsToTheLoadOfItsApi()
    {
        using var h = new ApplyHarness();
        ModSubScheduler unit = _registry.Open(Mod, 2);
        SystemExecutionContext own = h.Scheduler.ContextOfMod("own", Mod, 2, unit);
        RestrictedModApi api = ApiOf(unit, _registry, _services, own);
        SystemExecutionContext? seen = null;

        SystemExecutionContext.PushContext(h.Scheduler.ContextOfMod("earlier", Mod, 1));
        try { api.Subscribe<Heard>(_ => seen = SystemExecutionContext.Current); }
        finally { SystemExecutionContext.PopContext(); }
        api.Publish(new Heard());

        seen.Should().BeSameAs(own);
        _services.DropHandlersOf(Mod, 1).Should().Be(0);
        _services.DropHandlersOf(Mod, 2).Should().Be(1);
    }

    [Fact]
    public void AnEventQueuedFromNoContext_BelongsToTheLoadOfItsApi()
    {
        using var h = new ApplyHarness();
        ModSubScheduler unit = _registry.Open(Mod, 2);
        RestrictedModApi api = ApiOf(unit, _registry, _services, h.Scheduler.ContextOfMod("own", Mod, 2, unit));

        api.Publish(new Queued());

        SystemExecutionContext.Current.Should().BeNull();
        _services.DropDeferredOf(Mod, 1).Should().Be(0);
        _services.DropDeferredOf(Mod, 2).Should().Be(1);
    }

    /// <summary>
    /// The host subscribes to the bus itself. What it would do under the context of the publisher, a subscription
    /// for one, would count as the mod's and leave with it.
    /// </summary>
    [Fact]
    public void AHandlerWithNoContext_SeesNone_WhenAModPublishesFromNone()
    {
        using var h = new ApplyHarness();
        ModSubScheduler unit = _registry.Open(Mod, 2);
        RestrictedModApi api = ApiOf(unit, _registry, _services, h.Scheduler.ContextOfMod("own", Mod, 2, unit));
        bool wasCalled = false;
        SystemExecutionContext? seen = null;
        _services.Pawns.Subscribe<Heard>(_ => (wasCalled, seen) = (true, SystemExecutionContext.Current));

        api.Publish(new Heard());

        wasCalled.Should().BeTrue();
        seen.Should().BeNull();
    }

    [Fact]
    public void TheGate_AsksForTheTypesOfItsOwnLoad()
    {
        string owner = "mod." + Mod;
        var ledger = new KernelCapabilityRegistry();
        ledger.RegisterOwner(owner, 1, typeof(DeathEvent).Assembly);
        var manifest = new ModManifest
        {
            Id = Mod, Capabilities = ManifestCapabilities.Parse(["kernel.publish:Some.Other.Event"], null),
        };
        RestrictedModApi ofTheEarlier = Api(1), ofTheLater = Api(2);
        ledger.Hide(owner, 1);

        Action earlier = () => ofTheEarlier.Subscribe<DeathEvent>(_ => { });
        Action later = () => ofTheLater.Subscribe<DeathEvent>(_ => { });

        earlier.Should().NotThrow("a load that is hidden still runs and still owns its types");
        later.Should().Throw<CapabilityViolationException>("the later version does not have the type any more");

        RestrictedModApi Api(int load) => new(
            Mod, manifest, _registry, _registry.Open(Mod, load), new ModContractStore(), _services, ledger);
    }

    [Fact]
    public void AContract_IsPublishedForTheLoadOfItsApi()
    {
        var contracts = new ModContractStore();
        ModSubScheduler unit = _registry.Open(Mod, 2);
        ApiOf(unit, _registry, _services, contracts: contracts).PublishContract<IGiven>(new Given());

        contracts.RevokeAll(Mod, 1);
        contracts.TryGet<IGiven>(out _).Should().BeTrue();
        contracts.RevokeAll(Mod, 2);
        contracts.TryGet<IGiven>(out _).Should().BeFalse();
    }

    private static RestrictedModApi ApiOf(
        ModSubScheduler unit,
        ModRegistry registry,
        IGameServices services,
        SystemExecutionContext? ownContext = null,
        IModContractStore? contracts = null)
    {
        var api = new RestrictedModApi(
            unit.ModId, new ModManifest { Id = unit.ModId }, registry, unit, contracts ?? new ModContractStore(),
            services, new KernelCapabilityRegistry(), ownContext: ownContext);
        unit.Api = api;
        return api;
    }

    /// <summary>A unit with one of each: a system that counts, a store with its claim, a seeder.</summary>
    private ModSubScheduler OpenWithEverything(string modId, int load, out Counter counter, bool managed = true)
    {
        var counts = new Counter();
        ModSubScheduler unit = _registry.Open(modId, load);
        RestrictedModApi api = ApiOf(unit, _registry, _services);
        api.RegisterSystem(_ => new CountingSystem(counts));
        if (managed)
            api.RegisterManagedComponent<ManagedState>();
        api.RegisterWorldSeeder(_ => { });
        counter = counts;
        return unit;
    }

    public interface IGiven : IModContract { }

    private sealed class Given : IGiven { }

    public sealed class Counter
    {
        public int Disposed { get; set; }
    }

    public struct Alpha : IComponent { public int Value; }

    public struct Zeta : IComponent { public int Value; }

    [ManagedStorage]
    public sealed class ManagedState : IComponent { }

    public sealed record Heard : IEvent;

    [Deferred]
    public sealed record Queued : IEvent;

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class CountingSystem(Counter counter) : SystemBase
    {
        public override void Update(float delta) { }

        protected override void OnDispose() => counter.Disposed++;
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class StayingSystem(Counter counter) : SystemBase
    {
        public override void Update(float delta) { }

        protected override void OnDispose() => counter.Disposed++;
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class FailingSystem : SystemBase
    {
        protected override void OnInitialize() => throw new InvalidOperationException("deliberate failure");

        public override void Update(float delta) { }
    }

    [SystemAccess(reads: new Type[0], writes: new Type[0])]
    [TickRate(TickRates.REALTIME)]
    public sealed class Reader : SystemBase
    {
        public ManagedStore<ManagedState>? Seen { get; private set; }

        public override void Update(float delta) => Seen = ManagedStore<ManagedState>();
    }
}
