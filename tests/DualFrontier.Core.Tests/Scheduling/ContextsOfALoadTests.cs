using System;
using System.Collections.Generic;
using AwesomeAssertions;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Contracts.Modding;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using Xunit;

namespace DualFrontier.Core.Tests.Scheduling;

/// <summary>
/// While a mod is exchanged, two loads of it are in the session under one id. So the context of its code says
/// which load it is and reaches the managed stores of that load, and what goes wrong there names the load.
/// </summary>
public sealed class ContextsOfALoadTests : IDisposable
{
    private readonly NativeWorld _world = new();
    private readonly GameServices _services = new();
    private readonly RecordingSink _sink = new();
    private readonly StoresOf _ofTheScheduler = new();
    private readonly StoresOf _ofTheLoad = new();

    public ContextsOfALoadTests() => SystemExecutionContext.PopContext();

    public void Dispose()
    {
        SystemExecutionContext.PopContext();
        _world.Dispose();
    }

    [Fact]
    public void AContext_HasTheLoadAndTheStoresOfItsMetadata()
    {
        var numbered = new Probe();
        var plain = new OtherProbe();

        Build(
            (numbered, new SystemMetadata(SystemOrigin.Mod, "a.mod", TickRates.REALTIME, ModLoad: 7, _ofTheLoad)),
            (plain, new SystemMetadata(SystemOrigin.Mod, "a.mod", TickRates.REALTIME)));

        numbered.Load.Should().Be(7);
        numbered.Stores.Should().BeSameAs(_ofTheLoad.Store);
        plain.Load.Should().Be(0);
        plain.Stores.Should().BeSameAs(_ofTheScheduler.Store);
    }

    [Fact]
    public void TheContextOfASeeder_HasThem()
    {
        ParallelSystemScheduler scheduler = Build();
        int load = -1;
        ManagedStore<Note>? stores = null;
        void Look()
        {
            load = SystemExecutionContext.Current!.ModLoad;
            stores = SystemExecutionContext.Current.ResolveManagedStore<Note>();
        }

        scheduler.RunOutsideGraph("a.mod.seeder", SystemOrigin.Mod, "a.mod", Look, modLoad: 7, _ofTheLoad);
        load.Should().Be(7);
        stores.Should().BeSameAs(_ofTheLoad.Store);

        scheduler.RunOutsideGraph("a.mod.seeder", SystemOrigin.Mod, "a.mod", Look);
        load.Should().Be(0);
        stores.Should().BeSameAs(_ofTheScheduler.Store);
    }

    [Fact]
    public void TheContextOfAMod_HasThem()
    {
        SystemExecutionContext context = Build().ContextOfMod("a.mod (outside its systems)", "a.mod", modLoad: 7, _ofTheLoad);

        context.ModLoad.Should().Be(7);
        context.ResolveManagedStore<Note>().Should().BeSameAs(_ofTheLoad.Store);
    }

    [Fact]
    public void AFault_CarriesTheLoadOfItsContext()
    {
        var system = new Probe { ThrowsInUpdate = true, ThrowsInItsHandler = true };
        ParallelSystemScheduler scheduler = Build(
            (system, new SystemMetadata(SystemOrigin.Mod, "a.mod", TickRates.REALTIME, ModLoad: 7)));

        _services.Pawns.Publish(new Signal());
        scheduler.ReleaseQuarantine("a.mod");
        scheduler.ExecuteTick(0.1f);

        _sink.Reports.Should().HaveCount(2).And.AllSatisfy(report =>
        {
            report.ModId.Should().Be("a.mod");
            report.ModLoad.Should().Be(7);
        });
    }

    [Fact]
    public void ASystemThatThrowsInInitialize_IsNamedWithItsMod()
    {
        var cause = new ArgumentException("no such thing");
        Action start = () => Build(
            (new Probe { ThrownInInitialize = cause }, new SystemMetadata(SystemOrigin.Mod, "a.mod", TickRates.REALTIME, ModLoad: 7)));

        SystemInitializeException thrown = start.Should().Throw<InvalidOperationException>()
            .Which.Should().BeOfType<SystemInitializeException>().Subject;
        thrown.ModId.Should().Be("a.mod");
        thrown.ModLoad.Should().Be(7);
        thrown.SystemName.Should().Be(typeof(Probe).FullName);
        thrown.InnerException.Should().BeSameAs(cause);
        thrown.Message.Should().Be(
            $"System '{typeof(Probe)}' (mod 'a.mod') threw during Initialize: System.ArgumentException: no such thing");
    }

    [Fact]
    public void ACoreSystemThatThrowsInInitialize_NamesNoMod()
    {
        var graph = new DependencyGraph();
        graph.AddSystem(new Probe { ThrownInInitialize = new ArgumentException("no such thing") });
        graph.Build();

        Action start = () => _ = new ParallelSystemScheduler(
            graph.GetPhases(), new TickScheduler(), new Dictionary<SystemBase, SystemMetadata>(), _sink, _world, _services);

        SystemInitializeException thrown = start.Should().Throw<SystemInitializeException>().Which;
        thrown.ModId.Should().BeNull();
        thrown.ModLoad.Should().Be(0);
        thrown.Message.Should().StartWith($"System '{typeof(Probe)}' (core) threw during Initialize: ");
    }

    private ParallelSystemScheduler Build(params (SystemBase System, SystemMetadata Metadata)[] systems)
    {
        var graph = new DependencyGraph();
        var metadata = new Dictionary<SystemBase, SystemMetadata>();
        foreach ((SystemBase system, SystemMetadata ofIt) in systems)
        {
            graph.AddSystem(system);
            metadata[system] = ofIt;
        }
        graph.Build();
        return new ParallelSystemScheduler(
            graph.GetPhases(), new TickScheduler(), metadata, _sink, _world, _services, _ofTheScheduler);
    }

    private sealed class RecordingSink : IModFaultSink
    {
        public List<ModFaultReport> Reports { get; } = new();

        public bool ReportFault(ModFaultReport report)
        {
            Reports.Add(report);
            return true;
        }
    }

    private sealed class StoresOf : IManagedStorageResolver
    {
        public ManagedStore<Note> Store { get; } = new("a.mod");

        public ManagedStore<T>? Resolve<T>(string modId) where T : class, IComponent => Store as ManagedStore<T>;
    }

    [ManagedStorage]
    internal sealed class Note : IComponent { }

    internal sealed record Signal : IEvent;

    internal struct State : IComponent { }

    internal struct OtherState : IComponent { }

    internal abstract class ProbeBase : SystemBase
    {
        public bool ThrowsInUpdate { get; init; }
        public bool ThrowsInItsHandler { get; init; }
        public Exception? ThrownInInitialize { get; init; }
        public int Load { get; private set; } = -1;
        public ManagedStore<Note>? Stores { get; private set; }

        protected override void OnInitialize()
        {
            if (ThrownInInitialize is not null)
                throw ThrownInInitialize;
            Load = SystemExecutionContext.Current!.ModLoad;
            Stores = ManagedStore<Note>();
            Services.Pawns.Subscribe<Signal>(_ => Handle());
        }

        public override void Update(float delta)
        {
            if (ThrowsInUpdate)
                throw new InvalidOperationException("update boom");
        }

        private void Handle()
        {
            if (ThrowsInItsHandler)
                throw new InvalidOperationException("handler boom");
        }
    }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(State) })]
    internal sealed class Probe : ProbeBase { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(OtherState) })]
    internal sealed class OtherProbe : ProbeBase { }
}
