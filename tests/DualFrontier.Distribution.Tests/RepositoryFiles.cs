using System;
using System.IO;

namespace DualFrontier.Distribution.Tests;

/// <summary>Where the files of the repository lie that these tests read.</summary>
internal static class RepositoryFiles
{
    public static string Root { get; } = FindRoot();

    public static string DistributionProject { get; } =
        Path.Combine(Root, "distribution", "DualFrontier.Distribution.csproj");

    public static string GameManifest { get; } = Path.Combine(Root, "game.manifest.json");

    private static string FindRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "DualFrontier.sln")))
            directory = Path.GetDirectoryName(directory);
        return directory ?? throw new InvalidOperationException("DualFrontier.sln is not above the tests.");
    }
}
