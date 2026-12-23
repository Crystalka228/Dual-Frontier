using System;
using System.Diagnostics;
using System.IO;
using AwesomeAssertions;
using DualFrontier.Core.Interop;
using Xunit;

namespace DualFrontier.Runtime.Tests;

/// <summary>
/// The Launcher as a process, in a folder of its own outside the repository: the line and the exit code that
/// a player gets. What each refusal says is tested where it is thrown.
/// </summary>
public sealed class LauncherStartTests : IDisposable
{
    private readonly TempDirectory _temporary = new();
    private readonly string _game;

    public LauncherStartTests()
    {
        _game = Directory.CreateDirectory(Path.Combine(_temporary.Path, "game")).FullName;
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "DualFrontier.*"))
            File.Copy(file, Path.Combine(_game, Path.GetFileName(file)));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "game.manifest.json"), Manifest);
    }

    private string Manifest => Path.Combine(_game, "game.manifest.json");

    public void Dispose() => _temporary.Dispose();

    /// <summary>
    /// The process is started in a directory that holds a manifest: the refusal shows that it was not taken
    /// from there.
    /// </summary>
    [Fact]
    public void AnIncompleteFolder_IsOneLineAndExitCodeOne()
    {
        string elsewhere = Directory.CreateDirectory(Path.Combine(_temporary.Path, "elsewhere")).FullName;
        File.Move(Manifest, Path.Combine(elsewhere, "game.manifest.json"));

        (int exit, string error) = Start(elsewhere);

        exit.Should().Be(1, error);
        error.TrimEnd().Should().StartWith("[CANNOT START] the game is incomplete: game.manifest.json is missing")
            .And.NotContain("\n").And.NotContain(elsewhere);
    }

    [Fact]
    public void AComputerThatLacksSomething_IsOneLineAndExitCodeOne()
    {
        // Without a display, or without the libraries of one: this machine need not have them.
        (int exit, string error) = Start(_temporary.Path, withDisplay: false);

        exit.Should().Be(1, error);
        error.TrimEnd().Should().StartWith("[CANNOT START] ").And.NotContain("\n").And.NotContain("Exception");
    }

    /// <summary>
    /// The runtime, the window and the session exist by then. The release can hang or end the process, so
    /// the reason and the hint that belongs to it stand before the first line of the release.
    /// </summary>
    [RequiresDisplayFact]
    public void ARefusalBehindTheWindow_IsWrittenBeforeAnythingIsReleased()
    {
        CopyShadersTo(_game);
        File.WriteAllText(Path.Combine(_temporary.Path, "DualFrontier.sln"), "");

        (int exit, string error) = Start(_temporary.Path);

        exit.Should().Be(1, error);
        string[] lines = error.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(3, error);
        lines[0].Should().Be(
            $"[CANNOT START] the game is incomplete: there are no mods in '{Path.Combine(_game, "mods")}'; unpack the game again");
        lines[1].Should().StartWith("For a developer: ");
        lines[2].Should().StartWith("[SHUTDOWN] session closed");
    }

    /// <summary>
    /// The program finds the manifest of the folder around it, so it must not go on with assets of its own.
    /// </summary>
    [RequiresDisplayFact]
    public void TheAssets_AreLookedForFromTheManifest()
    {
        CopyShadersTo(_game);
        File.Move(Manifest, Path.Combine(_temporary.Path, "game.manifest.json"));

        (int exit, string error) = Start(_temporary.Path);

        exit.Should().Be(1, error);
        error.Should().StartWith("[CANNOT START] the game is incomplete: its folder 'assets/shaders' is missing " +
            $"(looked for {Path.Combine(_temporary.Path, "assets", "shaders")}, ").And.NotContain(_game);
    }

    private static void CopyShadersTo(string folder)
    {
        string shaders = Directory.CreateDirectory(Path.Combine(folder, "assets", "shaders")).FullName;
        string source = ProgramDirectory.FindUpwards(
            Path.Combine("assets", "shaders"), Directory.Exists, out _)!;
        foreach (string file in Directory.GetFiles(Path.Combine(source, "assets", "shaders")))
            File.Copy(file, Path.Combine(shaders, Path.GetFileName(file)));
    }

    private (int Exit, string Error) Start(string workingDirectory, bool withDisplay = true)
    {
        var start = new ProcessStartInfo(DotnetHost.Path, [Path.Combine(_game, "DualFrontier.Launcher.dll")])
        {
            WorkingDirectory = workingDirectory,
        };
        if (!withDisplay)
            start.Environment.Remove("DISPLAY");

        // A start that is refused takes a moment; the limits only stop a hang.
        BoundedChildProcess.Result run = BoundedChildProcess.Run(
            start, exitLimit: TimeSpan.FromMinutes(3), flushLimit: TimeSpan.FromSeconds(10));
        return (run.ExitCode, run.Stderr);
    }
}
