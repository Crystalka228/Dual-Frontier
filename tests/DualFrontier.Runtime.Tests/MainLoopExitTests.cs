using System;
using System.Collections.Generic;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Launcher;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// The way out of the main loop (RESOURCE_OWNERSHIP_AND_LIFETIME section 4, the shutdown law): the
/// session goes before the renderer, whether the window was closed or a frame threw.
/// </summary>
[Collection(ConsoleErrorCollection.Name)]
public sealed class MainLoopExitTests : IDisposable
{
    private readonly TextWriter _standardError = Console.Error;
    private readonly StringWriter _written = new();
    private readonly List<string> _order = new();

    public MainLoopExitTests() => Console.SetError(TextWriter.Synchronized(_written));

    public void Dispose() => Console.SetError(_standardError);

    [Fact]
    public void ALoopThatEnds_ReleasesTheSessionAndThenTheRenderer()
    {
        Program.RunThenRelease(() => _order.Add("loop"), () => _order.Add("session"), () => _order.Add("renderer"));

        _order.Should().Equal("loop", "session", "renderer");
        _written.ToString().Should().BeEmpty();
    }

    [Fact]
    public void ALoopThatThrows_ReleasesInTheSameOrder_AndTheExceptionComesOutWithItsStack()
    {
        Action run = () => Program.RunThenRelease(
            FailingFrame, () => _order.Add("session"), () => _order.Add("renderer"));

        run.Should().Throw<InvalidOperationException>().WithMessage("frame boom")
            .Which.StackTrace.Should().Contain(nameof(FailingFrame));
        _order.Should().Equal("session", "renderer");
        _written.ToString().Should().Contain("frame boom").And.Contain(nameof(FailingFrame));
    }

    /// <summary>
    /// A missed fence ends the process inside the release of the session, so the failure must be
    /// written before that begins.
    /// </summary>
    [Fact]
    public void TheFailureIsWrittenBeforeAnythingIsReleased()
    {
        string writtenAtRelease = "";
        Action run = () => Program.RunThenRelease(
            FailingFrame, () => writtenAtRelease = _written.ToString(), () => { });

        run.Should().Throw<InvalidOperationException>();
        writtenAtRelease.Should().Contain("frame boom").And.Contain(nameof(FailingFrame));
    }

    [Fact]
    public void ABrokenStandardError_DoesNotKeepTheSessionFromItsRelease()
    {
        var broken = new StringWriter();
        broken.Dispose();
        Console.SetError(broken);

        Action run = () => Program.RunThenRelease(
            FailingFrame, () => _order.Add("session"), () => _order.Add("renderer"));

        run.Should().Throw<InvalidOperationException>().WithMessage("frame boom");
        _order.Should().Equal("session", "renderer");
    }

    private static void FailingFrame() => throw new InvalidOperationException("frame boom");
}

/// <summary>Standard error belongs to the process, so its users run alone.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ConsoleErrorCollection
{
    public const string Name = "ConsoleError";
}
