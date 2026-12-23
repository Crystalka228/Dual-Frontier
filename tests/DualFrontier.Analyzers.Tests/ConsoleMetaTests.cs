using System;
using System.Linq;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The engine speaks through one log. A write to the console from anywhere else can hold a tick for ever, when the
/// stream is a pipe that nobody reads, and it is missing from what a screen shows.
/// </summary>
public sealed class ConsoleMetaTests
{
    private static readonly string[] MayNameTheConsole =
    [
        // The log itself.
        "src/DualFrontier.Core/Diagnostics/EngineLog.cs",
        // Copies both streams for a tool and hands every call on.
        "src/DualFrontier.DevBridge/LogTee.cs",
        // The runtime does not know the log. A host hands it in, and without one it uses standard error.
        "src/DualFrontier.Runtime/Graphics/VulkanDevice.cs",
    ];

    [Fact]
    public void OnlyTheLog_WritesToTheConsole()
    {
        string[] writers = RepoTree.TrackedCsFiles("src")
            .Where(file => RepoTree.Read(file).Split('\n').Any(NamesTheConsole))
            .ToArray();

        writers.Should().BeEquivalentTo(MayNameTheConsole);
    }

    private static bool NamesTheConsole(string line)
        => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
            && Regex.IsMatch(line, @"\bConsole\s*\.\s*(Out|Error|Write|SetOut|SetError|OpenStandard)");
}
