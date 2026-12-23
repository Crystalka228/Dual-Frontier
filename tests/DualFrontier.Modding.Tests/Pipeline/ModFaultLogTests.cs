using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using DualFrontier.Core.Diagnostics;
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

    public ModFaultLogTests() => _log = new EngineLog(() => TextWriter.Null, () => _written);

    [Fact]
    public void TheFirstFaultIsWritten_AndTheLaterOnesAreCounted()
    {
        var handler = new ModFaultHandler(_log);

        handler.ReportFault(Mod, "system 'A': System.Exception: first");
        handler.ReportFault(Mod, "system 'B': System.Exception: second");
        handler.ReportFault(Mod, "system 'B': System.Exception: third");

        handler.GetFault(Mod).Should().Be(new ModFault("system 'A': System.Exception: first", Count: 3));
        Lines().Should().ContainSingle()
            .Which.Should().StartWith($"[FAULT][{Mod}] system 'A': System.Exception: first ");
    }

    /// <summary>The line is out when the reporter goes on, because the next thing can be the end of the process.</summary>
    [Fact]
    public void TheLineOfAFault_IsOutBeforeTheReporterGoesOn()
    {
        new ModFaultHandler(_log).ReportFault(Mod, "boom");

        _written.ToString().Should().Contain("boom");
    }

    [Fact]
    public void AClearedFault_StartsAgain()
    {
        var handler = new ModFaultHandler(_log);
        handler.ReportFault(Mod, "first load");

        handler.ClearFault(Mod);
        handler.GetFault(Mod).Should().BeNull();
        handler.ReportFault(Mod, "second load");

        handler.GetFault(Mod).Should().Be(new ModFault("second load", Count: 1));
        Lines().Should().HaveCount(2);
    }

    [Fact]
    public void ALongMessageOfManyLines_BecomesOneBoundedLine()
    {
        var handler = new ModFaultHandler(_log);

        handler.ReportFault(Mod, "a\r\nb\nc" + new string('x', 1_000_000));

        handler.GetFault(Mod)!.FirstMessage.Should().StartWith("a b cx").And.EndWith("x...");
        Lines().Should().ContainSingle()
            .Which.Length.Should().BeLessThan(ModFaultHandler.MaxMessageLength + 300);
    }

    [Fact]
    public void ManyThreadsReportingOneMod_WriteOneLineAndLoseNoCount()
    {
        var handler = new ModFaultHandler(_log);

        Parallel.For(0, 1000, _ => handler.ReportFault(Mod, "boom"));

        handler.GetFault(Mod)!.Count.Should().Be(1000);
        Lines().Should().ContainSingle();
    }

    [Fact]
    public async Task ALogThatNobodyReads_DoesNotHoldTheReporter()
    {
        using var pipe = new BlockedWriter();
        var handler = new ModFaultHandler(new EngineLog(() => TextWriter.Null, () => pipe));

        Task report = Task.Run(() => handler.ReportFault(Mod, "boom"));
        Task finished = await Task.WhenAny(report, Task.Delay(TimeSpan.FromSeconds(60)));

        finished.Should().BeSameAs(report);
        pipe.IsHeld.Should().BeTrue();
        handler.GetFault(Mod)!.Count.Should().Be(1);
    }

    [Fact]
    public void ALogThatThrows_DoesNotReachTheReporter()
    {
        _written.Dispose();
        var handler = new ModFaultHandler(_log);

        Action report = () => handler.ReportFault(Mod, "boom");

        report.Should().NotThrow();
        handler.GetFaultedMods().Should().Equal(Mod);
    }

    private string[] Lines()
    {
        _log.FlushBeforeTheEnd().Should().BeTrue();
        return _written.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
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
