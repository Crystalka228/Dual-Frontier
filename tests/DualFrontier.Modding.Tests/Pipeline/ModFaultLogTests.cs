using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Diagnostics;
using DualFrontier.Core.ECS;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// What <see cref="ModFaultHandler"/> writes and keeps (MOD_OS_ARCHITECTURE section 9.5, the fault
/// path). It runs inside a tick, so a broken or blocked log must not reach the simulation.
/// </summary>
public sealed class ModFaultLogTests
{
    private const string Mod = "tests.fault.log";

    private readonly StringWriter _written = new();
    private readonly EngineLog _log;
    private long _tick;

    public ModFaultLogTests() => _log = new EngineLog(() => TextWriter.Null, () => _written);

    [Fact]
    public void TheFirstFaultIsWritten_AndTheLaterOnesAreCounted()
    {
        ModFaultHandler handler = Handler();
        ModFaultReport first = Faults.Report(Mod, "first", system: "A");

        _tick = 7;
        handler.ReportFault(first);
        _tick = 8;
        handler.ReportFault(Faults.Report(Mod, "second", system: "B"));
        _tick = 11;
        handler.ReportFault(Faults.Report(Mod, "third", system: "B"));

        handler.GetFault(Mod).Should().Be(new ModFault(first, FirstTick: 7, LastTick: 11, Count: 3, IsCounted: true));
        handler.GetFault(Mod)!.FirstMessage.Should().Be($"system 'A' in Update: {Faults.Kind}: first");
        Lines().Should().ContainSingle()
            .Which.Should().StartWith($"[FAULT][{Mod}] system 'A' in Update: {Faults.Kind}: first -- contained: ");
    }

    /// <summary>The line is out when the reporter goes on, because the next thing can be the end of the process.</summary>
    [Fact]
    public void TheLineOfAFault_IsOutBeforeTheReporterGoesOn()
    {
        Handler().ReportFault(Faults.Report(Mod, "boom"));

        _written.ToString().Should().Contain("boom");
    }

    /// <summary>What a player sees of a fault is that the mod is gone, and then he asks why.</summary>
    [Fact]
    public void TheFaultOfAnUnloadedMod_StaysReadable_AndIsNoLongerCounted()
    {
        ModFaultHandler handler = Handler();
        handler.ReportFault(Faults.Report(Mod, "first load"));
        long before = handler.Revision;

        handler.ClearFault(Mod);

        handler.GetFault(Mod).Should().BeNull();
        handler.GetFaultedMods().Should().BeEmpty();
        ModFault ended = handler.GetLastFault(Mod)!;
        ended.First.Text.Should().Be("first load");
        ended.IsCounted.Should().BeFalse();
        handler.ReadFaults().Should().Equal(ended);
        handler.Revision.Should().BeGreaterThan(before);

        handler.ForgetEndedFault(Mod);
        handler.GetLastFault(Mod).Should().BeNull();
        handler.ReadFaults().Should().BeEmpty();
    }

    [Fact]
    public void AClearedFault_StartsAgain()
    {
        ModFaultHandler handler = Handler();
        handler.ReportFault(Faults.Report(Mod, "first load"));

        handler.ClearFault(Mod);
        handler.NoteLoaded(Mod);
        handler.ReportFault(Faults.Report(Mod, "second load")).Should().BeTrue();

        handler.GetFault(Mod)!.Count.Should().Be(1);
        handler.ReadFaults().Should().ContainSingle().Which.First.Text.Should().Be("second load");
        Lines().Should().HaveCount(2);
    }

    /// <summary>
    /// Code of the mod still ran after its unload. That is no fault of a mod that runs, so nothing has to stop and
    /// nothing has to be unloaded, and it cannot stand for ever as one that does.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFaultAfterTheUnload_IsOfAModThatHasLeft_FromTheStart(bool hadLeftAtFault)
    {
        ModFaultHandler handler = Handler();
        if (hadLeftAtFault)
            handler.ReportFault(Faults.Report(Mod, "while it ran"));
        handler.ClearFault(Mod);
        long before = handler.Revision;

        handler.ReportFault(Faults.Report(Mod, "late")).Should().BeFalse();
        handler.ReportFault(Faults.Report(Mod, "later")).Should().BeFalse();

        handler.GetFault(Mod).Should().BeNull();
        handler.GetFaultedMods().Should().BeEmpty();
        ModFault shown = handler.ReadFaults().Should().ContainSingle().Subject;
        shown.IsCounted.Should().BeFalse();
        shown.First.Text.Should().Be(hadLeftAtFault ? "while it ran" : "late", "why it left matters more");
        (handler.Revision > before).Should().Be(!hadLeftAtFault, "a screen is laid out again when there is something new");
        Lines()[^1].Should().StartWith($"[FAULT][{Mod}] {Faults.Kind}: late -- ").And.Contain("unloaded already");
        Lines().Should().HaveCount(hadLeftAtFault ? 2 : 1);
    }

    /// <summary>A screen shows an ended fault, so it has to hear that there is none any more.</summary>
    [Fact]
    public void AnEndedFaultThatIsForgotten_IsNewForAScreen()
    {
        ModFaultHandler handler = Handler();
        handler.ReportFault(Faults.Report(Mod, "boom"));
        handler.ClearFault(Mod);
        long before = handler.Revision;

        handler.ForgetEndedFault(Mod);
        handler.Revision.Should().BeGreaterThan(before);
        before = handler.Revision;
        handler.ForgetEndedFault(Mod);
        handler.Revision.Should().Be(before);
    }

    [Fact]
    public void ALongMessageOfManyLines_BecomesOneBoundedLine()
    {
        ModFaultHandler handler = Handler();

        handler.ReportFault(Faults.Report(Mod, "a\r\nb\nc" + new string('x', 1_000_000), system: new string('s', 1_000_000)));

        ModFault fault = handler.GetFault(Mod)!;
        fault.First.Text.Should().StartWith("a b cx").And.EndWith("x...");
        fault.FirstMessage.Length.Should().BeLessThan(ModFaultHandler.MaxMessageLength + 10);
        Lines().Should().ContainSingle()
            .Which.Length.Should().BeLessThan(ModFaultHandler.MaxMessageLength + 300);
    }

    [Fact]
    public void ManyThreadsReportingOneMod_WriteOneLineAndLoseNoCount()
    {
        ModFaultHandler handler = Handler();

        Parallel.For(0, 1000, _ => handler.ReportFault(Faults.Report(Mod, "boom")));

        handler.GetFault(Mod)!.Count.Should().Be(1000);
        Lines().Should().ContainSingle();
    }

    [Fact]
    public async Task ALogThatNobodyReads_DoesNotHoldTheReporter()
    {
        using var pipe = new BlockedWriter();
        var handler = new ModFaultHandler(new EngineLog(() => TextWriter.Null, () => pipe));

        Task report = Task.Run(() => handler.ReportFault(Faults.Report(Mod, "boom")));
        Task finished = await Task.WhenAny(report, Task.Delay(TimeSpan.FromSeconds(60)));

        finished.Should().BeSameAs(report);
        pipe.IsHeld.Should().BeTrue();
        handler.GetFault(Mod)!.Count.Should().Be(1);
    }

    [Fact]
    public void ALogThatThrows_DoesNotReachTheReporter()
    {
        _written.Dispose();
        ModFaultHandler handler = Handler();

        Action report = () => handler.ReportFault(Faults.Report(Mod, "boom"));

        report.Should().NotThrow();
        handler.GetFaultedMods().Should().Equal(Mod);
    }

    private ModFaultHandler Handler() => new(_log, () => _tick);

    private string[] Lines()
    {
        _log.FlushBeforeTheEnd().Should().BeTrue();
        return _written.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).ToArray();
    }

    /// <summary>A pipe that nobody reads: a write does not come back until the end of the test.</summary>
    private sealed class BlockedWriter : TextWriter
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _released = new();

        public bool IsHeld => _entered.Wait(TimeSpan.FromSeconds(60)) && !_released.IsSet;

        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value)
        {
            _entered.Set();
            _released.Wait();
        }

        protected override void Dispose(bool disposing) => _released.Set();
    }
}
