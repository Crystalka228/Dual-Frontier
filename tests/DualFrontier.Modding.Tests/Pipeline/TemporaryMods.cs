using System;
using System.IO;
using DualFrontier.Modding.Tests.Sharing;

namespace DualFrontier.Modding.Tests.Pipeline;

/// <summary>Mod directories that one test needs. They are deleted with this object.</summary>
internal sealed class TemporaryMods : IDisposable
{
    private readonly TempDirectory _temporary = new();

    /// <param name="directoryName">Name of the directory that holds the mods.</param>
    internal TemporaryMods(string directoryName = "mods")
        => Root = Directory.CreateDirectory(_temporary.File(directoryName)).FullName;

    /// <summary>The directory that holds the mods.</summary>
    internal string Root { get; }

    /// <summary>
    /// Writes a manifest and no assembly: discovery accepts the directory, and the load fails.
    /// </summary>
    internal string Write(string id, string kind, string entryAssembly = "", string entryType = "")
    {
        string directory = Path.Combine(Root, id);
        TestManifest.Write(directory, id, kind, entryAssembly, entryType);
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
        foreach (string file in Directory.GetFiles(TestModPaths.Of(name)))
        {
            string fileName = Path.GetFileName(file);
            if (withManifest || fileName != TestManifest.FileName)
                File.Copy(file, Path.Combine(directory, fileName));
        }
    }

    public void Dispose() => _temporary.Dispose();
}
