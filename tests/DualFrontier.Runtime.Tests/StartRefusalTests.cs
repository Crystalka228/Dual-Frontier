using System;
using System.Collections.Generic;
using System.IO;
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
