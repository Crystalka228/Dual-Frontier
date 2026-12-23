using System;
using System.IO;

namespace DualFrontier.DevBridge.Tests.Absence;

internal static class RepositoryFiles
{
    public static string Root { get; } = FindRoot();

    /// <summary>The output directory of the Launcher from the same build as this assembly.</summary>
    public static string LauncherOutput { get; } = Path.Combine(
        Root, "src", "DualFrontier.Launcher", "bin",
        new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, new DirectoryInfo(AppContext.BaseDirectory).Name);

    private static string FindRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "DualFrontier.sln")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new InvalidOperationException("DualFrontier.sln is not above the tests.");
    }
}
