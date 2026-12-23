using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace DualFrontier.Distribution.Tests.Published;

/// <summary>
/// One of the folders a publish makes in the repository, and whether it can prove anything about the sources
/// beside it.
/// </summary>
internal sealed class PublishedFolder
{
    private static readonly PublishedFolder Player = new("dist", "dotnet publish distribution -c Release");

    private static readonly PublishedFolder WithTheBridge =
        new("dist-devbridge", "dotnet publish distribution -c Release -p:DevBridge=true");

    // What a published folder is made from. Documents and the native selftest are not in it.
    private static readonly string[] Sources =
    [
        "src", "mods", "distribution", "native", "assets/shaders", "tools/DualFrontier.Mod.ManifestRewriter",
        "game.manifest.json", "global.json", "Directory.*", ":!*.md", ":!native/*/test",
    ];

    private readonly string _name;
    private readonly string _command;
    private readonly Lazy<string?> _unusable;

    private PublishedFolder(string name, string command)
    {
        _name = name;
        _command = command;
        Path = System.IO.Path.Combine(RepositoryFiles.Root, name);
        _unusable = new Lazy<string?>(WhyUnusable);
    }

    public string Path { get; }

    /// <summary>
    /// Why this folder says nothing about the sources, with the command that changes it; null when it does.
    /// </summary>
    public string? Unusable => _unusable.Value;

    public static PublishedFolder Of(PublishedKind kind)
        => kind == PublishedKind.Player ? Player : WithTheBridge;

    /// <summary>The names of all files, from the folder on, with a slash between directories.</summary>
    public List<string> Files()
        => Directory.GetFiles(Path, "*", SearchOption.AllDirectories)
            .Select(file => System.IO.Path.GetRelativePath(Path, file))
            .ToList();

    /// <summary>
    /// Two questions, because each misses what the other sees. The build writes its commit into every assembly:
    /// that finds a folder of another commit, also one that was copied here just now. A change that is not
    /// committed has no commit: there the times tell. The time of the folder is that of its last entry, and a
    /// publish makes them all new.
    /// </summary>
    private string? WhyUnusable()
    {
        if (!Directory.Exists(Path))
            return $"there is no {_name}/; make it with `{_command}`";

        try
        {
            string commit = Git("rev-parse", "HEAD")[0];
            foreach (string assembly in Directory.GetFiles(Path, "DualFrontier.*.dll", SearchOption.AllDirectories))
            {
                string? version = FileVersionInfo.GetVersionInfo(assembly).ProductVersion;
                if (version?.EndsWith("+" + commit, StringComparison.Ordinal) != true)
                {
                    return $"{_name}/ is not of the commit {commit[..8]}: {System.IO.Path.GetFileName(assembly)} is " +
                        $"{version ?? "of none"}; make it again with `{_command}`";
                }
            }

            DateTime published = Directory.GetLastWriteTimeUtc(Path);
            string? newer = Git(["ls-files", "--cached", "--others", "--exclude-standard", "--", .. Sources])
                .FirstOrDefault(file => File.GetLastWriteTimeUtc(System.IO.Path.Combine(RepositoryFiles.Root, file)) > published);
            if (newer is not null)
                return $"{newer} has changed since {_name}/ was made; make it again with `{_command}`";
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return $"without git nobody can tell whether {_name}/ is of these sources: {ex.Message}";
        }

        // Both forms go to the same folder, and the list of files is that of the one without a runtime.
        return File.Exists(System.IO.Path.Combine(Path, "libcoreclr.so"))
            ? $"{_name}/ holds a .NET runtime of its own; make the other form with `{_command}`"
            : null;
    }

    private static string[] Git(params string[] arguments)
    {
        var info = new ProcessStartInfo("git") { WorkingDirectory = RepositoryFiles.Root, RedirectStandardOutput = true };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);
        using Process git = Process.Start(info)!;
        string output = git.StandardOutput.ReadToEnd();
        git.WaitForExit();
        return git.ExitCode == 0
            ? output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            : throw new InvalidOperationException($"git {string.Join(' ', arguments)} ended with {git.ExitCode}");
    }
}
