using System;
using System.IO;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

public sealed class LogTeeTests : IDisposable
{
    private readonly TextWriter _output = Console.Out;
    private readonly TextWriter _error = Console.Error;
    private readonly StringWriter _shownOutput = new();
    private readonly StringWriter _shownError = new();
    private readonly LogLines _lines = new();

    public LogTeeTests()
    {
        Console.SetOut(_shownOutput);
        Console.SetError(_shownError);
    }

    public void Dispose()
    {
        Console.SetOut(_output);
        Console.SetError(_error);
    }

    [Fact]
    public void TheConsoleShowsWhatItShowedWithoutTheTee()
    {
        WriteInManyWays();
        string withoutOutput = _shownOutput.ToString();
        string withoutError = _shownError.ToString();
        _shownOutput.GetStringBuilder().Clear();
        _shownError.GetStringBuilder().Clear();

        using (LogTee.Install(_lines))
            WriteInManyWays();

        withoutOutput.Should().NotBeEmpty();
        _shownOutput.ToString().Should().Be(withoutOutput);
        _shownError.ToString().Should().Be(withoutError);
    }

    [Fact]
    public void BothStreamsAreKeptInOrder_LineByLine()
    {
        using (LogTee.Install(_lines))
        {
            Console.Write("[a] fir");
            Console.Error.WriteLine("[b] between");
            Console.Write("st\r\n[a] second\n[a] unfinished");
        }

        _lines.Tail(10, "").Should().Be("[b] between\n[a] first\n[a] second\n");
        _lines.Tail(10, "[a]").Should().Be("[a] first\n[a] second\n");
        _lines.Tail(1, "[a]").Should().Be("[a] second\n");
        _lines.Tail(0, "").Should().BeEmpty();
        _lines.Tail(10, "[A]").Should().BeEmpty();
        _lines.Tail(uint.MaxValue, "between").Should().Be("[b] between\n");
    }

    [Fact]
    public void TheLogIsBoundedInLinesAndInTheirLength()
    {
        using (LogTee.Install(_lines))
        {
            for (int i = 0; i < LogLines.MaxLines + 5; i++)
                Console.WriteLine($"line {i}");
            Console.Write(new string('x', LogLines.MaxLineLength));
            Console.WriteLine();
            for (int i = 0; i < 100; i++)
                Console.Write(new string('y', LogLines.MaxLineLength));
            Console.WriteLine();
        }

        string[] kept = _lines.Tail(uint.MaxValue, "").Split('\n')[..^1];
        kept.Should().HaveCount(LogLines.MaxLines);
        kept[0].Should().Be("line 7");
        kept[^2].Should().Be(new string('x', LogLines.MaxLineLength));
        kept[^1].Should().Be(new string('y', LogLines.MaxLineLength) + LogLines.CutMark);
    }

    /// <summary>A progress bar never ends its line.</summary>
    [Fact]
    public void ALineThatNeverEnds_DoesNotGrow()
    {
        Console.SetOut(TextWriter.Null);
        string part = new('z', 1 << 20);
        using LogTee tee = LogTee.Install(_lines);
        long before = GC.GetTotalMemory(forceFullCollection: true);

        for (int i = 0; i < 64; i++)
            Console.Write(part);

        (GC.GetTotalMemory(forceFullCollection: true) - before).Should().BeLessThan(16 << 20);
        GC.KeepAlive(tee);
    }

    [Fact]
    public void AfterTheTee_TheConsoleIsTheOneOfBefore()
    {
        TextWriter output = Console.Out;
        TextWriter error = Console.Error;

        using (LogTee.Install(_lines))
        {
            Console.Out.Should().NotBeSameAs(output);
            Console.Error.Should().NotBeSameAs(error);
        }

        Console.WriteLine("later");
        Console.Error.WriteLine("later still");
        _shownOutput.ToString().Should().Be("later" + Environment.NewLine);
        _shownError.ToString().Should().Be("later still" + Environment.NewLine);
        _lines.Tail(10, "").Should().BeEmpty();
    }

    private static void WriteInManyWays()
    {
        Console.Write('a');
        Console.Write(1.5);
        Console.Write("text\nmore");
        Console.WriteLine();
        Console.WriteLine((string?)null);
        Console.WriteLine("line");
        Console.WriteLine("{0}-{1}", 1, 2);
        Console.WriteLine(new[] { 'x', 'y' }, 0, 1);
        Console.Out.Write("span".AsSpan());
        Console.Out.WriteLine("span line".AsSpan());
        Console.Out.Write((object)42);
        Console.Out.Flush();
        Console.Error.WriteLine(new InvalidOperationException("with a\nline break"));
    }
}
