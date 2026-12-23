using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace DualFrontier.Analyzers.Tests;

/// <summary>
/// The repository as the tests that read it see it: its root, and the C# files git tracks. An
/// untracked file is not part of the tree, so it moves no pin.
/// </summary>
internal static class RepoTree
{
    public static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DualFrontier.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("repo root (DualFrontier.sln) not found");
    }

    /// <summary>
    /// The tracked <c>.cs</c> files under <paramref name="folder"/>, as paths relative to the root
    /// with forward slashes. It throws when there is none, because a census of nothing passes.
    /// </summary>
    public static IReadOnlyList<string> TrackedCsFiles(string folder)
    {
        using var process = Process.Start(new ProcessStartInfo
        {
            FileName = "git",
            Arguments = $"ls-files -- {folder}",
            WorkingDirectory = Root(),
            RedirectStandardOutput = true,
            UseShellExecute = false,
        }) ?? throw new InvalidOperationException("could not start git");

        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        var files = new List<string>();
        foreach (string line in output.Split('\n'))
        {
            string rel = line.Trim();
            if (rel.EndsWith(".cs", StringComparison.Ordinal))
            {
                files.Add(rel);
            }
        }

        if (process.ExitCode != 0 || files.Count == 0)
        {
            throw new InvalidOperationException($"git ls-files found no tracked .cs file under {folder}");
        }

        return files;
    }

    public static string Read(string relativePath) => File.ReadAllText(Path.Combine(Root(), relativePath));
}
