using System;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The clock of the system can be set back or ahead at any moment, so nothing in src measures time with it:
/// that is what <c>FrameClock</c> and <c>Stopwatch</c> are for. No other test can show a wrong use, because
/// it would have to set the clock of the computer.
/// </summary>
public sealed class SystemClockMetaTests
{
    // They write down when something happened and compare it with nothing.
    private static readonly string[] TimeStamps =
    [
        "src/DualFrontier.Core/Diagnostics/EngineLog.cs", "src/DualFrontier.Runtime/Diagnostic/ValidationLog.cs",
    ];

    private static readonly Regex SystemClock = new(@"\bDateTime(Offset)?\s*\.\s*(Utc)?Now\b|\bEnvironment\s*\.\s*TickCount");

    [Fact]
    public void NothingInSrc_MeasuresTimeWithTheClockOfTheSystem()
        => RepoTree.TrackedCsFiles("src")
            .Where(file => SystemClock.IsMatch(RepoTree.Read(file)))
            .Should().BeEquivalentTo(TimeStamps);
}
