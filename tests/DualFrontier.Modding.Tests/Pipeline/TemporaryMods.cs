using System;
using System.IO;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>Mod directories that one test needs. They are deleted with this object.</summary>
internal sealed class TemporaryMods : IDisposable
{
    private readonly DirectoryInfo _temporary = Directory.CreateTempSubdirectory("df-modding-tests-");

    /// <param name="directoryName">Name of the directory that holds the mods.</param>
    internal TemporaryMods(string directoryName = "mods")
        => Root = _temporary.CreateSubdirectory(directoryName).FullName;

    /// <summary>The directory that holds the mods.</summary>
    internal string Root { get; }

    /// <summary>
    /// Writes a manifest and no assembly: discovery accepts the directory, and the load fails.
    /// </summary>
    internal string Write(string id, string kind, string entryAssembly = "", string entryType = "")
    {
        string directory = Directory.CreateDirectory(Path.Combine(Root, id)).FullName;
        File.WriteAllText(
            Path.Combine(directory, "mod.manifest.json"),
            $$"""
            {
              "manifestVersion": "3", "id": "{{id}}", "name": "{{id}}", "version": "1.0.0",
              "kind": "{{kind}}", "entryAssembly": "{{entryAssembly}}", "entryType": "{{entryType}}"
            }
            """);
        return directory;
    }

    /// <summary>Copies a mod that the build deployed next to the tests.</summary>
    internal string CopyFixture(string name)
    {
        string target = Directory.CreateDirectory(Path.Combine(Root, name)).FullName;
        CopyFixtureFiles(name, target);
        return target;
    }

    /// <summary>Copies the files of a deployed mod into <paramref name="directory"/>.</summary>
    internal static void CopyFixtureFiles(string name, string directory, bool withManifest = true)
    {
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)))
        {
            string fileName = Path.GetFileName(file);
            if (withManifest || fileName != "mod.manifest.json")
                File.Copy(file, Path.Combine(directory, fileName));
        }
    }

    public void Dispose() => _temporary.Delete(recursive: true);
}
