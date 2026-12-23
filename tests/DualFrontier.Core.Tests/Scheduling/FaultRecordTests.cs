using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Contracts.Attributes;
using DualFrontier.Contracts.Core;
using DualFrontier.Core.Bus;
using DualFrontier.Core.ECS;
using DualFrontier.Core.Interop;
using DualFrontier.Core.Scheduling;
using Xunit;

namespace DualFrontier.Core.Tests.Scheduling;

/// <summary>
/// What is recorded about a fault (CONCURRENCY_AND_MEMORY_MODEL section 7, fault policy): the text
/// that goes to the sink for a mod, and the record on standard error for the core.
/// </summary>
[Collection("SharedNativeSingleton")]
public sealed class FaultRecordTests : IDisposable
{
    private readonly NativeWorld _world = new();
    private readonly GameServices _services = new();
    private readonly RecordingSink _sink = new();
    private readonly TextWriter _standardError = Console.Error;
    private readonly StringWriter _written = new();

    public FaultRecordTests() => Console.SetError(TextWriter.Synchronized(_written));

    public void Dispose()
    {
        Console.SetError(_standardError);
        _world.Dispose();
    }

    [Fact]
    public void AModFault_NamesTheSystemTheExceptionAndTheMessage()
    {
        ParallelSystemScheduler scheduler = Build(new Faulty { Throws = true }, mod: "tests.mod");

        scheduler.ExecuteTick(0.1f);

        _sink.Messages.Should().Equal(
            $"system '{typeof(Faulty).FullName}' in Update: System.InvalidOperationException: update boom");
        _sink.Reports.Should().Equal(new ModFaultReport(
            "tests.mod", typeof(Faulty).FullName, ModActivity.Update, EventType: null,
            "System.InvalidOperationException", "update boom"));
        _written.ToString().Should().BeEmpty("the sink decides what is written about a mod");
    }

    /// <summary>The text of an exception is code of the mod as well, and it runs while the fault is recorded.</summary>
    [Fact]
    public void AModFault_WhoseCauseHasABrokenText_IsStillContainedAndRecorded()
    {
        ParallelSystemScheduler scheduler = Build(new Faulty { Throws = true, Cause = new BrokenText() }, mod: "tests.mod");

        scheduler.ExecuteTick(0.1f);

        _sink.Messages.Should().ContainSingle().Which.Should()
            .Contain("update boom").And.EndWith($"{typeof(BrokenText)}: (its text cannot be read)");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AModFaultInADelivery_IsReportedAndSkipsTheMod(bool deferred)
    {
        var system = new Faulty { HandlerThrows = true };
        ParallelSystemScheduler scheduler = Build(system, mod: "tests.mod");
        var quarantined = new List<string>();
        scheduler.OnModQuarantined = (modId, _) => quarantined.Add(modId);

        Publish(deferred);
        Publish(deferred);
        _services.FlushDeferred();
        scheduler.ExecuteTick(0.1f);

        system.Ticks.Should().Be(0);
        quarantined.Should().Equal("tests.mod");
        _sink.Messages.Should().HaveCount(2).And.AllBe(
            $"system '{typeof(Faulty).FullName}' in its handler of {(deferred ? typeof(DeferredSignal) : typeof(SyncSignal))}: " +
            "System.InvalidOperationException: handler boom");
        _sink.Reports.Should().AllSatisfy(report =>
        {
            report.Activity.Should().Be(ModActivity.EventHandler);
            report.EventType.Should().Be((deferred ? typeof(DeferredSignal) : typeof(SyncSignal)).ToString());
        });

        scheduler.ReleaseQuarantine("tests.mod");
        scheduler.ExecuteTick(0.1f);
        system.Ticks.Should().Be(1);
    }

    [Fact]
    public void ACoreFault_IsWrittenWithItsStack_AndRethrown()
    {
        ParallelSystemScheduler scheduler = Build(new Faulty { Throws = true }, mod: null);

        Action tick = () => scheduler.ExecuteTick(0.1f);

        tick.Should().Throw<AggregateException>().WithInnerException<InvalidOperationException>();
        _written.ToString().Should()
            .Contain($"[FAULT][core] system '{typeof(Faulty).FullName}' in Update")
            .And.Contain("System.InvalidOperationException: update boom")
            .And.Contain($"at {typeof(Faulty).FullName!.Replace('+', '.')}.Update(");
        _sink.Messages.Should().BeEmpty();
    }

    /// <summary>
    /// The publisher of a synchronous event can contain the rethrown fault, so the process may go
    /// on and the handler may throw again.
    /// </summary>
    [Fact]
    public void ACoreHandlerThatKeepsThrowing_IsWrittenOnce()
    {
        Build(new Faulty { HandlerThrows = true }, mod: null);

        for (int i = 0; i < 3; i++)
        {
            Action publish = () => Publish(deferred: false);
            publish.Should().Throw<InvalidOperationException>();
        }

        _written.ToString().Split("[FAULT][core]").Should().HaveCount(2);
    }

    private void Publish(bool deferred)
    {
        if (deferred)
            _services.Pawns.Publish(new DeferredSignal());
        else
            _services.Pawns.Publish(new SyncSignal());
    }

    private ParallelSystemScheduler Build(Faulty system, string? mod)
    {
        var graph = new DependencyGraph();
        graph.AddSystem(system);
        graph.Build();
        var metadata = new Dictionary<SystemBase, SystemMetadata>();
        if (mod is not null)
            metadata[system] = new SystemMetadata(SystemOrigin.Mod, mod, TickRates.REALTIME);
        return new ParallelSystemScheduler(
            graph.GetPhases(), new TickScheduler(), metadata, _sink, _world, _services);
    }

    private sealed class RecordingSink : IModFaultSink
    {
        public List<ModFaultReport> Reports { get; } = new();

        public IEnumerable<string> Messages => Reports.Select(report => report.Describe());

        public bool ReportFault(ModFaultReport report)
        {
            Reports.Add(report);
            return true;
        }
    }

    private sealed class BrokenText : Exception
    {
        public override string Message => throw new NullReferenceException();
    }

    internal sealed record SyncSignal : IEvent;

    [Deferred]
    internal sealed record DeferredSignal : IEvent;

    internal struct State : IComponent { }

    [SystemAccess(reads: new Type[0], writes: new[] { typeof(State) })]
    internal sealed class Faulty : SystemBase
    {
        public bool Throws { get; init; }
        public Exception? Cause { get; init; }
        public bool HandlerThrows { get; init; }
        public int Ticks;

        protected override void OnInitialize()
        {
            Services.Pawns.Subscribe<SyncSignal>(_ => Handle());
            Services.Pawns.Subscribe<DeferredSignal>(_ => Handle());
        }

        public override void Update(float delta)
        {
            Ticks++;
            if (Throws)
                throw new InvalidOperationException("update boom", Cause);
        }

        private void Handle()
        {
            if (HandlerThrows)
                throw new InvalidOperationException("handler boom");
        }
    }
}
