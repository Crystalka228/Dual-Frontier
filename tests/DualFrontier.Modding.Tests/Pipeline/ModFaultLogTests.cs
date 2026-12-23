using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Application.Modding;
using Xunit;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>
/// What <see cref="ModFaultHandler"/> writes and keeps (MOD_OS_ARCHITECTURE section 9.5, the fault
/// path). It runs inside a tick, so a broken or blocked log must not reach the simulation.
/// </summary>
public sealed class ModFaultLogTests
{
    private const string Mod = "tests.fault.log";

    [Fact]
    public void TheFirstFaultIsWritten_AndTheLaterOnesAreCounted()
    {
        var log = new LineLog();
        var handler = new ModFaultHandler(log);

        handler.ReportFault(Mod, "system 'A': System.Exception: first");
        handler.ReportFault(Mod, "system 'B': System.Exception: second");
        handler.ReportFault(Mod, "system 'B': System.Exception: third");

        handler.GetFault(Mod).Should().Be(new ModFault("system 'A': System.Exception: first", Count: 3));
        log.WaitFor(1).Should().ContainSingle()
            .Which.Should().StartWith($"[FAULT][{Mod}] system 'A': System.Exception: first ");
    }

    [Fact]
    public void AClearedFault_StartsAgain()
    {
        var log = new LineLog();
        var handler = new ModFaultHandler(log);
        handler.ReportFault(Mod, "first load");

        handler.ClearFault(Mod);
        handler.GetFault(Mod).Should().BeNull();
        handler.ReportFault(Mod, "second load");

        handler.GetFault(Mod).Should().Be(new ModFault("second load", Count: 1));
        log.WaitFor(2).Should().HaveCount(2);
    }

    [Fact]
    public void ALongMessageOfManyLines_BecomesOneBoundedLine()
    {
        var log = new LineLog();
        var handler = new ModFaultHandler(log);

        handler.ReportFault(Mod, "a\r\nb\nc" + new string('x', 1_000_000));

        handler.GetFault(Mod)!.FirstMessage.Should().StartWith("a b cx").And.EndWith("x...");
        log.WaitFor(1).Should().ContainSingle()
            .Which.Length.Should().BeLessThan(ModFaultHandler.MaxMessageLength + 300);
    }

    [Fact]
    public void ManyThreadsReportingOneMod_WriteOneLineAndLoseNoCount()
    {
        var log = new LineLog();
        var handler = new ModFaultHandler(log);

        Parallel.For(0, 1000, _ => handler.ReportFault(Mod, "boom"));

        handler.GetFault(Mod)!.Count.Should().Be(1000);
        log.WaitFor(1).Should().ContainSingle();
    }

    [Fact]
    public async Task ALogThatNobodyReads_DoesNotHoldTheReporter()
    {
        using var log = new BlockedWriter();
        var handler = new ModFaultHandler(log);

        Task report = Task.Run(() => handler.ReportFault(Mod, "boom"));
        Task finished = await Task.WhenAny(report, Task.Delay(TimeSpan.FromSeconds(60)));

        finished.Should().BeSameAs(report);
        log.IsHeld.Should().BeTrue();
        handler.GetFault(Mod)!.Count.Should().Be(1);
    }

    [Fact]
    public void ALogThatThrows_DoesNotReachTheReporter()
    {
        var log = new StringWriter();
        log.Dispose();
        var handler = new ModFaultHandler(log);

        Action report = () => handler.ReportFault(Mod, "boom");

        report.Should().NotThrow();
        handler.GetFaultedMods().Should().Equal(Mod);
    }

    /// <summary>
    /// Collects the lines. The handler waits for its writer only briefly, so on a loaded machine a
    /// line can arrive after <c>ReportFault</c> has returned.
    /// </summary>
    private sealed class LineLog : TextWriter
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public override Encoding Encoding => Encoding.UTF8;

        public override void WriteLine(string? value) => _lines.Enqueue(value ?? string.Empty);

        public string[] WaitFor(int count)
        {
            SpinWait.SpinUntil(() => _lines.Count >= count, TimeSpan.FromSeconds(60));
            return _lines.ToArray();
        }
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
