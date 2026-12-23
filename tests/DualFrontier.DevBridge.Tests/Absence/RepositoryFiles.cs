using System;
using System.IO;

namespace DualFrontier.DevBridge.Tests.Absence;

internal static class RepositoryFiles
{
    /// <summary>The output directory of the Launcher from the same build as this assembly.</summary>
    public static string LauncherOutput { get; } = Path.Combine(
        Repository.Root, "src", "DualFrontier.Launcher", "bin",
        new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name, new DirectoryInfo(AppContext.BaseDirectory).Name);
}
