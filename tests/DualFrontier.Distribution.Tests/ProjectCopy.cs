using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace DualFrontier.Distribution.Tests;

/// <summary>
/// The distribution project in a temporary repository that holds nothing else, so that a target which deletes
/// can run without the real dist/ in reach.
/// </summary>
internal sealed class ProjectCopy : IDisposable
{
    private readonly TempDirectory _temporary = new();

    public ProjectCopy()
    {
        Directory.CreateDirectory(Path.Combine(Root, "distribution"));
        foreach (string file in new[]
        {
            "global.json", "Directory.Build.props", "game.manifest.json",
            Path.Combine("distribution", Path.GetFileName(RepositoryFiles.DistributionProject)),
        })
        {
            File.Copy(Path.Combine(Repository.Root, file), Path.Combine(Root, file));
        }
    }

    public string Root => _temporary.Path;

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

    /// <summary>
    /// Puts a project that only reports files where the Launcher belongs, and an empty one for each mod.
    /// </summary>
    /// <param name="nativeLibrary">The Launcher reports the native library.</param>
    /// <param name="builtForTheBridge">Its assembly names the bridge.</param>
    /// <param name="restoredForTheBridge">Its dependency file does.</param>
    public void StandInForTheGame(bool nativeLibrary, bool builtForTheBridge, bool restoredForTheBridge)
    {
        const string LauncherName = "DualFrontier.Launcher";
        foreach (string reference in XDocument.Load(RepositoryFiles.DistributionProject).Descendants("ProjectReference")
                     .Select(element => ((string)element.Attribute("Include")!).Replace('\\', '/')))
        {
            string project = Path.GetFullPath(Path.Combine(Root, "distribution", reference));
            string folder = Path.GetDirectoryName(project)!;
            Directory.CreateDirectory(folder);
            if (Path.GetFileNameWithoutExtension(project) != LauncherName)
            {
                File.WriteAllText(project, "<Project><Target Name=\"GetRuntimeModFiles\" /></Project>");
                continue;
            }

            const string Assembly = LauncherName + ".dll";
            const string Dependencies = LauncherName + ".deps.json";
            File.WriteAllText(Path.Combine(folder, Assembly), builtForTheBridge ? "DualFrontier.DevBridge" : "");
            File.WriteAllText(
                Path.Combine(folder, Dependencies), restoredForTheBridge ? "\"DualFrontier.DevBridge/1.0.0\"" : "{}");
            string files = Assembly + ";" + Dependencies + (nativeLibrary ? ";DualFrontier.Core.Native.so" : "");
            File.WriteAllText(project,
                $"""
                <Project>
                  <Target Name="PublishItemsOutputGroup" Returns="@(File)">
                    <ItemGroup>
                      <Name Include="{files}" />
                      <File Include="@(Name->'$(MSBuildThisFileDirectory)%(Identity)')" RelativePath="%(Filename)%(Extension)" />
                    </ItemGroup>
                  </Target>
                </Project>
                """);
        }
    }

    /// <summary>Runs one target of the project and nothing before it but what it depends on.</summary>
    public Task<(int ExitCode, string Output)> RunAsync(string target, params string[] properties)
        => RunMsBuildAsync(["-t:" + target], properties);

    /// <summary>
    /// Publishes the project, without the Launcher and the mods: they would have to be built. So only the order of
    /// its targets among those of the SDK can be seen, and which folders they touch.
    /// </summary>
    public Task<(int ExitCode, string Output)> PublishAloneAsync(params string[] properties)
    {
        string path = Path.Combine(Root, "distribution", Path.GetFileName(RepositoryFiles.DistributionProject));
        XDocument project = XDocument.Load(path);
        project.Descendants("ProjectReference").Remove();
        project.Save(path);
        return RunMsBuildAsync(["-restore", "-t:Publish"], properties);
    }

    private async Task<(int ExitCode, string Output)> RunMsBuildAsync(string[] arguments, string[] properties)
    {
        ProcessStartInfo info = DotnetHost.Command(
            ["msbuild", "-nologo", .. arguments, .. properties.Select(property => "-p:" + property)]);
        info.WorkingDirectory = Path.Combine(Root, "distribution");

        // Seconds of work; the limits only stop a hang.
        BoundedChildProcess.Result build = await BoundedChildProcess.RunAsync(
            info, exitLimit: TimeSpan.FromMinutes(5), flushLimit: TimeSpan.FromSeconds(10));
        return (build.ExitCode, build.Stdout + build.Stderr);
    }

    public void Dispose() => _temporary.Dispose();
}
