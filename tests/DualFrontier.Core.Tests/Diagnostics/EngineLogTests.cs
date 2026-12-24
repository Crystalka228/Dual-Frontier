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

        // Not the flush at the end, which may put the engine first.
        SpinWait.SpinUntil(() => _console.ToString().Contains("last"), Patience).Should().BeTrue();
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

    /// <summary>No later line and no flush comes to help: the line that is behind the stuck one has to get out itself.</summary>
    [Fact]
    public void TheLastLineBehindAStuckOutput_NeedsNoOtherOne()
    {
        using var pipe = new UnreadPipe();
        var log = new EngineLog(() => pipe, () => _console);
        log.Write(EngineLogLevel.Info, "a.mod", "stuck", stream: EngineLogStream.Output);
        pipe.WaitUntilEntered(Patience);

        log.Write(EngineLogLevel.Error, "engine", "heard");

        SpinWait.SpinUntil(() => _console.ToString().Contains("heard"), Patience).Should().BeTrue();
    }

    /// <summary>
    /// The same when both lines wait before the thread takes the first one, as after a pause, in which it sleeps. It
    /// can wake up quicker than the second write comes, so there are several tries.
    /// </summary>
    [Fact]
    public void TheLastLineBehindAnOutputThatGetsStuckLater_NeedsNoOtherOneEither()
    {
        for (int i = 0; i < 5; i++)
        {
            using var pipe = new UnreadPipe();
            var console = new StringWriter();
            TextWriter output = TextWriter.Null;
            var log = new EngineLog(() => output, () => console);
            log.Write(EngineLogLevel.Info, "a.mod", "before the pause", stream: EngineLogStream.Output);
            log.FlushBeforeTheEnd().Should().BeTrue();
            Thread.Sleep(20);
            output = pipe;

            log.Write(EngineLogLevel.Info, "a.mod", "stuck", stream: EngineLogStream.Output);
            log.Write(EngineLogLevel.Error, "engine", "heard");

            SpinWait.SpinUntil(() => console.ToString().Contains("heard"), TimeSpan.FromSeconds(20)).Should().BeTrue();
        }
    }

    /// <summary>
    /// The mods have said more than a slow reader takes before the process ends, and why it ends is said last.
    /// </summary>
    [Fact]
    public void AtTheEnd_TheEngineIsHeard_BeforeWhatTheModsStillHadToSay()
    {
        const int Lines = 5000;
        var output = new SlowPipe();
        var log = new EngineLog(() => output, () => _console);
        for (int i = 1; i <= Lines; i++)
            log.Write(EngineLogLevel.Info, "a.mod", $"line {i}", stream: EngineLogStream.Output);
        log.Write(EngineLogLevel.Error, "engine", "why it ends");

        log.FlushBeforeTheEnd().Should().BeTrue();

        string[] engine = Written();
        engine[^1].Should().Be("[ERROR][engine] why it ends");
        engine[0].Should().StartWith("[WARNING][log] ").And.Contain(" lines before this one are lost");
        string[] mods = output.Taken;
        mods.Length.Should().BeLessThan(Lines);
        mods[^EngineLog.KeptAtTheEnd..].Should().Equal(
            Enumerable.Range(Lines - EngineLog.KeptAtTheEnd + 1, EngineLog.KeptAtTheEnd).Select(i => $"[INFO][a.mod] line {i}"));
        int lost = int.Parse(engine[0].Split(' ')[1]);
        (mods.Length + lost).Should().Be(Lines, "every line is out or counted");
    }

    /// <summary>
    /// The engine goes first only when there is no time for all. The output holds the lines until the process waits at
    /// its end, and then takes them at once. A loaded machine can be too slow for that, so there are several tries.
    /// </summary>
    [Fact]
    public void AtTheEnd_AQuickReaderGetsEverythingInItsOrder()
    {
        const int Lines = 2 * EngineLog.KeptAtTheEnd;
        string[] expected = [.. Enumerable.Range(1, Lines).Select(i => $"[INFO][a.mod] line {i}"), "[ERROR][engine] why it ends"];
        Enumerable.Range(0, 5).Any(_ => Ends().SequenceEqual(expected)).Should().BeTrue();

        static string[] Ends()
        {
            var both = new HeldUntilWaitedFor(Thread.CurrentThread);
            var log = new EngineLog(() => both, () => both);
            for (int i = 1; i <= Lines; i++)
                log.Write(EngineLogLevel.Info, "a.mod", $"line {i}", stream: EngineLogStream.Output);
            log.Write(EngineLogLevel.Error, "engine", "why it ends");
            both.TheEndBegins();
            log.FlushBeforeTheEnd().Should().BeTrue();
            return both.Taken;
        }
    }

    /// <summary>Whoever reads the engine has to learn how much of the other stream is gone, the line that is stuck included.</summary>
    [Fact]
    public void WhatWaitsForAStuckOutput_IsCounted()
    {
        const int Behind = 7;
        using var pipe = new UnreadPipe();
        var log = new EngineLog(() => pipe, () => _console);
        log.Write(EngineLogLevel.Info, "a.mod", "stuck", stream: EngineLogStream.Output);
        pipe.WaitUntilEntered(Patience);
        for (int i = 0; i < Behind; i++)
            log.Write(EngineLogLevel.Info, "a.mod", "behind it", stream: EngineLogStream.Output);
        log.Write(EngineLogLevel.Error, "engine", "heard");

        SpinWait.SpinUntil(() => _console.ToString().Contains("heard"), Patience).Should().BeTrue();

        Written()[0].Should().StartWith($"[WARNING][log] {Behind + 1} lines before this one are lost");
    }

    /// <summary>What a screen or a tick would pay for each line, when nobody reads: one wait, until a line is out again.</summary>
    [Fact]
    public void AfterAWaitInVain_TheNextLineThatGetsOut_MakesAFlushWaitAgain()
    {
        using var first = new UnreadPipe();
        TextWriter error = first;
        var log = new EngineLog(() => _console, () => error);
        log.Write(EngineLogLevel.Error, "engine", "stuck");
        log.Flush().Should().BeFalse();
        var slow = new SlowPipe();
        error = slow;
        first.Dispose();
        SpinWait.SpinUntil(log.Flush, Patience).Should().BeTrue();

        // A flush that returned at once would find the line still on its way.
        SpinWait.SpinUntil(() =>
        {
            log.Write(EngineLogLevel.Error, "engine", "again");
            return log.Flush();
        }, Patience).Should().BeTrue();
    }

    /// <summary>A line without a text takes memory too.</summary>
    [Fact]
    public void ShortLinesThatNobodyTakes_AreBoundedAsWell()
    {
        using var pipe = new UnreadPipe();
        var log = new EngineLog(() => _console, () => pipe);
        log.Write(EngineLogLevel.Error, "engine", "in the pipe");
        pipe.WaitUntilEntered(Patience);
        int most = EngineLog.MaxWaiting / EngineLog.EntryWeight;

        for (int i = 0; i < 2 * most; i++)
            log.Write(EngineLogLevel.Error, "a.mod", "", mark: "");
        log.Write(EngineLogLevel.Error, "engine", "the last word");
        pipe.Dispose();

        SpinWait.SpinUntil(() => pipe.Taken.Contains("the last word"), Patience).Should().BeTrue();
        pipe.Taken.Split(Environment.NewLine).Length.Should().BeLessThan(most + 10);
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

    /// <summary>
    /// The core rethrows its own fault, and that can end the process at once. The child is killed as soon as the
    /// fault is recorded.
    /// </summary>
    [Fact]
    public async Task AFaultOfTheCore_IsOutBeforeTheProcessCanEnd()
    {
        BoundedChildProcess.Result process = await BoundedChildProcess.RunAsync(
            DotnetHost.Command("exec", typeof(DyingProcess).Assembly.Location, DyingProcess.CoreFault),
            exitLimit: TimeSpan.FromMinutes(2), flushLimit: TimeSpan.FromSeconds(10));

        string[] lines = process.Stderr.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(2);
        lines[0].Should().StartWith("[FAULT][core] ").And.Contain("the core is broken");
        lines[1].Should().StartWith("[STACK] ");
        process.ExitCode.Should().NotBe(0);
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

    /// <summary>A stream that takes nothing until a thread has begun to wait.</summary>
    private sealed class HeldUntilWaitedFor(Thread waits) : TextWriter
    {
        private readonly List<string> _taken = new();
        private volatile bool _endBegins;

        public override Encoding Encoding => Encoding.UTF8;

        public string[] Taken
        {
            get
            {
                lock (_taken)
                    return _taken.ToArray();
            }
        }

        public void TheEndBegins() => _endBegins = true;

        public override void WriteLine(string? value)
        {
            if (!_endBegins || Taken.Length == 0)
                SpinWait.SpinUntil(() => _endBegins && (waits.ThreadState & System.Threading.ThreadState.WaitSleepJoin) != 0, Patience);
            lock (_taken)
                _taken.Add(value!);
        }
    }

    /// <summary>A pipe whose reader takes its time for each line.</summary>
    private sealed class SlowPipe : TextWriter
    {
        private readonly List<string> _taken = new();

        public override Encoding Encoding => Encoding.UTF8;

        public string[] Taken
        {
            get
            {
                lock (_taken)
                    return _taken.ToArray();
            }
        }

        public override void WriteLine(string? value)
        {
            Thread.Sleep(5);
            lock (_taken)
                _taken.Add(value!);
        }
    }
}
