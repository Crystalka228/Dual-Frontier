using System.IO;

namespace DualFrontier.Distribution.Tests;

/// <summary>Where the files of the repository lie that these tests read.</summary>
internal static class RepositoryFiles
{
    public static string DistributionProject { get; } =
        Path.Combine(Repository.Root, "distribution", "DualFrontier.Distribution.csproj");

    public static string GameManifest { get; } = Path.Combine(Repository.Root, "game.manifest.json");
}
