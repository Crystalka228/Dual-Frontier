using System;
using System.IO;

namespace DualFrontier.Tests.Shared;

/// <summary>
/// The working tree this build came from: the directory above the test that holds the solution file. Not the
/// one that holds <c>.git</c>, because a copy of the tree without git is a tree as well.
/// </summary>
internal static class Repository
{
    private const string Marker = "DualFrontier.sln";

    public static string Root { get; } = FindRoot();

    /// <summary>A compiled shader of the runtime.</summary>
    public static string Shader(string fileName) => Path.Combine(Root, "assets", "shaders", fileName);

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, Marker)))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException($"{Marker} is in no directory above {AppContext.BaseDirectory}");
    }
}
