using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DualFrontier.Core.Diagnostics;
using Xunit;

namespace DualFrontier.Core.Tests.Diagnostics;

/// <summary>
/// The log of the engine: one line for each entry, in their order, and nothing that a broken, slow or unread
/// stream can do to whoever writes.
/// </summary>
public sealed class EngineLogTests
{
    /// <summary>Long enough for a loaded machine; a test that gets its answer never waits for it.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly StringWriter _console = new();

    [Fact]
    public void EveryEntry_IsOneLine_InTheOrderOfTheWrites_WhateverItsStream()
    {
        var log = new EngineLog(() => _console, () => _console);

        log.Write(EngineLogLevel.Info, "a.mod", "first", stream: EngineLogStream.Output);
        log.Write(EngineLogLevel.Error, "a.mod", "second\r\nand\nmore", mark: "[FAULT][a.mod]");
        log.Write(EngineLogLevel.Warning, "engine", null);
        log.Write(EngineLogLevel.Debug, "a.mod", "last", stream: EngineLogStream.Output);

        log.FlushBeforeTheEnd().Should().BeTrue();
        Written().Should().Equal(
            "[INFO][a.mod] first", "[FAULT][a.mod] second and more", "[WARNING][engine] ", "[DEBUG][a.mod] last");
    }

    [Fact]
    public void EachStream_GetsItsOwnEntries()
    {
        var output = new StringWriter();
        var log = new EngineLog(() => output, () => _console);

        log.Write(EngineLogLevel.Info, "a.mod", "a word of a mod", stream: EngineLogStream.Output);
        log.Write(EngineLogLevel.Info, "engine", "a word of the engine");

        log.FlushBeforeTheEnd().Should().BeTrue();
        output.ToString().Should().Contain("a word of a mod").And.NotContain("engine");
        Written().Should().Equal("[INFO][engine] a word of the engine");
    }

    [Fact]
    public void ALongText_IsCut()
    {
        var log = new EngineLog(() => _console, () => _console);

        log.Write(EngineLogLevel.Error, "a.mod", new string('x', 1_000_000));

        log.ReadLast().Should().ContainSingle().Which.Text.Should().HaveLength(EngineLog.MaxTextLength + 3).And.EndWith("x...");
    }

    [Fact]
    public void TheLastEntries_StayReadableAsData()
    {
        var log = new EngineLog(() => _console, () => _console);
        DateTimeOffset before = DateTimeOffset.UtcNow;

        for (int i = 0; i < EngineLog.MaxKept + 5; i++)
            log.Write(EngineLogLevel.Warning, "a.mod", $"entry {i}");

        IReadOnlyList<EngineLogEntry> last = log.ReadLast();
        last.Should().HaveCount(EngineLog.MaxKept);
        last[0].Text.Should().Be("entry 5");
        last[^1].Should().Match<EngineLogEntry>(entry =>
            entry.Level == EngineLogLevel.Warning && entry.Source == "a.mod" && entry.Time >= before);
        log.Written.Should().Be(EngineLog.MaxKept + 5);
    }

    [Fact]
    public void AnException_IsAShortLine_AndItsStackAnotherOne()
    {
        var log = new EngineLog(() => _console, () => _console);

        log.WriteWithStack(EngineLogLevel.Error, "engine", "it failed", Thrown(), "[FATAL]");

        log.FlushBeforeTheEnd().Should().BeTrue();
        Written().Should().HaveCount(2);
        Written()[0].Should().Be("[FATAL] it failed: System.InvalidOperationException: outer -- caused by System.IO.IOException: inner");
        Written()[1].Should().StartWith("[STACK] ").And.Contain($"{nameof(EngineLogTests)}.{nameof(Thrown)}");
    }

    /// <summary>The text of an exception of a mod is code of the mod.</summary>
    [Fact]
    public void AnExceptionWhoseTextThrows_IsWrittenAllTheSame()
    {
        var log = new EngineLog(() => _console, () => _console);

        log.WriteWithStack(EngineLogLevel.Error, "engine", "it failed", new BrokenText(), "[FATAL]");

        log.FlushBeforeTheEnd().Should().BeTrue();
        Written()[0].Should().StartWith("[FATAL] it failed: ").And.Contain(nameof(BrokenText));
    }

    [Fact]
    public void AStreamThatThrows_ReachesNobody_AndTheLogGoesOn()
    {
        bool broken = true;
        var log = new EngineLog(() => _console, () => broken ? throw new IOException("broken pipe") : _console);

        Action write = () => log.Write(EngineLogLevel.Error, "engine", "lost");
        write.Should().NotThrow();
        log.FlushBeforeTheEnd().Should().BeTrue();
        broken = false;
        write.Should().NotThrow();

        log.FlushBeforeTheEnd().Should().BeTrue();
        Written().Should().ContainSingle();
    }

    [Fact]
    public async Task AStreamThatNobodyReads_HoldsNoWriter_AndIsWaitedForOnce()
    {
        using var pipe = new UnreadPipe();
        var log = new EngineLog(() => _console, () => pipe);

        Task writing = Task.Run(() =>
        {
            for (int i = 0; i < 100_000; i++)
                log.Write(EngineLogLevel.Error, "engine", "nobody reads this");
        });
        (await Task.WhenAny(writing, Task.Delay(Patience))).Should().BeSameAs(writing);

        log.Flush().Should().BeFalse();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < 1000; i++)
            log.Flush().Should().BeFalse();

        // Each of them alone would wait a tenth of a second.
        Stopwatch.GetElapsedTime(start).Should().BeLessThan(TimeSpan.FromSeconds(50));
    }

    /// <summary>A tool that collects standard error need not read what the mods say.</summary>
    [Fact]
    public void AnOutputThatNobodyReads_DoesNotKeepTheEngineFromSpeaking()
    {
        using var pipe = new UnreadPipe();
        var log = new EngineLog(() => pipe, () => _console);
        log.Write(EngineLogLevel.Info, "a.mod", "stuck", stream: EngineLogStream.Output);
        pipe.WaitUntilEntered(Patience);

        SpinWait.SpinUntil(() =>
        {
            log.Write(EngineLogLevel.Error, "engine", "heard");
            Thread.Sleep(20);
            return _console.ToString().Contains("heard");
        }, Patience).Should().BeTrue();
        pipe.Dispose();

        // Read again, the stream gets what comes from now on.
        SpinWait.SpinUntil(() =>
        {
            log.Write(EngineLogLevel.Info, "a.mod", "again", stream: EngineLogStream.Output);
            Thread.Sleep(20);
            return pipe.Taken.Contains("again");
        }, Patience).Should().BeTrue();
    }

    /// <summary>What waits is bounded, and the last words are the ones that are kept.</summary>
    [Fact]
    public void WhatNobodyTakes_IsBounded_AndTheOldestGoesFirst()
    {
        using var pipe = new UnreadPipe();
        var log = new EngineLog(() => _console, () => pipe);
        log.Write(EngineLogLevel.Error, "engine", "in the pipe");
        pipe.WaitUntilEntered(Patience);
        string text = new('x', EngineLog.MaxTextLength);
        int more = 2 * EngineLog.MaxWaiting / text.Length;

        for (int i = 0; i < more; i++)
            log.Write(EngineLogLevel.Error, "engine", text);
        log.Write(EngineLogLevel.Error, "engine", "the last word");
        pipe.Dispose();

        SpinWait.SpinUntil(() => pipe.Taken.Contains("the last word"), Patience).Should().BeTrue();
        string taken = pipe.Taken;
        taken.Length.Should().BeLessThan(EngineLog.MaxWaiting + 100_000);
        taken.Should().Contain("lines before this one are lost");
    }

    /// <summary>
    /// The process is a real one, because a thread that puts lines out dies with it. Without the last flush only
    /// the first lines are there.
    /// </summary>
    [Theory]
    [InlineData(DyingProcess.Returns, "line")]
    [InlineData(DyingProcess.Throws, "nobody catches this")]
    [InlineData(DyingProcess.FailsFast, "a fail-fast")]
    public async Task TheLastLinesOfAProcess_AreNotLost(string end, string saysAfterThem)
    {
        BoundedChildProcess.Result process = await BoundedChildProcess.RunAsync(
            DotnetHost.Command("exec", typeof(DyingProcess).Assembly.Location, end),
            exitLimit: TimeSpan.FromMinutes(2), flushLimit: TimeSpan.FromSeconds(10));

        string[] lines = process.Stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        string last = $"[ERROR][dying] line {DyingProcess.Lines}";
        lines.Count(line => line.StartsWith("[ERROR][dying]", StringComparison.Ordinal)).Should().Be(DyingProcess.Lines);
        string.Join('\n', lines.SkipWhile(line => line != last)).Should().Contain(saysAfterThem);
        (process.ExitCode == 0).Should().Be(end == DyingProcess.Returns);
    }

    private string[] Written() => _console.ToString().Split(Environment.NewLine)[..^1];

    private static Exception Thrown()
    {
        try
        {
            throw new InvalidOperationException("outer", new IOException("inner"));
        }
        catch (InvalidOperationException ex)
        {
            return ex;
        }
    }

    private sealed class BrokenText : Exception
    {
        public override string Message => throw new NullReferenceException();
    }

    /// <summary>A pipe that nobody reads: a write comes back only when the test ends that.</summary>
    private sealed class UnreadPipe : TextWriter
    {
        private readonly ManualResetEventSlim _entered = new();
        private readonly ManualResetEventSlim _read = new();
        private readonly StringBuilder _taken = new();

        public override Encoding Encoding => Encoding.UTF8;

        public string Taken
        {
            get
            {
                lock (_taken)
                    return _taken.ToString();
            }
        }

        public void WaitUntilEntered(TimeSpan patience) => _entered.Wait(patience).Should().BeTrue();

        public override void WriteLine(string? value)
        {
            _entered.Set();
            _read.Wait();
            lock (_taken)
                _taken.AppendLine(value);
        }

        protected override void Dispose(bool disposing) => _read.Set();
    }
}
