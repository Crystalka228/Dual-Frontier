using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace DualFrontier.Distribution.Tests;

/// <summary>
/// The distribution project in a temporary repository that holds nothing else, so that a target which deletes
/// can run without the real dist/ in reach.
/// </summary>
internal sealed class ProjectCopy : IDisposable
{
    public ProjectCopy()
    {
        Root = Directory.CreateTempSubdirectory("df-distribution-tests-").FullName;
        Directory.CreateDirectory(Path.Combine(Root, "distribution"));
        foreach (string file in new[]
        {
            "global.json", "Directory.Build.props", "game.manifest.json",
            Path.Combine("distribution", Path.GetFileName(RepositoryFiles.DistributionProject)),
        })
        {
            File.Copy(Path.Combine(RepositoryFiles.Root, file), Path.Combine(Root, file));
        }
    }

    public string Root { get; }

    /// <summary>Makes a folder with one file that no distribution has, and says where that file is.</summary>
    public string FolderWithAStranger(string name, bool withManifest)
    {
        string folder = Path.Combine(Root, name);
        Directory.CreateDirectory(folder);
        if (withManifest)
            File.Copy(RepositoryFiles.GameManifest, Path.Combine(folder, "game.manifest.json"));
        string stranger = Path.Combine(folder, "stranger.txt");
        File.WriteAllText(stranger, "not of the game");
        return stranger;
    }

    /// <summary>Runs one target of the project and nothing before it but what it depends on.</summary>
    public async Task<(int ExitCode, string Output)> RunAsync(string target, params string[] properties)
    {
        var info = new ProcessStartInfo(DotnetHost())
        {
            WorkingDirectory = Path.Combine(Root, "distribution"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add("msbuild");
        info.ArgumentList.Add("-t:" + target);
        info.ArgumentList.Add("-nologo");
        foreach (string property in properties)
            info.ArgumentList.Add("-p:" + property);

        // `dotnet test` leaves settings of its own MSBuild behind, a DevBridge from the caller's environment
        // would be read as the property, and a node that stays would hold the pipes open.
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            string name = (string)variable.Key;
            if (name.StartsWith("MSBUILD", StringComparison.OrdinalIgnoreCase)
                || name.Equals("DevBridge", StringComparison.OrdinalIgnoreCase))
            {
                info.Environment.Remove(name);
            }
        }
        info.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        using Process process = Process.Start(info)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> errors = process.StandardError.ReadToEndAsync();
        try
        {
            // Seconds of work; the limit only stops a hang.
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        return (process.ExitCode, await output + await errors);
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);

    private static string DotnetHost()
        => Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet"
            ? Environment.ProcessPath!
            : Path.Combine(Environment.GetEnvironmentVariable("DOTNET_ROOT") ?? "", "dotnet");
}
