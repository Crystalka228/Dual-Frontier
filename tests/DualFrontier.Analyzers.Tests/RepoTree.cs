using System;
using System.Collections.Generic;
using System.IO;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The repository as the tests that read it see it: the C# files git tracks. An untracked file is not part of
/// the tree, so it moves no pin.
/// </summary>
internal static class RepoTree
{
    /// <summary>
    /// The tracked <c>.cs</c> files under <paramref name="folder"/>, as paths relative to the root
    /// with forward slashes. It throws when there is none, because a census of nothing passes.
    /// </summary>
    public static IReadOnlyList<string> TrackedCsFiles(string folder)
    {
        string[] files = Array.FindAll(
            Git.Lines("ls-files", "--", folder), file => file.EndsWith(".cs", StringComparison.Ordinal));
        return files.Length > 0
            ? files
            : throw new InvalidOperationException($"git ls-files found no tracked .cs file under {folder}");
    }

    public static string Read(string relativePath) => File.ReadAllText(Path.Combine(Repository.Root, relativePath));
}
