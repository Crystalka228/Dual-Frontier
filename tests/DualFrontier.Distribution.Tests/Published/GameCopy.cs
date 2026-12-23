using System;
using System.Diagnostics;
using System.IO;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// A published folder copied out of the repository, where no file of the source tree can stand in for one that
/// is missing. A test may break its copy.
/// </summary>
internal sealed class GameCopy : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("df-distribution-game-").FullName;

    public GameCopy(PublishedKind kind)
    {
        PublishedFolder published = PublishedFolder.Of(kind);
        Folder = Path.Combine(_root, "game");
        Elsewhere = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(Elsewhere);
        foreach (string file in published.Files())
        {
            string target = Path.Combine(Folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(published.Path, file), target);
        }
    }

    public string Folder { get; }

    /// <summary>An empty directory beside the copy, to start the game from.</summary>
    public string Elsewhere { get; }

    /// <summary>Starts the program of the folder as a player does, with nothing on its command line.</summary>
    /// <param name="display">The value of DISPLAY.</param>
    public RunningGame Start(string display)
    {
        var info = new ProcessStartInfo(Path.Combine(Folder, "DualFrontier.Launcher"))
        {
            WorkingDirectory = Elsewhere,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment["DISPLAY"] = display;
        info.Environment.Remove("WAYLAND_DISPLAY");
        info.Environment["VK_LOADER_DRIVERS_SELECT"] = "*lvp*";
        // The runtime that runs this test, wherever it is installed.
        info.Environment["DOTNET_ROOT"] = Path.GetDirectoryName(DotnetHost.Path);
        return new RunningGame(Process.Start(info)!);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}
