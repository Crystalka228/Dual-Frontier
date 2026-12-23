using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AwesomeAssertions;
using DualFrontier.Core.Interop;
using DualFrontier.Launcher;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// What becomes of a start that this computer or this folder does not allow: one line, a release in the
/// order of the shutdown law (RESOURCE_OWNERSHIP_AND_LIFETIME section 4), and no crash. A defect stays one.
/// </summary>
[Collection(ConsoleErrorCollection.Name)]
public sealed class StartRefusalTests : IDisposable
{
    private readonly TextWriter _standardError = Console.Error;
    private readonly StringWriter _written = new();
    private readonly List<string> _order = new();
    private readonly string _folder = Directory.CreateTempSubdirectory("df-start-refusal-").FullName;

    public StartRefusalTests() => Console.SetError(TextWriter.Synchronized(_written));

    public void Dispose()
    {
        Console.SetError(_standardError);
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void ARefusedStart_SaysWhy_AndThenReleasesTheSessionTheRendererAndTheDevice()
    {
        bool started = TryStart(() => throw new CannotStartException("a file is missing", "unpack it"));

        started.Should().BeFalse();
        _order.Should().Equal("session after the line", "renderer", "device");
        _written.ToString().TrimEnd().Should().Be("[CANNOT START] a file is missing; unpack it");
    }

    /// <summary>What a start had begun is released on the way out of it, and that may end the process.</summary>
    [Fact]
    public void TheLineIsWritten_BeforeTheStartReleasesItsOwnParts()
    {
        TryStart(() =>
        {
            try
            {
                throw new CannotStartException("a file is missing", "unpack it");
            }
            finally
            {
                _order.Add(_written.ToString().Length > 0 ? "part after the line" : "part");
            }
        });

        _order.Should().Equal("part after the line", "session after the line", "renderer", "device");
    }

    /// <summary>
    /// The real parts and not stand-ins: the build of the tests has a manifest and no mods, so the start is
    /// refused when the window and the device exist already.
    /// </summary>
    [RequiresDisplayFact]
    public void ARefusedGame_HasLetGoOfTheDevice()
    {
        var game = new Game();

        Program.TryStart(game, captureFrames: false).Should().BeFalse();

        _written.ToString().Should().StartWith("[CANNOT START] the game is incomplete: there are no mods in");
        game.Session.Should().BeNull();
        game.Runtime.Should().NotBeNull();
        game.Runtime!.VulkanDevice.Handle.Should().Be(IntPtr.Zero);
        game.Runtime.VulkanInstance.Handle.Should().Be(IntPtr.Zero);
    }

    /// <summary>
    /// The runtime holds a connection to the display while the caller hears why it was not built, and none
    /// afterwards.
    /// </summary>
    [RequiresXcbFact]
    public void ARefusedRuntime_IsReleasedAfterTheCallerHasHeardWhy()
    {
        int before = OpenSockets();
        int whenHeard = -1;

        try
        {
            Runtime.Create(new RuntimeOptions { AssetsDirectory = "df-" + Guid.NewGuid().ToString("N") });
        }
        catch (CannotStartException) when ((whenHeard = OpenSockets()) >= 0)
        {
        }

        whenHeard.Should().BeGreaterThan(before);
        OpenSockets().Should().Be(before);

        static int OpenSockets() => Directory.GetFiles("/proc/self/fd")
            .Count(fd => new FileInfo(fd).LinkTarget?.StartsWith("socket:", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void AStartThatGoesWell_ReleasesNothing()
    {
        TryStart(() => { }).Should().BeTrue();

        _order.Should().BeEmpty();
        _written.ToString().Should().BeEmpty();
    }

    [Fact]
    public void ADefect_IsNeitherCaughtNorExplained()
    {
        Action start = () => TryStart(() => throw new InvalidOperationException("a mod threw"));

        start.Should().Throw<InvalidOperationException>().WithMessage("a mod threw");
        _order.Should().BeEmpty();
        _written.ToString().Should().BeEmpty();
    }

    [Fact]
    public void TheHintForADeveloper_IsWrittenInASourceTreeOnly()
    {
        var refusal = new CannotStartException("a file is missing", "unpack it", "build it");
        string program = Directory.CreateDirectory(Path.Combine(_folder, "bin")).FullName;

        Program.WriteRefusal(refusal, program);
        _written.ToString().Should().NotContain("build it");

        File.WriteAllText(Path.Combine(_folder, "DualFrontier.sln"), "");
        Program.WriteRefusal(refusal, program);
        _written.ToString().TrimEnd().Should().EndWith(
            $"[CANNOT START] a file is missing; unpack it{Environment.NewLine}For a developer: build it");
    }

    [Fact]
    public void ABrokenStandardError_DoesNotKeepThePartsFromTheirRelease()
    {
        var broken = new StringWriter();
        broken.Dispose();
        Console.SetError(broken);

        TryStart(() => throw new CannotStartException("a file is missing", "unpack it")).Should().BeFalse();

        _order.Should().HaveCount(3);
    }

    private bool TryStart(Action start) => Program.TryStart(
        start,
        () => _order.Add(_written.ToString().Length > 0 ? "session after the line" : "session"),
        () => _order.Add("renderer"),
        () => _order.Add("device"));
}
