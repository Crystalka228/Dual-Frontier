using System;
using System.Diagnostics;
using System.IO;
using AwesomeAssertions;
using DualFrontier.DevBridge.Tests.Absence;
using Xunit;

namespace DualFrontier.DevBridge.Tests.Bridge;

/// <summary>What the Launcher does with a flag of the bridge that it knows and cannot serve.</summary>
public sealed class LauncherMenuFlagTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(1);

    /// <summary>The process has no display, so one that went on would fail in another way.</summary>
    [Fact]
    public void TheLauncher_RefusesTheMenuFlag_UntilItHasAMenu()
    {
        using var directory = new TempDirectory();
        string socket = directory.File("s");
        ProcessStartInfo start = DotnetHost.Command(
            Path.Combine(RepositoryFiles.LauncherOutput, "DualFrontier.Launcher.dll"),
            $"--dev-bridge={socket}", "--dev-bridge-menu");
        start.Environment.Remove("DISPLAY");
        start.Environment.Remove("WAYLAND_DISPLAY");

        BoundedChildProcess.Result ended = BoundedChildProcess.Run(start, Limit, Limit);

        ended.ExitCode.Should().Be(2, ended.Stderr);
        ended.Stderr.Should().Contain("the engine does not start: '--dev-bridge-menu' needs a main menu");
        File.Exists(socket).Should().BeFalse();
    }
}
