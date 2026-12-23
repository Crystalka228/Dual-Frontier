using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using DualFrontier.DevBridge.Client.Engine;
using Xunit;

namespace DualFrontier.DevBridge.Client.Tests;

/// <summary>The directory that holds a socket, and the log that is read when the engine is gone.</summary>
public sealed class FilesTests
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [UnixFact]
    public void APrivateDirectory_IsItsOwnersAlone_NewOrFoundWider()
    {
        using TempDirectory directory = new();
        Directory.CreateDirectory(directory.File("wide"));
        File.SetUnixFileMode(directory.File("wide"), OwnerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherExecute);

        PrivateDirectory.Create(directory.File("new"));
        PrivateDirectory.Create(directory.File("wide"));

        File.GetUnixFileMode(directory.File("new")).Should().Be(OwnerOnly);
        File.GetUnixFileMode(directory.File("wide")).Should().Be(OwnerOnly);
    }

    [Fact]
    public void TheTail_IsTheLastLines_ThatContainTheFilter()
    {
        using TempDirectory directory = new();
        File.WriteAllText(directory.File("log"), "a1\nb1\na2\r\nb2\n\nb3");

        LogFile.Tail(directory.File("log"), 3).Should().Equal("b2", "", "b3");
        LogFile.Tail(directory.File("log"), 5, "a").Should().Equal("a1", "a2");
        LogFile.Tail(directory.File("log"), 0).Should().BeEmpty();
        LogFile.Tail(directory.File("none"), 3).Should().BeEmpty();
    }

    [Fact]
    public void ALongLog_IsReadFromItsEnd_InWholeLines()
    {
        using TempDirectory directory = new();
        using (StreamWriter writer = new(directory.File("log")))
        {
            for (int i = 0; i < 20_000; i++)
            {
                writer.Write($"line {i:00000} of the log, long enough to pass the window\n");
            }
        }

        IReadOnlyList<string> tail = LogFile.Tail(directory.File("log"), 100_000);

        tail.Should().NotBeEmpty().And.OnlyContain(line => line.StartsWith("line "));
        tail[^1].Should().StartWith("line 19999");
        tail.Count.Should().BeLessThan(20_000);
    }
}
