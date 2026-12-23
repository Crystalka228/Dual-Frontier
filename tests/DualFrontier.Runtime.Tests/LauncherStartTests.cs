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
    private readonly string _root = Directory.CreateTempSubdirectory("df-launcher-start-").FullName;
    private readonly string _game;

    public LauncherStartTests()
    {
        _game = Directory.CreateDirectory(Path.Combine(_root, "game")).FullName;
        foreach (string file in Directory.GetFiles(AppContext.BaseDirectory, "DualFrontier.*"))
            File.Copy(file, Path.Combine(_game, Path.GetFileName(file)));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "game.manifest.json"), Manifest);
    }

    private string Manifest => Path.Combine(_game, "game.manifest.json");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    /// <summary>
    /// The process is started in a directory that holds a manifest: the refusal shows that it was not taken
    /// from there.
    /// </summary>
    [Fact]
    public void AnIncompleteFolder_IsOneLineAndExitCodeOne()
    {
        string elsewhere = Directory.CreateDirectory(Path.Combine(_root, "elsewhere")).FullName;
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
        (int exit, string error) = Start(_root, withDisplay: false);

        exit.Should().Be(1, error);
        error.TrimEnd().Should().StartWith("[CANNOT START] ").And.NotContain("\n").And.NotContain("Exception");
    }

    /// <summary>The runtime and the window exist by then, and the session has been released by the composer.</summary>
    [RequiresDisplayFact]
    public void ARefusalBehindTheWindow_StillEndsWithExitCodeOne()
    {
        string shaders = Directory.CreateDirectory(Path.Combine(_game, "assets", "shaders")).FullName;
        string source = ProgramDirectory.FindUpwards(
            Path.Combine("assets", "shaders"), Directory.Exists, out _)!;
        foreach (string file in Directory.GetFiles(Path.Combine(source, "assets", "shaders")))
            File.Copy(file, Path.Combine(shaders, Path.GetFileName(file)));

        (int exit, string error) = Start(_root);

        exit.Should().Be(1, error);
        error.Should().Contain("[SHUTDOWN] session closed")
            .And.Contain($"[CANNOT START] the game is incomplete: there are no mods in '{Path.Combine(_game, "mods")}'")
            .And.NotContain("Exception");
    }

    private (int Exit, string Error) Start(string workingDirectory, bool withDisplay = true)
    {
        string root = Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "";
        string dotnet = Path.Combine(root, "dotnet");
        var start = new ProcessStartInfo(File.Exists(dotnet) ? dotnet : "dotnet")
        {
            RedirectStandardError = true,
            WorkingDirectory = workingDirectory,
        };
        start.ArgumentList.Add(Path.Combine(_game, "DualFrontier.Launcher.dll"));
        if (!withDisplay)
            start.Environment.Remove("DISPLAY");

        using Process process = Process.Start(start)!;
        using var limit = new Timer(_ => process.Kill(), null, TimeSpan.FromMinutes(3), Timeout.InfiniteTimeSpan);
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, error);
    }
}
